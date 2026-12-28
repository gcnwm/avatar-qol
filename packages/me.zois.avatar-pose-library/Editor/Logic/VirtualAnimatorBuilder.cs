using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;
using Object = UnityEngine.Object;
using TrackingType = com.hhotatea.avatar_pose_library.logic.AnimationLayerBuilder.TrackingType;

namespace com.hhotatea.avatar_pose_library.logic
{
    internal static class VirtualAnimatorBuilder
    {
        private sealed class VirtualStateDraft
        {
            public readonly VirtualState State;
            public readonly List<VirtualStateTransition> Transitions = new List<VirtualStateTransition>();
            public readonly List<StateMachineBehaviour> Behaviours = new List<StateMachineBehaviour>();

            public VirtualStateDraft(VirtualState state)
            {
                State = state;
            }

            public VirtualStateTransition MakeTransition(VirtualStateDraft to, bool exit)
            {
                var t = VirtualStateTransition.Create();
                t.SetDestination(to.State);
                t.CanTransitionToSelf = false;
                t.HasFixedDuration = true;
                t.Duration = 0f;
                t.ExitTime = exit ? 0f : (float?)null;
                Transitions.Add(t);
                return t;
            }

            public VirtualStateTransition CreateLoopTransition(string param, bool invert)
            {
                var t = VirtualStateTransition.Create();
                t.SetDestination(State);
                t.CanTransitionToSelf = true;
                t.HasFixedDuration = true;
                t.Duration = 0f;
                t.ExitTime = null;
                t.Conditions = ImmutableList.Create(new AnimatorCondition
                {
                    mode = invert ? AnimatorConditionMode.IfNot : AnimatorConditionMode.If,
                    parameter = param,
                });
                Transitions.Add(t);
                return t;
            }

            public VirtualStateTransition DuplicateTransition(VirtualStateTransition source)
            {
                var copy = (VirtualStateTransition)source.Clone();
                Transitions.Add(copy);
                return copy;
            }

            public T AddBehaviour<T>() where T : StateMachineBehaviour
            {
                var b = ScriptableObject.CreateInstance<T>();
                if (b == null)
                {
                    throw new InvalidOperationException(
                        $"Failed to create {typeof(T).FullName} for animator state '{State.Name}'.");
                }
                Behaviours.Add(b);
                return b;
            }

            public VRCAvatarParameterDriver AddParameterDriver()
            {
                var driver = AddBehaviour<VRCAvatarParameterDriver>();
                if (driver.parameters == null)
                {
                    driver.parameters = new List<VRC_AvatarParameterDriver.Parameter>();
                }
                return driver;
            }
        }

        private sealed class VirtualStateMachineDraft
        {
            public readonly VirtualStateMachine Machine;
            private readonly HashSet<string> _usedNames;
            private readonly List<VirtualStateDraft> _stateDrafts;
            private readonly List<VirtualStateMachine.VirtualChildState> _childStates;
            private readonly List<VirtualStateTransition> _anyStateTransitions;

            public VirtualStateMachineDraft(CloneContext cloneCtx, int estimatedStates = 16)
            {
                Machine = VirtualStateMachine.Create(cloneCtx, string.Empty);
                _usedNames = new HashSet<string>(estimatedStates, StringComparer.Ordinal);
                _stateDrafts = new List<VirtualStateDraft>(estimatedStates);
                _childStates = new List<VirtualStateMachine.VirtualChildState>(estimatedStates);
                _anyStateTransitions = new List<VirtualStateTransition>(2);
            }

            public VirtualStateDraft AddState(string name, bool writeDefaultValues, VirtualMotion motion = null)
            {
                string uniqueName = MakeUniqueName(name);
                var state = VirtualState.Create(uniqueName);
                state.WriteDefaultValues = writeDefaultValues;
                state.Motion = motion;
                var draft = new VirtualStateDraft(state);
                _stateDrafts.Add(draft);
                _childStates.Add(new VirtualStateMachine.VirtualChildState
                {
                    State = state,
                    Position = Vector3.zero,
                });
                return draft;
            }

            public VirtualStateTransition AddAnyStateTransition(CloneContext cloneCtx, VirtualStateDraft destination, AnimatorCondition[] conditions)
            {
                // Preserve Unity's default exitTime = 0.75f on AnyState transitions with hasExitTime = false.
                var raw = new AnimatorStateTransition
                {
                    canTransitionToSelf = false,
                    hasExitTime = false,
                    exitTime = 0.75f,
                    hasFixedDuration = true,
                    duration = 0.1f,
                };
                var vt = VirtualStateTransition.Clone(cloneCtx, raw);
                vt.SetDestination(destination.State);
                vt.Conditions = ImmutableList.Create(conditions);
                _anyStateTransitions.Add(vt);
                return vt;
            }

            public VirtualStateMachine Commit()
            {
                for (int i = 0; i < _stateDrafts.Count; i++)
                {
                    var draft = _stateDrafts[i];
                    if (draft.Behaviours.Count > 0)
                    {
                        draft.State.Behaviours = draft.Behaviours.ToImmutableList();
                    }
                    if (draft.Transitions.Count > 0)
                    {
                        draft.State.Transitions = draft.Transitions.ToImmutableList();
                    }
                }

                if (_childStates.Count > 0)
                {
                    Machine.States = _childStates.ToImmutableList();
                    Machine.DefaultState = _childStates[0].State;
                }
                if (_anyStateTransitions.Count > 0)
                {
                    Machine.AnyStateTransitions = _anyStateTransitions.ToImmutableList();
                }

                return Machine;
            }

            private string MakeUniqueName(string baseName)
            {
                if (_usedNames.Add(baseName)) return baseName;
                int suffix = 0;
                while (true)
                {
                    string candidate = $"{baseName} {suffix}";
                    if (_usedNames.Add(candidate)) return candidate;
                    suffix++;
                }
            }
        }

        private readonly struct PoseLocomotionMotions
        {
            public readonly VirtualMotion Main;
            public readonly VirtualMotion Before;
            public readonly VirtualMotion After;

            public PoseLocomotionMotions(VirtualMotion main, VirtualMotion before, VirtualMotion after)
            {
                Main = main;
                Before = before;
                After = after;
            }
        }

        public readonly struct VirtualControllerSet
        {
            public readonly VirtualAnimatorController BaseLocomotion;
            public readonly VirtualAnimatorController ActionLocomotion;
            public readonly VirtualAnimatorController Tracking;
            public readonly VirtualAnimatorController Fx;

            public VirtualControllerSet(
                VirtualAnimatorController baseLocomotion,
                VirtualAnimatorController actionLocomotion,
                VirtualAnimatorController tracking,
                VirtualAnimatorController fx)
            {
                BaseLocomotion = baseLocomotion;
                ActionLocomotion = actionLocomotion;
                Tracking = tracking;
                Fx = fx;
            }
        }

        public static VirtualControllerSet BuildVirtualControllers(
            CloneContext cloneCtx,
            AvatarPoseData data,
            GameObject avatarRoot,
            MotionBuilder.ClipAnalysisCache clipCache,
            bool allowPureMarkers)
        {
            clipCache ??= new MotionBuilder.ClipAnalysisCache();
            bool writeDefault = data.writeDefaultType == WriteDefaultType.OverrideTrue;
            var allParams = data.Parameters;
            var controllerParams = BuildBaseParameters(data, allParams);
            var noneMotion = cloneCtx.Clone(MotionBuilder.NoneAnimation);
            var frameMotion = cloneCtx.Clone(MotionBuilder.FrameAnimation);
            var freshClipCloneCtx = new CloneContext(cloneCtx.PlatformBindings);
            var priority = new LayerPriority(0);

            var baseLoco = VirtualAnimatorController.Create(cloneCtx, string.Empty);
            var actionLoco = VirtualAnimatorController.Create(cloneCtx, string.Empty);
            MergeParameters(baseLoco, controllerParams);
            MergeParameters(actionLoco, controllerParams);
            if (data.enableLocomotionAnimator)
            {
                var (baseMotions, actionMotions) = BuildLocomotionMotions(
                    data, cloneCtx, freshClipCloneCtx, clipCache, allowPureMarkers, buildActionCopy: true);
                baseLoco.AddLayer(priority, BuildLocomotionLayer(data, writeDefault, cloneCtx, clipCache, noneMotion, baseMotions));
                actionLoco.AddLayer(priority, BuildLocomotionLayer(data, writeDefault, cloneCtx, clipCache, noneMotion, actionMotions));
            }

            var tracking = VirtualAnimatorController.Create(cloneCtx, string.Empty);
            MergeParameters(tracking, controllerParams);
            string guid = data.Guid;
            tracking.AddLayer(priority, BuildTrackingLayer(
                cloneCtx, data, writeDefault, noneMotion,
                TrackingType.Action, $"{ConstVariables.ActionParamPrefix}_{guid}", guid,
                isActive: false, defaultWeight: 0f));
            tracking.AddLayer(priority, BuildTrackingLayer(
                cloneCtx, data, writeDefault, noneMotion,
                TrackingType.Space, $"{ConstVariables.PoseSpaceParamPrefix}_{guid}", guid,
                isActive: true, defaultWeight: 0f));

            var fx = VirtualAnimatorController.Create(cloneCtx, string.Empty);
            MergeParameters(fx, controllerParams);
            var fxLayers = BuildFxLayers(
                data, writeDefault, avatarRoot, cloneCtx, freshClipCloneCtx, clipCache,
                allParams, noneMotion, frameMotion, allowPureMarkers);
            for (int i = 0; i < fxLayers.Count; i++)
            {
                fx.AddLayer(priority, fxLayers[i]);
            }

            return new VirtualControllerSet(baseLoco, actionLoco, tracking, fx);
        }

        public static AnimatorController BuildStandaloneLocomotionAnimator(
            AvatarPoseData data,
            bool writeDefault,
            MotionBuilder.ClipAnalysisCache clipCache)
        {
            clipCache ??= new MotionBuilder.ClipAnalysisCache();
            var cloneCtx = new CloneContext(VRChatPlatformAnimatorBindings.Instance);
            var vac = VirtualAnimatorController.Create(cloneCtx, string.Empty);
            var allParams = data.Parameters;
            MergeParameters(vac, BuildBaseParameters(data, allParams));

            if (data.enableLocomotionAnimator)
            {
                var noneMotion = cloneCtx.Clone(MotionBuilder.NoneAnimation);
                var freshClipCloneCtx = new CloneContext(cloneCtx.PlatformBindings);
                var (poseMotions, _) = BuildLocomotionMotions(
                    data, cloneCtx, freshClipCloneCtx, clipCache, allowPureMarkers: false, buildActionCopy: false);
                var layer = BuildLocomotionLayer(data, writeDefault, cloneCtx, clipCache, noneMotion, poseMotions);
                vac.AddLayer(new LayerPriority(0), layer);
            }

            return MaterializeController(vac);
        }

        public static AnimatorController BuildStandaloneFxAnimator(
            AvatarPoseData data,
            bool writeDefault,
            MotionBuilder.ClipAnalysisCache clipCache)
        {
            clipCache ??= new MotionBuilder.ClipAnalysisCache();
            var cloneCtx = new CloneContext(VRChatPlatformAnimatorBindings.Instance);
            var vac = VirtualAnimatorController.Create(cloneCtx, string.Empty);
            var allParams = data.Parameters;
            MergeParameters(vac, BuildBaseParameters(data, allParams));

            var noneMotion = cloneCtx.Clone(MotionBuilder.NoneAnimation);
            var frameMotion = cloneCtx.Clone(MotionBuilder.FrameAnimation);
            var freshClipCloneCtx = new CloneContext(cloneCtx.PlatformBindings);
            var layers = BuildFxLayers(
                data, writeDefault, avatarRoot: null, cloneCtx, freshClipCloneCtx, clipCache,
                allParams, noneMotion, frameMotion, allowPureMarkers: false);
            for (int i = 0; i < layers.Count; i++)
            {
                vac.AddLayer(new LayerPriority(0), layers[i]);
            }

            return MaterializeController(vac);
        }

        public static AnimatorController BuildStandaloneTrackingAnimator(
            AvatarPoseData data,
            bool writeDefault)
        {
            var cloneCtx = new CloneContext(VRChatPlatformAnimatorBindings.Instance);
            var vac = VirtualAnimatorController.Create(cloneCtx, string.Empty);
            var allParams = data.Parameters;
            MergeParameters(vac, BuildBaseParameters(data, allParams));

            var noneMotion = cloneCtx.Clone(MotionBuilder.NoneAnimation);
            string guid = data.Guid;
            vac.AddLayer(new LayerPriority(0), BuildTrackingLayer(
                cloneCtx, data, writeDefault, noneMotion,
                TrackingType.Action, $"{ConstVariables.ActionParamPrefix}_{guid}", guid,
                isActive: false, defaultWeight: 0f));
            vac.AddLayer(new LayerPriority(0), BuildTrackingLayer(
                cloneCtx, data, writeDefault, noneMotion,
                TrackingType.Space, $"{ConstVariables.PoseSpaceParamPrefix}_{guid}", guid,
                isActive: true, defaultWeight: 0f));

            return MaterializeController(vac);
        }

        private static AnimatorController MaterializeController(VirtualAnimatorController vac)
        {
            var controller = new AnimatorController { name = vac.Name };
            controller.parameters = vac.Parameters.Values.ToArray();

            var virtualLayers = vac.Layers.ToList();
            var virtIndexToPhys = new Dictionary<int, int>(virtualLayers.Count);
            for (int i = 0; i < virtualLayers.Count; i++)
            {
                virtIndexToPhys[virtualLayers[i].VirtualLayerIndex] = i;
            }

            var motionCache = new Dictionary<VirtualMotion, Motion>();
            Motion MaterializeMotion(VirtualMotion vm)
            {
                if (vm == null) return null;
                if (motionCache.TryGetValue(vm, out var existing)) return existing;

                if (vm is VirtualBlendTree vbt)
                {
                    var bt = new BlendTree
                    {
                        name = vbt.Name,
                        blendType = vbt.BlendType,
                        blendParameter = vbt.BlendParameter,
                        blendParameterY = vbt.BlendParameterY,
                        useAutomaticThresholds = vbt.UseAutomaticThresholds,
                    };
                    motionCache[vm] = bt;
                    var children = new ChildMotion[vbt.Children.Count];
                    for (int i = 0; i < children.Length; i++)
                    {
                        var c = vbt.Children[i];
                        children[i] = new ChildMotion
                        {
                            motion = MaterializeMotion(c.Motion),
                            threshold = c.Threshold,
                            position = c.Position,
                            timeScale = c.TimeScale,
                            cycleOffset = c.CycleOffset,
                            directBlendParameter = c.DirectBlendParameter,
                            mirror = c.Mirror,
                        };
                    }
                    bt.children = children;
                    return bt;
                }

                if (vm is VirtualClip vc)
                {
                    var clip = new AnimationClip
                    {
                        name = vc.Name,
                        wrapMode = vc.WrapMode,
                        frameRate = vc.FrameRate,
                        legacy = vc.Legacy,
                    };
                    var floatBindings = vc.GetFloatCurveBindings().ToArray();
                    if (floatBindings.Length > 0)
                    {
                        var curves = new AnimationCurve[floatBindings.Length];
                        for (int i = 0; i < floatBindings.Length; i++)
                            curves[i] = vc.GetFloatCurve(floatBindings[i]);
                        UnityEditor.AnimationUtility.SetEditorCurves(clip, floatBindings, curves);
                    }
                    var objBindings = vc.GetObjectCurveBindings().ToArray();
                    if (objBindings.Length > 0)
                    {
                        var objCurves = new ObjectReferenceKeyframe[objBindings.Length][];
                        for (int i = 0; i < objBindings.Length; i++)
                            objCurves[i] = vc.GetObjectCurve(objBindings[i]);
                        UnityEditor.AnimationUtility.SetObjectReferenceCurves(clip, objBindings, objCurves);
                    }
                    UnityEditor.AnimationUtility.SetAnimationClipSettings(clip, vc.Settings);
                    motionCache[vm] = clip;
                    return clip;
                }

                return null;
            }

            var layers = new AnimatorControllerLayer[virtualLayers.Count];
            for (int li = 0; li < virtualLayers.Count; li++)
            {
                var vl = virtualLayers[li];
                var vsm = vl.StateMachine;
                var sm = new AnimatorStateMachine { name = vsm.Name };

                var stateMap = new Dictionary<VirtualState, AnimatorState>(vsm.States.Count);
                var childStates = new ChildAnimatorState[vsm.States.Count];
                for (int si = 0; si < vsm.States.Count; si++)
                {
                    var vcs = vsm.States[si];
                    var vs = vcs.State;
                    var state = new AnimatorState
                    {
                        name = vs.Name,
                        writeDefaultValues = vs.WriteDefaultValues,
                        speed = vs.Speed,
                        speedParameterActive = vs.SpeedParameter != null,
                        speedParameter = vs.SpeedParameter ?? string.Empty,
                        mirror = vs.Mirror,
                        mirrorParameterActive = vs.MirrorParameter != null,
                        mirrorParameter = vs.MirrorParameter ?? string.Empty,
                        cycleOffset = vs.CycleOffset,
                        cycleOffsetParameterActive = vs.CycleOffsetParameter != null,
                        cycleOffsetParameter = vs.CycleOffsetParameter ?? string.Empty,
                        motion = MaterializeMotion(vs.Motion),
                    };
                    if (vs.Behaviours.Count > 0)
                    {
                        var behaviours = vs.Behaviours.ToArray();
                        for (int bi = 0; bi < behaviours.Length; bi++)
                        {
                            if (behaviours[bi] is VRCAnimatorLayerControl lc && virtIndexToPhys.TryGetValue(lc.layer, out int physIdx))
                            {
                                lc.layer = physIdx;
                            }
                        }
                        state.behaviours = behaviours;
                    }
                    stateMap[vs] = state;
                    childStates[si] = new ChildAnimatorState { state = state, position = vcs.Position };
                }

                AnimatorStateTransition MaterializeTransition(VirtualStateTransition vt, float defaultExitTime = 0f)
                {
                    return new AnimatorStateTransition
                    {
                        destinationState = vt.DestinationState != null && stateMap.TryGetValue(vt.DestinationState, out var dst) ? dst : null,
                        canTransitionToSelf = vt.CanTransitionToSelf,
                        hasExitTime = vt.ExitTime.HasValue,
                        exitTime = vt.ExitTime ?? defaultExitTime,
                        hasFixedDuration = vt.HasFixedDuration,
                        duration = vt.Duration,
                        offset = vt.Offset,
                        interruptionSource = vt.InterruptionSource,
                        orderedInterruption = vt.OrderedInterruption,
                        conditions = vt.Conditions.ToArray(),
                    };
                }

                for (int si = 0; si < vsm.States.Count; si++)
                {
                    var vs = vsm.States[si].State;
                    if (vs.Transitions.Count == 0) continue;
                    var transitions = new AnimatorStateTransition[vs.Transitions.Count];
                    for (int ti = 0; ti < transitions.Length; ti++)
                        transitions[ti] = MaterializeTransition(vs.Transitions[ti]);
                    stateMap[vs].transitions = transitions;
                }

                sm.states = childStates;
                if (vsm.DefaultState != null && stateMap.TryGetValue(vsm.DefaultState, out var defState))
                    sm.defaultState = defState;
                if (vsm.AnyStateTransitions.Count > 0)
                {
                    var anyTrans = new AnimatorStateTransition[vsm.AnyStateTransitions.Count];
                    for (int ti = 0; ti < anyTrans.Length; ti++)
                        anyTrans[ti] = MaterializeTransition(vsm.AnyStateTransitions[ti], defaultExitTime: 0.75f);
                    sm.anyStateTransitions = anyTrans;
                }

                layers[li] = new AnimatorControllerLayer
                {
                    name = vl.Name,
                    defaultWeight = vl.DefaultWeight,
                    blendingMode = vl.BlendingMode,
                    stateMachine = sm,
                };
            }

            controller.layers = layers;
            return controller;
        }

        private static void MergeParameters(
            VirtualAnimatorController target,
            List<AnimatorControllerParameter> sourceParams)
        {
            var destParams = target.Parameters;
            bool changed = false;
            for (int i = 0; i < sourceParams.Count; i++)
            {
                var param = sourceParams[i];
                if (destParams.TryGetValue(param.name, out var existing))
                {
                    if (existing.type != param.type)
                    {
                        var promoted = new AnimatorControllerParameter
                        {
                            type = AnimatorControllerParameterType.Float,
                            name = param.name,
                            defaultFloat = existing.type switch
                            {
                                AnimatorControllerParameterType.Bool => existing.defaultBool ? 1 : 0,
                                AnimatorControllerParameterType.Int => existing.defaultInt,
                                _ => 0,
                            },
                        };
                        destParams = destParams.SetItem(param.name, promoted);
                        changed = true;
                    }
                    continue;
                }
                destParams = destParams.SetItem(param.name, param);
                changed = true;
            }
            if (changed) target.Parameters = destParams;
        }

        private static List<AnimatorControllerParameter> BuildBaseParameters(
            AvatarPoseData poseLibrary,
            IReadOnlyList<string> poseParameters)
        {
            string guid = poseLibrary.Guid;

            var list = new List<AnimatorControllerParameter>(19 + poseParameters.Count)
            {
                new AnimatorControllerParameter { name = $"{ConstVariables.HeightParamPrefix}_{guid}", type = AnimatorControllerParameterType.Float, defaultFloat = 0.5f },
                new AnimatorControllerParameter { name = $"{ConstVariables.SpeedParamPrefix}_{guid}", type = AnimatorControllerParameterType.Float, defaultFloat = 0.5f },
                new AnimatorControllerParameter { name = $"{ConstVariables.AudioParamPrefix}_{guid}", type = AnimatorControllerParameterType.Float, defaultFloat = 1.0f },
                new AnimatorControllerParameter { name = $"{ConstVariables.MirrorParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool, defaultBool = false },
                new AnimatorControllerParameter { name = $"{ConstVariables.MirrorCycleOffsetParamPrefix}_{guid}", type = AnimatorControllerParameterType.Float, defaultFloat = 0f },
            };

            for (int i = 0; i < poseParameters.Count; i++)
            {
                list.Add(new AnimatorControllerParameter { name = poseParameters[i], type = AnimatorControllerParameterType.Int });
            }

            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.OnPlayParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.BaseParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.HeadParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.ArmParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.FootParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.FingerParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.FaceParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.ResetParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.ActionParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.PoseSpaceParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.DummyParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });
            list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.HeightUpdateParamPrefix}_{guid}", type = AnimatorControllerParameterType.Bool });

            for (int i = 0; i < ConstVariables.PoseFlagCount; i++)
            {
                list.Add(new AnimatorControllerParameter { name = $"{ConstVariables.FlagParamPrefix}_{guid}_{i}", type = AnimatorControllerParameterType.Int });
            }

            return list;
        }

        private static string[] BuildFlagParams(string guid)
        {
            var flagParams = new string[ConstVariables.PoseFlagCount];
            for (int i = 0; i < ConstVariables.PoseFlagCount; i++)
            {
                flagParams[i] = $"{ConstVariables.FlagParamPrefix}_{guid}_{i}";
            }
            return flagParams;
        }

        private static (AnimationClip clip, VirtualClip vc) CreateEmptyMarkerClip()
        {
            var clip = new AnimationClip();
            // Wrap while empty so VirtualClip.FromMarker's SerializedObject(clip) read
            // does not serialize curves into unmanaged memory.
            var vc = VirtualClip.FromMarker(clip);
            return (clip, vc);
        }

        private static VirtualClip CreateSecondMarkerClipWithRootLevel(
            AnimationClip firstClip,
            bool loopTime,
            float secondLevel,
            string secondName)
        {
            var (secondClip, vc2) = CreateEmptyMarkerClip();
            EditorUtility.CopySerialized(firstClip, secondClip);
            secondClip.name = secondName;
            secondClip.wrapMode = firstClip.wrapMode;
            var settings = UnityEditor.AnimationUtility.GetAnimationClipSettings(firstClip);
            settings.loopTime = loopTime;
            settings.level = secondLevel;
            UnityEditor.AnimationUtility.SetAnimationClipSettings(secondClip, settings);
            return vc2;
        }

        private static VirtualClip WrapTransientClip(CloneContext freshClipCloneCtx, AnimationClip clip)
        {
            var vc = VirtualClip.Clone(freshClipCloneCtx, clip);
            Object.DestroyImmediate(clip);
            return vc;
        }

        private static VirtualMotion CreateVirtualFxMotion(
            AnimationClip anim,
            bool loop,
            CloneContext freshClipCloneCtx,
            MotionBuilder.ClipAnalysisCache clipCache,
            VirtualMotion noneMotion)
        {
            if (anim == null) return noneMotion;
            var analysis = clipCache.Get(anim);
            string name = $"{analysis.Name}(Clone)_Fx";
            var fxClip = new AnimationClip();
            MotionBuilder.PopulatePartClipFromAnalysis(fxClip, analysis, MotionBuilder.AnimationPart.Fx, overrideLoop: loop, explicitName: name);
            return WrapTransientClip(freshClipCloneCtx, fxClip);
        }

        private static VirtualMotion CreateVirtualNonePartMotion(
            AnimationClip anim,
            CloneContext freshClipCloneCtx,
            MotionBuilder.ClipAnalysisCache clipCache,
            VirtualMotion noneMotion,
            bool allowPureMarkers)
        {
            if (anim == null) return noneMotion;
            var analysis = clipCache.Get(anim);
            if (allowPureMarkers)
            {
                // Duration-only clip containing solely FakeAnimationKey; no downstream pass rewrites it.
                var (markerClip, vc) = CreateEmptyMarkerClip();
                MotionBuilder.PopulatePartClipFromAnalysis(markerClip, analysis, MotionBuilder.AnimationPart.None);
                return vc;
            }
            var clip = new AnimationClip();
            MotionBuilder.PopulatePartClipFromAnalysis(clip, analysis, MotionBuilder.AnimationPart.None);
            return WrapTransientClip(freshClipCloneCtx, clip);
        }

        private static VirtualClip WrapSecondRootLevelClip(
            CloneContext freshClipCloneCtx,
            AnimationClip firstClip,
            bool loopTime,
            float secondLevel,
            string secondName)
        {
            var secondClip = Object.Instantiate(firstClip);
            secondClip.name = secondName;
            secondClip.wrapMode = firstClip.wrapMode;
            var settings = UnityEditor.AnimationUtility.GetAnimationClipSettings(firstClip);
            settings.loopTime = loopTime;
            settings.level = secondLevel;
            UnityEditor.AnimationUtility.SetAnimationClipSettings(secondClip, settings);
            return WrapTransientClip(freshClipCloneCtx, secondClip);
        }

        private static VirtualMotion CloneForActionController(VirtualMotion motion, bool useMarker)
        {
            if (motion == null || useMarker) return motion;
            return motion is VirtualClip vc ? vc.Clone() : motion;
        }

        private static (VirtualMotion baseMotion, VirtualMotion actionMotion) BuildVirtualLocomotionMotion(
            AnimationClip anim,
            bool loop,
            bool height,
            bool speed,
            string guid,
            CloneContext cloneCtx,
            CloneContext freshClipCloneCtx,
            MotionBuilder.ClipAnalysisCache clipCache,
            bool allowPureMarkers,
            bool buildActionCopy)
        {
            var analysis = anim != null ? clipCache.Get(anim) : null;
            var isMoveAnimation = analysis != null && analysis.IsMove;
            var appSettings = DynamicVariables.Settings;
            float minMaxHeight = appSettings.minMaxHeight;
            string baseName = analysis != null ? $"{analysis.Name}(Clone)_Locomotion" : "None_Locomotion";
            // Only clips containing strictly humanoid muscle/root/motion curves (no object paths,
            // no custom Animator parameters, no PPtr curves) are eligible for marker wrapping.
            bool useMarker = allowPureMarkers && analysis != null && analysis.IsPureHumanoidLocomotion;

            var vbt = VirtualBlendTree.Create(string.Empty);
            VirtualBlendTree actionVbt = buildActionCopy ? VirtualBlendTree.Create(string.Empty) : null;
            string heightParam = $"{ConstVariables.HeightParamPrefix}_{guid}";
            string speedParam = $"{ConstVariables.SpeedParamPrefix}_{guid}";

            if (isMoveAnimation)
            {
                VirtualMotion vm0, vm1;
                if (!height)
                {
                    if (useMarker)
                    {
                        var (c, vc) = CreateEmptyMarkerClip();
                        MotionBuilder.PopulatePartClipFromAnalysis(
                            c, analysis, MotionBuilder.AnimationPart.Locomotion, overrideLoop: loop, explicitName: baseName);
                        vm0 = vm1 = vc;
                    }
                    else
                    {
                        var c = MotionBuilder.CreatePartClipFromAnalysis(
                            analysis, MotionBuilder.AnimationPart.Locomotion, overrideLoop: loop, explicitName: baseName);
                        vm0 = vm1 = WrapTransientClip(freshClipCloneCtx, c);
                    }
                }
                else if (analysis.HasMotionTY)
                {
                    if (useMarker)
                    {
                        var (c0, vc0) = CreateEmptyMarkerClip();
                        MotionBuilder.PopulateMotionLevelClipFromAnalysis(c0, analysis, loop, minMaxHeight, $"{baseName}_levelM{minMaxHeight}");
                        var (c1, vc1) = CreateEmptyMarkerClip();
                        MotionBuilder.PopulateMotionLevelClipFromAnalysis(c1, analysis, loop, -minMaxHeight, $"{baseName}_levelM{-minMaxHeight}");
                        vm0 = vc0;
                        vm1 = vc1;
                    }
                    else
                    {
                        var c0 = MotionBuilder.CreateMotionLevelClipFromAnalysis(analysis, loop, minMaxHeight, $"{baseName}_levelM{minMaxHeight}");
                        var c1 = MotionBuilder.CreateMotionLevelClipFromAnalysis(analysis, loop, -minMaxHeight, $"{baseName}_levelM{-minMaxHeight}");
                        vm0 = WrapTransientClip(freshClipCloneCtx, c0);
                        vm1 = WrapTransientClip(freshClipCloneCtx, c1);
                    }
                }
                else
                {
                    if (useMarker)
                    {
                        var (c0, vc0) = CreateEmptyMarkerClip();
                        MotionBuilder.PopulateMotionLevelClipFromAnalysis(c0, analysis, loop, minMaxHeight, $"{baseName}_levelR{minMaxHeight}");
                        vm0 = vc0;
                        vm1 = CreateSecondMarkerClipWithRootLevel(c0, loop, analysis.Settings.level - minMaxHeight, $"{baseName}_levelR{-minMaxHeight}");
                    }
                    else
                    {
                        var c0 = MotionBuilder.CreateMotionLevelClipFromAnalysis(analysis, loop, minMaxHeight, $"{baseName}_levelR{minMaxHeight}");
                        vm1 = WrapSecondRootLevelClip(freshClipCloneCtx, c0, loop, analysis.Settings.level - minMaxHeight, $"{baseName}_levelR{-minMaxHeight}");
                        vm0 = WrapTransientClip(freshClipCloneCtx, c0);
                    }
                }

                vbt.BlendType = BlendTreeType.Simple1D;
                vbt.BlendParameter = heightParam;
                vbt.UseAutomaticThresholds = false;
                vbt.Children = ImmutableList.Create(
                    new VirtualBlendTree.VirtualChildMotion { Motion = vm0, Threshold = 0f, TimeScale = 1f, DirectBlendParameter = "Blend" },
                    new VirtualBlendTree.VirtualChildMotion { Motion = vm1, Threshold = 1f, TimeScale = 1f, DirectBlendParameter = "Blend" }
                );

                if (actionVbt != null)
                {
                    var avm0 = CloneForActionController(vm0, useMarker);
                    var avm1 = ReferenceEquals(vm1, vm0) ? avm0 : CloneForActionController(vm1, useMarker);
                    actionVbt.BlendType = BlendTreeType.Simple1D;
                    actionVbt.BlendParameter = heightParam;
                    actionVbt.UseAutomaticThresholds = false;
                    actionVbt.Children = ImmutableList.Create(
                        new VirtualBlendTree.VirtualChildMotion { Motion = avm0, Threshold = 0f, TimeScale = 1f, DirectBlendParameter = "Blend" },
                        new VirtualBlendTree.VirtualChildMotion { Motion = avm1, Threshold = 1f, TimeScale = 1f, DirectBlendParameter = "Blend" }
                    );
                }
            }
            else
            {
                VirtualMotion vm00, vm01, vm10, vm11;
                if (analysis == null)
                {
                    var noneVm = cloneCtx.Clone(MotionBuilder.NoneAnimation);
                    vm00 = vm01 = vm10 = vm11 = noneVm;
                }
                else if (speed)
                {
                    string moveName = $"{baseName}_move";
                    float noiseScale = appSettings.motionNoiseScale;
                    if (!height)
                    {
                        if (useMarker)
                        {
                            var (c0, vc0) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateIdleClipFromAnalysis(c0, analysis, 0f, moveName);
                            var (c1, vc1) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateIdleClipFromAnalysis(c1, analysis, noiseScale, moveName);
                            vm00 = vm01 = vc0;
                            vm10 = vm11 = vc1;
                        }
                        else
                        {
                            var c0 = MotionBuilder.CreateIdleClipFromAnalysis(analysis, 0f, moveName);
                            var c1 = MotionBuilder.CreateIdleClipFromAnalysis(analysis, noiseScale, moveName);
                            vm00 = vm01 = WrapTransientClip(freshClipCloneCtx, c0);
                            vm10 = vm11 = WrapTransientClip(freshClipCloneCtx, c1);
                        }
                    }
                    else if (analysis.HasMotionTY)
                    {
                        if (useMarker)
                        {
                            var (c00, vc00) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateIdleClipFromAnalysis(c00, analysis, 0f, $"{moveName}_levelM{minMaxHeight}", minMaxHeight, true);
                            var (c01, vc01) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateIdleClipFromAnalysis(c01, analysis, 0f, $"{moveName}_levelM{-minMaxHeight}", -minMaxHeight, true);
                            var (c10, vc10) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateIdleClipFromAnalysis(c10, analysis, noiseScale, $"{moveName}_levelM{minMaxHeight}", minMaxHeight, true);
                            var (c11, vc11) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateIdleClipFromAnalysis(c11, analysis, noiseScale, $"{moveName}_levelM{-minMaxHeight}", -minMaxHeight, true);
                            vm00 = vc00;
                            vm01 = vc01;
                            vm10 = vc10;
                            vm11 = vc11;
                        }
                        else
                        {
                            var c00 = MotionBuilder.CreateIdleClipFromAnalysis(analysis, 0f, $"{moveName}_levelM{minMaxHeight}", minMaxHeight, true);
                            var c01 = MotionBuilder.CreateIdleClipFromAnalysis(analysis, 0f, $"{moveName}_levelM{-minMaxHeight}", -minMaxHeight, true);
                            var c10 = MotionBuilder.CreateIdleClipFromAnalysis(analysis, noiseScale, $"{moveName}_levelM{minMaxHeight}", minMaxHeight, true);
                            var c11 = MotionBuilder.CreateIdleClipFromAnalysis(analysis, noiseScale, $"{moveName}_levelM{-minMaxHeight}", -minMaxHeight, true);
                            vm00 = WrapTransientClip(freshClipCloneCtx, c00);
                            vm01 = WrapTransientClip(freshClipCloneCtx, c01);
                            vm10 = WrapTransientClip(freshClipCloneCtx, c10);
                            vm11 = WrapTransientClip(freshClipCloneCtx, c11);
                        }
                    }
                    else
                    {
                        if (useMarker)
                        {
                            var (c00, vc00) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateIdleClipFromAnalysis(c00, analysis, 0f, $"{moveName}_levelR{minMaxHeight}", minMaxHeight, false);
                            vm00 = vc00;
                            vm01 = CreateSecondMarkerClipWithRootLevel(c00, true, analysis.Settings.level - minMaxHeight, $"{moveName}_levelR{-minMaxHeight}");

                            var (c10, vc10) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateIdleClipFromAnalysis(c10, analysis, noiseScale, $"{moveName}_levelR{minMaxHeight}", minMaxHeight, false);
                            vm10 = vc10;
                            vm11 = CreateSecondMarkerClipWithRootLevel(c10, true, analysis.Settings.level - minMaxHeight, $"{moveName}_levelR{-minMaxHeight}");
                        }
                        else
                        {
                            var c00 = MotionBuilder.CreateIdleClipFromAnalysis(analysis, 0f, $"{moveName}_levelR{minMaxHeight}", minMaxHeight, false);
                            vm01 = WrapSecondRootLevelClip(freshClipCloneCtx, c00, true, analysis.Settings.level - minMaxHeight, $"{moveName}_levelR{-minMaxHeight}");
                            vm00 = WrapTransientClip(freshClipCloneCtx, c00);

                            var c10 = MotionBuilder.CreateIdleClipFromAnalysis(analysis, noiseScale, $"{moveName}_levelR{minMaxHeight}", minMaxHeight, false);
                            vm11 = WrapSecondRootLevelClip(freshClipCloneCtx, c10, true, analysis.Settings.level - minMaxHeight, $"{moveName}_levelR{-minMaxHeight}");
                            vm10 = WrapTransientClip(freshClipCloneCtx, c10);
                        }
                    }
                }
                else
                {
                    if (!height)
                    {
                        if (useMarker)
                        {
                            var (c, vc) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulatePartClipFromAnalysis(
                                c, analysis, MotionBuilder.AnimationPart.Locomotion, overrideLoop: loop, explicitName: baseName);
                            vm00 = vm01 = vm10 = vm11 = vc;
                        }
                        else
                        {
                            var c = MotionBuilder.CreatePartClipFromAnalysis(
                                analysis, MotionBuilder.AnimationPart.Locomotion, overrideLoop: loop, explicitName: baseName);
                            vm00 = vm01 = vm10 = vm11 = WrapTransientClip(freshClipCloneCtx, c);
                        }
                    }
                    else if (analysis.HasMotionTY)
                    {
                        if (useMarker)
                        {
                            var (c0, vc0) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateMotionLevelClipFromAnalysis(c0, analysis, loop, minMaxHeight, $"{baseName}_levelM{minMaxHeight}");
                            var (c1, vc1) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateMotionLevelClipFromAnalysis(c1, analysis, loop, -minMaxHeight, $"{baseName}_levelM{-minMaxHeight}");
                            vm00 = vm10 = vc0;
                            vm01 = vm11 = vc1;
                        }
                        else
                        {
                            var c0 = MotionBuilder.CreateMotionLevelClipFromAnalysis(analysis, loop, minMaxHeight, $"{baseName}_levelM{minMaxHeight}");
                            var c1 = MotionBuilder.CreateMotionLevelClipFromAnalysis(analysis, loop, -minMaxHeight, $"{baseName}_levelM{-minMaxHeight}");
                            vm00 = vm10 = WrapTransientClip(freshClipCloneCtx, c0);
                            vm01 = vm11 = WrapTransientClip(freshClipCloneCtx, c1);
                        }
                    }
                    else
                    {
                        if (useMarker)
                        {
                            var (c0, vc0) = CreateEmptyMarkerClip();
                            MotionBuilder.PopulateMotionLevelClipFromAnalysis(c0, analysis, loop, minMaxHeight, $"{baseName}_levelR{minMaxHeight}");
                            var vc1 = CreateSecondMarkerClipWithRootLevel(c0, loop, analysis.Settings.level - minMaxHeight, $"{baseName}_levelR{-minMaxHeight}");
                            vm00 = vm10 = vc0;
                            vm01 = vm11 = vc1;
                        }
                        else
                        {
                            var c0 = MotionBuilder.CreateMotionLevelClipFromAnalysis(analysis, loop, minMaxHeight, $"{baseName}_levelR{minMaxHeight}");
                            var vc1 = WrapSecondRootLevelClip(freshClipCloneCtx, c0, loop, analysis.Settings.level - minMaxHeight, $"{baseName}_levelR{-minMaxHeight}");
                            var vc0 = WrapTransientClip(freshClipCloneCtx, c0);
                            vm00 = vm10 = vc0;
                            vm01 = vm11 = vc1;
                        }
                    }
                }

                vbt.BlendType = BlendTreeType.FreeformCartesian2D;
                vbt.BlendParameter = heightParam;
                vbt.BlendParameterY = speedParam;
                vbt.Children = ImmutableList.Create(
                    new VirtualBlendTree.VirtualChildMotion { Motion = vm00, Position = new Vector2(0f, 0f), TimeScale = 1f, DirectBlendParameter = "Blend" },
                    new VirtualBlendTree.VirtualChildMotion { Motion = vm01, Position = new Vector2(1f, 0f), TimeScale = 1f, DirectBlendParameter = "Blend" },
                    new VirtualBlendTree.VirtualChildMotion { Motion = vm10, Position = new Vector2(0f, 1f), TimeScale = 1f, DirectBlendParameter = "Blend" },
                    new VirtualBlendTree.VirtualChildMotion { Motion = vm11, Position = new Vector2(1f, 1f), TimeScale = 1f, DirectBlendParameter = "Blend" }
                );

                if (actionVbt != null)
                {
                    bool shareClip = useMarker || analysis == null;
                    var avm00 = CloneForActionController(vm00, shareClip);
                    var avm01 = ReferenceEquals(vm01, vm00) ? avm00 : CloneForActionController(vm01, shareClip);
                    var avm10 = ReferenceEquals(vm10, vm00) ? avm00 : (ReferenceEquals(vm10, vm01) ? avm01 : CloneForActionController(vm10, shareClip));
                    var avm11 = ReferenceEquals(vm11, vm00) ? avm00 : (ReferenceEquals(vm11, vm01) ? avm01 : (ReferenceEquals(vm11, vm10) ? avm10 : CloneForActionController(vm11, shareClip)));
                    actionVbt.BlendType = BlendTreeType.FreeformCartesian2D;
                    actionVbt.BlendParameter = heightParam;
                    actionVbt.BlendParameterY = speedParam;
                    actionVbt.Children = ImmutableList.Create(
                        new VirtualBlendTree.VirtualChildMotion { Motion = avm00, Position = new Vector2(0f, 0f), TimeScale = 1f, DirectBlendParameter = "Blend" },
                        new VirtualBlendTree.VirtualChildMotion { Motion = avm01, Position = new Vector2(1f, 0f), TimeScale = 1f, DirectBlendParameter = "Blend" },
                        new VirtualBlendTree.VirtualChildMotion { Motion = avm10, Position = new Vector2(0f, 1f), TimeScale = 1f, DirectBlendParameter = "Blend" },
                        new VirtualBlendTree.VirtualChildMotion { Motion = avm11, Position = new Vector2(1f, 1f), TimeScale = 1f, DirectBlendParameter = "Blend" }
                    );
                }
            }

            return (vbt, actionVbt);
        }

        private static (List<PoseLocomotionMotions> baseMotions, List<PoseLocomotionMotions> actionMotions) BuildLocomotionMotions(
            AvatarPoseData data,
            CloneContext cloneCtx,
            CloneContext freshClipCloneCtx,
            MotionBuilder.ClipAnalysisCache clipCache,
            bool allowPureMarkers,
            bool buildActionCopy)
        {
            var baseList = new List<PoseLocomotionMotions>(data.PoseCount);
            var actionList = buildActionCopy ? new List<PoseLocomotionMotions>(data.PoseCount) : null;
            string guid = data.Guid;
            bool height = data.enableHeightParam;
            bool speed = data.enableSpeedParam;

            foreach (var category in data.categories)
            {
                foreach (var pose in category.poses)
                {
                    var anim = clipCache.GetSafeAnimation(pose.animationClip, pose.beforeAnimationClip, pose.afterAnimationClip);
                    var (mainB, mainA) = BuildVirtualLocomotionMotion(anim, pose.tracking.loop, height, speed, guid, cloneCtx, freshClipCloneCtx, clipCache, allowPureMarkers, buildActionCopy);
                    VirtualMotion beforeB = null, beforeA = null;
                    if (pose.beforeAnimationClip)
                    {
                        (beforeB, beforeA) = BuildVirtualLocomotionMotion(pose.beforeAnimationClip, pose.tracking.loop, height, speed, guid, cloneCtx, freshClipCloneCtx, clipCache, allowPureMarkers, buildActionCopy);
                    }
                    VirtualMotion afterB = null, afterA = null;
                    if (pose.afterAnimationClip)
                    {
                        (afterB, afterA) = BuildVirtualLocomotionMotion(pose.afterAnimationClip, pose.tracking.loop, height, speed, guid, cloneCtx, freshClipCloneCtx, clipCache, allowPureMarkers, buildActionCopy);
                    }
                    baseList.Add(new PoseLocomotionMotions(mainB, beforeB, afterB));
                    actionList?.Add(new PoseLocomotionMotions(mainA, beforeA, afterA));
                }
            }
            return (baseList, actionList);
        }

        private static VirtualLayer BuildLocomotionLayer(
            AvatarPoseData data,
            bool writeDefault,
            CloneContext cloneCtx,
            MotionBuilder.ClipAnalysisCache clipCache,
            VirtualMotion noneMotion,
            List<PoseLocomotionMotions> poseMotions)
        {
            string guid = data.Guid;
            var sm = new VirtualStateMachineDraft(cloneCtx, data.PoseCount + 16);
            var defaultState = sm.AddState("Default", writeDefault, noneMotion);
            sm.AddAnyStateTransition(cloneCtx, defaultState, new[]
            {
                new AnimatorCondition
                {
                    mode = AnimatorConditionMode.If,
                    parameter = $"{ConstVariables.ResetParamPrefix}_{guid}",
                }
            });

            string mirrorParam = $"{ConstVariables.MirrorParamPrefix}_{guid}";
            string speedParam = $"{ConstVariables.SpeedParamPrefix}_{guid}";
            string cycleOffsetParam = $"{ConstVariables.MirrorCycleOffsetParamPrefix}_{guid}";
            var flagParams = BuildFlagParams(guid);

            int motionIdx = 0;
            foreach (var category in data.categories)
            {
                foreach (var pose in category.poses)
                {
                    var motions = poseMotions[motionIdx++];
                    bool isMove = clipCache.IsMove(pose.animationClip);
                    var flags = pose.GetAnimatorFlag();
                    string valueStr = pose.Value.ToString();

                    var poseState = sm.AddState("Pose_" + valueStr, writeDefault, motions.Main);
                    poseState.State.MirrorParameter = mirrorParam;
                    if (isMove)
                    {
                        poseState.State.Speed = pose.tracking.motionSpeed * 2f;
                        poseState.State.SpeedParameter = speedParam;
                        if (pose.tracking.loop)
                        {
                            poseState.State.CycleOffsetParameter = cycleOffsetParam;
                        }
                    }

                    var inCondsBuilder = ImmutableList.CreateBuilder<AnimatorCondition>();
                    for (int i = 0; i < flags.Length; i++)
                    {
                        inCondsBuilder.Add(new AnimatorCondition
                        {
                            mode = AnimatorConditionMode.Equals,
                            parameter = flagParams[i],
                            threshold = flags[i],
                        });
                    }
                    var inConds = inCondsBuilder.ToImmutable();

                    if (pose.beforeAnimationClip)
                    {
                        var beforeState = sm.AddState("Before_" + valueStr, writeDefault, motions.Before);
                        beforeState.State.MirrorParameter = mirrorParam;

                        var joinTransition = defaultState.MakeTransition(beforeState, false);
                        joinTransition.Conditions = inConds;

                        var bypassTransition = beforeState.MakeTransition(poseState, true);
                        bypassTransition.Duration = 0.1f;
                    }
                    else
                    {
                        var joinTransition = defaultState.MakeTransition(poseState, false);
                        joinTransition.Conditions = inConds;
                    }

                    if (pose.afterAnimationClip)
                    {
                        var afterState = sm.AddState("After_" + valueStr, writeDefault, motions.After);
                        afterState.State.MirrorParameter = mirrorParam;

                        for (int i = 0; i < flags.Length; i++)
                        {
                            var leftTransition = poseState.MakeTransition(afterState, false);
                            leftTransition.Conditions = ImmutableList.Create(new AnimatorCondition
                            {
                                mode = AnimatorConditionMode.NotEqual,
                                parameter = flagParams[i],
                                threshold = flags[i],
                            });
                        }

                        var bypassTransition = afterState.MakeTransition(defaultState, true);
                        bypassTransition.Duration = 0.1f;
                    }
                    else
                    {
                        for (int i = 0; i < flags.Length; i++)
                        {
                            var leftTransition = poseState.MakeTransition(defaultState, false);
                            leftTransition.Conditions = ImmutableList.Create(new AnimatorCondition
                            {
                                mode = AnimatorConditionMode.NotEqual,
                                parameter = flagParams[i],
                                threshold = flags[i],
                            });
                        }
                    }
                }
            }

            var layer = VirtualLayer.Create(cloneCtx, $"{ConstVariables.MotionAnimatorPrefix}_{guid}");
            layer.DefaultWeight = 1f;
            layer.BlendingMode = AnimatorLayerBlendingMode.Override;
            layer.StateMachine = sm.Commit();
            return layer;
        }

        private static List<VirtualLayer> BuildFxLayers(
            AvatarPoseData data,
            bool writeDefault,
            GameObject avatarRoot,
            CloneContext cloneCtx,
            CloneContext freshClipCloneCtx,
            MotionBuilder.ClipAnalysisCache clipCache,
            IReadOnlyList<string> allParameters,
            VirtualMotion noneMotion,
            VirtualMotion frameMotion,
            bool allowPureMarkers)
        {
            var layers = new List<VirtualLayer>(12);
            string guid = data.Guid;
            int poseCount = data.PoseCount;

            string speedParam = $"{ConstVariables.SpeedParamPrefix}_{guid}";
            string actionParam = $"{ConstVariables.ActionParamPrefix}_{guid}";
            string onPlayParam = $"{ConstVariables.OnPlayParamPrefix}_{guid}";
            string mirrorParam = $"{ConstVariables.MirrorParamPrefix}_{guid}";
            string cycleOffsetParam = $"{ConstVariables.MirrorCycleOffsetParamPrefix}_{guid}";
            string audioParam = $"{ConstVariables.AudioParamPrefix}_{guid}";
            string audioSourcePath = $"{ConstVariables.AudioParamPrefix}_{guid}";
            string resetParam = $"{ConstVariables.ResetParamPrefix}_{guid}";
            string headParam = $"{ConstVariables.HeadParamPrefix}_{guid}";
            string armParam = $"{ConstVariables.ArmParamPrefix}_{guid}";
            string footParam = $"{ConstVariables.FootParamPrefix}_{guid}";
            string fingerParam = $"{ConstVariables.FingerParamPrefix}_{guid}";
            string baseParam = $"{ConstVariables.BaseParamPrefix}_{guid}";
            string faceParam = $"{ConstVariables.FaceParamPrefix}_{guid}";
            var flagParams = BuildFlagParams(guid);

            // OnPlay turns off when After starts, before Reset. With After clips, keep the FX layer
            // on until it is back in Default. Other libraries keep the official 1.2.44 timing.
            bool holdFxLayer = data.enableFxAnimator &&
                data.categories.Any(category => category.poses.Any(pose => pose.afterAnimationClip));

            // 1. Param layer (ModularAvatarMergeAnimator promotes the first layer's weight to 1f on merge)
            {
                var sm = new VirtualStateMachineDraft(cloneCtx, poseCount * 2 + allParameters.Count + 8);
                var defaultState = sm.AddState("Default", writeDefault, noneMotion);
                var resetState = sm.AddState("Reset", writeDefault, frameMotion);
                {
                    var driver = resetState.AddParameterDriver();
                    for (int i = 0; i < ConstVariables.PoseFlagCount; i++)
                    {
                        driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                        {
                            type = VRC_AvatarParameterDriver.ChangeType.Set,
                            name = flagParams[i],
                            value = 0,
                        });
                    }
                    driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                    {
                        type = VRC_AvatarParameterDriver.ChangeType.Set,
                        name = resetParam,
                        value = 0f,
                    });
                    driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                    {
                        type = VRC_AvatarParameterDriver.ChangeType.Set,
                        name = onPlayParam,
                        value = 0f,
                    });
                }
                resetState.MakeTransition(defaultState, true);

                var preResets = new Dictionary<string, VirtualStateDraft>(allParameters.Count);
                var preResetConds = new ImmutableList<AnimatorCondition>[allParameters.Count];
                for (int i = 0; i < allParameters.Count; i++)
                {
                    string param = allParameters[i];
                    var preResetState = sm.AddState("PreReset" + param, writeDefault, frameMotion);
                    var driver = preResetState.AddParameterDriver();
                    driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                    {
                        type = VRC_AvatarParameterDriver.ChangeType.Set,
                        name = param,
                        value = 0,
                    });
                    preResetState.MakeTransition(resetState, true);
                    preResets.Add(param, preResetState);
                    preResetConds[i] = ImmutableList.Create(new AnimatorCondition
                    {
                        mode = AnimatorConditionMode.NotEqual,
                        parameter = param,
                        threshold = 0,
                    });
                }

                sm.AddAnyStateTransition(cloneCtx, defaultState, new[]
                {
                    new AnimatorCondition { mode = AnimatorConditionMode.If, parameter = resetParam }
                });

                foreach (var category in data.categories)
                {
                    foreach (var pose in category.poses)
                    {
                        bool isMove = clipCache.IsMove(pose.animationClip);
                        var anim = clipCache.GetSafeAnimation(pose.animationClip, pose.beforeAnimationClip, pose.afterAnimationClip);
                        string valueStr = pose.Value.ToString();
                        string poseParam = pose.Parameter;
                        var flags = pose.GetAnimatorFlag();

                        var reserveState = sm.AddState("Reserve_" + valueStr, writeDefault, frameMotion);
                        {
                            var driver = reserveState.AddParameterDriver();
                            driver.parameters.Capacity = 3 + flags.Length;
                            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                            {
                                type = VRC_AvatarParameterDriver.ChangeType.Set,
                                name = speedParam,
                                value = pose.tracking.motionSpeed == 0f ? 0f : 0.5f,
                            });
                            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                            {
                                type = VRC_AvatarParameterDriver.ChangeType.Set,
                                name = actionParam,
                                value = 1f,
                            });
                            for (int i = 0; i < flags.Length; i++)
                            {
                                driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                                {
                                    type = VRC_AvatarParameterDriver.ChangeType.Set,
                                    name = flagParams[i],
                                    value = flags[i],
                                });
                            }
                            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                            {
                                type = VRC_AvatarParameterDriver.ChangeType.Set,
                                name = onPlayParam,
                                value = 1f,
                            });
                            if (data.suppressAdditiveAnimator)
                            {
                                var action = reserveState.AddBehaviour<VRCPlayableLayerControl>();
                                action.layer = VRC_PlayableLayerControl.BlendableLayer.Action;
                                action.goalWeight = 1f;
                            }
                        }

                        var poseState = sm.AddState("Pose_" + valueStr, writeDefault,
                            CreateVirtualNonePartMotion(anim, freshClipCloneCtx, clipCache, noneMotion, allowPureMarkers));
                        if (isMove)
                        {
                            poseState.State.Speed = pose.tracking.motionSpeed * 2f;
                            poseState.State.SpeedParameter = speedParam;
                        }
                        if (pose.audioClip)
                        {
                            var vapa = poseState.AddBehaviour<VRCAnimatorPlayAudio>();
                            vapa.SourcePath = audioSourcePath;
                            vapa.VolumeApplySettings = VRC_AnimatorPlayAudio.ApplySettings.NeverApply;
                            vapa.PitchApplySettings = VRC_AnimatorPlayAudio.ApplySettings.NeverApply;
                            vapa.ClipsApplySettings = VRC_AnimatorPlayAudio.ApplySettings.AlwaysApply;
                            vapa.Clips = new[] { pose.audioClip };
                            vapa.LoopApplySettings = VRC_AnimatorPlayAudio.ApplySettings.AlwaysApply;
                            vapa.Loop = pose.tracking.loop;
                            vapa.PlayOnEnter = true;
                            vapa.StopOnEnter = false;
                            vapa.PlayOnExit = false;
                            vapa.StopOnExit = true;
                        }

                        var joinTransition = defaultState.MakeTransition(reserveState, false);
                        joinTransition.Conditions = ImmutableList.Create(new AnimatorCondition
                        {
                            mode = AnimatorConditionMode.Equals,
                            parameter = poseParam,
                            threshold = pose.Value,
                        });

                        if (pose.beforeAnimationClip)
                        {
                            var beforeState = sm.AddState("Before_" + valueStr, writeDefault,
                                CreateVirtualNonePartMotion(pose.beforeAnimationClip, freshClipCloneCtx, clipCache, noneMotion, allowPureMarkers));
                            beforeState.State.MirrorParameter = mirrorParam;

                            var bypassTransition = reserveState.MakeTransition(beforeState, true);
                            bypassTransition.Duration = 0.1f;
                            beforeState.MakeTransition(poseState, true);
                        }
                        else
                        {
                            reserveState.MakeTransition(poseState, true);
                        }

                        var leftTransition = poseState.MakeTransition(resetState, false);
                        leftTransition.Conditions = ImmutableList.Create(new AnimatorCondition
                        {
                            mode = AnimatorConditionMode.NotEqual,
                            parameter = poseParam,
                            threshold = pose.Value,
                        });

                        var preResetState = preResets[poseParam];
                        for (int i = 0; i < allParameters.Count; i++)
                        {
                            string parameter = allParameters[i];
                            if (parameter == poseParam) continue;
                            var preResetTransition = poseState.MakeTransition(preResetState, false);
                            preResetTransition.Conditions = preResetConds[i];
                        }

                        if (!pose.tracking.loop)
                        {
                            poseState.MakeTransition(preResetState, true);
                        }
                    }
                }

                var paramLayer = VirtualLayer.Create(cloneCtx, $"{ConstVariables.ParamAnimatorPrefix}_{guid}");
                paramLayer.DefaultWeight = 0f;
                paramLayer.BlendingMode = AnimatorLayerBlendingMode.Override;
                paramLayer.StateMachine = sm.Commit();
                layers.Add(paramLayer);
            }

            // 2. FX layer
            if (data.enableFxAnimator)
            {
                var sm = new VirtualStateMachineDraft(cloneCtx, poseCount + 8);
                var defaultState = sm.AddState("Default", writeDefault, noneMotion);
                if (holdFxLayer)
                {
                    defaultState.AddParameterDriver().parameters.Add(new VRC_AvatarParameterDriver.Parameter
                    {
                        type = VRC_AvatarParameterDriver.ChangeType.Set,
                        name = faceParam,
                        value = 0f,
                    });
                }

                VirtualMotion resetMotion = frameMotion;
                if (data.enableAutoResetAnim && avatarRoot != null)
                {
                    var resetClip = MotionBuilder.ResetAnimation(avatarRoot, MotionBuilder.ResetSources(data), clipCache);
                    resetMotion = WrapTransientClip(freshClipCloneCtx, resetClip);
                }

                var resetState = sm.AddState("Reset", writeDefault, resetMotion);
                var trackingOffParam = resetState.AddParameterDriver();
                foreach (var pName in new[] { headParam, armParam, footParam, fingerParam, baseParam, actionParam })
                {
                    trackingOffParam.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                    {
                        type = VRC_AvatarParameterDriver.ChangeType.Set,
                        name = pName,
                        value = 0f,
                    });
                }
                var actionOff = resetState.AddBehaviour<VRCPlayableLayerControl>();
                actionOff.layer = VRC_PlayableLayerControl.BlendableLayer.Action;
                actionOff.goalWeight = 0f;

                resetState.MakeTransition(defaultState, true);

                sm.AddAnyStateTransition(cloneCtx, defaultState, new[]
                {
                    new AnimatorCondition { mode = AnimatorConditionMode.If, parameter = resetParam }
                });

                foreach (var category in data.categories)
                {
                    foreach (var pose in category.poses)
                    {
                        bool isMove = clipCache.IsMove(pose.animationClip);
                        var flags = pose.GetAnimatorFlag();
                        var anim = clipCache.GetSafeAnimation(pose.animationClip, pose.beforeAnimationClip, pose.afterAnimationClip);
                        string valueStr = pose.Value.ToString();

                        var fxMotion = CreateVirtualFxMotion(anim, pose.tracking.loop, freshClipCloneCtx, clipCache, noneMotion);
                        var poseState = sm.AddState("Pose_" + valueStr, writeDefault, fxMotion);
                        poseState.State.MirrorParameter = mirrorParam;

                        var driver = poseState.AddParameterDriver();
                        driver.parameters.Capacity = 6;
                        driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = headParam, value = pose.tracking.head ? 1f : 0f });
                        driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = armParam, value = pose.tracking.arm ? 1f : 0f });
                        driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = footParam, value = pose.tracking.foot ? 1f : 0f });
                        driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = fingerParam, value = pose.tracking.finger ? 1f : 0f });
                        driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = baseParam, value = pose.tracking.locomotion ? 1f : 0f });
                        driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = faceParam, value = pose.tracking.fx ? 1f : 0f });

                        if (isMove)
                        {
                            poseState.State.Speed = pose.tracking.motionSpeed * 2f;
                            poseState.State.SpeedParameter = speedParam;
                            if (pose.tracking.loop)
                            {
                                poseState.State.CycleOffsetParameter = cycleOffsetParam;
                            }
                        }

                        var inCondsBuilder = ImmutableList.CreateBuilder<AnimatorCondition>();
                        for (int i = 0; i < flags.Length; i++)
                        {
                            inCondsBuilder.Add(new AnimatorCondition
                            {
                                mode = AnimatorConditionMode.Equals,
                                parameter = flagParams[i],
                                threshold = flags[i],
                            });
                        }
                        var inConds = inCondsBuilder.ToImmutable();

                        if (pose.beforeAnimationClip)
                        {
                            var beforeMotion = CreateVirtualFxMotion(pose.beforeAnimationClip, pose.tracking.loop, freshClipCloneCtx, clipCache, noneMotion);
                            var beforeState = sm.AddState("Before_" + valueStr, writeDefault, beforeMotion);
                            beforeState.State.MirrorParameter = mirrorParam;

                            var joinTransition = defaultState.MakeTransition(beforeState, false);
                            joinTransition.Conditions = inConds;

                            var bypassTransition = beforeState.MakeTransition(poseState, true);
                            bypassTransition.Duration = 0.1f;

                            var actionOn = beforeState.AddBehaviour<VRCPlayableLayerControl>();
                            actionOn.layer = VRC_PlayableLayerControl.BlendableLayer.Action;
                            actionOn.goalWeight = 1f;

                            if (holdFxLayer)
                            {
                                // Default cleared this, and the pose sets it too late for Before.
                                beforeState.AddParameterDriver().parameters.Add(new VRC_AvatarParameterDriver.Parameter
                                {
                                    type = VRC_AvatarParameterDriver.ChangeType.Set,
                                    name = faceParam,
                                    value = pose.tracking.fx ? 1f : 0f,
                                });
                            }
                        }
                        else
                        {
                            var joinTransition = defaultState.MakeTransition(poseState, false);
                            joinTransition.Conditions = inConds;

                            var actionOn = poseState.AddBehaviour<VRCPlayableLayerControl>();
                            actionOn.layer = VRC_PlayableLayerControl.BlendableLayer.Action;
                            actionOn.goalWeight = 1f;
                        }

                        if (pose.afterAnimationClip)
                        {
                            var afterMotion = CreateVirtualFxMotion(pose.afterAnimationClip, pose.tracking.loop, freshClipCloneCtx, clipCache, noneMotion);
                            var afterState = sm.AddState("After_" + valueStr, writeDefault, afterMotion);
                            afterState.State.MirrorParameter = mirrorParam;

                            for (int i = 0; i < flags.Length; i++)
                            {
                                var leftTransition = poseState.MakeTransition(afterState, false);
                                leftTransition.Conditions = ImmutableList.Create(new AnimatorCondition
                                {
                                    mode = AnimatorConditionMode.NotEqual,
                                    parameter = flagParams[i],
                                    threshold = flags[i],
                                });
                            }

                            var bypassTransition = afterState.MakeTransition(resetState, true);
                            bypassTransition.Duration = 0.1f;
                        }
                        else
                        {
                            for (int i = 0; i < flags.Length; i++)
                            {
                                var leftTransition = poseState.MakeTransition(resetState, false);
                                leftTransition.Conditions = ImmutableList.Create(new AnimatorCondition
                                {
                                    mode = AnimatorConditionMode.NotEqual,
                                    parameter = flagParams[i],
                                    threshold = flags[i],
                                });
                            }
                        }
                    }
                }

                var fxLayer = VirtualLayer.Create(cloneCtx, $"{ConstVariables.FxAnimatorPrefix}_{guid}");
                fxLayer.DefaultWeight = 0f;
                fxLayer.BlendingMode = AnimatorLayerBlendingMode.Override;
                fxLayer.StateMachine = sm.Commit();
                layers.Add(fxLayer);
            }

            // 3. Tracking layers + Reset layer + Audio layer
            var baseTrackingLayer = BuildTrackingLayer(cloneCtx, data, writeDefault, noneMotion, TrackingType.Base, baseParam, guid, false, 0f);
            layers.Add(baseTrackingLayer);
            layers.Add(BuildTrackingLayer(cloneCtx, data, writeDefault, noneMotion, TrackingType.Head, headParam, guid, false, 0f));
            layers.Add(BuildTrackingLayer(cloneCtx, data, writeDefault, noneMotion, TrackingType.Arm, armParam, guid, false, 0f));
            layers.Add(BuildTrackingLayer(cloneCtx, data, writeDefault, noneMotion, TrackingType.Foot, footParam, guid, false, 0f));
            layers.Add(BuildTrackingLayer(cloneCtx, data, writeDefault, noneMotion, TrackingType.Finger, fingerParam, guid, false, 0f));

            // Face layer controls layer index 1 of fxAnimator (AnimPoseFx if enabled, else AnimPoseBase).
            int faceTargetVirtualLayerIndex = layers.Count > 1 ? layers[1].VirtualLayerIndex : -1;
            layers.Add(BuildTrackingLayer(cloneCtx, data, writeDefault, noneMotion, TrackingType.Face, faceParam, guid, true, 0f, faceTargetVirtualLayerIndex, !holdFxLayer));
            layers.Add(BuildTrackingLayer(cloneCtx, data, writeDefault, noneMotion, TrackingType.Mirror, mirrorParam, guid, false, 0f));
            layers.Add(BuildResetLayer(cloneCtx, data, writeDefault, resetParam, allParameters, frameMotion));

            if (data.EnableAudioMode)
            {
                layers.Add(BuildAudioVolumeLayer(cloneCtx, freshClipCloneCtx, writeDefault, audioParam, audioSourcePath, DynamicVariables.Settings.audioVolume, frameMotion));
            }

            return layers;
        }

        private static VirtualLayer BuildTrackingLayer(
            CloneContext cloneCtx,
            AvatarPoseData poseLibrary,
            bool writeDefault,
            VirtualMotion noneMotion,
            TrackingType type,
            string param,
            string guid,
            bool isActive,
            float defaultWeight,
            int faceTargetVirtualLayerIndex = -1,
            bool offWithPlay = true)
        {
            var sm = new VirtualStateMachineDraft(cloneCtx, 3);
            var offIdleState = sm.AddState("OffIdle", writeDefault, noneMotion);
            var offConState = sm.AddState("OnToOff", writeDefault, noneMotion);
            var onConState = sm.AddState("OnIdle", writeDefault, noneMotion);

            switch (type)
            {
                case TrackingType.Base:
                    var locoOn = offConState.AddBehaviour<VRCAnimatorLocomotionControl>();
                    locoOn.disableLocomotion = false;
                    var locoOff = onConState.AddBehaviour<VRCAnimatorLocomotionControl>();
                    locoOff.disableLocomotion = true;
                    break;

                case TrackingType.Head:
                    ApplyTracking(offConState, onConState,
                        off => off.trackingHead = VRC_AnimatorTrackingControl.TrackingType.Tracking,
                        on => on.trackingHead = VRC_AnimatorTrackingControl.TrackingType.Animation);
                    break;

                case TrackingType.Arm:
                    ApplyTracking(offConState, onConState,
                        off => { off.trackingLeftHand = VRC_AnimatorTrackingControl.TrackingType.Tracking; off.trackingRightHand = VRC_AnimatorTrackingControl.TrackingType.Tracking; },
                        on => { on.trackingLeftHand = VRC_AnimatorTrackingControl.TrackingType.Animation; on.trackingRightHand = VRC_AnimatorTrackingControl.TrackingType.Animation; });
                    break;

                case TrackingType.Foot:
                    ApplyTracking(offConState, onConState,
                        off => { off.trackingLeftFoot = VRC_AnimatorTrackingControl.TrackingType.Tracking; off.trackingRightFoot = VRC_AnimatorTrackingControl.TrackingType.Tracking; off.trackingHip = VRC_AnimatorTrackingControl.TrackingType.Tracking; },
                        on => { on.trackingLeftFoot = VRC_AnimatorTrackingControl.TrackingType.Animation; on.trackingRightFoot = VRC_AnimatorTrackingControl.TrackingType.Animation; on.trackingHip = VRC_AnimatorTrackingControl.TrackingType.Animation; });
                    break;

                case TrackingType.Finger:
                    var gestureOff = offConState.AddBehaviour<VRCPlayableLayerControl>();
                    gestureOff.layer = VRC_PlayableLayerControl.BlendableLayer.Gesture;
                    gestureOff.goalWeight = 1f;
                    var gestureOn = onConState.AddBehaviour<VRCPlayableLayerControl>();
                    gestureOn.layer = VRC_PlayableLayerControl.BlendableLayer.Gesture;
                    gestureOn.goalWeight = 0f;
                    ApplyTracking(offConState, onConState,
                        off => { off.trackingLeftFingers = VRC_AnimatorTrackingControl.TrackingType.Tracking; off.trackingRightFingers = VRC_AnimatorTrackingControl.TrackingType.Tracking; },
                        on => { on.trackingLeftFingers = VRC_AnimatorTrackingControl.TrackingType.Animation; on.trackingRightFingers = VRC_AnimatorTrackingControl.TrackingType.Animation; });
                    break;

                case TrackingType.Face:
                    var fxOff = offConState.AddBehaviour<VRCAnimatorLayerControl>();
                    fxOff.playable = VRC_AnimatorLayerControl.BlendableLayer.FX;
                    fxOff.layer = faceTargetVirtualLayerIndex;
                    fxOff.goalWeight = 0f;
                    var fxOn = onConState.AddBehaviour<VRCAnimatorLayerControl>();
                    fxOn.playable = VRC_AnimatorLayerControl.BlendableLayer.FX;
                    fxOn.layer = faceTargetVirtualLayerIndex;
                    fxOn.goalWeight = 1f;
                    break;

                case TrackingType.Action:
                    if (poseLibrary.suppressAdditiveAnimator)
                    {
                        var additiveOff = offConState.AddBehaviour<VRCPlayableLayerControl>();
                        additiveOff.layer = VRC_PlayableLayerControl.BlendableLayer.Additive;
                        additiveOff.goalWeight = 1f;
                        var additiveOn = onConState.AddBehaviour<VRCPlayableLayerControl>();
                        additiveOn.layer = VRC_PlayableLayerControl.BlendableLayer.Additive;
                        additiveOn.goalWeight = 0f;
                    }
                    var actionOff = onConState.AddBehaviour<VRCPlayableLayerControl>();
                    actionOff.layer = VRC_PlayableLayerControl.BlendableLayer.Action;
                    actionOff.goalWeight = 0f;
                    break;

                case TrackingType.Space:
                    var spaceEnter = onConState.AddBehaviour<VRCAnimatorTemporaryPoseSpace>();
                    spaceEnter.enterPoseSpace = true;
                    var spaceExit = offConState.AddBehaviour<VRCAnimatorTemporaryPoseSpace>();
                    spaceExit.enterPoseSpace = false;
                    break;

                case TrackingType.Mirror:
                    var mirrorOff = offConState.AddParameterDriver();
                    mirrorOff.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{ConstVariables.MirrorCycleOffsetParamPrefix}_{guid}", value = 0f });
                    var mirrorOn = onConState.AddParameterDriver();
                    mirrorOn.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{ConstVariables.MirrorCycleOffsetParamPrefix}_{guid}", value = 0.5f });
                    break;
            }

            string dummyParam = $"{ConstVariables.DummyParamPrefix}_{guid}";
            var fromOffToOn = offIdleState.MakeTransition(onConState, false);
            fromOffToOn.Conditions = ImmutableList.Create(new AnimatorCondition { mode = AnimatorConditionMode.If, parameter = param });

            var fromOnToOff = onConState.MakeTransition(offConState, false);
            fromOnToOff.Conditions = ImmutableList.Create(new AnimatorCondition { mode = AnimatorConditionMode.IfNot, parameter = param });

            var fromOffToOff = offConState.MakeTransition(offIdleState, false);
            fromOffToOff.Conditions = ImmutableList.Create(new AnimatorCondition { mode = AnimatorConditionMode.IfNot, parameter = dummyParam });

            if (isActive)
            {
                string playParam = $"{ConstVariables.OnPlayParamPrefix}_{guid}";
                fromOffToOn.Conditions = ImmutableList.Create(
                    new AnimatorCondition { mode = AnimatorConditionMode.If, parameter = param },
                    new AnimatorCondition { mode = AnimatorConditionMode.If, parameter = playParam });
                fromOnToOff.Conditions = ImmutableList.Create(new AnimatorCondition { mode = AnimatorConditionMode.IfNot, parameter = param });
                if (offWithPlay)
                {
                    var secondOff = onConState.DuplicateTransition(fromOnToOff);
                    secondOff.Conditions = ImmutableList.Create(new AnimatorCondition { mode = AnimatorConditionMode.IfNot, parameter = playParam });
                }
            }

            onConState.CreateLoopTransition(dummyParam, true);

            var layer = VirtualLayer.Create(cloneCtx, param);
            layer.DefaultWeight = defaultWeight;
            layer.BlendingMode = AnimatorLayerBlendingMode.Override;
            layer.StateMachine = sm.Commit();
            return layer;
        }

        private static void ApplyTracking(
            VirtualStateDraft offState,
            VirtualStateDraft onState,
            Action<VRCAnimatorTrackingControl> configureOff,
            Action<VRCAnimatorTrackingControl> configureOn)
        {
            configureOff(offState.AddBehaviour<VRCAnimatorTrackingControl>());
            configureOn(onState.AddBehaviour<VRCAnimatorTrackingControl>());
        }

        private static VirtualLayer BuildResetLayer(
            CloneContext cloneCtx,
            AvatarPoseData poseLibrary,
            bool writeDefault,
            string param,
            IReadOnlyList<string> parameters,
            VirtualMotion frameMotion)
        {
            var sm = new VirtualStateMachineDraft(cloneCtx, 2);
            var defaultState = sm.AddState("Default", writeDefault, frameMotion);
            var resetState = sm.AddState("Reset", writeDefault, frameMotion);

            var driver = resetState.AddParameterDriver();
            for (int i = 0; i < parameters.Count; i++)
            {
                driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = parameters[i], value = 0 });
            }
            string guid = poseLibrary.Guid;
            foreach (var prefix in new[] {
                ConstVariables.OnPlayParamPrefix, ConstVariables.HeadParamPrefix, ConstVariables.ArmParamPrefix,
                ConstVariables.FootParamPrefix, ConstVariables.FingerParamPrefix, ConstVariables.BaseParamPrefix,
                ConstVariables.MirrorParamPrefix, ConstVariables.ActionParamPrefix, ConstVariables.FaceParamPrefix })
            {
                driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{prefix}_{guid}", value = 0 });
            }
            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{ConstVariables.MirrorCycleOffsetParamPrefix}_{guid}", value = 0 });
            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{ConstVariables.PoseSpaceParamPrefix}_{guid}", value = 0 });
            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{ConstVariables.SpeedParamPrefix}_{guid}", value = 0.5f });
            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{ConstVariables.HeightParamPrefix}_{guid}", value = 0.5f });
            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{ConstVariables.AudioParamPrefix}_{guid}", value = 1f });
            driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = param, value = 0 });
            for (int i = 0; i < ConstVariables.PoseFlagCount; i++)
            {
                driver.parameters.Add(new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = $"{ConstVariables.FlagParamPrefix}_{guid}_{i}", value = 0 });
            }

            var action = resetState.AddBehaviour<VRCPlayableLayerControl>();
            action.layer = VRC_PlayableLayerControl.BlendableLayer.Action;
            action.goalWeight = 0f;

            var gesture = resetState.AddBehaviour<VRCPlayableLayerControl>();
            gesture.layer = VRC_PlayableLayerControl.BlendableLayer.Gesture;
            gesture.goalWeight = 1f;

            var resetTransition = defaultState.MakeTransition(resetState, true);
            resetTransition.Conditions = ImmutableList.Create(new AnimatorCondition { mode = AnimatorConditionMode.If, parameter = param });
            resetState.MakeTransition(defaultState, true);

            var layer = VirtualLayer.Create(cloneCtx, param);
            layer.DefaultWeight = 0f;
            layer.BlendingMode = AnimatorLayerBlendingMode.Override;
            layer.StateMachine = sm.Commit();
            return layer;
        }

        private static VirtualLayer BuildAudioVolumeLayer(
            CloneContext cloneCtx,
            CloneContext freshClipCloneCtx,
            bool writeDefault,
            string param,
            string obj,
            float volume,
            VirtualMotion frameMotion)
        {
            const int count = 100;
            var sm = new VirtualStateMachineDraft(cloneCtx, count + 3);
            var defaultState = sm.AddState("Default", writeDefault, frameMotion);
            var noneClip = WrapTransientClip(freshClipCloneCtx, MotionBuilder.CreateFrameAnimation(DynamicVariables.Settings.paramRate));

            float step = 1f / count;
            float shift = 1f / 512f;
            for (int i = -1; i < count + 1; i++)
            {
                float v = (float)i / count;
                var poseState = sm.AddState("Volume_" + i.ToString(), writeDefault, noneClip);

                var vapa = poseState.AddBehaviour<VRCAnimatorPlayAudio>();
                vapa.SourcePath = obj;
                vapa.VolumeApplySettings = VRC_AnimatorPlayAudio.ApplySettings.AlwaysApply;
                vapa.Volume = new Vector2(v * volume, v * volume);
                vapa.PitchApplySettings = VRC_AnimatorPlayAudio.ApplySettings.NeverApply;
                vapa.ClipsApplySettings = VRC_AnimatorPlayAudio.ApplySettings.NeverApply;
                vapa.LoopApplySettings = VRC_AnimatorPlayAudio.ApplySettings.NeverApply;
                vapa.PlayOnEnter = true;
                vapa.StopOnEnter = false;
                vapa.PlayOnExit = false;
                vapa.StopOnExit = false;

                var joinTransition = defaultState.MakeTransition(poseState, false);
                joinTransition.Conditions = ImmutableList.Create(
                    new AnimatorCondition { mode = AnimatorConditionMode.Greater, parameter = param, threshold = v - shift },
                    new AnimatorCondition { mode = AnimatorConditionMode.Less, parameter = param, threshold = v + step + shift });

                var leftTransition1 = poseState.MakeTransition(defaultState, false);
                leftTransition1.Conditions = ImmutableList.Create(
                    new AnimatorCondition { mode = AnimatorConditionMode.Less, parameter = param, threshold = v - shift });

                var leftTransition2 = poseState.MakeTransition(defaultState, false);
                leftTransition2.Conditions = ImmutableList.Create(
                    new AnimatorCondition { mode = AnimatorConditionMode.Greater, parameter = param, threshold = v + step + shift });
            }

            var layer = VirtualLayer.Create(cloneCtx, param);
            layer.DefaultWeight = 0f;
            layer.BlendingMode = AnimatorLayerBlendingMode.Override;
            layer.StateMachine = sm.Commit();
            return layer;
        }
    }
}
