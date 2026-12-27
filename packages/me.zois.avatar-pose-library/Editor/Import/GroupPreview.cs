using System;
using System.Collections.Generic;
using System.Linq;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.logic;
using com.hhotatea.avatar_pose_library.model;

using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace Gcnwm.AplFolderImport
{
    internal sealed class GroupPreview : EditorWindow
    {
        [NonSerialized] private AvatarPoseLibrary library;
        private int index, page;
        private string warning;
        private int revision;
        private Vector2 scroll;
        private readonly List<(string label, Texture2D image)> frames = new();

        [MenuItem("CONTEXT/AvatarPoseLibrary/MA 整组预览")]
        private static void OpenContext(MenuCommand command) => Open((AvatarPoseLibrary)command.context);

        internal static void Open(AvatarPoseLibrary target)
        {
            var window = GetWindow<GroupPreview>("APL · MA 整组预览");
            if (window.library == target) return;
            window.Detach();
            window.library = target;
            window.index = window.page = 0;
        }

        private void OnDisable() => Detach();

        private void Clear()
        {
            PreviewService.Clear();
            Detach();
        }

        private void Detach()
        {
            frames.Clear();
            warning = null;
            revision++;
            scroll = Vector2.zero;
        }

        private void OnGUI()
        {
            var groups = library ? library.data?.categories : null;
            var avatar = library ? library.GetComponentInParent<VRCAvatarDescriptor>() : null;
            if (!avatar || EditorUtility.IsPersistent(avatar) || groups == null || groups.Count == 0)
            {
                EditorGUILayout.HelpBox("从场景中带有姿势组的 Avatar 打开预览。", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField(avatar.name, EditorStyles.boldLabel);
            var next = EditorGUILayout.Popup(Mathf.Clamp(index, 0, groups.Count - 1),
                groups.Select((g, i) => $"{i + 1} · {g.name} ({g.poses.Count})").ToArray());
            if (next != index) { frames.Clear(); revision++; page = 0; scroll = Vector2.zero; }
            index = next;
            int pages = Math.Max(1, (groups[index].poses.Count(p => p?.animationClip) + PreviewService.PageSize - 1) / PreviewService.PageSize);
            int selected = pages == 1 ? 0 : EditorGUILayout.IntSlider("预览页", page + 1, 1, pages) - 1;
            if (page != selected) { frames.Clear(); revision++; page = selected; scroll = Vector2.zero; }
            if (AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("请先退出动画预览和播放模式。", MessageType.Info);
            else
            {
                if (GUILayout.Button("清理预览")) Clear();
                bool force = GUILayout.Button("强制重新烘焙");
                if (force || GUILayout.Button(pages > 1 ? "预览本页 / 更新变化项" : "预览整组 / 更新变化项"))
                {
                    if (force) Clear();
                    frames.Clear();
                    warning = null;
                    int ticket = ++revision;
                    var source = library;
                    var group = groups[index];
                    // NDMF may refresh the Inspector while it is processing the clone.
                    EditorApplication.delayCall += () =>
                    {
                        if (!this || ticket != revision || !source || source != library || !avatar ||
                            AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode) return;
                        try { RenderGroup(avatar, source.data, group, frames, page); }
                        catch (OperationCanceledException) { Detach(); }
                        catch (Exception error) { Detach(); warning = error.Message; Debug.LogException(error); }
                        finally { EditorUtility.ClearProgressBar(); Repaint(); }
                    };
                }
            }
            if (warning != null) EditorGUILayout.HelpBox(warning, MessageType.Error);
            if (PreviewService.PossiblyStale) EditorGUILayout.HelpBox("可能过期：请检查依赖后更新或强制重新烘焙。", MessageType.Warning);
            EditorGUILayout.HelpBox("VRCFury 和其他未验证的裁剪插件可能改变上传结果。", MessageType.Info);
            EditorGUILayout.LabelField($"快照 · {frames.Count} 张　更改 Avatar 或姿势后请刷新", EditorStyles.miniLabel);
            int columns = Mathf.Max(1, (int)((position.width - 20) / 134));
            scroll = EditorGUILayout.BeginScrollView(scroll);
            for (int i = 0; i < frames.Count; i += columns)
            {
                EditorGUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(i + columns, frames.Count); j++)
                {
                    var frame = frames[j];
                    EditorGUILayout.BeginVertical(GUILayout.Width(130));
                    var tile = GUILayoutUtility.GetRect(128, 128);
                    EditorGUI.DrawRect(tile, new Color(.32f, .34f, .38f));
                    if (frame.image) GUI.DrawTexture(tile, frame.image, ScaleMode.ScaleToFit);
                    GUILayout.Label(new GUIContent(frame.label, frame.label), EditorStyles.centeredGreyMiniLabel,
                        GUILayout.Width(128));
                    EditorGUILayout.EndVertical();
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        internal static void RenderGroup(VRCAvatarDescriptor avatar, AvatarPoseData data, PoseCategory group,
            List<(string label, Texture2D image)> frames, int page = 0)
        {
            var poses = group.poses.Where(p => p?.animationClip)
                .Skip(page * PreviewService.PageSize).Take(PreviewService.PageSize).ToArray();
            if (poses.Length == 0) return;

            var images = PreviewService.RenderFrames(avatar, DynamicVariables.GetCameraSettings(data),
                poses.Select(p => p.animationClip).ToArray(), i =>
                    EditorUtility.DisplayCancelableProgressBar("APL", i == 0
                        ? "检查缓存，必要时同步烘焙（期间无法取消）"
                        : $"处理预览 {i + 1}/{poses.Length}", (float)i / poses.Length));
            for (int i = 0; i < poses.Length; i++)
                frames.Add(((images[i].Warning == null ? "" : "⚠ " + images[i].Warning + " · ") +
                    poses[i].GetDisplayName(poses[i].animationClip.name), images[i].Image));
        }
    }
}
