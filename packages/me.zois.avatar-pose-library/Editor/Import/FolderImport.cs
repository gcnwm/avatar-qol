using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.logic;
using com.hhotatea.avatar_pose_library.model;
using Object = UnityEngine.Object;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("com.hhotatea.avatar-pose-library.Tests.Editor")]
namespace Gcnwm.AplFolderImport
{
    internal static class FolderImport
    {
        internal sealed class Plan
        {
            public readonly List<PoseCategory> groups = new();
            public readonly List<PoseEntry> missing = new();
            public PoseCategory destination;
            public int duplicates, empty, nested, unsupported;
            public int Added => groups.Sum(g => g.poses.Count);
            public IEnumerable<PoseEntry> Entries => groups.SelectMany(g => g.poses);
            public string Summary => Strings.Summary(destination==null?groups.Count:0,Added,duplicates,empty,nested,unsupported);
            public void Apply(AvatarPoseLibrary library)
            {
                if (Added == 0) return;
                Edit(library, () => {
                    if (destination == null) library.data.categories.AddRange(groups);
                    else destination.poses.AddRange(Entries);
                });
            }
        }

        public static void Edit(AvatarPoseLibrary library, Action change)
        {
            Undo.RegisterCompleteObjectUndo(library, Strings.Edit);
            change();
            PoseCollection.Ensure(library.data);
            PrefabUtility.RecordPrefabInstancePropertyModifications(library);
            EditorUtility.SetDirty(library);
        }

        internal static void Import(AvatarPoseLibrary library, IEnumerable<string> folders) =>
            Scan(folders.Select(AssetDatabase.LoadMainAssetAtPath),null,false).Apply(library);

        static string Key(AnimationClip clip) => clip && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(clip,out string guid,out long id)
            ? guid + ":" + id : null;

        static IEnumerable<AnimationClip> Clips(string path) =>
            AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .Where(c => c && !c.name.StartsWith("__preview__",StringComparison.Ordinal));

        public static Plan Scan(IEnumerable<Object> input, PoseCategory destination, bool split)
        {
            var plan = new Plan { destination = destination };
            var seen = new HashSet<string>();
            var existing = new HashSet<string>();
            if (destination != null)
                foreach (var p in destination.poses) existing.Add(Key(p.animationClip));
            var menu = DynamicVariables.Settings.Menu;
            var order = Comparer<string>.Create(EditorUtility.NaturalCompare);
            void Add(string title, IEnumerable<AnimationClip> clips)
            {
                var group = new PoseCategory { name=title, thumbnail=menu.category.thumbnail };
                foreach (var clip in clips.OrderBy(c=>c.name,order).ThenBy(AssetDatabase.GetAssetPath,order))
                {
                    string key = Key(clip);
                    if (key == null) { plan.unsupported++; continue; }
                    if (!seen.Add(key) || existing.Contains(key)) { plan.duplicates++; continue; }
                    bool moving = MotionBuilder.IsMoveAnimation(clip);
                    group.poses.Add(new PoseEntry {
                        animationClip=clip, name="", autoThumbnail=true, thumbnail=menu.pose.thumbnail,
                        tracking=new TrackingSetting { locomotion=false, motionSpeed=moving?1:0,
                            loop=!moving || MotionBuilder.IsLoopAnimation(clip) }
                    });
                }
                if (group.poses.Count > 0) plan.groups.Add(group);
            }
            var items = input.Where(o=>o).ToArray();
            var folders = items.Select(AssetDatabase.GetAssetPath).Where(AssetDatabase.IsValidFolder)
                .OrderBy(x=>x.Length).ThenBy(x=>x,order).ToList();
            var roots = new List<string>();
            foreach (var folder in folders)
            {
                if (roots.Any(f=>folder==f || folder.StartsWith(f+"/",StringComparison.Ordinal)))
                { plan.nested++; continue; }
                roots.Add(folder);
                var paths = AssetDatabase.FindAssets("t:AnimationClip t:Model",new[]{folder})
                    .Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(x=>x,order);
                var clips = paths.SelectMany(Clips).ToArray();
                if (clips.Length == 0) { plan.empty++; continue; }
                if (split && destination == null)
                    foreach (var part in clips.GroupBy(c=>Path.GetDirectoryName(AssetDatabase.GetAssetPath(c))))
                        Add(Path.GetFileName(part.Key),part);
                else Add(Path.GetFileName(folder),clips);
            }
            var loose = new List<AnimationClip>();
            foreach (var obj in items)
            {
                var path = AssetDatabase.GetAssetPath(obj);
                if (AssetDatabase.IsValidFolder(path)) continue;
                if (obj is AnimationClip clip) loose.Add(clip);
                else
                {
                    var sub = string.IsNullOrEmpty(path) ? Array.Empty<AnimationClip>() : Clips(path).ToArray();
                    if (sub.Length == 0) plan.unsupported++;
                    loose.AddRange(sub);
                }
            }
            Add(Strings.Loose,loose);
            if (destination != null)
                plan.missing.AddRange(destination.poses.Where(p=>!seen.Contains(Key(p.animationClip))));
            return plan;
        }
    }
}
