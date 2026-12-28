using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using com.hhotatea.avatar_pose_library.logic;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

[assembly: ExportsPlugin(typeof(AutoThumbnailPlugin))]
namespace com.hhotatea.avatar_pose_library.editor
{
    public class AutoThumbnailPlugin : Plugin<AutoThumbnailPlugin>
    {
        protected override void Configure()
        {
            InPhase(BuildPhase.Optimizing)
                .AfterPlugin("nadena.dev.modular-avatar")
                .BeforePlugin("jp.lilxyzw.ndmfmeshsimplifier.NDMF.NDMFPlugin")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .WithCompatibleExtension(typeof(AnimatorServicesContext), seq => seq.Run(AplText.Get("AutoThumbnailPlugin1"), ctx =>
                {
                    if (PreviewService.TakeSnapshot(ctx.AvatarRootObject)) return;
                    var settings = ctx.AvatarRootObject.GetComponentsInChildren<AvatarPoseLibrary>();
                    Dictionary<(string param, int value), VRCExpressionsMenu.Control> menuIndex = null;
                    foreach (var setting in settings)
                    {
                        using var log = new AplLog.Scope(setting);
                        var timer = AplLog.Verbose ? System.Diagnostics.Stopwatch.StartNew() : null;
                        var data = setting.data;
                        if (data != null)
                        {
                            if (UnityEditor.AnimationMode.InAnimationMode())
                            {
                                AplLog.Warn(AplText.Get("AutoThumbnailPlugin2"));
                                Object.DestroyImmediate(setting);
                                continue;
                            }
                            var cameraSettings = DynamicVariables.GetCameraSettings(data);
                            menuIndex ??= BuildMenuIndex(ctx.AvatarDescriptor.expressionsMenu);
                            var batchPoses = new List<PoseEntry>();
                            var batchClips = new List<UnityEngine.AnimationClip>();
                            var batchControls = new List<VRCExpressionsMenu.Control>();

                            if (data.categories != null)
                            {
                                foreach (var category in data.categories)
                                {
                                    if (category?.poses == null) continue;
                                    foreach (var pose in category.poses)
                                    {
                                        if (pose == null || !pose.autoThumbnail) continue;
                                        if (pose.Parameter != null && menuIndex.TryGetValue((pose.Parameter, pose.Value), out var control))
                                        {
                                            batchPoses.Add(pose);
                                            batchClips.Add(pose.animationClip);
                                            batchControls.Add(control);
                                        }
                                    }
                                }
                            }

                            if (batchClips.Count > 0)
                            {
                                var clipCache = ctx.GetState<DataConvertPlugin.PendingVirtualAnimators>()?.ClipCache;
                                using (var capture = new ThumbnailGenerator(ctx.AvatarRootObject, links: ctx.GetState<ShapeLinks>()))
                                {
                                    capture.CaptureBatchReadable(
                                        batchClips,
                                        cameraSettings,
                                        (idx, icon) =>
                                        {
                                            if (!icon)
                                            {
                                                AplLog.WarnException(
                                                    AplText.Get("AutoThumbnailPlugin4", batchPoses[idx].name, ""),
                                                    new InvalidOperationException(AplText.Get("AutoThumbnailPlugin3")),
                                                    setting);
                                                return;
                                            }
                                            batchControls[idx].icon = icon;
                                        },
                                        (idx, error) =>
                                        {
                                            AplLog.WarnException(AplText.Get("AutoThumbnailPlugin4", batchPoses[idx].name, ""), error, setting);
                                        },
                                        clipCache);
                                }
                            }
                        }

                        if (timer != null) AplLog.Detail(AplText.Get("AutoThumbnailPlugin1")+" "+timer.Elapsed.TotalMilliseconds+"ms");
                        Object.DestroyImmediate(setting);
                    }
                }));
        }

        private static Dictionary<(string param, int value), VRCExpressionsMenu.Control> BuildMenuIndex(VRCExpressionsMenu menu)
        {
            var index = new Dictionary<(string param, int value), VRCExpressionsMenu.Control>();
            if (menu?.controls == null) return index;
            var visited = new HashSet<VRCExpressionsMenu>();
            IndexMenu(menu, index, visited);
            return index;
        }

        private static void IndexMenu(
            VRCExpressionsMenu menu,
            Dictionary<(string param, int value), VRCExpressionsMenu.Control> index,
            HashSet<VRCExpressionsMenu> visited)
        {
            if (!menu || menu.controls == null || !visited.Add(menu)) return;
            foreach (var control in menu.controls)
            {
                if (control == null) continue;
                switch (control.type)
                {
                    case VRCExpressionsMenu.Control.ControlType.SubMenu:
                        if (control.subMenu != null) IndexMenu(control.subMenu, index, visited);
                        break;

                    case VRCExpressionsMenu.Control.ControlType.Toggle:
                        var name = control.parameter?.name;
                        if (!string.IsNullOrEmpty(name))
                        {
                            int rounded = Mathf.RoundToInt(control.value);
                            if (Math.Abs(control.value - rounded) < 0.01f)
                            {
                                var key = (name, rounded);
                                if (!index.ContainsKey(key)) index.Add(key, control);
                            }
                        }
                        break;
                }
            }
        }
    }
}
