using UnityEditor;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;

namespace com.hhotatea.avatar_pose_library.editor
{
    [CustomEditor(typeof(AvatarPoseLibrary))]
    public sealed class AvatarPoseLibraryEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var library = (AvatarPoseLibrary)target;
            var settings = DynamicVariables.Settings;
            if (!library.isInitialized && GUILayout.Button("Initialize pose library"))
            {
                Undo.RecordObject(library, "Initialize pose library");
                library.data ??= new AvatarPoseData();
                if (library.data.categories.Count == 0 && string.IsNullOrEmpty(library.data.name) && !library.data.thumbnail)
                {
                    library.data.name = settings.Menu.main.title;
                    library.data.thumbnail = settings.Menu.main.thumbnail;
                }
                library.isInitialized = true;
                PrefabUtility.RecordPrefabInstancePropertyModifications(library);
                EditorUtility.SetDirty(library);
            }

            serializedObject.Update();
            var data = serializedObject.FindProperty("data");
            EditorGUILayout.PropertyField(data, true);
            serializedObject.ApplyModifiedProperties();
            if (library.data == null) return;

            EditorGUILayout.LabelField("Library presets", EditorStyles.boldLabel);
            foreach (var preset in settings.SettingsPresets)
            {
                if (!GUILayout.Button(preset.defaultName)) continue;
                Undo.RecordObject(library, "Apply library preset");
                preset.Apply(library.data);
                PrefabUtility.RecordPrefabInstancePropertyModifications(library);
                EditorUtility.SetDirty(library);
            }
        }
    }
}
