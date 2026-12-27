using System;
using UnityEngine;

namespace com.hhotatea.avatar_pose_library.component
{
    // [CreateAssetMenu(menuName = "HhotateA/AvatarPoseSettings")]
    public class AvatarPoseSettings : ScriptableObject
    {
        public MenuContext menuContext;
        public APLSettingsPreset[] settingsPresets;
        public MenuContext Menu => menuContext;
        public APLSettingsPreset[] SettingsPresets => settingsPresets;
        public int thumbnailLayer = 4;

        /// <summary>
        /// サムネイルテクスチャのサイズ
        /// </summary>
        public int texSize = 128;

        /// <summary>
        /// モーションにノイズを混ぜる
        /// </summary>
        public float motionLong = 15f;
        public float motionDuration = 0.5f;
        // public float motionNoiseTime = 0.1f;
        public float motionNoiseScale = 0.6f;

        public float minMaxHeight = 1f;
        public float paramRate = 0f;

        /// <summary>
        /// サムネ撮影の設定
        /// </summary>
        public CameraSettings cameraBoth;
        public CameraSettings cameraFx;
        public CameraSettings cameraLocomotion;

        /// <summary>
        /// オーディオの設定
        /// </summary>
        public AudioRolloffMode audioRolloffMode = AudioRolloffMode.Logarithmic;
        public float audioMinDistance = 0.3f;
        public float audioMaxDistance = 3.3f;
        public float audioVolume = 0.15f;
        public float audioPitch = 1.0f;

        /// <summary>
        /// キャッシュ用のパス
        /// </summary>
        public string cachePath = "Assets/_APLCache";
    }

    [Serializable]
    public class CameraSettings
    {
        public float lookAtFace = 0f;
        public float posAvatarToHead = 0.5f;
        public float fieldOfView = 30f;
        public float cameraDistance = 1f;
        public Vector3 cameraOffset = Vector3.zero;
        public Vector3 cameraTarget = Vector3.zero;
    }
}
