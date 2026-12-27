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
        const long Budget = 128L * 1024 * 1024;
        static readonly LinkedList<Hash128> recent = new();
        static readonly Dictionary<Hash128, (Texture2D image, LinkedListNode<Hash128> node, long bytes)> cache = new();
        static readonly HashSet<Object> copies = new();
        static GameObject processing, template;
        static ShapeLinks links;
        static Scene scene;
        static Hash128 fingerprint;
        static double lastUse;
        static bool busy, cancelled;
        public static bool PossiblyStale { get; private set; }
        public static int Bakes { get; private set; }
        public static int Shots { get; private set; }
        public static double BakeMs { get; private set; }
        public static double CaptureMs { get; private set; }
        public static long Bytes { get; private set; }

        static PreviewService()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting += Clear;
            EditorApplication.playModeStateChanged += _ => Clear();
            EditorSceneManager.activeSceneChangedInEditMode += (_, _) => Clear();
            EditorSceneManager.sceneClosing += (s, _) => { if (s != scene) Clear(); };
            Undo.undoRedoPerformed += Changed;
            EditorApplication.projectChanged += Changed;
            ObjectChangeEvents.changesPublished += OnChanges;
            EditorApplication.update += () => {
                if (!busy && scene.IsValid() && EditorApplication.timeSinceStartup - lastUse > 60) ReleaseScene();
            };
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
            scene = default;
            template = processing = null;
            links = null;
        }

        static void Reset()
        {
            ReleaseScene();
            foreach (var entry in cache.Values) if (entry.image) Object.DestroyImmediate(entry.image);
            cache.Clear();
            Bytes = 0;
            recent.Clear();
            PossiblyStale = false;
        }

        public static void Clear()
        {
            if (busy) cancelled = true;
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
            foreach (var r in template.GetComponentsInChildren<Renderer>(true))
            {
                if (r is SkinnedMeshRenderer skin) skin.sharedMesh = Copy(skin.sharedMesh);
                r.sharedMaterials = r.sharedMaterials.Select(Copy).ToArray();
            }
            foreach (var f in template.GetComponentsInChildren<MeshFilter>(true)) f.sharedMesh = Copy(f.sharedMesh);
            return true;
        }

        static void Bake(GameObject source)
        {
            var watch = Stopwatch.StartNew();
            scene = EditorSceneManager.NewPreviewScene();
            var host = EditorUtility.CreateGameObjectWithHideFlags("APL Preview", HideFlags.HideAndDontSave);
            SceneManager.MoveGameObjectToScene(host, scene);
            processing = Object.Instantiate(source, host.transform, true);
            foreach (var apl in processing.GetComponentsInChildren<AvatarPoseLibrary>(true))
                Object.DestroyImmediate(apl);
            links = new ShapeLinks();
            links.Read(processing);
            try
            {
                using var scope = new OverrideTemporaryDirectoryScope(null);
                var context = AvatarProcessor.ProcessAvatar(processing, AmbientPlatform.CurrentPlatform);
                if (!context.Successful || !template) throw new InvalidOperationException("NDMF 未完成预览构建，请检查构建日志。");
            }
            finally
            {
                if (processing) Object.DestroyImmediate(processing);
                processing = null;
            }
            BakeMs = watch.Elapsed.TotalMilliseconds;
            Bakes++;
        }

        static void Validate(AnimationClip clip)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
            {
                var t = b.path.Length == 0 ? template.transform : template.transform.Find(b.path);
                bool valid = t && (b.type == typeof(GameObject) || t.GetComponent(b.type));
                if (valid && b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal))
                {
                    var skin = t.GetComponent<SkinnedMeshRenderer>();
                    valid = skin && skin.sharedMesh && skin.sharedMesh.GetBlendShapeIndex(b.propertyName.Substring(11)) >= 0;
                }
                if (!valid) throw new InvalidOperationException($"缺少动画目标 {b.path} / {b.propertyName}，请检查合并和裁剪插件。");
            }
        }

        public static Texture2D[] Render(VRCAvatarDescriptor avatar, CameraSettings camera,
            IReadOnlyList<AnimationClip> clips, Func<int, bool> cancel = null, bool refresh = false)
        {
            if (busy || AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请先结束当前预览、动画录制或播放模式。");
            if (clips.Count > PageSize) throw new ArgumentException($"一次最多请求 {PageSize} 张，请分批预览。");
            busy = true;
            cancelled = false;
            BakeMs = CaptureMs = 0;
            ThumbnailGenerator generator = null;
            try
            {
                var next = Fingerprint(avatar.gameObject);
                if (refresh || next != fingerprint) Reset();
                fingerprint = next;
                var output = new Texture2D[clips.Count];
                string lens = JsonUtility.ToJson(camera);
                var pin = new HashSet<Hash128>();
                for (int i = 0; i < clips.Count; i++)
                {
                    if (cancelled || cancel?.Invoke(i) == true) throw new OperationCanceledException();
                    var clip = clips[i];
                    var key = Hash128.Compute(clip.GetInstanceID() + lens + EditorJsonUtility.ToJson(clip));
                    pin.Add(key);
                    if (cache.TryGetValue(key, out var entry))
                    {
                        recent.Remove(entry.node);
                        recent.AddFirst(entry.node);
                        output[i] = entry.image;
                        continue;
                    }
                    if (!template)
                    {
                        Bake(avatar.gameObject);
                        fingerprint = Fingerprint(avatar.gameObject);
                    }
                    Validate(clip);
                    var timer = Stopwatch.StartNew();
                    generator ??= new ThumbnailGenerator(template, Size, links);
                    var image = generator.Capture(clip, camera);
                    image.hideFlags = HideFlags.HideAndDontSave;
                    long bytes = Math.Max(Size * Size * 4L, UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(image));
                    while (Bytes + bytes > Budget)
                    {
                        var tail = recent.Last;
                        while (tail != null && pin.Contains(tail.Value)) tail = tail.Previous;
                        if (tail == null)
                        {
                            Object.DestroyImmediate(image);
                            throw new InvalidOperationException("预览纹理超过 128 MiB，请减少单次请求数。");
                        }
                        Bytes -= cache[tail.Value].bytes;
                        Object.DestroyImmediate(cache[tail.Value].image);
                        cache.Remove(tail.Value);
                        recent.Remove(tail);
                    }
                    cache.Add(key, (image, recent.AddFirst(key), bytes));
                    Bytes += bytes;
                    output[i] = image;
                    Shots++;
                    CaptureMs += timer.Elapsed.TotalMilliseconds;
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
                    lastUse = EditorApplication.timeSinceStartup;
                    if (cancelled) Reset();
                }
            }
        }
    }
}
