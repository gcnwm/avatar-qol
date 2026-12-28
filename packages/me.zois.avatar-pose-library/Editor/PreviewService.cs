using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.logic;
using com.hhotatea.avatar_pose_library.model;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace com.hhotatea.avatar_pose_library.editor
{
    // Textures are borrowed until eviction or Clear. Callers never destroy them.
    [InitializeOnLoad]
    public static class PreviewService
    {
        const int Size = 256;
        public const int PageSize = 128;
        public static int Capacity => (int)(Budget / Math.Max(Size*Size*4L+1024, cache.Count == 0 ? Size*Size*8+1024 : Bytes/cache.Count));
        const long Budget = 128L * 1024 * 1024;
        // Maximum runtime memory allowed for keeping the prepared preview scene alive while an Inspector is idle.
        public const long IdleSceneBudget = 128L * 1024 * 1024;
        static readonly LinkedList<Hash128> recent = new();
        static readonly Dictionary<Hash128, (Frame frame, LinkedListNode<Hash128> node, long bytes, AnimationClip clip, Hash128 stamp)> cache = new();
        static readonly HashSet<Object> copies = new();
        static readonly Dictionary<Editor, GameObject> activeInspectors = new();
        static readonly List<Editor> deadInspectors = new();
        public readonly struct Frame
        {
            public readonly Texture2D Image;
            public readonly string Warning;
            public bool Failed => !Image;
            public Frame(Texture2D image, string warning) { Image = image; Warning = warning; }
        }

        static GameObject owner;
        static readonly Dictionary<string, Transform> originals = new(StringComparer.Ordinal);
        static readonly Dictionary<string, Transform> relocated = new(StringComparer.Ordinal);
        static readonly Dictionary<string, Transform> ownerByPath = new(StringComparer.Ordinal);
        static readonly Dictionary<string, Transform> templateByPath = new(StringComparer.Ordinal);
        static readonly Dictionary<(string path, Type type, string blendShape), bool> validateCache = new();
        static GameObject processing, template;
        static ShapeLinks links;
        static ThumbnailGenerator cachedGenerator;
        static Scene scene;
        static Hash128 fingerprint;
        static double lastUse;
        static bool busy, cancelled, clearRequested;
        static bool lastBakeMayHaveImportedAssets;
        static bool unknownPluginsRequireAssetContainer;
        static string activePreviewTempPath;
        static long preparedSceneBytes;
        public static bool PossiblyStale { get; private set; }
        public static int Bakes { get; private set; }
        public static int Shots { get; private set; }
        internal static int RenderCalls { get; private set; }
        public static double BakeMs { get; private set; }
        public static double CaptureMs { get; private set; }
        public static long Bytes { get; private set; }
        public static long PreparedSceneBytes => template
            ? preparedSceneBytes + (cachedGenerator != null ? cachedGenerator.RenderTextureBytes : 0L)
            : 0L;

        static readonly Dictionary<AnimationClip, int> clipCurveRevisions = new();
        static readonly Dictionary<AnimationClip, (int dirty, int rev, Hash128 hash)> clipHashes = new();

        static readonly Type AaoTagType =
            Type.GetType("Anatawa12.AvatarOptimizer.AvatarTagComponent, com.anatawa12.avatar-optimizer.runtime");
        static readonly Type AaoTraceAndOptimizeType =
            Type.GetType("Anatawa12.AvatarOptimizer.TraceAndOptimize, com.anatawa12.avatar-optimizer.runtime");
        static readonly byte[] NdmfModuleId = typeof(AvatarProcessor).Assembly.ManifestModule.ModuleVersionId.ToByteArray();
        static readonly byte[] MaModuleId = typeof(nadena.dev.modular_avatar.core.ModularAvatarMergeArmature).Assembly.ManifestModule.ModuleVersionId.ToByteArray();

        static Hash128 ClipHash(AnimationClip clip)
        {
            int dirty = EditorUtility.GetDirtyCount(clip);
            clipCurveRevisions.TryGetValue(clip, out int rev);
            if (clipHashes.TryGetValue(clip, out var entry) &&
                entry.dirty == dirty && entry.rev == rev)
                return entry.hash;
            if (clipHashes.Count >= 1024) clipHashes.Clear();

            var hash = new Hash128();
            hash.Append(clip.GetInstanceID());
            hash.Append(dirty);
            hash.Append(rev);
            string path = AssetDatabase.GetAssetPath(clip);
            if (!string.IsNullOrEmpty(path))
            {
                var dep = AssetDatabase.GetAssetDependencyHash(path);
                HashUtilities.AppendHash(ref dep, ref hash);
            }
            clipHashes[clip] = (dirty, rev, hash);
            return hash;
        }

        const string Recovery = "Library/APLPreview.owner";

        static void Recover()
        {
            if (!System.IO.File.Exists(Recovery)) return;
            var fields = System.IO.File.ReadAllLines(Recovery);
            if (fields.Length != 2 || !Guid.TryParseExact(fields[0], "N", out _) ||
                !Guid.TryParseExact(fields[1], "N", out _)) return;
            var path = "Assets/APLPreview_" + fields[0];
            if (AssetDatabase.GUIDToAssetPath(fields[1]) != path ||
                AssetDatabase.AssetPathToGUID(path) != fields[1]) return;
            if (AssetDatabase.DeleteAsset(path)) System.IO.File.Delete(Recovery);
            else AplLog.Error(AplText.Get("PreviewService1") + " " + path);
        }

        static PreviewService()
        {
            EditorApplication.delayCall += Recover;
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting += Clear;
            EditorApplication.playModeStateChanged += _ => Clear();
            EditorSceneManager.activeSceneChangedInEditMode += (_, _) => Clear();
            EditorSceneManager.sceneClosing += (s, _) => { if (s != scene) Clear(); };
            AnimationUtility.onCurveWasModified += (clip, _, _) =>
            {
                if (!clip) return;
                clipCurveRevisions.TryGetValue(clip, out int rev);
                clipCurveRevisions[clip] = rev + 1;
                clipHashes.Remove(clip);
                Changed();
            };
            Undo.undoRedoPerformed += NotifyAssetsChanged;
            EditorApplication.projectChanged += NotifyAssetsChanged;
            ObjectChangeEvents.changesPublished += OnChanges;
            EditorApplication.update += Maintain;
        }

        static void PruneInspectors()
        {
            deadInspectors.Clear();
            foreach (var kv in activeInspectors)
            {
                if (!kv.Key || !kv.Value) deadInspectors.Add(kv.Key);
            }
            for (int i = 0; i < deadInspectors.Count; i++) activeInspectors.Remove(deadInspectors[i]);
            deadInspectors.Clear();
        }

        static bool HasActiveInspectorForOwner()
        {
            if (!owner) return false;
            PruneInspectors();
            foreach (var kv in activeInspectors)
            {
                if (kv.Value == owner) return true;
            }
            return false;
        }

        internal static void AttachInspector(Editor editor, GameObject avatar)
        {
            if (!editor) return;
            PruneInspectors();
            if (avatar) activeInspectors[editor] = avatar;
            else activeInspectors.Remove(editor);

            // Release idle prepared scene immediately when switching Inspector to another avatar.
            if (!busy && scene.IsValid() && owner && avatar && avatar != owner && !HasActiveInspectorForOwner())
            {
                ReleaseScene();
            }
        }

        internal static void DetachInspector(Editor editor)
        {
            if (!editor) return;
            bool removed = activeInspectors.Remove(editor);
            PruneInspectors();
            // Release prepared scene immediately when the last Inspector showing this avatar closes.
            if (removed && !busy && scene.IsValid() && !HasActiveInspectorForOwner())
            {
                ReleaseScene();
            }
        }

        static long ComputePreparedSceneBytes()
        {
            long total = 0L;
            var seen = new HashSet<Object>();
            void Add(Object o)
            {
                if (o && seen.Add(o))
                    total += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(o);
            }
            if (template)
            {
                foreach (var t in template.GetComponentsInChildren<Transform>(true))
                {
                    Add(t.gameObject);
                    foreach (var c in t.GetComponents<Component>()) Add(c);
                }
            }
            foreach (var asset in copies) Add(asset);
            return total;
        }

        static Hash128 lighting;
        static Hash128 SceneLighting(Scene destination = default)
        {
            var hash = new Hash128();
            hash.Append(QualitySettings.antiAliasing);
            hash.Append((int)RenderSettings.ambientMode);
            hash.Append(RenderSettings.ambientIntensity);
            hash.Append(RenderSettings.reflectionIntensity);
            void Asset(Object value)
            {
                hash.Append(value ? value.GetInstanceID() : 0);
                if (value) hash.Append(EditorUtility.GetDirtyCount(value));
            }
            Asset(RenderSettings.customReflectionTexture);
            Asset(RenderSettings.skybox);
            Asset(LightmapSettings.lightProbes);
            var sky = RenderSettings.ambientSkyColor;
            var ground = RenderSettings.ambientGroundColor;
            var equator = RenderSettings.ambientEquatorColor;
            hash.Append(ref sky);
            hash.Append(ref ground);
            hash.Append(ref equator);
            var ambient = RenderSettings.ambientProbe;
            hash.Append(ref ambient);
            var background = RenderSettings.ambientLight;
            hash.Append(ref background);
            void Include<T>(T source) where T : Behaviour
            {
                if (!source.isActiveAndEnabled || EditorSceneManager.IsPreviewScene(source.gameObject.scene)) return;
                var transform = source.transform;
                var matrix = transform.localToWorldMatrix;
                hash.Append(ref matrix);
                hash.Append(EditorJsonUtility.ToJson(source));
                if (!destination.IsValid()) return;
                var go = EditorUtility.CreateGameObjectWithHideFlags("APL Lighting", HideFlags.HideAndDontSave);
                SceneManager.MoveGameObjectToScene(go,destination);
                go.transform.SetPositionAndRotation(transform.position, transform.rotation);
                go.transform.localScale = transform.lossyScale;
                go.layer = source.gameObject.layer;
                EditorUtility.CopySerialized(source,go.AddComponent<T>());
            }
            foreach (var light in Object.FindObjectsOfType<Light>()) Include(light);
            foreach (var probe in Object.FindObjectsOfType<ReflectionProbe>()) Include(probe);
            return hash;
        }

        static double nextLightingCheck;
        static void Maintain()
        {
            if (Blocked) return;
            double now = EditorApplication.timeSinceStartup;
            if (owner && cache.Count > 0)
            {
                if (!Recheck(now) && now >= nextLightingCheck)
                {
                    nextLightingCheck = now + .5;
                    SetStale(avatarChanged, SceneLighting() != lighting);
                }
            }
            if (!owner && (cache.Count > 0 || template)) Reset();
            else if (scene.IsValid())
            {
                bool inspectorActive = HasActiveInspectorForOwner();
                bool withinBudget = PreparedSceneBytes <= IdleSceneBudget;
                if ((!inspectorActive || !withinBudget) && EditorApplication.timeSinceStartup - lastUse > 60)
                {
                    ReleaseScene();
                }
            }
        }

        internal static void NotifyAssetsChanged()
        {
            clipHashes.Clear();
            Changed();
        }

        sealed class PreviewAssetWatcher : AssetPostprocessor
        {
            static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
            {
                if (busy) return;
                if ((importedAssets != null && importedAssets.Length > 0) ||
                    (deletedAssets != null && deletedAssets.Length > 0) ||
                    (movedAssets != null && movedAssets.Length > 0))
                {
                    NotifyAssetsChanged();
                }
            }
        }

        static void OnChanges(ref ObjectChangeEventStream events)
        {
            if (busy || cache.Count == 0) return;
            for (int i = 0; i < events.length; i++)
            {
                if (events.GetEventType(i) == ObjectChangeKind.ChangeGameObjectOrComponentProperties)
                {
                    events.GetChangeGameObjectOrComponentPropertiesEvent(i, out var change);
                    if (EditorUtility.InstanceIDToObject(change.instanceId) is AvatarPoseLibrary) continue;
                }
                Changed();
                break;
            }
        }

        internal static bool Blocked => busy || EditorApplication.isCompiling ||
            EditorApplication.isPlayingOrWillChangePlaymode || AnimationMode.InAnimationMode();

        static double due = double.PositiveInfinity, deadline;
        static bool avatarChanged;
        static readonly HashSet<Texture2D> oldImages = new();
        internal static bool Stale(Frame frame) => PossiblyStale || oldImages.Contains(frame.Image);

        static void Changed() => Schedule(EditorApplication.timeSinceStartup);

        internal static void Schedule(double now)
        {
            if (busy || cache.Count == 0) return;
            if (double.IsPositiveInfinity(due)) deadline = now + .8;
            due = Math.Min(deadline, now + .25);
        }

        static void SetStale(bool avatar, bool lights, bool clipsChanged = false)
        {
            avatarChanged = avatar;

            bool stale = avatar || lights;
            if (PossiblyStale == stale && !clipsChanged) return;
            PossiblyStale = stale;
            PruneInspectors();
            foreach (var pair in activeInspectors)
                if (pair.Value == owner) pair.Key.Repaint();
        }

        internal static bool Recheck(double now)
        {
            if (now < due || !owner || Blocked) return false;
            due = double.PositiveInfinity;
            nextLightingCheck = now + .5;
            bool changed = false;
            foreach (var item in cache.Values)
            {
                bool stale = !item.clip || ClipHash(item.clip) != item.stamp;
                changed |= stale ? oldImages.Add(item.frame.Image) : oldImages.Remove(item.frame.Image);
            }
            SetStale(Fingerprint(owner) != fingerprint, SceneLighting() != lighting, changed);
            return true;
        }

        static readonly List<int> materialTexturePropertyIds = new();

        static void AppendAssetHash(Object obj, ref Hash128 hash, HashSet<Object> assets, HashSet<string> dependencies)
        {
            if (!obj || obj is GameObject || obj is Component || !assets.Add(obj)) return;
            if (obj is Material material)
            {
                hash.Append(material.ComputeCRC());
                hash.Append(material.renderQueue);
                hash.Append(material.shader ? material.shader.GetInstanceID() : 0);
                if (material.shader)
                {
                    materialTexturePropertyIds.Clear();
                    material.GetTexturePropertyNameIDs(materialTexturePropertyIds);
                    for (int t = 0; t < materialTexturePropertyIds.Count; t++)
                    {
                        var tex = material.GetTexture(materialTexturePropertyIds[t]);
                        if (tex) AppendAssetHash(tex, ref hash, assets, dependencies);
                    }
                }
            }
            if (obj is Mesh mesh && mesh.isReadable)
            {
                using var data = Mesh.AcquireReadOnlyMeshData(mesh);
                var m0 = data[0];
                hash.Append(m0.GetIndexData<byte>());
                for (int k = 0; k < m0.vertexBufferCount; k++)
                {
                    hash.Append(m0.GetVertexData<byte>(k));
                }
            }
            hash.Append(obj.GetInstanceID());
            hash.Append(EditorUtility.GetDirtyCount(obj));
            string path = AssetDatabase.GetAssetPath(obj);
            if (!string.IsNullOrEmpty(path) && dependencies.Add(path))
            {
                var dep = AssetDatabase.GetAssetDependencyHash(path);
                HashUtilities.AppendHash(ref dep, ref hash);
            }
        }

        static bool IsPrimitiveArrayElement(string elementType)
        {
            return elementType == "float" || elementType == "int" || elementType == "bool" ||
                   elementType == "byte" || elementType == "double" || elementType == "long" ||
                   elementType == "uint" || elementType == "short" || elementType == "ushort" ||
                   elementType == "Vector2f" || elementType == "Vector3f" || elementType == "Vector4f" ||
                   elementType == "Quaternionf" || elementType == "ColorRGBA" || elementType == "Matrix4x4f";
        }

        static Hash128 Fingerprint(GameObject root)
        {
            var hash = new Hash128();
            hash.Append(root.GetInstanceID());
            hash.Append((int)EditorUserBuildSettings.activeBuildTarget);
            hash.Append(NdmfModuleId);
            hash.Append(MaModuleId);

            var assets = new HashSet<Object>();
            var dependencies = new HashSet<string>(StringComparer.Ordinal);
            var components = root.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                var component = components[i];
                if (!component || component is AvatarPoseLibrary) continue;
                var go = component.gameObject;
                hash.Append(component.GetInstanceID());

                if (component is Transform t)
                {
                    hash.Append(go.name);
                    hash.Append(go.activeSelf ? 1 : 0);
                    hash.Append(go.layer);
                    hash.Append(go.tag);
                    var p = t.localPosition;
                    hash.Append(p.x); hash.Append(p.y); hash.Append(p.z);
                    var r = t.localRotation;
                    hash.Append(r.x); hash.Append(r.y); hash.Append(r.z); hash.Append(r.w);
                    var s = t.localScale;
                    hash.Append(s.x); hash.Append(s.y); hash.Append(s.z);
                    hash.Append(t.parent ? t.parent.GetInstanceID() : 0);
                    hash.Append(t.GetSiblingIndex());
                    continue;
                }

                if (component is MeshFilter mf)
                {
                    AppendAssetHash(mf.sharedMesh, ref hash, assets, dependencies);
                    continue;
                }

                if (component is Collider col)
                {
                    hash.Append(go.name);
                    hash.Append(go.activeSelf ? 1 : 0);
                    hash.Append(go.layer);
                    hash.Append(go.tag);
                    hash.Append(EditorJsonUtility.ToJson(col));
                    AppendAssetHash(col.sharedMaterial, ref hash, assets, dependencies);
                    continue;
                }

                if (component is MeshRenderer mr)
                {
                    hash.Append(go.name);
                    hash.Append(go.activeSelf ? 1 : 0);
                    hash.Append(go.layer);
                    hash.Append(go.tag);
                    hash.Append(EditorJsonUtility.ToJson(mr));
                    var mats = mr.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                        AppendAssetHash(mats[m], ref hash, assets, dependencies);
                    AppendAssetHash(mr.additionalVertexStreams, ref hash, assets, dependencies);
                    AppendAssetHash(mr.enlightenVertexStream, ref hash, assets, dependencies);
                    continue;
                }

                if (component is SkinnedMeshRenderer smr)
                {
                    hash.Append(go.name);
                    hash.Append(go.activeSelf ? 1 : 0);
                    hash.Append(go.layer);
                    hash.Append(go.tag);
                    hash.Append(EditorJsonUtility.ToJson(smr));
                    // EditorJsonUtility.ToJson can omit m_Bones; hash bones and runtime weights explicitly.
                    var bones = smr.bones;
                    hash.Append(bones.Length);
                    for (int b = 0; b < bones.Length; b++)
                        hash.Append(bones[b] ? bones[b].GetInstanceID() : 0);
                    hash.Append(smr.rootBone ? smr.rootBone.GetInstanceID() : 0);
                    var mesh = smr.sharedMesh;
                    AppendAssetHash(mesh, ref hash, assets, dependencies);
                    if (mesh)
                    {
                        int bsCount = mesh.blendShapeCount;
                        hash.Append(bsCount);
                        for (int b = 0; b < bsCount; b++)
                            hash.Append(smr.GetBlendShapeWeight(b));
                    }
                    var mats = smr.sharedMaterials;
                    for (int m = 0; m < mats.Length; m++)
                        AppendAssetHash(mats[m], ref hash, assets, dependencies);
                    continue;
                }

                if (component is Animator anim)
                {
                    hash.Append(go.name);
                    hash.Append(go.activeSelf ? 1 : 0);
                    hash.Append(go.layer);
                    hash.Append(go.tag);
                    hash.Append(EditorJsonUtility.ToJson(anim));
                    AppendAssetHash(anim.avatar, ref hash, assets, dependencies);
                    AppendAssetHash(anim.runtimeAnimatorController, ref hash, assets, dependencies);
                    continue;
                }

                // Cover every serialized field and ObjectReference on all other components.
                hash.Append(go.name);
                hash.Append(go.activeSelf ? 1 : 0);
                hash.Append(go.layer);
                hash.Append(go.tag);
                hash.Append(EditorJsonUtility.ToJson(component));

                using var serialized = new SerializedObject(component);
                var prop = serialized.GetIterator();
                bool enterChildren = true;
                while (prop.Next(enterChildren))
                {
                    enterChildren = prop.propertyType != SerializedPropertyType.String &&
                                    !(prop.isArray && prop.propertyType == SerializedPropertyType.Generic && IsPrimitiveArrayElement(prop.arrayElementType));
                    if (prop.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var refObj = prop.objectReferenceValue;
                    hash.Append(refObj ? refObj.GetInstanceID() : 0);
                    AppendAssetHash(refObj, ref hash, assets, dependencies);
                }
            }
            return hash;
        }

        static void ReleaseScene()
        {
            cachedGenerator?.Dispose();
            cachedGenerator = null;
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            foreach (var asset in copies)
                if (asset && !EditorUtility.IsPersistent(asset)) Object.DestroyImmediate(asset);
            copies.Clear();
            originals.Clear();
            relocated.Clear();
            ownerByPath.Clear();
            templateByPath.Clear();
            validateCache.Clear();
            scene = default;
            template = processing = null;
            links = null;
            preparedSceneBytes = 0L;
        }

        static void Reset()
        {
            ReleaseScene();
            foreach (var entry in cache.Values) if (entry.frame.Image) Object.DestroyImmediate(entry.frame.Image);
            cache.Clear();
            clipHashes.Clear();
            Bytes = 0;
            recent.Clear();
            oldImages.Clear();
            avatarChanged = false;
            due = double.PositiveInfinity;
            PossiblyStale = false;
        }

        public static void Clear()
        {
            if (busy) clearRequested = cancelled = true;
            else Reset();
        }

        internal static bool IsPreview(GameObject root) => processing && root == processing;

        static bool ShouldDetachAsset(Object source)
        {
            if (!source) return false;
            if (copies.Contains(source)) return false;
            if (!EditorUtility.IsPersistent(source)) return true;
            if (!string.IsNullOrEmpty(activePreviewTempPath))
            {
                string path = AssetDatabase.GetAssetPath(source);
                if (!string.IsNullOrEmpty(path) && path.StartsWith(activePreviewTempPath, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        static void DetachNonPersistentAssets(GameObject targetRoot)
        {
            var assets = new Dictionary<Object, Object>();
            T CopyIfNonPersistent<T>(T source) where T : Object
            {
                if (!source) return null;
                if (!ShouldDetachAsset(source)) return source;
                if (assets.TryGetValue(source, out var value)) return (T)value;
                var clone = Object.Instantiate(source);
                copies.Add(clone);
                assets.Add(source, clone);
                return clone;
            }

            foreach (var animator in targetRoot.GetComponentsInChildren<Animator>(true))
            {
                if (animator.avatar && ShouldDetachAsset(animator.avatar))
                    animator.avatar = CopyIfNonPersistent(animator.avatar);
                if (animator.runtimeAnimatorController && ShouldDetachAsset(animator.runtimeAnimatorController))
                    animator.runtimeAnimatorController = null;
            }
            foreach (var r in targetRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r is SkinnedMeshRenderer skin) skin.sharedMesh = CopyIfNonPersistent(skin.sharedMesh);
                var mats = r.sharedMaterials;
                bool anyDetach = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (ShouldDetachAsset(mats[i]))
                    {
                        anyDetach = true;
                        break;
                    }
                }
                if (anyDetach)
                {
                    var cloned = new Material[mats.Length];
                    for (int i = 0; i < mats.Length; i++) cloned[i] = CopyIfNonPersistent(mats[i]);
                    r.sharedMaterials = cloned;
                }
            }
            foreach (var f in targetRoot.GetComponentsInChildren<MeshFilter>(true))
                f.sharedMesh = CopyIfNonPersistent(f.sharedMesh);
        }

        static void IndexTransformPaths(Transform root, Dictionary<string, Transform> map)
        {
            map.Clear();
            var stack = new Stack<(Transform t, string path)>();
            stack.Push((root, string.Empty));
            while (stack.Count > 0)
            {
                var (t, path) = stack.Pop();
                if (!map.ContainsKey(path)) map[path] = t;
                int childCount = t.childCount;
                for (int i = childCount - 1; i >= 0; i--)
                {
                    var child = t.GetChild(i);
                    string childPath = path.Length == 0 ? child.name : path + "/" + child.name;
                    stack.Push((child, childPath));
                }
            }
        }

        internal static bool TakeSnapshot(GameObject root)
        {
            if (!IsPreview(root)) return false;
            // AAO decides whether to run at the next pass. Avoid allocating unused optimized assets.
            if (AaoTagType != null)
                foreach (var component in root.GetComponentsInChildren(AaoTagType, true))
                    if (component) Object.DestroyImmediate(component);
            template = Object.Instantiate(root, root.transform.parent);
            template.SetActive(false);
            // MA can rename objects with characters which cannot be resolved by Transform.Find.
            Transform Match(Transform t) => t == root.transform ? template.transform :
                Match(t.parent).GetChild(t.GetSiblingIndex());
            foreach (var pair in originals)
                if (pair.Value && pair.Value.IsChildOf(root.transform))
                    relocated[pair.Key] = Match(pair.Value);
            originals.Clear();
            links = links.Copy(root.transform, template.transform);
            DetachNonPersistentAssets(template);
            IndexTransformPaths(template.transform, templateByPath);
            validateCache.Clear();
            preparedSceneBytes = ComputePreparedSceneBytes();

            // Strip the disposable processing clone immediately so post-snapshot passes
            // (CheckMipStreamingPass, RecalculateAllMeshes, BuildContext.Serialize) do not
            // inspect or serialize discarded preview meshes/materials/controllers to disk.
            StripDisposableProcessingClone(root);
            return true;
        }

        static void StripDisposableProcessingClone(GameObject root)
        {
            for (int i = root.transform.childCount - 1; i >= 0; i--)
            {
                Object.DestroyImmediate(root.transform.GetChild(i).gameObject);
            }
            foreach (var r in root.GetComponents<Renderer>()) Object.DestroyImmediate(r);
            foreach (var mf in root.GetComponents<MeshFilter>()) Object.DestroyImmediate(mf);
            if (root.TryGetComponent<Animator>(out var anim))
            {
                anim.avatar = null;
                anim.runtimeAnimatorController = null;
            }
            if (root.TryGetComponent<VRCAvatarDescriptor>(out var desc))
            {
                desc.expressionsMenu = null;
                desc.expressionParameters = null;
                // Keep baseAnimationLayers / specialAnimationLayers non-empty with isDefault=false
                // so CheckMipStreamingPass revalidates the already-empty virtual controllers instead
                // of triggering VRChatPlatformAnimatorBindings' fallback controller loader.
            }
        }

        static UnityEditor.Animations.AnimatorController ReplaceDefaultProxyLayers(GameObject targetRoot)
        {
            if (!targetRoot.TryGetComponent<VRCAvatarDescriptor>(out var desc)) return null;
            var empty = new UnityEditor.Animations.AnimatorController { name = "APLPreviewEmpty" };

            if (desc.baseAnimationLayers == null || desc.baseAnimationLayers.Length == 0)
            {
                desc.baseAnimationLayers = new[]
                {
                    new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.Base, isDefault = false, animatorController = empty },
                    new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.Additive, isDefault = false, animatorController = empty },
                    new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.Gesture, isDefault = false, animatorController = empty },
                    new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.Action, isDefault = false, animatorController = empty },
                    new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.FX, isDefault = false, animatorController = empty },
                };
            }
            else
            {
                for (int i = 0; i < desc.baseAnimationLayers.Length; i++)
                {
                    var layer = desc.baseAnimationLayers[i];
                    if (layer.isDefault || layer.animatorController == null)
                    {
                        layer.isDefault = false;
                        layer.animatorController = empty;
                        desc.baseAnimationLayers[i] = layer;
                    }
                }
            }

            if (desc.specialAnimationLayers == null || desc.specialAnimationLayers.Length == 0)
            {
                desc.specialAnimationLayers = new[]
                {
                    new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.Sitting, isDefault = false, animatorController = empty },
                    new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.TPose, isDefault = false, animatorController = empty },
                    new VRCAvatarDescriptor.CustomAnimLayer { type = VRCAvatarDescriptor.AnimLayerType.IKPose, isDefault = false, animatorController = empty },
                };
            }
            else
            {
                for (int i = 0; i < desc.specialAnimationLayers.Length; i++)
                {
                    var layer = desc.specialAnimationLayers[i];
                    if (layer.isDefault || layer.animatorController == null)
                    {
                        layer.isDefault = false;
                        layer.animatorController = empty;
                        desc.specialAnimationLayers[i] = layer;
                    }
                }
            }

            desc.customizeAnimationLayers = true;
            return empty;
        }

        static bool CanUseFastBake(GameObject source)
        {
            if (BuildChecks.HasUnknownExternalPlugins()) return false;
            foreach (var component in source.GetComponentsInChildren<Component>(true))
            {
                if (!component) continue;
                if (component is AvatarPoseLibrary) continue;
                var type = component.GetType();
                if (type == AaoTraceAndOptimizeType) continue;
                if (AaoTagType != null && AaoTagType.IsAssignableFrom(type)) return false;
                if (component is nadena.dev.modular_avatar.core.AvatarTagComponent) return false;
                if (component is INDMFEditorOnly) return false;
                var ns = type.Namespace;
                if (ns != null && (ns.StartsWith("nadena.dev.modular_avatar", StringComparison.Ordinal) ||
                    (ns.StartsWith("nadena.dev.ndmf", StringComparison.Ordinal) && type.Name != "NDMFAvatarRoot")))
                    return false;
            }
            return true;
        }

        static void StripEditorOnly(Transform root)
        {
            var toDestroy = new List<GameObject>();
            CollectEditorOnly(root, toDestroy);
            for (int i = 0; i < toDestroy.Count; i++)
            {
                if (toDestroy[i]) Object.DestroyImmediate(toDestroy[i]);
            }
        }

        static void CollectEditorOnly(Transform node, List<GameObject> toDestroy)
        {
            for (int i = 0; i < node.childCount; i++)
            {
                var child = node.GetChild(i);
                if (child.CompareTag("EditorOnly"))
                {
                    toDestroy.Add(child.gameObject);
                }
                else
                {
                    CollectEditorOnly(child, toDestroy);
                }
            }
        }

        static Action<GameObject> prepare = Bake;

        static void Bake(GameObject source)
        {
            var watch = Stopwatch.StartNew();
            lastBakeMayHaveImportedAssets = false;
            scene = EditorSceneManager.NewPreviewScene();
            SceneLighting(scene);
            var host = EditorUtility.CreateGameObjectWithHideFlags("APL Preview", HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(host, scene);

            IndexTransformPaths(source.transform, ownerByPath);
            validateCache.Clear();

            if (CanUseFastBake(source))
            {
                template = Object.Instantiate(source, host.transform, true);
                foreach (var apl in template.GetComponentsInChildren<AvatarPoseLibrary>(true))
                    Object.DestroyImmediate(apl);
                if (AaoTagType != null)
                    foreach (var tag in template.GetComponentsInChildren(AaoTagType, true))
                        if (tag) Object.DestroyImmediate(tag);
                StripEditorOnly(template.transform);
                foreach (var t in template.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
                DetachNonPersistentAssets(template);
                template.SetActive(false);
                links = new ShapeLinks();
                IndexTransformPaths(template.transform, templateByPath);
                foreach (var kv in templateByPath) relocated[kv.Key] = kv.Value;
                preparedSceneBytes = ComputePreparedSceneBytes();
                BakeMs = watch.Elapsed.TotalMilliseconds;
                Bakes++;
                return;
            }

            bool external = BuildChecks.HasUnknownExternalPlugins();

            void PrepareProcessingClone(out UnityEditor.Animations.AnimatorController emptyProxy, List<Object> tempClones)
            {
                processing = Object.Instantiate(source, host.transform, true);
                foreach (var apl in processing.GetComponentsInChildren<AvatarPoseLibrary>(true))
                    Object.DestroyImmediate(apl);
                processing.SetActive(true);
                emptyProxy = ReplaceDefaultProxyLayers(processing);
                originals.Clear();
                IndexTransformPaths(processing.transform, originals);
                foreach (var merge in processing.GetComponentsInChildren<nadena.dev.modular_avatar.core.ModularAvatarMergeArmature>())
                {
                    var map = merge.GetBonesMapping();
                    if (map == null) continue;
                    foreach (var (target, sourceBone) in map)
                        originals[AnimationUtility.CalculateTransformPath(sourceBone, processing.transform)] = target;
                }
                links = new ShapeLinks();
                links.Read(processing);

                if (external)
                {
                    IsolateNonPersistentAssets(processing, tempClones);
                }
            }

            void IsolateNonPersistentAssets(GameObject targetRoot, List<Object> tempClones)
            {
                var detached = new Dictionary<Object, Object>();
                T CloneAssetIfNeeded<T>(T obj) where T : Object
                {
                    if (!obj || obj is Component || obj is GameObject || EditorUtility.IsPersistent(obj)) return obj;
                    if (!detached.TryGetValue(obj, out var clone))
                    {
                        if (obj.GetType().Namespace == "UnityEditor.Animations")
                        {
                            clone = (Object)Activator.CreateInstance(obj.GetType());
                            EditorUtility.CopySerialized(obj, clone);
                        }
                        else clone = Object.Instantiate(obj);
                        detached.Add(obj, clone);
                        copies.Add(clone);
                        tempClones.Add(clone);
                        Isolate(clone, obj);
                    }
                    return (T)clone;
                }
                void Isolate(Object target, Object sourceAsset = null)
                {
                    using var so = new SerializedObject(target);
                    using var original = sourceAsset ? new SerializedObject(sourceAsset) : null;
                    var it = so.GetIterator();
                    bool enterChildren = true;
                    while (it.Next(enterChildren))
                    {
                        enterChildren = it.propertyType != SerializedPropertyType.String &&
                                        !(it.isArray && it.propertyType == SerializedPropertyType.Generic && IsPrimitiveArrayElement(it.arrayElementType));
                        if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var obj = original == null ? it.objectReferenceValue : original.FindProperty(it.propertyPath)?.objectReferenceValue;
                        var isolated = CloneAssetIfNeeded(obj);
                        if (isolated != obj) it.objectReferenceValue = isolated;
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach (var component in targetRoot.GetComponentsInChildren<Component>(true))
                {
                    if (!component || component is Transform) continue;
                    if (component is Collider col)
                    {
                        if (col.sharedMaterial && !EditorUtility.IsPersistent(col.sharedMaterial))
                            col.sharedMaterial = CloneAssetIfNeeded(col.sharedMaterial);
                        continue;
                    }
                    if (component is MeshFilter mf)
                    {
                        if (mf.sharedMesh && !EditorUtility.IsPersistent(mf.sharedMesh))
                            mf.sharedMesh = CloneAssetIfNeeded(mf.sharedMesh);
                        continue;
                    }
                    if (component is MeshRenderer mr)
                    {
                        var mats = mr.sharedMaterials;
                        bool changed = false;
                        for (int m = 0; m < mats.Length; m++)
                        {
                            var isolated = CloneAssetIfNeeded(mats[m]);
                            if (isolated != mats[m]) { mats[m] = isolated; changed = true; }
                        }
                        if (changed) mr.sharedMaterials = mats;
                        if (mr.additionalVertexStreams && !EditorUtility.IsPersistent(mr.additionalVertexStreams))
                            mr.additionalVertexStreams = CloneAssetIfNeeded(mr.additionalVertexStreams);
                        if (mr.enlightenVertexStream && !EditorUtility.IsPersistent(mr.enlightenVertexStream))
                            mr.enlightenVertexStream = CloneAssetIfNeeded(mr.enlightenVertexStream);
                        continue;
                    }
                    if (component is SkinnedMeshRenderer smr)
                    {
                        if (smr.sharedMesh && !EditorUtility.IsPersistent(smr.sharedMesh))
                            smr.sharedMesh = CloneAssetIfNeeded(smr.sharedMesh);
                        var mats = smr.sharedMaterials;
                        bool changed = false;
                        for (int m = 0; m < mats.Length; m++)
                        {
                            var isolated = CloneAssetIfNeeded(mats[m]);
                            if (isolated != mats[m]) { mats[m] = isolated; changed = true; }
                        }
                        if (changed) smr.sharedMaterials = mats;
                        continue;
                    }
                    if (component is Animator anim)
                    {
                        if (anim.avatar && !EditorUtility.IsPersistent(anim.avatar))
                            anim.avatar = CloneAssetIfNeeded(anim.avatar);
                        if (anim.runtimeAnimatorController && !EditorUtility.IsPersistent(anim.runtimeAnimatorController))
                            anim.runtimeAnimatorController = CloneAssetIfNeeded(anim.runtimeAnimatorController);
                        continue;
                    }
                    Isolate(component);
                }
            }

            void DestroyTemp(UnityEditor.Animations.AnimatorController emptyProxy, List<Object> tempClones, bool keepCopies)
            {
                if (processing) Object.DestroyImmediate(processing);
                if (emptyProxy) Object.DestroyImmediate(emptyProxy);
                if (!keepCopies)
                {
                    for (int i = 0; i < tempClones.Count; i++)
                    {
                        copies.Remove(tempClones[i]);
                        if (tempClones[i] && !EditorUtility.IsPersistent(tempClones[i]))
                            Object.DestroyImmediate(tempClones[i]);
                    }
                }
                tempClones.Clear();
                processing = null;
            }

            // Try NDMF's official NullAssetSaver path first (zero AssetDatabase disk churn).
            // If an unknown legacy plugin fails without a persistent AssetContainer, latch and retry with a temp folder.
            if (!external || !unknownPluginsRequireAssetContainer)
            {
                var tempClones = new List<Object>();
                UnityEditor.Animations.AnimatorController emptyProxy = null;
                bool succeeded = false;
                try
                {
                    PrepareProcessingClone(out emptyProxy, tempClones);
                    activePreviewTempPath = null;
                    using (var scope = new OverrideTemporaryDirectoryScope(null))
                    {
                        var context = AvatarProcessor.ProcessAvatar(processing, AmbientPlatform.CurrentPlatform);
                        if (context.Successful && template)
                        {
                            succeeded = true;
                        }
                        else if (!external)
                        {
                            throw new InvalidOperationException(AplText.Get("PreviewService1"));
                        }
                    }
                }
                catch when (external)
                {
                    succeeded = false;
                }
                finally
                {
                    DestroyTemp(emptyProxy, tempClones, keepCopies: succeeded);
                }

                if (succeeded)
                {
                    BakeMs = watch.Elapsed.TotalMilliseconds;
                    Bakes++;
                    return;
                }

                // Clean up partial snapshot if any before retrying with a disk-backed AssetContainer.
                if (template) { Object.DestroyImmediate(template); template = null; }
                foreach (var asset in copies)
                    if (asset && !EditorUtility.IsPersistent(asset)) Object.DestroyImmediate(asset);
                copies.Clear();
                relocated.Clear();
                templateByPath.Clear();
                unknownPluginsRequireAssetContainer = true;
            }

            // Disk-backed fallback for legacy external plugins that require a non-null AssetContainer.
            lastBakeMayHaveImportedAssets = true;
            var fallbackClones = new List<Object>();
            UnityEditor.Animations.AnimatorController fallbackProxy = null;
            bool fallbackSucceeded = false;
            try
            {
                PrepareProcessingClone(out fallbackProxy, fallbackClones);
                Recover();
                var token = Guid.NewGuid().ToString("N");
                var guid = AssetDatabase.CreateFolder("Assets", "APLPreview_" + token);
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path)) throw new InvalidOperationException(AplText.Get("PreviewService1"));
                void Cleanup()
                {
                    Recover();
                }
                AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
                try
                {
                    try { System.IO.File.WriteAllLines(Recovery, new[] { token, guid }); }
                    catch
                    {
                        if (AssetDatabase.GUIDToAssetPath(guid) == path) AssetDatabase.DeleteAsset(path);
                        throw;
                    }
                    activePreviewTempPath = path;
                    using var scope = new OverrideTemporaryDirectoryScope(path);
                    var context = AvatarProcessor.ProcessAvatar(processing, AmbientPlatform.CurrentPlatform);
                    if (!context.Successful || !template) throw new InvalidOperationException(AplText.Get("PreviewService1"));
                    fallbackSucceeded = true;
                }
                finally
                {
                    activePreviewTempPath = null;
                    AssemblyReloadEvents.beforeAssemblyReload -= Cleanup;
                    Cleanup();
                }
                BakeMs = watch.Elapsed.TotalMilliseconds;
                Bakes++;
            }
            finally
            {
                DestroyTemp(fallbackProxy, fallbackClones, keepCopies: fallbackSucceeded);
            }

        }

        static bool Has(Transform t, Type type, string blendShapeName)
        {
            if (!t || (type != typeof(GameObject) && !t.GetComponent(type))) return false;
            if (blendShapeName == null) return true;
            var skin = t.GetComponent<SkinnedMeshRenderer>();
            return skin && skin.sharedMesh && skin.sharedMesh.GetBlendShapeIndex(blendShapeName) >= 0;
        }

        static bool IsBindingLost(EditorCurveBinding b)
        {
            string blendShape = b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)
                ? b.propertyName.Substring(11)
                : null;
            var key = (b.path, b.type, blendShape);
            if (validateCache.TryGetValue(key, out bool cachedLost)) return cachedLost;

            Transform ownerTransform;
            if (b.path.Length == 0)
            {
                ownerTransform = owner.transform;
            }
            else if (!ownerByPath.TryGetValue(b.path, out ownerTransform))
            {
                ownerTransform = owner.transform.Find(b.path);
                ownerByPath[b.path] = ownerTransform;
            }

            bool lost = false;
            if (Has(ownerTransform, b.type, blendShape))
            {
                if (!relocated.TryGetValue(b.path, out var moved) || !Has(moved, b.type, blendShape))
                {
                    Transform tplTransform;
                    if (b.path.Length == 0)
                    {
                        tplTransform = template.transform;
                    }
                    else if (!templateByPath.TryGetValue(b.path, out tplTransform))
                    {
                        tplTransform = template.transform.Find(b.path);
                        templateByPath[b.path] = tplTransform;
                    }
                    lost = !Has(tplTransform, b.type, blendShape);
                }
            }

            validateCache[key] = lost;
            return lost;
        }

        static string Validate(AnimationClip clip, out EditorCurveBinding[] floatBindings, out EditorCurveBinding[] objBindings)
        {
            HashSet<string> lost = null;
            floatBindings = AnimationUtility.GetCurveBindings(clip);
            for (int i = 0; i < floatBindings.Length; i++)
            {
                var b = floatBindings[i];
                if (IsBindingLost(b))
                {
                    lost ??= new HashSet<string>();
                    lost.Add($"{b.path} / {b.propertyName}");
                }
            }
            objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            for (int i = 0; i < objBindings.Length; i++)
            {
                var b = objBindings[i];
                if (IsBindingLost(b))
                {
                    lost ??= new HashSet<string>();
                    lost.Add($"{b.path} / {b.propertyName}");
                }
            }
            return lost == null ? null : AplText.Get("PreviewService2", string.Join(", ", lost));
        }

        // Read only already-known keys. A cache miss here never starts avatar processing.
        public static bool TryBorrow(GameObject avatar, string lens, AnimationClip clip, out Frame frame)
        {
            frame = default;
            if (!clip || !owner || owner != avatar || !clipHashes.TryGetValue(clip, out var stamp) ||
                stamp.dirty != EditorUtility.GetDirtyCount(clip)) return false;
            clipCurveRevisions.TryGetValue(clip, out int rev);
            if (stamp.rev != rev) return false;
            var key = Hash128.Compute(clip.GetInstanceID() + lens + stamp.hash);
            if (!cache.TryGetValue(key, out var entry) || !entry.frame.Image) return false;
            frame = entry.frame;
            recent.Remove(entry.node);
            recent.AddFirst(entry.node);
            return true;
        }

        public static Texture2D[] Render(VRCAvatarDescriptor avatar, CameraSettings camera,
            IReadOnlyList<AnimationClip> clips, Func<int, bool> cancel = null, bool refresh = false)
            => RenderFrames(avatar, camera, clips, cancel, refresh).Select(f => f.Image).ToArray();

        public static Frame[] RenderFrames(VRCAvatarDescriptor avatar, CameraSettings camera,
            IReadOnlyList<AnimationClip> clips, Func<int, bool> cancel = null, bool refresh = false)
        {
            if (Blocked)
                throw new InvalidOperationException(AplText.Get("PreviewService3"));
            if (clips.Count > PageSize) throw new ArgumentException(AplText.Get("PreviewService4", PageSize));
            busy = true;
            RenderCalls++;
            clearRequested = cancelled = false;
            BakeMs = CaptureMs = 0;
            int hits = 0, initialShots = Shots;
            AplLog.Begin(avatar);
            bool batchStarted = false;
            try
            {
                var next = Fingerprint(avatar.gameObject);
                ThumbnailGenerator.EnsureAmbient();
                var currentLighting = SceneLighting();
                if (refresh || next != fingerprint || currentLighting != lighting) Reset();
                lighting = currentLighting;
                fingerprint = next;
                owner = avatar.gameObject;
                var output = new Frame[clips.Count];
                string lens = JsonUtility.ToJson(camera);
                var pin = new HashSet<Hash128>();
                for (int i = 0; i < clips.Count; i++)
                {
                    if (cancelled || cancel?.Invoke(i) == true) throw new OperationCanceledException();
                    bool preparing = false;
                    try
                    {
                        var clip = clips[i];
                        if (!clip) throw new ArgumentException(AplText.Get("NoClip"));
                        var key = Hash128.Compute(clip.GetInstanceID() + lens + ClipHash(clip));
                        pin.Add(key);
                        if (cache.TryGetValue(key, out var entry))
                        {
                            recent.Remove(entry.node);
                            recent.AddFirst(entry.node);
                            hits++;
                            output[i] = entry.frame;
                            continue;
                        }
                        if (!template)
                        {
                            preparing = true;
                            prepare(avatar.gameObject);
                            fingerprint = Fingerprint(avatar.gameObject);
                            if (lastBakeMayHaveImportedAssets)
                            {
                                // Asset imports during preparation can update clip dependency hashes.
                                key = Hash128.Compute(clip.GetInstanceID() + lens + ClipHash(clip));
                                pin.Add(key);
                            }
                            preparing = false;
                        }
                        var warning = Validate(clip, out var floatBindings, out var objBindings);
                        var timer = Stopwatch.StartNew();
                        if (cachedGenerator == null)
                        {
                            cachedGenerator = new ThumbnailGenerator(template, Size, links);
                        }
                        if (!batchStarted)
                        {
                            cachedGenerator.BeginBatch(environmentReady: true);
                            batchStarted = true;
                        }
                        var image = cachedGenerator.CaptureGpuInBatch(clip, camera, floatBindings, objBindings);
                        long bytes = Math.Max(Size * Size * 4L, UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(image));
                        while (Bytes + bytes > Budget)
                        {
                            var tail = recent.Last;
                            while (tail != null && pin.Contains(tail.Value)) tail = tail.Previous;
                            if (tail == null)
                            {
                                Object.DestroyImmediate(image);
                                throw new InvalidOperationException(AplText.Get("PreviewService5"));
                            }
                            oldImages.Remove(cache[tail.Value].frame.Image);
                            Bytes -= cache[tail.Value].bytes;
                            Object.DestroyImmediate(cache[tail.Value].frame.Image);
                            cache.Remove(tail.Value);
                            recent.Remove(tail);
                        }
                        output[i] = new Frame(image, warning);
                        cache.Add(key, (output[i], recent.AddFirst(key), bytes, clip, ClipHash(clip)));
                        Bytes += bytes;
                        Shots++;
                        CaptureMs += timer.Elapsed.TotalMilliseconds;
                    }
                    catch (Exception error) when (!(error is OperationCanceledException))
                    {
                        if (batchStarted)
                        {
                            cachedGenerator?.EndBatch();
                            batchStarted = false;
                        }
                        cachedGenerator?.Dispose();
                        cachedGenerator = null;
                        if (preparing) throw;
                        AplLog.Failure(error, avatar);
                        output[i] = new Frame(null, error.Message);
                    }
                }
                SetStale(false, false);
                return output;
            }
            catch { cancelled = true; throw; }
            finally
            {
                try
                {
                    if (batchStarted) cachedGenerator?.EndBatch();
                }
                finally
                {
                    busy = false;
                    if (AplLog.Verbose)
                        AplLog.Detail($"{AplText.Get("PreviewTiming")} prepare={BakeMs:F2}ms capture={CaptureMs:F2}ms shots={Shots-initialShots} hits={hits}",avatar);
                    lastUse = EditorApplication.timeSinceStartup;
                    if (clearRequested) Reset();
                    else if (cancelled) ReleaseScene();
                }
            }
        }
    }
}
