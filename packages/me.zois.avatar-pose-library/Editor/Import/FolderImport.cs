using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.logic;
using com.hhotatea.avatar_pose_library.model;

namespace Gcnwm.AplFolderImport
{
    [InitializeOnLoad]
    internal static class FolderImport
    {
        static FolderImport() => Editor.finishedDefaultHeaderGUI += Draw;

        private static void Draw(Editor editor)
        {
            if (editor.targets.Length != 1 || !(editor.target is GameObject go)
                || !go.TryGetComponent<AvatarPoseLibrary>(out var library)
                || EditorUtility.IsPersistent(go) || !GUI.enabled) return;

            if (go.GetComponents<AvatarPoseLibrary>().Length > 1)
            {
                EditorGUILayout.HelpBox("请使用目标 AvatarPoseLibrary 组件右键菜单中的 Import Pose Folder。", MessageType.Info);
                return;
            }

            var area = EditorGUILayout.GetControlRect(false, 36);
            GUI.Box(area, "APL  ·  拖入 Project 文件夹创建姿势组（含子目录）", EditorStyles.helpBox);
            if (GUILayout.Button("MA 整组预览…")) GroupPreview.Open(library);
            var e = Event.current;
            if (!area.Contains(e.mousePosition) ||
                (e.type != EventType.DragUpdated && e.type != EventType.DragPerform)) return;

            var folders = DragAndDrop.objectReferences.Select(obj => AssetDatabase.GetAssetPath(obj))
                .Where(AssetDatabase.IsValidFolder).Distinct().ToArray();
            if (folders.Length == 0) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                Import(library, folders);
                editor.Repaint();
            }
            e.Use();
        }

        [MenuItem("CONTEXT/AvatarPoseLibrary/Import Pose Folder")]
        private static void ChooseFolder(MenuCommand command)
        {
            var path = EditorUtility.OpenFolderPanel("Import Pose Folder", Application.dataPath, "");
            if (string.IsNullOrEmpty(path)) return;
            var relative = FileUtil.GetProjectRelativePath(path);
            if (!AssetDatabase.IsValidFolder(relative))
            {
                EditorUtility.DisplayDialog("APL", "请选择项目 Assets 内的文件夹。", "OK");
                return;
            }
            Import((AvatarPoseLibrary)command.context, new[] { relative });
        }

        internal static void Import(AvatarPoseLibrary library, IEnumerable<string> folders)
        {
            if (!library || EditorUtility.IsPersistent(library) || !library.isInitialized || library.data == null)
            {
                EditorUtility.DisplayDialog("APL", "请先在场景或 Prefab 模式中点击组件上的 Initialize pose library。", "OK");
                return;
            }

            var menu = DynamicVariables.Settings.Menu;
            var groups = new List<PoseCategory>();
            foreach (var folder in folders.Distinct())
            {
                var group = new PoseCategory { name = Path.GetFileName(folder), thumbnail = menu.category.thumbnail };
                foreach (var clip in Clips(folder))
                {
                    bool moving = MotionBuilder.IsMoveAnimation(clip);
                    group.poses.Add(new PoseEntry
                    {
                        name = string.Empty, animationClip = clip, autoThumbnail = true,
                        thumbnail = menu.pose.thumbnail,
                        tracking = new TrackingSetting
                        {
                            locomotion = false, motionSpeed = moving ? 1f : 0f,
                            loop = !moving || MotionBuilder.IsLoopAnimation(clip)
                        }
                    });
                }
                if (group.poses.Count > 0) groups.Add(group);
                else Debug.LogWarning($"APL 跳过空目录，未找到动画片段：{folder}", library);
            }
            if (groups.Count == 0) return;

            Undo.RegisterCompleteObjectUndo(library, "Import Pose Folders");
            library.data.categories.AddRange(groups);
            PrefabUtility.RecordPrefabInstancePropertyModifications(library);
            EditorUtility.SetDirty(library);
        }

        private static IEnumerable<AnimationClip> Clips(string folder)
        {
            return AssetDatabase.FindAssets("t:AnimationClip", new[] { folder })
                .Select(AssetDatabase.GUIDToAssetPath).Distinct()
                .OrderBy(path => path, StringComparer.Ordinal)
                .SelectMany(path => AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                    .Where(clip => clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    .OrderBy(clip => clip.name, StringComparer.Ordinal))
                .Distinct();
        }
    }
}
