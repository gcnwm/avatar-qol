using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using System.Linq;
using VRC.SDK3.Avatars.ScriptableObjects;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.logic;
using com.hhotatea.avatar_pose_library.model;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using AnimatorUtility = com.hhotatea.avatar_pose_library.logic.AnimatorUtility;

[assembly: ExportsPlugin(typeof(DataConvertPlugin))]
namespace com.hhotatea.avatar_pose_library.editor
{
    public class DataConvertPlugin : Plugin<DataConvertPlugin>
    {
        public override string DisplayName => "AvatarPoseLibrary";

        internal sealed class PendingAnimatorItem
        {
            public AvatarPoseData Data;
            public CacheModel CachedAsset;
            public ModularAvatarMergeAnimator BaseMerge;
            public ModularAvatarMergeAnimator ActionMerge;
            public ModularAvatarMergeAnimator FxMerge;
            public ModularAvatarMergeAnimator TrackingMerge;
        }

        internal sealed class PendingVirtualAnimators
        {
            public readonly List<PendingAnimatorItem> Items = new List<PendingAnimatorItem>();
            public MotionBuilder.ClipAnalysisCache ClipCache;
        }

        private static AnimatorController _placeholderController;

        private static AnimatorController GetPlaceholderController()
        {
            if (!_placeholderController)
            {
                _placeholderController = new AnimatorController
                {
                    name = "__APL_VirtualPlaceholder__",
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            return _placeholderController;
        }

        protected override void Configure()
        {
            InPhase(BuildPhase.Generating)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run(AplText.Get("DataConvertPlugin1"), ctx =>
                {
                    if (PreviewService.IsPreview(ctx.AvatarRootObject)) return;
                    var settings = ctx.AvatarRootObject
                        .GetComponentsInChildren<AvatarPoseLibrary>()
                        .Where(setting => setting.data != null)
                        .ToArray();
                    using var log = new AplLog.Scope(settings.FirstOrDefault());
                    var timer = AplLog.Verbose ? System.Diagnostics.Stopwatch.StartNew() : null;
                    if (settings.Length > 0) ctx.GetState<ShapeLinks>().Read(ctx.AvatarRootObject);
                    if (settings.Any(setting => setting.data.debugForceBuildError))
                    {
                        BuildChecks.Report(settings, ctx);
                        throw new InvalidOperationException(
                            AplText.Get("DataConvertPlugin2"));
                    }
                    var combinedData = AvatarPoseData.Combine(
                        settings.Select(e => e.data)
                        .ToArray());
                    ctx.GetState<CombinedPoseDataCache>().CombinedData = combinedData;
                    BuildChecks.Report(settings, ctx);

                    if (combinedData.Count == 0)
                    {
                        return;
                    }

                    var pending = ctx.GetState<PendingVirtualAnimators>();
                    pending.ClipCache ??= new MotionBuilder.ClipAnalysisCache();

                    foreach (var d in combinedData)
                    {
                        var go = new GameObject(d.Guid);
                        var root = FindRootComponent(settings, d);
                        go.transform.SetParent(root?.transform ?? ctx.AvatarRootObject.transform);

                        timer?.Restart();
                        if (d.EnableAudioMode)
                        {
                            BuildAudioSource(ctx.AvatarRootObject.transform, d);
                        }

                        if (d.enableUseCache)
                        {
                            var cachedRaw = GetRawAssetCache(d, pending.ClipCache);
                            if (cachedRaw != null)
                            {
                                var result = new GameObject();
                                var matchAvatarWriteDefaults = d.writeDefaultType == WriteDefaultType.MatchAvatar;
                                var placeholder = GetPlaceholderController();

                                var maBase = result.AddComponent<ModularAvatarMergeAnimator>();
                                ConfigureMergeAnimator(maBase, placeholder, VRCAvatarDescriptor.AnimLayerType.Base, matchAvatarWriteDefaults);

                                var maAction = result.AddComponent<ModularAvatarMergeAnimator>();
                                ConfigureMergeAnimator(maAction, placeholder, VRCAvatarDescriptor.AnimLayerType.Action, matchAvatarWriteDefaults);

                                var maFx = result.AddComponent<ModularAvatarMergeAnimator>();
                                ConfigureMergeAnimator(maFx, placeholder, VRCAvatarDescriptor.AnimLayerType.FX, matchAvatarWriteDefaults);

                                var maTracking = result.AddComponent<ModularAvatarMergeAnimator>();
                                ConfigureMergeAnimator(maTracking, placeholder, VRCAvatarDescriptor.AnimLayerType.Base, matchAvatarWriteDefaults);

                                result.transform.SetParent(go.transform);

                                pending.Items.Add(new PendingAnimatorItem
                                {
                                    Data = d,
                                    CachedAsset = cachedRaw,
                                    BaseMerge = maBase,
                                    ActionMerge = maAction,
                                    FxMerge = maFx,
                                    TrackingMerge = maTracking,
                                });

                                var menuObj = UnityEngine.Object.Instantiate(cachedRaw.menuObject);
                                menuObj.name = cachedRaw.libraryName;
                                BuildRuntimeMenuObject(go, menuObj, root?.transform, ctx.AvatarRootObject.transform);

                                var paramObj = UnityEngine.Object.Instantiate(cachedRaw.paramObject);
                                paramObj.transform.SetParent(go.transform);
                            }
                            else
                            {
                                var assets = CreateCacheAssets(d, pending.ClipCache);
                                BuildCachedRuntimeAnimator(go, assets, d, ctx.AvatarRootObject, pending.ClipCache);
                                BuildRuntimeMenuObject(go, assets.menuObject, root?.transform, ctx.AvatarRootObject.transform);
                                assets.paramObject.transform.SetParent(go.transform);
                            }
                        }
                        else
                        {
                            var result = new GameObject();
                            var matchAvatarWriteDefaults = d.writeDefaultType == WriteDefaultType.MatchAvatar;
                            var placeholder = GetPlaceholderController();

                            var maBase = result.AddComponent<ModularAvatarMergeAnimator>();
                            ConfigureMergeAnimator(maBase, placeholder, VRCAvatarDescriptor.AnimLayerType.Base, matchAvatarWriteDefaults);

                            var maAction = result.AddComponent<ModularAvatarMergeAnimator>();
                            ConfigureMergeAnimator(maAction, placeholder, VRCAvatarDescriptor.AnimLayerType.Action, matchAvatarWriteDefaults);

                            var maFx = result.AddComponent<ModularAvatarMergeAnimator>();
                            ConfigureMergeAnimator(maFx, placeholder, VRCAvatarDescriptor.AnimLayerType.FX, matchAvatarWriteDefaults);

                            var maTracking = result.AddComponent<ModularAvatarMergeAnimator>();
                            ConfigureMergeAnimator(maTracking, placeholder, VRCAvatarDescriptor.AnimLayerType.Base, matchAvatarWriteDefaults);

                            result.transform.SetParent(go.transform);

                            pending.Items.Add(new PendingAnimatorItem
                            {
                                Data = d,
                                BaseMerge = maBase,
                                ActionMerge = maAction,
                                FxMerge = maFx,
                                TrackingMerge = maTracking,
                            });

                            if (MenuBuilder.CanBuildDirectMenuAsset(d) && !IsItemRoot(root?.transform))
                            {
                                var menuHost = new GameObject(d.name);
                                menuHost.transform.SetParent(d.target != null ? ctx.AvatarRootObject.transform : go.transform);
                                var installer = menuHost.AddComponent<ModularAvatarMenuInstaller>();
                                installer.installTargetMenu = d.target;
                                installer.menuToAppend = MenuBuilder.BuildPoseMenuAsset(d);
                            }
                            else
                            {
                                var menuObj = MenuBuilder.BuildPoseMenu(d);
                                BuildRuntimeMenuObject(go, menuObj, root?.transform, ctx.AvatarRootObject.transform);
                            }

                            var paramObj = ParameterBuilder.BuildPoseParameter(d);
                            paramObj.transform.SetParent(go.transform);
                        }

                        if (timer != null) AplLog.Detail($"{AplText.Get("BuildTiming")} runtime={timer.Elapsed.TotalMilliseconds:F2}ms");
                    }
                });

            InPhase(BuildPhase.Transforming)
                .BeforePlugin("nadena.dev.modular-avatar")
                .WithRequiredExtension(typeof(VirtualControllerContext), seq => seq.Run("Populate pose animators", ctx =>
                {
                    if (PreviewService.IsPreview(ctx.AvatarRootObject)) return;
                    var pending = ctx.GetState<PendingVirtualAnimators>();
                    if (pending.Items.Count == 0) return;

                    var vcc = ctx.Extension<VirtualControllerContext>();
                    var clipCache = pending.ClipCache ?? new MotionBuilder.ClipAnalysisCache();

                    for (int i = 0; i < pending.Items.Count; i++)
                    {
                        var item = pending.Items[i];
                        if (item.CachedAsset != null)
                        {
                            PopulateFromCachedAsset(vcc, item, ctx.AvatarRootObject, clipCache);
                            continue;
                        }
                        var controllers = VirtualAnimatorBuilder.BuildVirtualControllers(
                            vcc.CloneContext, item.Data, ctx.AvatarRootObject, clipCache, allowPureMarkers: true);

                        if (item.BaseMerge) vcc.Controllers[item.BaseMerge] = controllers.BaseLocomotion;
                        if (item.ActionMerge) vcc.Controllers[item.ActionMerge] = controllers.ActionLocomotion;
                        if (item.FxMerge) vcc.Controllers[item.FxMerge] = controllers.Fx;
                        if (item.TrackingMerge) vcc.Controllers[item.TrackingMerge] = controllers.Tracking;
                    }
                }));
        }

        private static void PopulateFromCachedAsset(
            VirtualControllerContext vcc,
            PendingAnimatorItem item,
            GameObject avatarRoot,
            MotionBuilder.ClipAnalysisCache clipCache)
        {
            var cached = item.CachedAsset;
            var cloneCtx = vcc.CloneContext;
            if (item.BaseMerge && cached.locomotionLayer)
            {
                vcc.Controllers[item.BaseMerge] = cloneCtx.CloneDistinct(cached.locomotionLayer, VRCAvatarDescriptor.AnimLayerType.Base);
            }
            if (item.ActionMerge && cached.locomotionLayer)
            {
                vcc.Controllers[item.ActionMerge] = cloneCtx.CloneDistinct(cached.locomotionLayer, VRCAvatarDescriptor.AnimLayerType.Action);
            }
            if (item.TrackingMerge && cached.trackingLayer)
            {
                vcc.Controllers[item.TrackingMerge] = cloneCtx.CloneDistinct(cached.trackingLayer, VRCAvatarDescriptor.AnimLayerType.Base);
            }
            if (item.FxMerge && cached.paramLayer)
            {
                var fxVac = cloneCtx.CloneDistinct(cached.paramLayer, VRCAvatarDescriptor.AnimLayerType.FX);
                if (item.Data.enableAutoResetAnim && avatarRoot != null)
                {
                    var anims = item.Data.categories
                        .SelectMany(category => category.poses)
                        .Select(pose => pose.animationClip)
                        .ToArray();
                    var resetClip = MotionBuilder.ResetAnimation(avatarRoot, anims, clipCache);
                    var freshClipCtx = new CloneContext(cloneCtx.PlatformBindings);
                    var resetMotion = VirtualClip.Clone(freshClipCtx, resetClip);
                    UnityEngine.Object.DestroyImmediate(resetClip);

                    string fxLayerName = $"{ConstVariables.FxAnimatorPrefix}_{item.Data.Guid}";
                    foreach (var layer in fxVac.Layers)
                    {
                        if (layer.Name != fxLayerName || layer.StateMachine == null) continue;
                        foreach (var cs in layer.StateMachine.States)
                        {
                            if (cs.State != null && cs.State.Name == ConstVariables.StateNameReset)
                            {
                                cs.State.Motion = resetMotion;
                            }
                        }
                    }
                }
                vcc.Controllers[item.FxMerge] = fxVac;
            }
        }

        private static CacheModel GetRawAssetCache(AvatarPoseData data, MotionBuilder.ClipAnalysisCache clipCache)
        {
            var cache = new CacheSave(data.ToHash());
            var raw = cache.LoadRawAsset();
            if (raw)
            {
                if (AplLog.Verbose) AplLog.Detail(AplText.Get("CacheHit"));
                return raw;
            }

            if (AplLog.Verbose) AplLog.Detail(AplText.Get("CacheMiss"));
            var asset = CreateCacheAssets(data, clipCache);
            if (cache.SaveAsset(asset))
            {
                raw = cache.LoadRawAsset();
                if (raw)
                {
                    return raw;
                }
            }
            return null;
        }

        private static CacheModel CreateCacheAssets(AvatarPoseData data, MotionBuilder.ClipAnalysisCache clipCache)
        {
            var overrideWriteDefault = data.writeDefaultType == WriteDefaultType.OverrideTrue;

            var cache = ScriptableObject.CreateInstance<CacheModel>();
            cache.locomotionLayer = AnimatorBuilder.BuildLocomotionAnimator(data, overrideWriteDefault, clipCache);
            cache.paramLayer = AnimatorBuilder.BuildFxAnimator(data, overrideWriteDefault, clipCache);
            cache.trackingLayer = AnimatorBuilder.BuildTrackingAnimator(data, overrideWriteDefault);
            cache.menuObject = MenuBuilder.BuildPoseMenu(data);
            cache.paramObject = ParameterBuilder.BuildPoseParameter(data);
            return cache;
        }

        private static void BuildCachedRuntimeAnimator(
            GameObject obj,
            CacheModel assets,
            AvatarPoseData data,
            GameObject root,
            MotionBuilder.ClipAnalysisCache clipCache)
        {
            var result = new GameObject();
            var matchAvatarWriteDefaults = data.writeDefaultType == WriteDefaultType.MatchAvatar;

            var maBase = result.AddComponent<ModularAvatarMergeAnimator>();
            ConfigureMergeAnimator(maBase, assets.locomotionLayer, VRCAvatarDescriptor.AnimLayerType.Base, matchAvatarWriteDefaults);

            var maAction = result.AddComponent<ModularAvatarMergeAnimator>();
            ConfigureMergeAnimator(maAction, assets.locomotionLayer, VRCAvatarDescriptor.AnimLayerType.Action, matchAvatarWriteDefaults);

            var maFx = result.AddComponent<ModularAvatarMergeAnimator>();
            var fxAnimator = GetFxAnimatorForBuild(assets.paramLayer, data, root, clipCache);
            ConfigureMergeAnimator(maFx, fxAnimator, VRCAvatarDescriptor.AnimLayerType.FX, matchAvatarWriteDefaults);

            var maTracking = result.AddComponent<ModularAvatarMergeAnimator>();
            ConfigureMergeAnimator(maTracking, assets.trackingLayer, VRCAvatarDescriptor.AnimLayerType.Base, matchAvatarWriteDefaults);

            result.transform.SetParent(obj.transform);
        }

        private static RuntimeAnimatorController GetFxAnimatorForBuild(
            AnimatorController cachedAnimator,
            AvatarPoseData data,
            GameObject root,
            MotionBuilder.ClipAnalysisCache clipCache)
        {
            var overrideWriteDefault = data.writeDefaultType == WriteDefaultType.OverrideTrue;
            if (!cachedAnimator)
            {
                AplLog.Warn(AplText.Get("DataConvertPlugin3"));
                cachedAnimator = AnimatorBuilder.BuildFxAnimator(data, overrideWriteDefault, clipCache);
            }

            if (!data.enableAutoResetAnim)
            {
                return cachedAnimator;
            }

            var animator = cachedAnimator;
            if (animator != null && AssetDatabase.Contains(animator))
            {
                animator = AnimatorBuilder.BuildFxAnimator(data, overrideWriteDefault, clipCache);
            }

            return AnimatorUtility.ReplaceResetAnimation(animator, data, root, clipCache);
        }

        void BuildRuntimeMenuObject(GameObject obj, GameObject result, Transform main, Transform root)
        {
            foreach (var installer in result.GetComponentsInChildren<ModularAvatarMenuInstaller>())
            {
                installer.transform.SetParent(root);
            }
            if (result.transform.parent != null)
            {
                return;
            }

            if (IsItemRoot(main))
            {
                var parent = main.parent;
                result.transform.SetParent(parent);
                int targetIndex = main.GetSiblingIndex();
                result.transform.SetSiblingIndex(targetIndex + 1);
            }
            else
            {
                result.AddComponent<ModularAvatarMenuInstaller>();
                result.transform.SetParent(obj.transform);
            }
        }

        void BuildAudioSource(Transform root, AvatarPoseData data)
        {
            var result = new GameObject($"{ConstVariables.AudioParamPrefix}_{data.Guid}");
            result.transform.SetParent(root);
            var audio = result.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.mute = false;
            audio.rolloffMode = DynamicVariables.Settings.audioRolloffMode;
            audio.minDistance = DynamicVariables.Settings.audioMinDistance;
            audio.maxDistance = DynamicVariables.Settings.audioMaxDistance;
            audio.volume = DynamicVariables.Settings.audioVolume;
            audio.pitch = DynamicVariables.Settings.audioPitch;
        }

        private static bool IsItemRoot(Transform root)
        {
            if (root == null) return false;
            var parent = root.parent;
            if (parent == null) return false;
            var menuRoot = parent.gameObject;

            if (menuRoot.GetComponent<ModularAvatarMenuGroup>()) return true;

            var item = menuRoot.GetComponent<ModularAvatarMenuItem>();
            if (item &&
                item.Control?.type == VRCExpressionsMenu.Control.ControlType.SubMenu &&
                item.MenuSource == SubmenuSource.Children)
            {
                return true;
            }

            return false;
        }

        private static void ConfigureMergeAnimator(
            ModularAvatarMergeAnimator mergeAnimator,
            RuntimeAnimatorController animator,
            VRCAvatarDescriptor.AnimLayerType layerType,
            bool matchAvatarWriteDefaults)
        {
            mergeAnimator.layerPriority = 1;
            mergeAnimator.animator = animator;
            mergeAnimator.pathMode = MergeAnimatorPathMode.Absolute;
            mergeAnimator.matchAvatarWriteDefaults = matchAvatarWriteDefaults;
            mergeAnimator.layerType = layerType;
        }

        private static AvatarPoseLibrary FindRootComponent(
            AvatarPoseLibrary[] settings,
            AvatarPoseData data)
        {
            return settings.FirstOrDefault(setting => ReferenceEquals(setting.data, data))
                ?? settings.FirstOrDefault(setting =>
                    setting.data.target == null &&
                    string.Equals(setting.data.name, data.name, StringComparison.Ordinal));
        }
    }
}
