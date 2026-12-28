using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEditor;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;

namespace Zois.AvatarPoseLibrary
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;
    public sealed class PoseCollection : ScriptableObject
    {
        public const int Current=1;
        public int format=Current;
        public AvatarPoseData snapshot=new();
        public List<string> options=new();
        public List<string> required=new();

        internal bool Damaged => snapshot?.categories == null || options == null || required == null ||
            snapshot.categories.Any(g => g?.poses == null || g.poses.Any(p => p == null)) ||
            required.Any(k => string.IsNullOrEmpty(k) || k.Split('/').Length != 2 ||
                typeof(PoseEntry).GetField(k.Split('/')[1]) == null);

        internal void Check()
        {
            if(format!=Current) throw new InvalidOperationException(AplText.Get("PoseCollection1", format, Current));
            if (Damaged) throw new InvalidDataException(AplText.Get("CollectionDamaged"));
        }

        internal static readonly string[] Allowed={
            "enableHeightParam","enableSpeedParam","enableMirrorParam","enableTrackingParam","enableDeepSync",
            "enablePoseSpace","enableAutoResetAnim","enableLocomotionAnimator","enableFxAnimator",
            "suppressAdditiveAnimator","writeDefaultType","thumbnail","target","settings"
        };

        internal static T Copy<T>(T value) => JsonUtility.FromJson<T>(JsonUtility.ToJson(value));

        internal static void Ensure(AvatarPoseData data)
        {
            var ids=new HashSet<string>();
            var sources=new HashSet<string>();
            void Fix(ref string id,ref string key)
            {
                if(string.IsNullOrEmpty(id) || !ids.Add(id))
                {
                    id=Guid.NewGuid().ToString("N");
                    ids.Add(id);
                    key="";
                }
                if(!string.IsNullOrEmpty(key) && !sources.Add(key)) key="";
            }
            foreach(var g in data.categories)
            {
                Fix(ref g.localId,ref g.sourceKey);
                foreach(var p in g.poses) Fix(ref p.localId,ref p.sourceKey);
            }
        }

        internal static void Transfer(AvatarPoseData from,AvatarPoseData to,IEnumerable<string> fields)
        {
            foreach(string key in fields.Intersect(Allowed))
            {
                var f=typeof(AvatarPoseData).GetField(key);
                f.SetValue(to,f.GetValue(from));
            }
        }

        internal static PoseCollection Save(AvatarPoseLibrary library,string path,IEnumerable<PoseCategory> selection,IEnumerable<string> fields)
        {
            var target=AssetDatabase.LoadAssetAtPath<PoseCollection>(path);
            if(target) target.Check();
            else if(File.Exists(path) || AssetDatabase.LoadMainAssetAtPath(path))
                throw new InvalidDataException(AplText.Get("CollectionDamaged"));
            if (File.Exists(path) && new FileInfo(path).IsReadOnly)
                throw new IOException(AplText.Get("CollectionWrite"));
            var probe = Path.Combine(Path.GetDirectoryName(path), ".apl-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 1, FileOptions.DeleteOnClose);
                stream.WriteByte(0);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                throw new IOException(AplText.Get("CollectionWrite"), error);
            }
            var selected=selection.ToHashSet();
            if(!selected.Any()) throw new InvalidOperationException(AplText.Get("PoseCollection3"));
            var options=fields.Intersect(Allowed).ToList();
            FolderImport.Edit(library,()=>Ensure(library.data));
            var data=new AvatarPoseData();
            Transfer(library.data,data,options);
            var required=new List<string>();
            foreach(var group in library.data.categories.Where(selected.Contains))
            {
                var copy=Copy(group);
                copy.sourceKey="";
                if(!options.Contains("target")) copy.target=null;
                foreach(var p in copy.poses)
                {
                    p.sourceKey="";
                    if(!options.Contains("target")) p.target=null;
                    foreach(var field in new[]{"beforeAnimationClip","afterAnimationClip","audioClip","thumbnail","target"})
                        if(typeof(PoseEntry).GetField(field).GetValue(p) is UnityEngine.Object obj && obj)
                            required.Add(p.localId+"/"+field);
                }
                data.categories.Add(copy);
            }
            bool create=!target;
            if(create) target=CreateInstance<PoseCollection>();
            else Undo.RegisterCompleteObjectUndo(target,AplText.Get("PoseCollection4"));
            target.options=options;
            target.required=required;
            target.snapshot=data;
            if(create) AssetDatabase.CreateAsset(target,path);
            EditorUtility.SetDirty(target);
            AssetDatabase.SaveAssetIfDirty(target);
            return target;
        }
    }

    [CustomEditor(typeof(PoseCollection))]
    internal sealed class CollectionInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var asset=(PoseCollection)target;
            if(asset.format!=PoseCollection.Current)
            {
                EditorGUILayout.HelpBox(AplText.Get("PoseCollection5", asset.format),MessageType.Warning);
                return;
            }
            if(asset.Damaged)
            {
                EditorGUILayout.HelpBox(AplText.Get("CollectionDamaged"),MessageType.Error);
                return;
            }
            var groups=asset.snapshot.categories;
            EditorGUILayout.LabelField(AplText.Get("PoseCollection6", groups.Count, groups.Sum(g=>g.poses.Count)),EditorStyles.boldLabel);
            foreach(var group in groups)
            {
                int missing=group.poses.Count(p=>!p.animationClip || asset.required.Any(k=>k.StartsWith(p.localId+"/",StringComparison.Ordinal)
                    && !(typeof(PoseEntry).GetField(k.Split('/')[1]).GetValue(p) as UnityEngine.Object)));
                EditorGUILayout.LabelField(group.name,AplText.Get("PoseCollection7", group.poses.Count, missing));
            }
            EditorGUILayout.HelpBox(AplText.Get("PoseCollection8",AplText.Get("CollectionPanel3")),MessageType.Info);
        }
    }
}
