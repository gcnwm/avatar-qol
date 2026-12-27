using System;
using System.Collections.Generic;
using nadena.dev.modular_avatar.core;
using UnityEngine;

namespace com.hhotatea.avatar_pose_library.logic
{
    // MA rewrites animator clips, but the APL sampler reads the original pose.
    public sealed class ShapeLinks
    {
        readonly List<(SkinnedMeshRenderer source, string from, SkinnedMeshRenderer target, string to,
            AnimationCurve curve)> links = new();

        bool missing;

        public void Read(GameObject root)
        {
            foreach (var sync in root.GetComponentsInChildren<ModularAvatarBlendshapeSync>())
            foreach (var b in sync.Bindings)
            {
                var source = b.ReferenceMesh?.Get(sync);
                if (!source) { missing = true; continue; }
                links.Add((source.GetComponent<SkinnedMeshRenderer>(), b.Blendshape,
                    sync.GetComponent<SkinnedMeshRenderer>(),
                    string.IsNullOrWhiteSpace(b.LocalBlendshape) ? b.Blendshape : b.LocalBlendshape,
                    b.RemapCurveIsValid ? b.RemapCurve : null));
            }
        }

        internal ShapeLinks Copy(Transform root, Transform clone)
        {
            if (missing) throw new InvalidOperationException("Blendshape Sync 引用丢失，请检查来源网格。");
            var result = new ShapeLinks();
            SkinnedMeshRenderer Resolve(SkinnedMeshRenderer r) => r
                ? clone.Find(UnityEditor.AnimationUtility.CalculateTransformPath(r.transform, root))
                    ?.GetComponent<SkinnedMeshRenderer>() : null;
            foreach (var l in links)
                result.links.Add((Resolve(l.source), l.from, Resolve(l.target), l.to, l.curve));
            foreach (var l in result.links)
                if (!l.source || !l.target || !l.source.sharedMesh || !l.target.sharedMesh ||
                    l.source.sharedMesh.GetBlendShapeIndex(l.from) < 0 || l.target.sharedMesh.GetBlendShapeIndex(l.to) < 0)
                    throw new InvalidOperationException($"缺少 Blendshape Sync 目标 {l.from} → {l.to}，请检查合并和裁剪插件。");
            return result;
        }

        internal void Apply()
        {
            foreach (var l in links)
            {
                int i = l.source && l.source.sharedMesh ? l.source.sharedMesh.GetBlendShapeIndex(l.from) : -1;
                int j = l.target && l.target.sharedMesh ? l.target.sharedMesh.GetBlendShapeIndex(l.to) : -1;
                if (i < 0 || j < 0)
                {
                    Debug.LogWarning("APL: unavailable Blendshape Sync target " + l.to);
                    continue;
                }
                float weight = l.source.GetBlendShapeWeight(i);
                l.target.SetBlendShapeWeight(j, l.curve?.Evaluate(weight) ?? weight);
            }
        }
    }
}
