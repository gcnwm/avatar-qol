using System;
using System.Collections.Generic;
using System.Linq;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.logic;
using com.hhotatea.avatar_pose_library.model;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace Gcnwm.AplFolderImport
{
    internal sealed class GroupPreview : EditorWindow
    {
        [NonSerialized] private AvatarPoseLibrary library;
        private int index;
        private Vector2 scroll;
        private readonly List<(string label, Texture2D image)> frames = new();

        [MenuItem("CONTEXT/AvatarPoseLibrary/MA 整组预览")]
        private static void OpenContext(MenuCommand command) => Open((AvatarPoseLibrary)command.context);

        internal static void Open(AvatarPoseLibrary target)
        {
            var window = GetWindow<GroupPreview>("APL · MA 整组预览");
            if (window.library == target) return;
            window.Clear();
            window.library = target;
            window.index = 0;
        }

        private void OnDisable() => Clear();

        private void Clear()
        {
            foreach (var frame in frames)
                if (frame.image) DestroyImmediate(frame.image);
            frames.Clear();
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
            if (next != index) Clear();
            index = next;
            if (AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("请先退出动画预览和播放模式。", MessageType.Info);
            else if (GUILayout.Button("Bake 一次并刷新整组"))
            {
                Clear();
                var source = library;
                var group = groups[index];
                // NDMF may refresh the Inspector while it is processing the clone.
                EditorApplication.delayCall += () =>
                {
                    if (!this || !source || source != library || !avatar ||
                        AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode) return;
                    try { RenderGroup(avatar, source.data, group, frames); }
                    catch { Clear(); throw; }
                    finally { EditorUtility.ClearProgressBar(); Repaint(); }
                };
            }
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
                    GUI.DrawTexture(tile, frame.image, ScaleMode.ScaleToFit);
                    GUILayout.Label(new GUIContent(frame.label, frame.label), EditorStyles.centeredGreyMiniLabel,
                        GUILayout.Width(128));
                    EditorGUILayout.EndVertical();
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        internal static void RenderGroup(VRCAvatarDescriptor avatar, AvatarPoseData data, PoseCategory group,
            List<(string label, Texture2D image)> frames)
        {
            var poses = group.poses.Where(p => p?.animationClip).ToArray();
            if (poses.Length == 0) return;
            var settings = DynamicVariables.GetCameraSettings(data);
            var clone = Instantiate(avatar.gameObject);
            try
            {
                // Skip APL's own menu and thumbnail passes on the preview copy.
                foreach (var component in clone.GetComponentsInChildren<AvatarPoseLibrary>(true))
                    DestroyImmediate(component);
                EditorUtility.DisplayProgressBar("APL", "正在烘焙 Avatar…", 0);
                using (new OverrideTemporaryDirectoryScope(null))
                    AvatarProcessor.ProcessAvatar(clone);
                using var camera = new ThumbnailGenerator(clone);
                for (int i = 0; i < poses.Length; i++)
                {
                    var pose = poses[i];
                    var label = pose.GetDisplayName(pose.animationClip.name);
                    if (EditorUtility.DisplayCancelableProgressBar("APL", label, (float)i / poses.Length)) break;
                    var image = camera.Capture(pose.animationClip, settings);
                    if (image) frames.Add((label, image));
                }
            }
            finally { DestroyImmediate(clone); }
        }
    }
}
