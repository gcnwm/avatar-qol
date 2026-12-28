using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Zois.AvatarPoseLibrary;
using com.hhotatea.avatar_pose_library.model;

namespace com.hhotatea.avatar_pose_library.editor
{
    public sealed partial class AvatarPoseLibraryEditor
    {
        internal int panel;
        internal PoseCollection collection;
        internal CollectionPlan comparison;
        internal readonly HashSet<PoseCategory> included=new();
        readonly HashSet<string> options=new();
        bool showOptions;
        Vector2 changesScroll;

        internal void BeginSave()
        {
            panel=1;
            included.Clear();
            options.Clear();
            included.UnionWith(Data.categories.Where(g=>g.poses.Any(selected.Contains)));
            if(included.Count==0) included.UnionWith(Data.categories);
        }

        void Choices(IEnumerable<string> keys,HashSet<string> set)
        {
            showOptions=EditorGUILayout.Foldout(showOptions,AplText.Get("CollectionPanel1"),true);
            if(!showOptions) return;
            foreach(var key in keys.Intersect(PoseCollection.Allowed))
                if(EditorGUILayout.ToggleLeft(Labels[key],set.Contains(key))) set.Add(key);
                else set.Remove(key);
        }

        bool CollectionPanel()
        {
            if(panel==0)
            {
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(AplText.Get("CollectionPanel2"))) Later(BeginSave);
                if(GUILayout.Button(AplText.Get("CollectionPanel3"))) Later(()=>{panel=2;comparison=null;collection=null;});
                GUILayout.EndHorizontal();
                return false;
            }
            if(notice!="") EditorGUILayout.HelpBox(notice,MessageType.None);
            if(GUILayout.Button(AplText.Get("CollectionPanel4"))) {panel=0;return true;}
            if(panel==1)
            {
                GUILayout.Label(AplText.Get("CollectionPanel2"),EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(AplText.Get("CollectionPanel5"),MessageType.Info);
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(AplText.Get("CollectionPanel6")))included.UnionWith(Data.categories);
                if(GUILayout.Button(AplText.Get("CollectionPanel7"))){included.Clear();if(current!=null)included.Add(current);}
                GUILayout.EndHorizontal();
                foreach(var g in Data.categories)
                    if(EditorGUILayout.ToggleLeft(AplText.Get("CollectionPanel8", g.name, g.poses.Count),included.Contains(g))) included.Add(g);
                    else included.Remove(g);
                Choices(PoseCollection.Allowed,options);
                using(new EditorGUI.DisabledScope(included.Count==0))
                    if(GUILayout.Button(AplText.Get("CollectionPanel9"))) Later(()=>{
                        var path=EditorUtility.SaveFilePanelInProject(AplText.Get("CollectionPanel10"),"PoseCollection","asset",AplText.Get("CollectionPanel11"));
                        if(path=="") return;
                        collection=PoseCollection.Save(Library,path,included,options);
                        EditorGUIUtility.PingObject(collection);
                        panel=0;notice=AplText.Get("CollectionPanel12",included.Count);
                    });
                return true;
            }
            EditorGUI.BeginChangeCheck();
            collection=(PoseCollection)EditorGUILayout.ObjectField(AplText.Get("CollectionPanel14"),collection,typeof(PoseCollection),false);
            var mode=(CollectionPlan.Method)EditorGUILayout.Popup(AplText.Get("CollectionPanel15"),(int)(comparison?.method??0),
                new[]{AplText.Get("CollectionPanel16"),AplText.Get("CollectionPanel17"),AplText.Get("CollectionPanel18")});
            if(EditorGUI.EndChangeCheck())
            {
                comparison=null;
                if(collection) Later(()=>comparison=new CollectionPlan(Library,collection,mode));
            }
            if(comparison==null) return true;
            if(comparison.nonHuman && comparison.groups.SelectMany(g=>g.items).Any(i=>
                new[]{i.incoming.animationClip,i.incoming.beforeAnimationClip,i.incoming.afterAnimationClip}.Any(c=>c && c.humanMotion))) EditorGUILayout.HelpBox(AplText.Get("CollectionPanel19"),MessageType.Warning);
            if(mode==CollectionPlan.Method.Replace) EditorGUILayout.HelpBox(AplText.Get("CollectionPanel20"),MessageType.Warning);
            if(mode==CollectionPlan.Method.Append) EditorGUILayout.HelpBox(AplText.Get("CollectionPanel21"),MessageType.Warning);
            if(mode==CollectionPlan.Method.Merge) EditorGUILayout.HelpBox(AplText.Get("CollectionPanel22"),MessageType.Info);
            changesScroll=EditorGUILayout.BeginScrollView(changesScroll,GUILayout.MaxHeight(450));
            foreach(var row in comparison.groups)
            {
                row.include=EditorGUILayout.ToggleLeft(AplText.Get("CollectionPanel8",row.incoming.name,row.items.Count),row.include,EditorStyles.boldLabel);
                if(row.conflict) EditorGUILayout.HelpBox(AplText.Get("CollectionPanel23"),MessageType.Warning);
                if(!row.include)continue;
                if(mode==CollectionPlan.Method.Replace)
                {
                    int old=Data.categories.IndexOf(row.local)+1;
                    int dest=EditorGUILayout.Popup(AplText.Get("CollectionPanel24"),old,new[]{AplText.Get("CollectionPanel25")}.Concat(Data.categories.Select((g,i)=>$"{i+1} · {g.name}")).ToArray());
                    if(dest!=old) comparison.Bind(row,dest==0?null:Data.categories[dest-1]);
                }
                if(row.local!=null && mode==CollectionPlan.Method.Merge)
                {
                    if(row.local.name!=row.incoming.name || row.local.thumbnail!=row.incoming.thumbnail || collection.options.Contains("target"))
                        row.metadata=EditorGUILayout.ToggleLeft(AplText.Get("CollectionPanel26", row.local.name),row.metadata,new GUIStyle(EditorStyles.label){wordWrap=true});
                    row.order=EditorGUILayout.ToggleLeft(AplText.Get("CollectionPanel27"),row.order,new GUIStyle(EditorStyles.label){wordWrap=true});
                    foreach(var extra in row.local.poses.Except(row.items.Select(i=>i.local)))
                        GUILayout.Label(AplText.Get("CollectionPanel28",Name(extra)));
                }
                int same=0;
                foreach(var item in row.items)
                {
                    if(string.IsNullOrEmpty(item.difference) && string.IsNullOrEmpty(item.warning) && mode==CollectionPlan.Method.Merge) {same++;continue;}
                    item.take=EditorGUILayout.ToggleLeft(item.Title+"  ·  "+(string.IsNullOrEmpty(item.difference)?AplText.Get("CollectionPanel29"):item.difference),item.take,new GUIStyle(EditorStyles.label){wordWrap=true});
                    if(!string.IsNullOrEmpty(item.warning))
                    {
                        EditorGUILayout.HelpBox(AplText.Get("CollectionPanel30",item.warning),MessageType.Warning);
                        if(item.missingPath)
                            item.allowMissingPath=EditorGUILayout.ToggleLeft(AplText.Get("CollectionPanel32"),item.allowMissingPath,new GUIStyle(EditorStyles.label){wordWrap=true});
                        foreach(string key in new[]{"animationClip","beforeAnimationClip","afterAnimationClip","audioClip","thumbnail","target"})
                        {
                            var f=typeof(PoseEntry).GetField(key);
                            var value=(UnityEngine.Object)f.GetValue(item.incoming);
                            if(key!="animationClip" && !value && !collection.required.Contains(item.incoming.localId+"/"+key)) continue;
                            var next=EditorGUILayout.ObjectField(Labels[key],value,f.FieldType,false);
                            if(value!=next) {f.SetValue(item.incoming,next);comparison.Check(item);}
                        }
                    }
                }
                if(same>0) GUILayout.Label(AplText.Get("CollectionPanel33", same));
                if(mode==CollectionPlan.Method.Replace && row.local!=null)
                    EditorGUILayout.HelpBox(AplText.Get("CollectionPanel34",row.Removed.Count(),string.Join("、",row.Removed.Select(Name))),MessageType.Warning);
            }
            EditorGUILayout.EndScrollView();
            Choices(collection.options,comparison.settings);
            if(GUILayout.Button(mode==CollectionPlan.Method.Replace?AplText.Get("CollectionPanel36"):AplText.Get("CollectionPanel37")))
                Later(()=>{
                    comparison.Apply();
                    panel=0;notice=AplText.Get("CollectionPanel38");
                    ResetView();
                });
            return true;
        }
    }
}
