using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using com.hhotatea.avatar_pose_library.model;

namespace com.hhotatea.avatar_pose_library.logic
{
    static class AnimatorUtility
    {
        private static T CreateAndAttachStateMachineBehaviourFallback<T>(AnimatorState state)
            where T : StateMachineBehaviour
        {
            var behaviourType = typeof(T);
            var behaviour = ScriptableObject.CreateInstance<T>();
            if (behaviour == null)
            {
                throw new InvalidOperationException(
                    $"Failed to create {behaviourType.FullName} for animator state '{state.name}'.");
            }

            try
            {
                var behaviours = state.behaviours ?? Array.Empty<StateMachineBehaviour>();
                Array.Resize(ref behaviours, behaviours.Length + 1);
                behaviours[behaviours.Length - 1] = behaviour;
                state.behaviours = behaviours;

                if (state.behaviours == null
                    || !state.behaviours.Any(candidate => ReferenceEquals(candidate, behaviour)))
                {
                    throw new InvalidOperationException(
                        $"Unity did not attach {behaviourType.FullName} to animator state '{state.name}'.");
                }

                return behaviour;
            }
            catch (Exception exception)
            {
                UnityEngine.Object.DestroyImmediate(behaviour);
                throw new InvalidOperationException(
                    $"Failed to attach {behaviourType.FullName} to animator state '{state.name}'.",
                    exception);
            }
        }

        public static Motion MakeFxAnim(this AnimationClip anim, bool loop)
        {
            return MakeFxAnim(anim, loop, null);
        }

        internal static Motion MakeFxAnim(this AnimationClip anim, bool loop, MotionBuilder.ClipAnalysisCache cache)
        {
            if (anim == null) return MotionBuilder.NoneAnimation;
            var analysis = cache != null ? cache.Get(anim) : new MotionBuilder.ClipAnalysis(anim);
            return MotionBuilder.CreatePartClipFromAnalysis(
                analysis,
                MotionBuilder.AnimationPart.Fx,
                overrideLoop: loop,
                explicitName: $"{analysis.Name}(Clone)_Fx");
        }

        public static AnimatorController ReplaceResetAnimation(AnimatorController animator, AvatarPoseData data, GameObject root)
        {
            return ReplaceResetAnimation(animator, data, root, null);
        }

        internal static AnimatorController ReplaceResetAnimation(
            AnimatorController animator, AvatarPoseData data, GameObject root, MotionBuilder.ClipAnalysisCache clipCache)
        {
            if (!data.enableAutoResetAnim)
            {
                return animator;
            }
            var anims = data.categories
                .SelectMany(category => category.poses)
                .Select(pose => pose.animationClip)
                .ToArray();
            var resetClip = MotionBuilder.ResetAnimation(root, anims, clipCache);

            foreach (var layer in animator.layers)
            {
                if (layer.name != $"{ConstVariables.FxAnimatorPrefix}_{data.Guid}")
                {
                    continue;
                }
                foreach (var state in layer.stateMachine.states)
                {
                    if (state.state == null)
                    {
                        continue;
                    }
                    if (state.state.name == ConstVariables.StateNameReset)
                    {
                        state.state.motion = resetClip;
                    }
                }
            }
            return animator;
        }

        public static bool IsIncludeVRCShapeKey(AnimationClip anim)
        {
            if (anim == null)
            {
                return false;
            }

            return UnityEditor.AnimationUtility.GetCurveBindings(anim)
                .Any(binding => IsVRCShapeKey(binding.type, binding.path, binding.propertyName));
        }

        public static bool IsVRCShapeKey(Type type, string path, string propertyName)
        {
            return type == typeof(SkinnedMeshRenderer)
                && path == "Body"
                && propertyName.StartsWith("blendShape.vrc.", StringComparison.Ordinal);
        }
    }
}
