using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace com.hhotatea.avatar_pose_library.model
{
    [Serializable]
    public class TrackingSetting
    {
        public bool head = true;
        public bool arm = true;
        public bool foot = true;
        public bool finger = true;
        public bool locomotion = true;
        public bool fx = true;
        public float motionSpeed = 1f;
        public bool loop = true;
    }

    [Serializable]
    public class PoseEntry
    {
        [HideInInspector] public string localId, sourceKey;
        public string name;
        public bool autoThumbnail;
        public Texture2D thumbnail;
        public AnimationClip beforeAnimationClip;
        public AnimationClip afterAnimationClip;
        public AnimationClip animationClip;
        public AudioClip audioClip;
        public VRCExpressionsMenu target;

        // このポーズの再生中に適用するトラッキング設定。
        public TrackingSetting tracking = new TrackingSetting();

        // AnimatorとExpression Menuの生成処理で使用する値。
        public string Parameter { get; set; }
        public int Value { get; set; }
        public int Index { get; set; }

        public string GetDisplayName(string defaultName)
        {
            if (!string.IsNullOrEmpty(name)) return name;
            return animationClip ? animationClip.name : defaultName ?? string.Empty;
        }

        /// <summary>ポーズのインデックスをAnimatorで扱える8ビット単位のフラグに分割します。</summary>
        public int[] GetAnimatorFlag()
        {
            return new[]
            {
                Index & 0xFF,
                (Index >> 8) & 0xFF,
            };
        }
    }

    [Serializable]
    public class PoseCategory
    {
        [HideInInspector] public string localId, sourceKey;
        public string name;
        public Texture2D thumbnail;
        public List<PoseEntry> poses = new List<PoseEntry>();
        public VRCExpressionsMenu target;

        // このカテゴリ内のポーズで共有する生成済みパラメーター名。
        public string Parameter { get; set; }
    }

    [Serializable]
    public class AvatarPoseData
    {
        public string name = "";
        public Texture2D thumbnail;
        public List<PoseCategory> categories = new List<PoseCategory>();
        public bool enableHeightParam = true;
        public bool enableSpeedParam = true;
        public bool enableMirrorParam = true;
        public bool enableTrackingParam = true;
        public bool enableDeepSync = true;
        public bool enablePoseSpace = true;
        public bool enableUseCache;
        public bool enableAutoResetAnim = true;
        public bool enableLocomotionAnimator = true;
        public bool enableFxAnimator = true;
        public bool suppressAdditiveAnimator = true;
        public string parameterOverride = "";
        public string menuLanguage = "";

        public bool debugForceBuildError;

        public VRCExpressionsMenu target;
        public VRCExpressionsMenu settings;
        public WriteDefaultType writeDefaultType = WriteDefaultType.MatchAvatar;

        // ビルド時に生成する値のため、Unityのシリアライズ対象には含めません。
        public string Guid { get; set; }

        public List<string> Parameters => Categories
            .SelectMany(category => category.poses ?? Enumerable.Empty<PoseEntry>())
            .Select(pose => pose?.Parameter)
            .Where(parameter => !string.IsNullOrEmpty(parameter))
            .Distinct()
            .ToList();

        public int PoseCount => Categories.Sum(category => category.poses?.Count ?? 0);

        public bool EnableAudioMode => Categories
            .Any(category => category.poses?.Any(pose => pose?.audioClip != null) == true);

        private IEnumerable<PoseCategory> Categories =>
            categories?.Where(category => category != null) ?? Enumerable.Empty<PoseCategory>();

        /// <summary>安定したIDと各ポーズのAnimator用の値を再生成します。</summary>
        public AvatarPoseData UpdateParameter()
        {
            Guid = string.IsNullOrWhiteSpace(parameterOverride)
                ? ToHash()
                : parameterOverride;
            var value = ConstVariables.MaxAnimationState + 1;
            var poseIndex = 1;
            var parameterName = "";

            foreach (var category in Categories)
            {
                foreach (var pose in category.poses ?? Enumerable.Empty<PoseEntry>())
                {
                    if (pose == null)
                    {
                        continue;
                    }

                    if (value > ConstVariables.MaxAnimationState)
                    {
                        parameterName = $"AnimPose_{Guid}_{poseIndex}";
                        value = 1;
                    }

                    pose.Parameter = parameterName;
                    pose.Value = value++;
                    pose.Index = poseIndex++;
                }
            }

            return this;
        }

        /// <summary>
        /// 明示的なExpression Menuが指定されていない同名のデータを統合します。
        /// </summary>
        public static List<AvatarPoseData> Combine(AvatarPoseData[] data)
        {
            if (data == null)
            {
                return new List<AvatarPoseData>();
            }

            var sources = data.Where(item => item != null).ToArray();
            var result = new List<AvatarPoseData>();

            foreach (var libraryName in sources.Select(item => item.name).Distinct())
            {
                var combined = new AvatarPoseData { name = libraryName };
                var hasSettings = false;

                foreach (var source in sources)
                {
                    if (source.name != libraryName || source.target != null)
                    {
                        continue;
                    }

                    if (!hasSettings)
                    {
                        combined.CopySettingsFrom(source);
                        hasSettings = true;
                    }

                    if (string.IsNullOrWhiteSpace(combined.parameterOverride) &&
                        !string.IsNullOrWhiteSpace(source.parameterOverride))
                    {
                        combined.parameterOverride = source.parameterOverride;
                    }

                    combined.categories.AddRange(source.categories ?? Enumerable.Empty<PoseCategory>());
                }

                if (combined.categories.Count > 0)
                {
                    result.Add(combined.UpdateParameter());
                }
            }

            foreach (var source in sources.Where(item => item.target != null))
            {
                result.Add(source.UpdateParameter());
            }

            return result;
        }

        private void CopySettingsFrom(AvatarPoseData source)
        {
            menuLanguage = source.menuLanguage;
            thumbnail = source.thumbnail;
            enableHeightParam = source.enableHeightParam;
            enableSpeedParam = source.enableSpeedParam;
            enableMirrorParam = source.enableMirrorParam;
            enableTrackingParam = source.enableTrackingParam;
            enableDeepSync = source.enableDeepSync;
            enablePoseSpace = source.enablePoseSpace;
            enableUseCache = source.enableUseCache;
            enableAutoResetAnim = source.enableAutoResetAnim;
            writeDefaultType = source.writeDefaultType;
            enableLocomotionAnimator = source.enableLocomotionAnimator;
            enableFxAnimator = source.enableFxAnimator;
            suppressAdditiveAnimator = source.suppressAdditiveAnimator;
            parameterOverride = source.parameterOverride;
        }

        /// <summary>生成アセット名とキャッシュキーに使用する短いコンテンツハッシュを返します。</summary>
        // Frozen 1.2.44 serialization order, including nested references.
        [Serializable]
        sealed class LegacyTrackingSetting
        {
            public bool head;
            public bool arm;
            public bool foot;
            public bool finger;
            public bool locomotion;
            public bool fx;
            public float motionSpeed;
            public bool loop;
            public LegacyTrackingSetting(TrackingSetting value)
            {
                head = value.head;
                arm = value.arm;
                foot = value.foot;
                finger = value.finger;
                locomotion = value.locomotion;
                fx = value.fx;
                motionSpeed = value.motionSpeed;
                loop = value.loop;
            }
        }

        [Serializable]
        sealed class LegacyPoseEntry
        {
            public string name;
            public bool autoThumbnail;
            public Texture2D thumbnail;
            public AnimationClip beforeAnimationClip;
            public AnimationClip afterAnimationClip;
            public AnimationClip animationClip;
            public AudioClip audioClip;
            public VRCExpressionsMenu target;
            public LegacyTrackingSetting tracking;
            public LegacyPoseEntry(PoseEntry value)
            {
                name = value.name;
                autoThumbnail = value.autoThumbnail;
                thumbnail = value.thumbnail;
                beforeAnimationClip = value.beforeAnimationClip;
                afterAnimationClip = value.afterAnimationClip;
                animationClip = value.animationClip;
                audioClip = value.audioClip;
                target = value.target;
                tracking = value.tracking == null ? null : new LegacyTrackingSetting(value.tracking);
            }
        }

        [Serializable]
        sealed class LegacyPoseCategory
        {
            public string name;
            public Texture2D thumbnail;
            public List<LegacyPoseEntry> poses;
            public VRCExpressionsMenu target;
            public LegacyPoseCategory(PoseCategory value)
            {
                name = value.name;
                thumbnail = value.thumbnail;
                if (value.poses != null)
                {
                    int n = value.poses.Count;
                    poses = new List<LegacyPoseEntry>(n);
                    for (int i = 0; i < n; i++) poses.Add(new LegacyPoseEntry(value.poses[i]));
                }
                target = value.target;
            }
        }

        [Serializable]
        sealed class LegacyAvatarPoseData
        {
            public string name;
            public Texture2D thumbnail;
            public List<LegacyPoseCategory> categories;
            public bool enableHeightParam;
            public bool enableSpeedParam;
            public bool enableMirrorParam;
            public bool enableTrackingParam;
            public bool enableDeepSync;
            public bool enablePoseSpace;
            public bool enableUseCache;
            public bool enableAutoResetAnim;
            public bool enableLocomotionAnimator;
            public bool enableFxAnimator;
            public bool suppressAdditiveAnimator;
            public string parameterOverride;
            public bool debugForceBuildError;
            public VRCExpressionsMenu target;
            public VRCExpressionsMenu settings;
            public WriteDefaultType writeDefaultType;
            public LegacyAvatarPoseData(AvatarPoseData value)
            {
                name = value.name;
                thumbnail = value.thumbnail;
                if (value.categories != null)
                {
                    int n = value.categories.Count;
                    categories = new List<LegacyPoseCategory>(n);
                    for (int i = 0; i < n; i++) categories.Add(new LegacyPoseCategory(value.categories[i]));
                }
                enableHeightParam = value.enableHeightParam;
                enableSpeedParam = value.enableSpeedParam;
                enableMirrorParam = value.enableMirrorParam;
                enableTrackingParam = value.enableTrackingParam;
                enableDeepSync = value.enableDeepSync;
                enablePoseSpace = value.enablePoseSpace;
                enableUseCache = value.enableUseCache;
                enableAutoResetAnim = value.enableAutoResetAnim;
                enableLocomotionAnimator = value.enableLocomotionAnimator;
                enableFxAnimator = value.enableFxAnimator;
                suppressAdditiveAnimator = value.suppressAdditiveAnimator;
                parameterOverride = value.parameterOverride;
                debugForceBuildError = value.debugForceBuildError;
                target = value.target;
                settings = value.settings;
                writeDefaultType = value.writeDefaultType;
            }
        }

        public string ToHash()
        {
#if UNITY_EDITOR
            var json = UnityEditor.EditorJsonUtility.ToJson(new LegacyAvatarPoseData(this), false);
#else
            var json = JsonUtility.ToJson(new LegacyAvatarPoseData(this), false);
#endif
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(json ?? ""));
            var hash = new StringBuilder(bytes.Length * 2);
            foreach (var value in bytes)
            {
                hash.Append(value.ToString("x2"));
            }

            return hash.ToString(0, ConstVariables.HashLong);
        }
    }

    public enum WriteDefaultType
    {
        MatchAvatar,
        OverrideTrue,
        OverrideFalse
    }
}
