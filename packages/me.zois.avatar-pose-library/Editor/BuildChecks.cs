using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using nadena.dev.ndmf;
using nadena.dev.ndmf.localization;
using nadena.dev.modular_avatar.core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using com.hhotatea.avatar_pose_library.logic;

namespace com.hhotatea.avatar_pose_library.editor
{
    public static class BuildChecks
    {
        public sealed class Issue
        {
            public string key,text;
            public bool fatal;
            public PoseCategory group;
            public PoseEntry pose;
            public AvatarPoseLibrary owner;
            public List<Issue> children=new();
        }

        static bool Reachable(VRCExpressionsMenu menu,VRCExpressionsMenu target,HashSet<VRCExpressionsMenu> visited)
        {
            if(!menu || !visited.Add(menu))return false;
            return menu==target || menu.controls.Any(c=>c!=null && Reachable(c.subMenu,target,visited));
        }

        private static bool? _cachedDuplicateInstall;
        private static bool? _cachedHasUnknownExternalPlugins;

        static BuildChecks()
        {
            EditorApplication.projectChanged += () => _cachedDuplicateInstall = null;
        }

        internal static bool HasUnknownExternalPlugins()
        {
            if (!_cachedHasUnknownExternalPlugins.HasValue)
            {
                _cachedHasUnknownExternalPlugins = AppDomain.CurrentDomain.GetAssemblies().Any(a =>
                {
                    if (a == typeof(AvatarProcessor).Assembly || a == typeof(BuildChecks).Assembly) return false;
                    var name = a.GetName().Name;
                    if (name == "nadena.dev.ndmf.vrchat" ||
                        name == "nadena.dev.modular-avatar.core.editor" ||
                        name == "com.anatawa12.avatar-optimizer.editor")
                        return false;
                    return a.IsDefined(typeof(ExportsPlugin), false);
                });
            }
            return _cachedHasUnknownExternalPlugins.Value;
        }

        private static bool HasDuplicateInstallation()
        {
            if (!_cachedDuplicateInstall.HasValue)
            {
                _cachedDuplicateInstall = AssetDatabase.FindAssets("AvatarPoseLibrary t:MonoScript")
                    .Count(g => AssetDatabase.GUIDToAssetPath(g).EndsWith("/AvatarPoseLibrary.cs")) > 1;
            }
            return _cachedDuplicateInstall.Value;
        }

        public static List<Issue> Scan(AvatarPoseLibrary lib, bool? duplicate = null)
        {
            return ScanInternal(lib, duplicate, fatalOnly: false, buildContext: null);
        }

        private static List<Issue> ScanInternal(AvatarPoseLibrary lib, bool? duplicate, bool fatalOnly, BuildContext buildContext)
        {
            var result = new List<Issue>();
            var descriptor = lib.GetComponentInParent<VRCAvatarDescriptor>(true);
            var root = descriptor ? descriptor.transform : lib.transform.root;
            var paths = new Issue { key = "Paths", owner = lib };
            PoseCategory group = null;
            PoseEntry pose = null;
            void Add(string key, bool fatal = false, params object[] args)
            {
                var label = lib.name + (group == null ? "" : " / " + group.name) + (pose == null ? "" : " / " + pose.GetDisplayName("#" + (group.poses.IndexOf(pose) + 1)));
                result.Add(new Issue { key = key, text = label + " · " + AplText.Get(key, args), owner = lib, group = group, pose = pose, fatal = fatal });
            }
            void Menu(VRCExpressionsMenu menu)
            {
                if (!ReferenceEquals(menu, null) && menu.GetInstanceID() != 0 && (!menu || descriptor && !Reachable(descriptor.expressionsMenu, menu, new()))) Add("BadMenu");
            }
            void Lost(UnityEngine.Object obj)
            {
                if (!ReferenceEquals(obj, null) && !obj && obj.GetInstanceID() != 0) Add("Lost");
            }
            if (!descriptor) Add("NoDescriptor", true);
            if (!fatalOnly && !root.GetComponent<Animator>()) Add("NoAnimator");
            if (duplicate ?? HasDuplicateInstallation()) Add("Duplicate", true);
            var data = lib.data;
            if (data == null) return result;

            if (!fatalOnly)
            {
                Menu(data.target); Menu(data.settings); Lost(LegacyIcon.Display(data.thumbnail) ?? data.thumbnail);
                var transformCache = new Dictionary<string, Transform>(StringComparer.Ordinal);
                foreach (var g in data.categories)
                {
                    group = g; pose = null;
                    if (g.poses.Count == 0) Add("Empty");
                    Menu(g.target); Lost(LegacyIcon.Display(g.thumbnail) ?? g.thumbnail);
                    foreach (var p in g.poses)
                    {
                        pose = p;
                        if (!p.animationClip) Add("MissingClip");
                        Lost(p.audioClip); Lost(LegacyIcon.Display(p.thumbnail) ?? p.thumbnail); Menu(p.target);
                        foreach (var clip in new[] { p.animationClip, p.beforeAnimationClip, p.afterAnimationClip })
                        {
                            Lost(clip);
                            if (!clip) continue;
                            var missing = new HashSet<string>();
                            foreach (var binding in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                            {
                                Transform node;
                                if (binding.path.Length == 0)
                                {
                                    node = root;
                                }
                                else if (!transformCache.TryGetValue(binding.path, out node))
                                {
                                    node = root.Find(binding.path);
                                    transformCache[binding.path] = node;
                                }
                                if (node)
                                {
                                    if (!binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                                    var renderer = node.GetComponent<SkinnedMeshRenderer>(); var mesh = renderer ? renderer.sharedMesh : null;
                                    if (mesh && mesh.GetBlendShapeIndex(binding.propertyName.Substring(11)) >= 0) continue;
                                }
                                if (!missing.Add(binding.path + (node ? "/" + binding.propertyName : ""))) continue;
                                paths.children.Add(new Issue { owner = lib, group = g, pose = p, text = g.name + " / " + p.GetDisplayName(clip.name) + " · " + binding.path + " / " + binding.propertyName });
                            }
                        }
                    }
                }
                if (paths.children.Count > 0) { paths.text = AplText.Get("Paths", paths.children.Count); result.Add(paths); }
            }

            group = null; pose = null;
            if (!descriptor) return result;
            int bits = Bits(root.gameObject, fatalOnly ? null : name => Add("Conflict", false, name), buildContext);
            if (bits > VRCExpressionParameters.MAX_PARAMETER_COST) Add("Budget", true, bits, VRCExpressionParameters.MAX_PARAMETER_COST);
            return result;
        }

        public static int Bits(GameObject root, Action<string> conflict = null)
        {
            return Bits(root, conflict, null);
        }

        internal static int Bits(GameObject root, Action<string> conflict, BuildContext buildContext)
        {
            // Descriptor declarations already participate in the NDMF merge.
            var mismatches = new HashSet<string>();
            var paramInfo = buildContext != null ? ParameterInfo.ForContext(buildContext) : ParameterInfo.ForUI;
            var parameters = paramInfo.GetParametersForObject(root, (kind, a, b) =>
            {
                if (kind == ParameterInfo.ConflictType.TypeMismatch &&
                    (a.Source is AvatarPoseLibrary || b.Source is AvatarPoseLibrary))
                    mismatches.Add(a.EffectiveName);
            }).ToArray();
            if (conflict != null)
            {
                foreach (var name in mismatches) conflict.Invoke(name);
            }
            return parameters.Where(p => p.Namespace == ParameterNamespace.Animator).Sum(p => p.BitUsage);
        }

        static readonly Localizer Messages = new("en", () => new List<(string, Func<string, string>)>{
            ("en", key => key == "APL" ? "{0}" : null)});
        internal static void Report(AvatarPoseLibrary[] libraries, BuildContext buildContext = null)
        {
            foreach (var lib in libraries.Take(1))
            {
                try
                {
                    using (ErrorReport.WithContextObject(lib))
                        foreach (var issue in ScanInternal(lib, null, fatalOnly: true, buildContext: buildContext).Where(i => i.fatal))
                            ErrorReport.ReportError(Messages, ErrorSeverity.NonFatal, "APL", issue.text);
                }
                catch (Exception error) { AplLog.Failure(error, lib); }
            }
        }
    }
}
