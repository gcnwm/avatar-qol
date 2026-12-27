using System;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using UnityEditor;
using UnityEngine;

namespace com.hhotatea.avatar_pose_library.editor
{
    public static class DynamicVariables
    {
        internal static string SettingsPath => AssetDatabase.GUIDToAssetPath("3c2c2e7390444f889d29059690313d8b");
        private static AvatarPoseSettings cachedSettings;

        public static string CurrentVersion =>
            UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(DynamicVariables).Assembly)?.version
            ?? throw new InvalidOperationException("AvatarPoseLibrary package metadata is missing.");

        public static AvatarPoseSettings Settings
        {
            get
            {
                if (!cachedSettings)
                    cachedSettings = AssetDatabase.LoadAssetAtPath<AvatarPoseSettings>(SettingsPath);
                if (!cachedSettings || !cachedSettings.Menu || cachedSettings.SettingsPresets == null ||
                    cachedSettings.SettingsPresets.Length != 4 ||
                    Array.Exists(cachedSettings.SettingsPresets, preset => !preset) ||
                    cachedSettings.cameraBoth == null || cachedSettings.cameraFx == null ||
                    cachedSettings.cameraLocomotion == null || cachedSettings.texSize <= 0)
                    throw new InvalidOperationException(
                        $"AvatarPoseLibrary configuration or required references are missing in Editor/Defaults/Library.asset ({SettingsPath}). Reinstall APL Next.");
                return cachedSettings;
            }
        }

        public static CameraSettings GetCameraSettings(AvatarPoseData library)
        {
            if (library == null)
            {
                throw new ArgumentNullException(nameof(library));
            }

            if (library.enableFxAnimator && library.enableLocomotionAnimator)
            {
                return Settings.cameraBoth;
            }

            if (library.enableFxAnimator)
            {
                return Settings.cameraFx;
            }

            return library.enableLocomotionAnimator
                ? Settings.cameraLocomotion
                : new CameraSettings();
        }
    }
}
