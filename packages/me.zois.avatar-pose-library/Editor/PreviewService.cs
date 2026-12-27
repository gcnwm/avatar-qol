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
        static readonly LinkedList<Hash128> recent = new();
        static readonly Dictionary<Hash128, (Frame frame, LinkedListNode<Hash128> node, long bytes)> cache = new();
        static readonly HashSet<Object> copies = new();
        public readonly struct Frame
        {
            public readonly Texture2D Image;
            public readonly string Warning;
            public bool Failed => !Image;
            public Frame(Texture2D image, string warning) { Image = image; Warning = warning; }
        }

        static GameObject owner;
        static readonly Dictionary<string, Transform> originals = new();
        static readonly Dictionary<string, Transform> relocated = new();
        static GameObject processing, template;
        static ShapeLinks links;
        static Scene scene;
        static Hash128 fingerprint;
        static double lastUse;
        static bool busy, cancelled, clearRequested;
        public static bool PossiblyStale { get; private set; }
        public static int Bakes { get; private set; }
        public static int Shots { get; private set; }
        public static double BakeMs { get; private set; }
        public static double CaptureMs { get; private set; }
        public static long Bytes { get; private set; }

        static readonly Dictionary<AnimationClip, (int dirty, Hash128 hash)> clipHashes = new();

        static Hash128 ClipHash(AnimationClip clip)
        {
            int dirty = EditorUtility.GetDirtyCount(clip);
            if (clipHashes.TryGetValue(clip, out var entry) && entry.dirty == dirty) return entry.hash;
            if (clipHashes.Count >= 1024) clipHashes.Clear();
            var hash = Hash128.Compute(EditorJsonUtility.ToJson(clip));
            clipHashes[clip] = (dirty, hash);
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
            AnimationUtility.onCurveWasModified += (clip, _, _) => { if (clip) clipHashes.Remove(clip); };
            Undo.undoRedoPerformed += () => { clipHashes.Clear(); Changed(); };
            EditorApplication.projectChanged += () => { clipHashes.Clear(); Changed(); };
            ObjectChangeEvents.changesPublished += OnChanges;
            EditorApplication.update += Maintain;
        }

        static void Maintain()
        {
            if (busy) return;
            if (!owner && (cache.Count > 0 || template)) Reset();
            else if (scene.IsValid() && EditorApplication.timeSinceStartup - lastUse > 60) ReleaseScene();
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

        static void Changed()
        {
            if (!busy && cache.Count > 0) PossiblyStale = true;
        }

        static Hash128 Fingerprint(GameObject root)
        {
            var text = new StringBuilder().Append(root.GetInstanceID()).Append(EditorUserBuildSettings.activeBuildTarget);
            var assets = new HashSet<Object>();
            var dependencies = new HashSet<string>();
            foreach (var plugin in new[] { typeof(AvatarProcessor).Assembly, typeof(nadena.dev.modular_avatar.core.ModularAvatarMergeArmature).Assembly })
                text.Append(plugin.ManifestModule.ModuleVersionId);
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (!component || component is AvatarPoseLibrary) continue;
                var go = component.gameObject;
                text.Append(component.GetInstanceID()).Append(go.name).Append(go.activeSelf).Append(go.layer)
                    .Append(EditorJsonUtility.ToJson(component));
                using var serialized = new SerializedObject(component);
                var prop = serialized.GetIterator();
                while (prop.Next(true))
                {
                    if (prop.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var obj = prop.objectReferenceValue;
                    if (!obj || obj is GameObject || obj is Component || !assets.Add(obj)) continue;
                    if (obj is Material material) text.Append(material.ComputeCRC());
                    if (obj is Mesh mesh && mesh.isReadable)
                    {
                        using var data = Mesh.AcquireReadOnlyMeshData(mesh);
                        var indices = new Hash128();
                        indices.Append(data[0].GetIndexData<byte>());
                        text.Append(indices);
                        for (int k=0; k<data[0].vertexBufferCount; k++)
                        {
                            var hash = new Hash128();
                            hash.Append(data[0].GetVertexData<byte>(k));
                            text.Append(hash);
                        }
                    }
                    string path = AssetDatabase.GetAssetPath(obj);
                    text.Append(obj.GetInstanceID()).Append(EditorUtility.GetDirtyCount(obj));
                    if (!string.IsNullOrEmpty(path) && dependencies.Add(path))
                        text.Append(AssetDatabase.GetAssetDependencyHash(path));
                }
            }
            return Hash128.Compute(text.ToString());
        }

        static void ReleaseScene()
        {
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            foreach (var asset in copies)
                if (asset && !EditorUtility.IsPersistent(asset)) Object.DestroyImmediate(asset);
            copies.Clear();
            originals.Clear();
            relocated.Clear();
            scene = default;
            template = processing = null;
            links = null;
        }

        static void Reset()
        {
            ReleaseScene();
            foreach (var entry in cache.Values) if (entry.frame.Image) Object.DestroyImmediate(entry.frame.Image);
            cache.Clear();
            clipHashes.Clear();
            Bytes = 0;
            recent.Clear();
            PossiblyStale = false;
        }

        public static void Clear()
        {
            if (busy) clearRequested = cancelled = true;
            else Reset();
        }

        internal static bool IsPreview(GameObject root) => processing && root == processing;

        internal static bool TakeSnapshot(GameObject root)
        {
            if (!IsPreview(root)) return false;
            // AAO decides whether to run at the next pass. Avoid allocating unused optimized assets.
            var tag = Type.GetType("Anatawa12.AvatarOptimizer.AvatarTagComponent, com.anatawa12.avatar-optimizer.runtime");
            if (tag != null)
                foreach (var component in root.GetComponentsInChildren(tag, true))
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
            var assets = new Dictionary<Object, Object>();
            T Copy<T>(T source) where T : Object
            {
                if (!source) return null;
                if (assets.TryGetValue(source, out var value)) return (T)value;
                var clone = Object.Instantiate(source);
                copies.Add(clone);
                assets.Add(source, clone);
                return clone;
            }
            foreach (var animator in template.GetComponentsInChildren<Animator>(true)) if (animator.avatar && !EditorUtility.IsPersistent(animator.avatar)) animator.avatar = Copy(animator.avatar);
            foreach (var r in template.GetComponentsInChildren<Renderer>(true))
            {
                if (r is SkinnedMeshRenderer skin) skin.sharedMesh = Copy(skin.sharedMesh);
                r.sharedMaterials = r.sharedMaterials.Select(Copy).ToArray();
            }
            foreach (var f in template.GetComponentsInChildren<MeshFilter>(true)) f.sharedMesh = Copy(f.sharedMesh);
            return true;
        }

        static Action<GameObject> prepare = Bake;

        static void Bake(GameObject source)
        {
            var watch = Stopwatch.StartNew();
            scene = EditorSceneManager.NewPreviewScene();
            var host = EditorUtility.CreateGameObjectWithHideFlags("APL Preview", HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(host, scene);
            processing = Object.Instantiate(source, host.transform, true);
            foreach (var apl in processing.GetComponentsInChildren<AvatarPoseLibrary>(true))
                Object.DestroyImmediate(apl);
            processing.SetActive(true);
            string Path(Transform t) => AnimationUtility.CalculateTransformPath(t, processing.transform);
            foreach (var t in processing.GetComponentsInChildren<Transform>(true)) originals[Path(t)] = t;
            foreach (var merge in processing.GetComponentsInChildren<nadena.dev.modular_avatar.core.ModularAvatarMergeArmature>())
            {
                var map = merge.GetBonesMapping();
                if (map == null) continue;
                foreach (var (target, sourceBone) in map) originals[Path(sourceBone)] = target;
            }
            links = new ShapeLinks();
            links.Read(processing);
            try
            {
                // Only the tested baseline can use a null asset saver. Unknown plugins
                // get a container on their first run, without replaying failed passes.
                bool external = AppDomain.CurrentDomain.GetAssemblies().Any(a =>
                    a != typeof(AvatarProcessor).Assembly && a != typeof(AutoThumbnailPlugin).Assembly &&
                    a.GetName().Name != "nadena.dev.ndmf.vrchat" && a.GetName().Name != "nadena.dev.modular-avatar.core.editor" &&
                    a.IsDefined(typeof(ExportsPlugin), false));
                void Process(string directory)
                {
                    using var scope = new OverrideTemporaryDirectoryScope(directory);
                    var context = AvatarProcessor.ProcessAvatar(processing, AmbientPlatform.CurrentPlatform);
                    if (!context.Successful || !template) throw new InvalidOperationException(AplText.Get("PreviewService1"));
                    BakeMs = watch.Elapsed.TotalMilliseconds;
                    Bakes++;
                }
                if (!external)
                {
                    Process(null);
                    return;
                }
                // NDMF serializes every reachable nonpersistent asset on Finish.
                // Never let the temporary container take ownership of source objects.
                var detached = new Dictionary<Object, Object>();
                void Isolate(Object target, Object sourceAsset = null)
                {
                    using var so = new SerializedObject(target);
                    using var original = sourceAsset ? new SerializedObject(sourceAsset) : null;
                    var it = so.GetIterator();
                    while (it.Next(true))
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var obj = original == null ? it.objectReferenceValue : original.FindProperty(it.propertyPath)?.objectReferenceValue;
                        if (!obj || obj is Component || obj is GameObject || EditorUtility.IsPersistent(obj)) continue;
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
                            Isolate(clone, obj);
                        }
                        it.objectReferenceValue = clone;
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach (var component in processing.GetComponentsInChildren<Component>(true))
                    if (component && !(component is Transform)) Isolate(component);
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
                    Process(path);
                }
                finally
                {
                    AssemblyReloadEvents.beforeAssemblyReload -= Cleanup;
                    Cleanup();
                }
            }
            finally
            {
                if (processing) Object.DestroyImmediate(processing);
                processing = null;
            }

        }

        static bool Has(Transform t, EditorCurveBinding b)
        {
            if (!t || (b.type != typeof(GameObject) && !t.GetComponent(b.type))) return false;
            if (!b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) return true;
            var skin = t.GetComponent<SkinnedMeshRenderer>();
            return skin && skin.sharedMesh && skin.sharedMesh.GetBlendShapeIndex(b.propertyName.Substring(11)) >= 0;
        }

        static string Validate(AnimationClip clip)
        {
            var lost = new HashSet<string>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
            {
                if (!Has(b.path.Length == 0 ? owner.transform : owner.transform.Find(b.path), b)) continue;
                if (relocated.TryGetValue(b.path, out var moved) && Has(moved, b)) continue;
                if (!Has(b.path.Length == 0 ? template.transform : template.transform.Find(b.path), b))
                    lost.Add($"{b.path} / {b.propertyName}");
            }
            return lost.Count == 0 ? null : AplText.Get("PreviewService2",string.Join(", ", lost));
        }

        // Read only already-known keys. A cache miss here never starts avatar processing.
        public static bool TryBorrow(GameObject avatar, string lens, AnimationClip clip, out Frame frame)
        {
            frame = default;
            if (!clip || !owner || owner != avatar || !clipHashes.TryGetValue(clip, out var stamp) ||
                stamp.dirty != EditorUtility.GetDirtyCount(clip)) return false;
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
            if (busy || AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException(AplText.Get("PreviewService3"));
            if (clips.Count > PageSize) throw new ArgumentException(AplText.Get("PreviewService4", PageSize));
            busy = true;
            clearRequested = cancelled = false;
            BakeMs = CaptureMs = 0;
            int hits = 0, initialShots = Shots;
            AplLog.Begin(avatar);
            ThumbnailGenerator generator = null;
            try
            {
                var next = Fingerprint(avatar.gameObject);
                if (refresh || next != fingerprint) Reset();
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
                            // Asset imports can invalidate clip stamps during preparation.
                            key = Hash128.Compute(clip.GetInstanceID() + lens + ClipHash(clip));
                            pin.Add(key);
                            preparing = false;
                        }
                        var warning = Validate(clip);
                        var timer = Stopwatch.StartNew();
                        generator ??= new ThumbnailGenerator(template, Size, links);
                        var image = generator.Capture(clip, camera);
                        image.hideFlags = HideFlags.HideAndDontSave;
                        image.Apply(false, true);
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
                            Bytes -= cache[tail.Value].bytes;
                            Object.DestroyImmediate(cache[tail.Value].frame.Image);
                            cache.Remove(tail.Value);
                            recent.Remove(tail);
                        }
                        output[i] = new Frame(image, warning);
                        cache.Add(key, (output[i], recent.AddFirst(key), bytes));
                        Bytes += bytes;
                        Shots++;
                        CaptureMs += timer.Elapsed.TotalMilliseconds;
                    }
                    catch (Exception error) when (!(error is OperationCanceledException))
                    {
                        generator?.Dispose();
                        generator = null;
                        if (preparing) throw;
                        AplLog.Failure(error, avatar);
                        output[i] = new Frame(null, error.Message);
                    }
                }
                PossiblyStale = false;
                return output;
            }
            catch { cancelled = true; throw; }
            finally
            {
                try { generator?.Dispose(); }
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
