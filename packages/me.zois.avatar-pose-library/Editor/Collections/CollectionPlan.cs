using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;

namespace Zois.AvatarPoseLibrary
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;
    internal sealed class CollectionPlan
    {
        internal enum Method { Merge, Append, Replace }
        internal sealed class Item
        {
            public PoseEntry incoming, local;
            public bool take, missingPath, allowMissingPath;
            public string difference, warning;
            public string Title => incoming.GetDisplayName(incoming.animationClip?incoming.animationClip.name:AplText.Get("NoClip"));
        }
        internal sealed class Group
        {
            public PoseCategory incoming, local;
            public bool include=true, metadata, order, conflict;
            public readonly List<Item> items=new();
            public IEnumerable<PoseEntry> Removed => local==null?Enumerable.Empty<PoseEntry>():
                local.poses.Except(items.Where(i=>i.take).Select(i=>i.local));
        }

        public readonly List<Group> groups=new();
        public readonly HashSet<string> settings=new();
        public readonly bool nonHuman;
        public readonly Method method;
        readonly AvatarPoseLibrary library;
        readonly PoseCollection asset;
        readonly string prefix, original, source;
        readonly Transform root;
        readonly HashSet<string> required;

        internal CollectionPlan(AvatarPoseLibrary library,PoseCollection asset,Method method)
        {
            asset.Check();
            this.library=library;
            this.asset=asset;
            this.method=method;
            original=EditorJsonUtility.ToJson(library);
            source=EditorJsonUtility.ToJson(asset);
            prefix=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset))+"/";
            var animator=library.GetComponentInParent<Animator>(true);
            root=animator?animator.transform:library.transform;
            nonHuman=!animator || !animator.avatar || !animator.avatar.isHuman;
            required=asset.required.ToHashSet();
            var existing=library.data.categories;
            var ids=new HashSet<string>();
            void Verify(string id)
            {
                if(string.IsNullOrWhiteSpace(id) || !ids.Add(id)) throw new InvalidOperationException(AplText.Get("CollectionPlan1"));
            }
            foreach(var g in asset.snapshot.categories)
            {
                Verify(g.localId);
                foreach(var item in g.poses) Verify(item.localId);
                var local=method==Method.Append?null:existing.FirstOrDefault(x=>x.sourceKey==prefix+g.localId ||
                    (string.IsNullOrEmpty(x.sourceKey) && x.localId==g.localId));
                var row=new Group{incoming=g,local=local,metadata=local==null || method==Method.Replace};
                row.conflict=existing.Any(x=>x!=local && x.name==g.name);
                if(row.conflict && local==null) row.include=false;
                if(method==Method.Replace && local==null) row.include=false;
                groups.Add(row);
                Bind(row,local);
            }
        }

        internal void Bind(Group row,PoseCategory local)
        {
            row.local=local;
            row.items.Clear();
            var ids=new HashSet<string>();
            var mapped=new Dictionary<string,PoseEntry>();
            if(local!=null) foreach(var p in local.poses)
            {
                var key=string.IsNullOrEmpty(p.sourceKey)?prefix+p.localId:p.sourceKey;
                if(key!=prefix && !mapped.TryAdd(key,p)) throw new InvalidOperationException(AplText.Get("CollectionPlan2"));
            }
            foreach(var p in row.incoming.poses)
            {
                if(string.IsNullOrEmpty(p.localId) || !ids.Add(p.localId)) throw new InvalidOperationException(AplText.Get("CollectionPlan3"));
                mapped.TryGetValue(prefix+p.localId,out var match);
                var item=new Item{incoming=PoseCollection.Copy(p),local=match};
                var changes=new List<string>();
                if(match!=null)
                {
                    foreach(var f in typeof(PoseEntry).GetFields())
                    {
                        if(!Strings.Labels.ContainsKey(f.Name) || (f.Name=="target" && !asset.options.Contains("target"))) continue;
                        var a=f.GetValue(match);
                        var b=f.GetValue(p);
                        if(typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType))
                        {
                            if((UnityEngine.Object)a!=(UnityEngine.Object)b) changes.Add(Strings.Labels[f.Name]);
                        }
                        else if(!Equals(a,b)) changes.Add(Strings.Labels[f.Name]);
                    }
                    foreach(var f in typeof(TrackingSetting).GetFields())
                        if(!Equals(f.GetValue(match.tracking),f.GetValue(p.tracking))) changes.Add(Strings.Labels[f.Name]);
                }
                item.difference=match==null?AplText.Get("CollectionPlan4"):string.Join("、",changes);
                Check(item);
                if(local!=null && local.poses.Any(x=>x!=match && x.GetDisplayName(x.animationClip?x.animationClip.name:"")==item.Title))
                    item.warning=AplText.Get("CollectionPlan5",item.warning).Trim();
                item.take=(match==null || method==Method.Replace) && string.IsNullOrEmpty(item.warning);
                row.items.Add(item);
            }
        }

        internal void Check(Item item)
        {
            var pose=item.incoming;
            item.missingPath=false;
            var problems=new HashSet<string>();
            if(!pose.animationClip) problems.Add(AplText.Get("CollectionPlan6"));
            foreach(var field in new[]{"beforeAnimationClip","afterAnimationClip","audioClip","thumbnail","target"})
                if(required.Contains(pose.localId+"/"+field) && !(typeof(PoseEntry).GetField(field).GetValue(pose) as UnityEngine.Object))
                    problems.Add(AplText.Get("CollectionPlan7",Strings.Labels[field]));
            foreach(var clip in new[]{pose.animationClip,pose.beforeAnimationClip,pose.afterAnimationClip})
            {
                if(!clip) continue;
                foreach(var b in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                {
                    if(b.type==typeof(Animator) && nonHuman && clip.humanMotion) problems.Add(AplText.Get("CollectionPlan8"));
                    if(!item.allowMissingPath && b.path!="" && !root.Find(b.path)) {item.missingPath=true;problems.Add(AplText.Get("CollectionPlan9",b.path));}
                }
            }
            item.warning=string.Join("、",problems);
        }

        public void Apply(Action afterWrite=null)
        {
            asset.Check();
            if(original!=EditorJsonUtility.ToJson(library) || source!=EditorJsonUtility.ToJson(asset))
                throw new InvalidOperationException(AplText.Get("CollectionPlan10"));
            var next=PoseCollection.Copy(library.data);
            PoseCollection.Ensure(next);
            var used=new HashSet<PoseCategory>();
            bool menus=settings.Contains("target");
            foreach(var row in groups.Where(g=>g.include))
            {
                if(method==Method.Replace && row.local==null) throw new InvalidOperationException(AplText.Get("CollectionPlan11"));
                var local=row.local==null?null:next.categories[library.data.categories.IndexOf(row.local)];
                if(local!=null && !used.Add(local)) throw new InvalidOperationException(AplText.Get("CollectionPlan12"));
                if(local==null)
                {
                    if(!row.items.Any(i=>i.take) && row.items.Count>0) continue;
                    local=new PoseCategory {localId=Guid.NewGuid().ToString("N")};
                    next.categories.Add(local);
                }
                if(method!=Method.Append) local.sourceKey=prefix+row.incoming.localId;
                if(row.metadata || method==Method.Replace)
                {
                    local.name=row.incoming.name;
                    local.thumbnail=row.incoming.thumbnail;
                    if(menus) local.target=row.incoming.target;
                }
                var ordered=new List<PoseEntry>();
                foreach(var item in row.items)
                {
                    int index=item.local==null?-1:row.local.poses.IndexOf(item.local);
                    if(!item.take)
                    {
                        if(index>=0 && method!=Method.Replace) ordered.Add(local.poses[index]);
                        continue;
                    }
                    Check(item);
                    if(!string.IsNullOrEmpty(item.warning)) throw new InvalidOperationException(AplText.Get("CollectionPlan13",item.warning));
                    var copy=PoseCollection.Copy(item.incoming);
                    copy.sourceKey=method==Method.Append?"":prefix+copy.localId;
                    copy.localId=index<0?Guid.NewGuid().ToString("N"):local.poses[index].localId;
                    if(!menus) copy.target=item.local?.target;
                    if(index>=0) local.poses[index]=copy;
                    else local.poses.Add(copy);
                    ordered.Add(copy);
                }
                if(method==Method.Replace) local.poses=ordered;
                else if(row.order) local.poses=ordered.Concat(local.poses.Except(ordered)).ToList();
            }
            PoseCollection.Transfer(asset.snapshot,next,settings.Intersect(asset.options));
            PoseCollection.Ensure(next);
            Undo.IncrementCurrentGroup();
            int group=Undo.GetCurrentGroup();
            try
            {
                FolderImport.Edit(library,()=>{ library.data=next; afterWrite?.Invoke(); });
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }
    }
}
