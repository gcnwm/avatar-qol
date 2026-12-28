using System.Collections.Generic;
using nadena.dev.ndmf;
using nadena.dev.modular_avatar.core;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using com.hhotatea.avatar_pose_library.editor;
using Unity.Collections;
using UnityEngine;
using System.Linq;

namespace com.hhotatea.avatar_pose_library.logic
{
    internal sealed class CombinedPoseDataCache
    {
        public List<AvatarPoseData> CombinedData;
    }

    // AvatarPoseLibrary のパラメータを提供するクラス
    [ParameterProviderFor(typeof(AvatarPoseLibrary))]
    public sealed class AvatarPoseLibraryParametersProvider : IParameterProvider
    {
        private readonly AvatarPoseLibrary _component;

        public AvatarPoseLibraryParametersProvider(AvatarPoseLibrary comp)
        {
            _component = comp;
        }

        public IEnumerable<ProvidedParameter> GetSuppliedParameters(BuildContext ctx = null)
        {
            if (_component == null || _component.data == null)
            {
                yield break;
            }

            // 最上位オブジェクトのみで実行
            if (!_component.gameObject.activeInHierarchy || !_component.IsRootComponent())
            {
                yield break;
            }

            // データ抽出
            var combinedData = ctx?.GetState<CombinedPoseDataCache>()?.CombinedData;
            if (combinedData == null)
            {
                combinedData = AvatarPoseData.Combine(
                    _component.GetComponentMember()
                        .Select(e => CloneShallowForParameters(e.data))
                        .ToArray());
            }
            if (combinedData.Count == 0)
            {
                yield break;
            }

            foreach (var data in combinedData)
            {
                // AvatarPoseLibrary のデータからパラメータ設定を構築
                foreach (var cfg in ParameterBuilder.Describe(data))
                {
                    var type = cfg.syncType switch
                    {
                        ParameterSyncType.Bool => AnimatorControllerParameterType.Bool,
                        ParameterSyncType.Int => AnimatorControllerParameterType.Int,
                        ParameterSyncType.Float => AnimatorControllerParameterType.Float,
                        _ => AnimatorControllerParameterType.Float
                    };

                    yield return new ProvidedParameter(
                        name: cfg.nameOrPrefix,
                        namespace_: ParameterNamespace.Animator,
                        source: _component,
                        plugin: DataConvertPlugin.Instance,
                        parameterType: type
                    )
                    {
                        WantSynced = !cfg.localOnly
                    };
                }

            }
        }

        private static AvatarPoseData CloneShallowForParameters(AvatarPoseData src)
        {
            if (src == null) return null;
            var copy = new AvatarPoseData
            {
                name = src.name,
                thumbnail = src.thumbnail,
                enableHeightParam = src.enableHeightParam,
                enableSpeedParam = src.enableSpeedParam,
                enableMirrorParam = src.enableMirrorParam,
                enableTrackingParam = src.enableTrackingParam,
                enableDeepSync = src.enableDeepSync,
                enablePoseSpace = src.enablePoseSpace,
                enableUseCache = src.enableUseCache,
                enableAutoResetAnim = src.enableAutoResetAnim,
                enableLocomotionAnimator = src.enableLocomotionAnimator,
                enableFxAnimator = src.enableFxAnimator,
                suppressAdditiveAnimator = src.suppressAdditiveAnimator,
                parameterOverride = src.parameterOverride,
                menuLanguage = src.menuLanguage,
                debugForceBuildError = src.debugForceBuildError,
                target = src.target,
                settings = src.settings,
                writeDefaultType = src.writeDefaultType,
                categories = new List<PoseCategory>(src.categories?.Count ?? 0),
            };
            if (src.categories != null)
            {
                for (int i = 0; i < src.categories.Count; i++)
                {
                    var cat = src.categories[i];
                    if (cat == null) { copy.categories.Add(null); continue; }
                    var catCopy = new PoseCategory
                    {
                        name = cat.name,
                        thumbnail = cat.thumbnail,
                        target = cat.target,
                        poses = new List<PoseEntry>(cat.poses?.Count ?? 0),
                    };
                    if (cat.poses != null)
                    {
                        for (int j = 0; j < cat.poses.Count; j++)
                        {
                            var p = cat.poses[j];
                            if (p == null) { catCopy.poses.Add(null); continue; }
                            catCopy.poses.Add(new PoseEntry
                            {
                                name = p.name,
                                autoThumbnail = p.autoThumbnail,
                                thumbnail = p.thumbnail,
                                beforeAnimationClip = p.beforeAnimationClip,
                                afterAnimationClip = p.afterAnimationClip,
                                animationClip = p.animationClip,
                                audioClip = p.audioClip,
                                target = p.target,
                                tracking = p.tracking,
                            });
                        }
                    }
                    copy.categories.Add(catCopy);
                }
            }
            return copy;
        }
    }
}
