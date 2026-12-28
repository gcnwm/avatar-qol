using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using Unity.Collections;
using VRC.SDK3.Avatars.Components;
using UnityEditor;
using System;
using System.Collections.Generic;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using com.hhotatea.avatar_pose_library.component;
using Object = UnityEngine.Object;

namespace com.hhotatea.avatar_pose_library.logic
{
    public class ThumbnailGenerator : IDisposable
    {
        private readonly struct TransformSnapshot
        {
            public readonly Transform Transform;
            public readonly GameObject GameObject;
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly Vector3 Scale;
            public readonly bool Active;

            public TransformSnapshot(Transform t)
            {
                Transform = t;
                GameObject = t.gameObject;
                Position = t.localPosition;
                Rotation = t.localRotation;
                Scale = t.localScale;
                Active = GameObject.activeSelf;
            }
        }

        private readonly struct RendererSnapshot
        {
            public readonly Renderer Renderer;
            public readonly Material[] Materials;
            public readonly bool Enabled;

            public RendererSnapshot(Renderer r)
            {
                Renderer = r;
                Materials = r.sharedMaterials;
                Enabled = r.enabled;
            }
        }

        private readonly struct BlendShapeSnapshot
        {
            public readonly SkinnedMeshRenderer Skin;
            public readonly int Index;
            public readonly float Weight;

            public BlendShapeSnapshot(SkinnedMeshRenderer skin, int index, float weight)
            {
                Skin = skin;
                Index = index;
                Weight = weight;
            }
        }

        private float AvatarHeight = 1.5f;

        private GameObject avatarGO;
        private bool avatarWasActive;
        private Animator avatarAnimator;
        private AnimatorCullingMode originalCullingMode;
        private bool originalApplyRootMotion;
        private RuntimeAnimatorController originalController;

        private GameObject cameraGO;
        private Transform headTransform;
        private Quaternion headInverse;

        private Dictionary<GameObject, int> currentLayers = new Dictionary<GameObject, int>();

        private Camera camera;
        private RenderTexture renderTexture;
        private int texSize;
        internal long RenderTextureBytes => renderTexture ? UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(renderTexture) : 0L;

        private static readonly HashSet<string> HumanAnimatorProperties = CreateHumanAnimatorProperties();
        private static readonly HashSet<string> SupportedTransformProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z",
            "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w",
            "localEulerAnglesRaw.x", "localEulerAnglesRaw.y", "localEulerAnglesRaw.z",
            "localEulerAnglesBaked.x", "localEulerAnglesBaked.y", "localEulerAnglesBaked.z",
            "m_LocalScale.x", "m_LocalScale.y", "m_LocalScale.z",
        };

        private static HashSet<string> CreateHumanAnimatorProperties()
        {
            var set = new HashSet<string>(HumanTrait.MuscleName, StringComparer.Ordinal);
            foreach (var prefix in new[] { "RootT", "MotionT", "LeftFootT", "RightFootT", "LeftHandT", "RightHandT" })
            {
                set.Add(prefix + ".x");
                set.Add(prefix + ".y");
                set.Add(prefix + ".z");
            }
            foreach (var prefix in new[] { "RootQ", "MotionQ", "LeftFootQ", "RightFootQ", "LeftHandQ", "RightHandQ" })
            {
                set.Add(prefix + ".x");
                set.Add(prefix + ".y");
                set.Add(prefix + ".z");
                set.Add(prefix + ".w");
            }
            foreach (var side in new[] { "LeftHand", "RightHand" })
                foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                {
                    set.Add($"{side}.{finger}.Spread");
                    for (int joint = 1; joint <= 3; joint++)
                        set.Add($"{side}.{finger}.{joint} Stretched");
                }
            return set;
        }

        private readonly ShapeLinks links;
        private readonly TransformSnapshot[] transformSnapshots;
        private readonly RendererSnapshot[] rendererSnapshots;
        private readonly BlendShapeSnapshot[] blendShapeSnapshots;
        private readonly Dictionary<string, int> transformIndexByPath;
        private readonly HashSet<string> duplicatePaths;
        private readonly int[] humanBoneIndices;
        private readonly bool canUseTargetedRestore;
        private readonly bool hasHumanAvatar;
        private readonly List<int> dirtyTransformIndices = new List<int>(64);
        private readonly bool[] dirtyTransformMarks;
        private bool dirtyAllTransforms;
        private bool dirtyRenderers;
        private bool dirtyBlendShapes;

        readonly List<SkinnedMeshRenderer> forced = new();
        private bool inBatch;
        private bool hasLinks;
        private bool dirtyState;
        private bool dirtyMaterials;
        private bool usePlayableGraph;
        private PlayableGraph playableGraph;
        private AnimationPlayableOutput playableOutput;

        public ThumbnailGenerator(GameObject contextObject, int size = 0, ShapeLinks links = null)
        {
            this.links = links;

            var transformList = new List<TransformSnapshot>(64);
            var transformToIndex = new Dictionary<Transform, int>(64);
            transformIndexByPath = new Dictionary<string, int>(64, StringComparer.Ordinal);
            duplicatePaths = new HashSet<string>(StringComparer.Ordinal);
            IndexHierarchy(contextObject.transform, string.Empty, transformList, transformToIndex, transformIndexByPath, duplicatePaths);
            transformSnapshots = transformList.ToArray();
            dirtyTransformMarks = new bool[transformSnapshots.Length];

            var renderers = contextObject.GetComponentsInChildren<Renderer>(true);
            rendererSnapshots = new RendererSnapshot[renderers.Length];
            var blendList = new List<BlendShapeSnapshot>();
            for (int i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                rendererSnapshots[i] = new RendererSnapshot(renderer);
                if (renderer is SkinnedMeshRenderer skin && skin.sharedMesh)
                {
                    int bsCount = skin.sharedMesh.blendShapeCount;
                    for (int j = 0; j < bsCount; j++)
                    {
                        blendList.Add(new BlendShapeSnapshot(skin, j, skin.GetBlendShapeWeight(j)));
                    }
                }
            }
            blendShapeSnapshots = blendList.ToArray();

            var descriptor = contextObject.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (!descriptor)
            {
                AplLog.Warn(AplText.Get("ThumbnailGenerator1"));
                return;
            }

            avatarGO = contextObject;
            avatarWasActive = avatarGO.activeSelf;

            avatarAnimator = descriptor.GetComponent<Animator>();
            if (avatarAnimator && avatarAnimator.avatar != null && avatarAnimator.avatar.isHuman)
            {
                headTransform = avatarAnimator.GetBoneTransform(HumanBodyBones.Head);
                if (headTransform)
                {
                    headInverse = Quaternion.Inverse(headTransform.rotation);
                }
                var boneSet = new HashSet<int> { 0 };
                foreach (HumanBodyBones bone in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (bone == HumanBodyBones.LastBone) continue;
                    var bt = avatarAnimator.GetBoneTransform(bone);
                    while (bt != null && transformToIndex.TryGetValue(bt, out int idx))
                    {
                        boneSet.Add(idx);
                        if (idx == 0) break;
                        bt = bt.parent;
                    }
                }
                humanBoneIndices = new int[boneSet.Count];
                boneSet.CopyTo(humanBoneIndices);
                hasHumanAvatar = true;
                canUseTargetedRestore = true;
            }
            else if (avatarAnimator == null || avatarAnimator.avatar == null)
            {
                humanBoneIndices = Array.Empty<int>();
                hasHumanAvatar = false;
                canUseTargetedRestore = true;
            }
            else
            {
                humanBoneIndices = Array.Empty<int>();
                hasHumanAvatar = false;
                canUseTargetedRestore = false;
            }

            AvatarHeight = descriptor.ViewPosition.y * 1.2f + 0.1f;

            SetLayerRecursively(avatarGO, DynamicVariables.Settings.thumbnailLayer);

            cameraGO = new GameObject("ThumbnailCamera");
            cameraGO.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraGO, avatarGO.scene);
            camera = cameraGO.AddComponent<Camera>();
            camera.enabled = false;
            camera.scene = avatarGO.scene;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.cullingMask = 1 << DynamicVariables.Settings.thumbnailLayer;
            camera.orthographic = false;
            camera.allowHDR = true;
            camera.allowMSAA = true;
            camera.useOcclusionCulling = false;
            camera.allowDynamicResolution = false;

            ApplyCameraPos(new CameraSettings());

            if (size == 0) size = DynamicVariables.Settings.texSize;
            texSize = size;
            renderTexture = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            renderTexture.filterMode = FilterMode.Point;
            camera.targetTexture = renderTexture;
            avatarGO.SetActive(false);
        }

        private static void IndexHierarchy(
            Transform node,
            string path,
            List<TransformSnapshot> snapshots,
            Dictionary<Transform, int> transformToIndex,
            Dictionary<string, int> indexByPath,
            HashSet<string> duplicatePaths)
        {
            int idx = snapshots.Count;
            snapshots.Add(new TransformSnapshot(node));
            transformToIndex[node] = idx;
            if (!indexByPath.ContainsKey(path)) indexByPath[path] = idx;
            else duplicatePaths.Add(path);

            int childCount = node.childCount;
            for (int i = 0; i < childCount; i++)
            {
                var child = node.GetChild(i);
                string childPath = path.Length == 0 ? child.name : path + "/" + child.name;
                IndexHierarchy(child, childPath, snapshots, transformToIndex, indexByPath, duplicatePaths);
            }
        }

        private void RestoreState(bool restoreMaterials, bool restoreRootActive = true)
        {
            for (int i = 0; i < transformSnapshots.Length; i++)
            {
                ref readonly var s = ref transformSnapshots[i];
                s.Transform.SetLocalPositionAndRotation(s.Position, s.Rotation);
                s.Transform.localScale = s.Scale;
                if ((i != 0 || restoreRootActive) && s.GameObject.activeSelf != s.Active)
                {
                    s.GameObject.SetActive(s.Active);
                }
            }

            for (int i = 0; i < rendererSnapshots.Length; i++)
            {
                ref readonly var s = ref rendererSnapshots[i];
                if (s.Renderer.enabled != s.Enabled)
                {
                    s.Renderer.enabled = s.Enabled;
                }
                if (restoreMaterials)
                {
                    s.Renderer.sharedMaterials = s.Materials;
                }
            }

            for (int i = 0; i < blendShapeSnapshots.Length; i++)
            {
                ref readonly var s = ref blendShapeSnapshots[i];
                s.Skin.SetBlendShapeWeight(s.Index, s.Weight);
            }
        }

        private void RestoreBlendShapes()
        {
            for (int i = 0; i < blendShapeSnapshots.Length; i++)
            {
                ref readonly var s = ref blendShapeSnapshots[i];
                s.Skin.SetBlendShapeWeight(s.Index, s.Weight);
            }
        }

        private void EnsurePlayableGraph()
        {
            if (playableGraph.IsValid()) return;
            playableGraph = PlayableGraph.Create("APLThumbnail");
            playableGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            playableOutput = AnimationPlayableOutput.Create(playableGraph, "Preview", avatarAnimator);
        }

        private void DestroyPlayableGraph()
        {
            if (playableGraph.IsValid()) playableGraph.Destroy();
            playableGraph = default;
            playableOutput = default;
        }

        private bool CanSampleWithPlayableGraph(EditorCurveBinding[] floatBindings, EditorCurveBinding[] objBindings)
        {
            if (!usePlayableGraph || !canUseTargetedRestore) return false;

            for (int i = 0; i < floatBindings.Length; i++)
            {
                var b = floatBindings[i];
                if (b.type == typeof(Animator))
                {
                    if (!hasHumanAvatar || !string.IsNullOrEmpty(b.path) || !HumanAnimatorProperties.Contains(b.propertyName))
                        return false;
                }
                else if (b.type == typeof(Transform))
                {
                    if (!SupportedTransformProperties.Contains(b.propertyName))
                        return false;
                }
                else if (b.type == typeof(GameObject))
                {
                    if (string.IsNullOrEmpty(b.path) || b.propertyName != "m_IsActive")
                        return false;
                }
                else if (b.type == typeof(SkinnedMeshRenderer))
                {
                    if (b.propertyName != "m_Enabled" && !b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal))
                        return false;
                }
                else if (typeof(Renderer).IsAssignableFrom(b.type))
                {
                    if (b.propertyName != "m_Enabled")
                        return false;
                }
                else
                {
                    return false;
                }
            }

            for (int i = 0; i < objBindings.Length; i++)
            {
                var b = objBindings[i];
                if (!typeof(Renderer).IsAssignableFrom(b.type) ||
                    !b.propertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        internal void BeginBatch()
        {
            if (inBatch || avatarGO == null) return;
            if (AnimationMode.InAnimationMode()) throw new InvalidOperationException(AplText.Get("ThumbnailGenerator2"));

            if (dirtyState)
            {
                RestoreTargetedInBatch();
                dirtyState = false;
            }
            avatarGO.SetActive(true);
            hasLinks = links != null && links.HasLinks;

            usePlayableGraph = avatarAnimator != null && avatarAnimator.gameObject == avatarGO;
            if (usePlayableGraph)
            {
                originalCullingMode = avatarAnimator.cullingMode;
                originalApplyRootMotion = avatarAnimator.applyRootMotion;
                originalController = avatarAnimator.runtimeAnimatorController;
                avatarAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                avatarAnimator.applyRootMotion = false;
                avatarAnimator.runtimeAnimatorController = null;
            }

            inBatch = true;
            try
            {
                // Multiple camera renders share a Unity frame. Refresh skinning for every pose.
                foreach (var skin in avatarGO.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (!skin.forceMatrixRecalculationPerRender)
                    {
                        forced.Add(skin);
                        skin.forceMatrixRecalculationPerRender = true;
                    }
            }
            catch
            {
                EndBatch();
                throw;
            }
        }

        internal void EndBatch()
        {
            if (!inBatch) return;
            try
            {
                if (usePlayableGraph)
                {
                    DestroyPlayableGraph();
                    if (avatarAnimator)
                    {
                        avatarAnimator.cullingMode = originalCullingMode;
                        avatarAnimator.applyRootMotion = originalApplyRootMotion;
                        avatarAnimator.runtimeAnimatorController = originalController;
                    }
                }
                if (AnimationMode.InAnimationMode())
                {
                    AnimationMode.StopAnimationMode();
                }

                if (dirtyState)
                {
                    RestoreTargetedInBatch();
                    dirtyState = false;
                }
                if (avatarGO) avatarGO.SetActive(false);
            }
            finally
            {
                foreach(var skin in forced)
                    if(skin) skin.forceMatrixRecalculationPerRender = false;
                forced.Clear();
                inBatch = false;
                usePlayableGraph = false;
                dirtyState = false;
                dirtyMaterials = false;
            }
        }

        private void MarkTransformDirty(int index)
        {
            if (index >= 0 && index < dirtyTransformMarks.Length && !dirtyTransformMarks[index])
            {
                dirtyTransformMarks[index] = true;
                dirtyTransformIndices.Add(index);
            }
        }

        private void RecordDirtyFromClip(
            AnimationClip poseClip,
            EditorCurveBinding[] floatBindings,
            EditorCurveBinding[] objBindings)
        {
            if (!canUseTargetedRestore)
            {
                dirtyAllTransforms = true;
                dirtyRenderers = true;
                dirtyBlendShapes = true;
                return;
            }

            bool hasAnimatorCurves = false;
            floatBindings ??= AnimationUtility.GetCurveBindings(poseClip);
            for (int i = 0; i < floatBindings.Length; i++)
            {
                var b = floatBindings[i];
                if (b.type == typeof(Animator))
                {
                    hasAnimatorCurves = true;
                }
                else if (b.type == typeof(Transform) || b.type == typeof(GameObject))
                {
                    if (duplicatePaths.Contains(b.path))
                        dirtyAllTransforms = true;
                    else if (transformIndexByPath.TryGetValue(b.path, out int idx))
                        MarkTransformDirty(idx);
                }
                else if (b.type == typeof(SkinnedMeshRenderer))
                {
                    if (b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal))
                        dirtyBlendShapes = true;
                    else
                        dirtyRenderers = true;
                }
                else if (typeof(Renderer).IsAssignableFrom(b.type))
                {
                    dirtyRenderers = true;
                }
            }

            if (hasAnimatorCurves)
            {
                for (int i = 0; i < humanBoneIndices.Length; i++)
                    MarkTransformDirty(humanBoneIndices[i]);
            }

            if (objBindings.Length > 0)
            {
                dirtyRenderers = true;
                dirtyMaterials = true;
            }

            if (hasLinks)
            {
                dirtyBlendShapes = true;
            }
        }

        private void RestoreTargetedInBatch()
        {
            if (dirtyAllTransforms)
            {
                RestoreState(restoreMaterials: dirtyMaterials, restoreRootActive: false);
                dirtyAllTransforms = false;
                dirtyRenderers = false;
                dirtyBlendShapes = false;
                dirtyMaterials = false;
                return;
            }

            for (int i = 0; i < dirtyTransformIndices.Count; i++)
            {
                int idx = dirtyTransformIndices[i];
                dirtyTransformMarks[idx] = false;
                ref readonly var s = ref transformSnapshots[idx];
                s.Transform.SetLocalPositionAndRotation(s.Position, s.Rotation);
                s.Transform.localScale = s.Scale;
                if (idx != 0 && s.GameObject.activeSelf != s.Active)
                {
                    s.GameObject.SetActive(s.Active);
                }
            }
            dirtyTransformIndices.Clear();

            if (dirtyRenderers || dirtyMaterials)
            {
                for (int i = 0; i < rendererSnapshots.Length; i++)
                {
                    ref readonly var s = ref rendererSnapshots[i];
                    if (s.Renderer.enabled != s.Enabled)
                    {
                        s.Renderer.enabled = s.Enabled;
                    }
                    if (dirtyMaterials)
                    {
                        s.Renderer.sharedMaterials = s.Materials;
                    }
                }
                dirtyRenderers = false;
                dirtyMaterials = false;
            }

            if (dirtyBlendShapes)
            {
                RestoreBlendShapes();
                dirtyBlendShapes = false;
            }
        }

        private void RenderPoseInBatch(
            AnimationClip poseClip,
            CameraSettings cameraSettings,
            Rect pixelRect,
            RenderTexture targetRT,
            EditorCurveBinding[] floatBindings = null,
            EditorCurveBinding[] objBindings = null)
        {
            floatBindings ??= AnimationUtility.GetCurveBindings(poseClip);
            objBindings ??= AnimationUtility.GetObjectReferenceCurveBindings(poseClip);
            bool hasObjectCurves = objBindings.Length > 0;
            float sampleTime = poseClip.length <= 0f
                ? 0f
                : (!hasObjectCurves || MotionBuilder.IsMoveAnimation(poseClip)) ? 0.5f : 0f;

            if (CanSampleWithPlayableGraph(floatBindings, objBindings))
            {
                if (dirtyState)
                {
                    RestoreTargetedInBatch();
                    dirtyState = false;
                }

                EnsurePlayableGraph();
                var clipPlayable = AnimationClipPlayable.Create(playableGraph, poseClip);
                try
                {
                    clipPlayable.SetApplyFootIK(false);
                    clipPlayable.SetApplyPlayableIK(false);
                    clipPlayable.SetTime(sampleTime);
                    clipPlayable.SetTime(sampleTime);
                    playableOutput.SetSourcePlayable(clipPlayable);
                    playableGraph.Evaluate(0f);

                    ApplyCameraPos(cameraSettings);
                    if (hasLinks) links.Apply();

                    camera.targetTexture = targetRT;
                    camera.pixelRect = pixelRect;
                    camera.Render();
                }
                finally
                {
                    playableOutput.SetSourcePlayable(Playable.Null);
                    if (clipPlayable.IsValid()) clipPlayable.Destroy();
                }

                RecordDirtyFromClip(poseClip, floatBindings, objBindings);
                dirtyState = true;
                return;
            }

            if (dirtyState)
            {
                RestoreTargetedInBatch();
                dirtyState = false;
            }
            DestroyPlayableGraph();

            AnimationMode.StartAnimationMode();
            try
            {
                AnimationMode.BeginSampling();
                try
                {
                    AnimationMode.SampleAnimationClip(avatarGO, poseClip, sampleTime);
                }
                finally
                {
                    AnimationMode.EndSampling();
                }

                ApplyCameraPos(cameraSettings);
                if (hasLinks) links.Apply();

                camera.targetTexture = targetRT;
                camera.pixelRect = pixelRect;
                camera.Render();
            }
            finally
            {
                if (AnimationMode.InAnimationMode())
                {
                    AnimationMode.StopAnimationMode();
                }
                if (hasLinks) RestoreBlendShapes();
            }
        }

        /// <summary>
        /// Renders a single pose directly to a non-readable GPU-only Texture2D (zero ReadPixels stall).
        /// Intended for PreviewService where non-readable textures are required.
        /// </summary>
        internal Texture2D CaptureGpuInBatch(
            AnimationClip poseClip,
            CameraSettings cameraSettings,
            EditorCurveBinding[] floatBindings = null,
            EditorCurveBinding[] objBindings = null)
        {
            if (poseClip == null || avatarGO == null || camera == null || renderTexture == null)
            {
                return null;
            }

            RenderPoseInBatch(poseClip, cameraSettings, new Rect(0, 0, texSize, texSize), renderTexture, floatBindings, objBindings);

            if ((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0)
            {
                var gpuTex = new Texture2D(texSize, texSize, renderTexture.graphicsFormat, TextureCreationFlags.DontInitializePixels);
                gpuTex.hideFlags = HideFlags.HideAndDontSave;
                gpuTex.Apply(false, true);
                Graphics.CopyTexture(renderTexture, 0, 0, gpuTex, 0, 0);
                return gpuTex;
            }

            var fallback = ReadRenderTextureToTexture2D(renderTexture);
            fallback.hideFlags = HideFlags.HideAndDontSave;
            fallback.Apply(false, true);
            return fallback;
        }

        /// <summary>
        /// Batch-captures readable Texture2D icons using a RenderTexture atlas to amortize GPU readback stalls.
        /// </summary>
        internal void CaptureBatchReadable(
            IReadOnlyList<AnimationClip> clips,
            CameraSettings cameraSettings,
            Action<int, Texture2D> onCaptured,
            Action<int, Exception> onError,
            MotionBuilder.ClipAnalysisCache clipCache = null)
        {
            if (clips == null || clips.Count == 0 || avatarGO == null || camera == null)
            {
                return;
            }

            int maxAtlasDim = Math.Min(2048, SystemInfo.maxTextureSize);
            int tilesPerSide = Math.Max(1, maxAtlasDim / texSize);
            int maxTiles = tilesPerSide * tilesPerSide;

            // Choose smallest power-of-two/compact grid needed for this batch.
            int count = clips.Count;
            int batchTilesPerSide = 1;
            while (batchTilesPerSide < tilesPerSide && batchTilesPerSide * batchTilesPerSide < count)
            {
                batchTilesPerSide *= 2;
            }
            if (batchTilesPerSide > tilesPerSide) batchTilesPerSide = tilesPerSide;
            int atlasCols = batchTilesPerSide;
            int atlasRows = Math.Min(batchTilesPerSide, (count + atlasCols - 1) / atlasCols);
            int atlasW = atlasCols * texSize;
            int atlasH = atlasRows * texSize;
            int capacity = atlasCols * atlasRows;

            RenderTexture atlasRT = null;
            Texture2D atlasReadback = null;
            var slotIndices = new int[capacity];

            BeginBatch();
            try
            {
                atlasRT = new RenderTexture(atlasW, atlasH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                atlasRT.filterMode = FilterMode.Point;
                atlasReadback = new Texture2D(atlasW, atlasH, TextureFormat.RGBA32, false);

                int offset = 0;
                while (offset < count)
                {
                    int filled = 0;
                    camera.targetTexture = atlasRT;

                    while (offset < count && filled < capacity)
                    {
                        int idx = offset++;
                        var clip = clips[idx];
                        if (clip == null)
                        {
                            onError?.Invoke(idx, new InvalidOperationException(AplText.Get("AutoThumbnailPlugin3")));
                            continue;
                        }

                        try
                        {
                            int col = filled % atlasCols;
                            int row = filled / atlasCols;
                            EditorCurveBinding[] cachedFloats = null;
                            EditorCurveBinding[] cachedObjs = null;
                            if (clipCache != null)
                            {
                                var analysis = clipCache.Get(clip);
                                if (analysis != null)
                                {
                                    cachedFloats = analysis.AllBindings;
                                    if (!analysis.HasObjectCurves) cachedObjs = Array.Empty<EditorCurveBinding>();
                                }
                            }
                            if (QualitySettings.antiAliasing > 1)
                            {
                                // Resolve the camera's MSAA before packing so edge samples never span tiles.
                                RenderPoseInBatch(clip, cameraSettings, new Rect(0, 0, texSize, texSize), renderTexture, cachedFloats, cachedObjs);
                                Graphics.CopyTexture(renderTexture, 0, 0, 0, 0, texSize, texSize,
                                    atlasRT, 0, 0, col * texSize, row * texSize);
                            }
                            else
                                RenderPoseInBatch(clip, cameraSettings, new Rect(col * texSize, row * texSize, texSize, texSize), atlasRT, cachedFloats, cachedObjs);
                            slotIndices[filled++] = idx;
                        }
                        catch (Exception ex)
                        {
                            onError?.Invoke(idx, ex);
                        }
                    }

                    if (filled == 0) continue;

                    var prevActive = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = atlasRT;
                        atlasReadback.ReadPixels(new Rect(0, 0, atlasW, atlasH), 0, 0, false);
                    }
                    finally
                    {
                        RenderTexture.active = prevActive;
                    }

                    var srcData = atlasReadback.GetRawTextureData<Color32>();
                    for (int s = 0; s < filled; s++)
                    {
                        int col = s % atlasCols;
                        int row = s / atlasCols;
                        var tile = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false);
                        var dstData = tile.GetRawTextureData<Color32>();

                        int srcBaseX = col * texSize;
                        int srcBaseY = row * texSize;
                        for (int y = 0; y < texSize; y++)
                        {
                            NativeArray<Color32>.Copy(
                                srcData,
                                (srcBaseY + y) * atlasW + srcBaseX,
                                dstData,
                                y * texSize,
                                texSize);
                        }

                        tile.Apply(false, false);
                        onCaptured(slotIndices[s], tile);
                    }
                }
            }
            finally
            {
                if (camera != null)
                {
                    camera.targetTexture = renderTexture;
                    camera.pixelRect = new Rect(0, 0, texSize, texSize);
                }
                if (atlasReadback != null) Object.DestroyImmediate(atlasReadback);
                if (atlasRT != null)
                {
                    atlasRT.Release();
                    Object.DestroyImmediate(atlasRT);
                }
                EndBatch();
            }
        }

        private static Texture2D ReadRenderTextureToTexture2D(RenderTexture rt)
        {
            var currentActiveRT = RenderTexture.active;
            Texture2D texture = null;
            try
            {
                RenderTexture.active = rt;
                texture = new Texture2D(
                    rt.width,
                    rt.height,
                    TextureFormat.RGBA32,
                    false);
                texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                texture.Apply();
                return texture;
            }
            catch
            {
                if (texture) Object.DestroyImmediate(texture);
                throw;
            }
            finally
            {
                RenderTexture.active = currentActiveRT;
            }
        }

        /// <summary>
        /// 指定したアニメーションポーズを適用し、サムネイルを生成します。
        /// </summary>
        public Texture2D Capture(AnimationClip poseClip, CameraSettings cameraSettings)
        {
            if (poseClip == null || avatarGO == null || camera == null || renderTexture == null)
            {
                return null;
            }

            bool ownsBatch = !inBatch;
            if (ownsBatch) BeginBatch();
            try
            {
                RenderPoseInBatch(poseClip, cameraSettings, new Rect(0, 0, texSize, texSize), renderTexture);
                return ReadRenderTextureToTexture2D(renderTexture);
            }
            finally
            {
                if (ownsBatch) EndBatch();
            }
        }

        void ApplyCameraPos(CameraSettings cameraSettings)
        {
            var aPos = avatarGO.transform.position;
            var hPos = headTransform ? headTransform.position : aPos + Vector3.up * AvatarHeight;

            var distance = AvatarHeight / (2f * Mathf.Tan(cameraSettings.fieldOfView * 0.5f * Mathf.Deg2Rad));
            distance = distance * cameraSettings.cameraDistance;
            var headFoward = headTransform ? headTransform.rotation * headInverse * Vector3.forward : Vector3.forward;
            var center = Vector3.Lerp(aPos, hPos, cameraSettings.posAvatarToHead);
            var target = Vector3.Lerp(aPos, hPos, cameraSettings.posAvatarToHead);

            camera.nearClipPlane = distance * 0.01f;
            camera.farClipPlane = distance * 2.5f;
            camera.fieldOfView = cameraSettings.fieldOfView;

            cameraGO.transform.position = center
                + distance * Vector3.Lerp(Vector3.forward, headFoward, cameraSettings.lookAtFace).normalized
                + cameraSettings.cameraOffset * AvatarHeight;
            cameraGO.transform.LookAt(target
                + cameraSettings.cameraTarget * AvatarHeight);
        }

        public Texture2D Capture(AnimationClip poseClip)
        {
            var cameraSettings = DynamicVariables.Settings.cameraBoth;
            return Capture(poseClip, cameraSettings);
        }

        public void Dispose()
        {
            if (inBatch)
            {
                EndBatch();
            }

            if (currentLayers != null)
            {
                ResetLayers();
            }

            if (cameraGO != null)
            {
                camera.targetTexture = null;
                Object.DestroyImmediate(cameraGO);
                cameraGO = null;
            }

            if (renderTexture != null)
            {
                renderTexture.Release();
                Object.DestroyImmediate(renderTexture);
                renderTexture = null;
            }

            if (avatarGO != null)
            {
                if (dirtyState)
                {
                    RestoreTargetedInBatch();
                    dirtyState = false;
                }
                avatarGO.SetActive(avatarWasActive);
            }
        }

        private void SetLayerRecursively(GameObject obj, int layer)
        {
            currentLayers.Add(obj, obj.layer);
            obj.layer = layer;
            foreach (Transform child in obj.transform)
            {
                SetLayerRecursively(child.gameObject, layer);
            }
        }

        void ResetLayers()
        {
            foreach (var cl in currentLayers)
            {
                if (cl.Key)
                {
                    cl.Key.layer = cl.Value;
                }
            }
            currentLayers = new Dictionary<GameObject, int>();
        }
    }
}
