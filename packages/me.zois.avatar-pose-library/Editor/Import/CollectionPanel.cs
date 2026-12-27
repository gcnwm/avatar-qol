using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Gcnwm.AplFolderImport;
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
            showOptions=EditorGUILayout.Foldout(showOptions,"可选设置与菜单（默认不带入）",true);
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
                if(GUILayout.Button("保存为姿势库")) Later(BeginSave);
                if(GUILayout.Button("应用姿势库")) Later(()=>{panel=2;comparison=null;collection=null;});
                GUILayout.EndHorizontal();
                return false;
            }
            if(notice!="") EditorGUILayout.HelpBox(notice,MessageType.None);
            if(GUILayout.Button("返回姿势列表")) {panel=0;return true;}
            if(panel==1)
            {
                GUILayout.Label("保存为姿势库",EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("只保存项目内的素材引用。选择要保存的组。",MessageType.Info);
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("全部组"))included.UnionWith(Data.categories);
                if(GUILayout.Button("仅当前组")){included.Clear();if(current!=null)included.Add(current);}
                GUILayout.EndHorizontal();
                foreach(var g in Data.categories)
                    if(EditorGUILayout.ToggleLeft($"{g.name}  ·  {g.poses.Count} 项",included.Contains(g))) included.Add(g);
                    else included.Remove(g);
                Choices(PoseCollection.Allowed,options);
                using(new EditorGUI.DisabledScope(included.Count==0))
                    if(GUILayout.Button("保存到项目…")) Later(()=>{
                        var path=EditorUtility.SaveFilePanelInProject("保存姿势库","PoseCollection","asset","选择保存位置");
                        if(path=="") return;
                        collection=PoseCollection.Save(Library,path,included,options);
                        EditorGUIUtility.PingObject(collection);
                        panel=0;notice="已保存 "+included.Count+" 组";
                    });
                return true;
            }
            EditorGUI.BeginChangeCheck();
            collection=(PoseCollection)EditorGUILayout.ObjectField("姿势库",collection,typeof(PoseCollection),false);
            var mode=(CollectionPlan.Method)EditorGUILayout.Popup("应用方式",(int)(comparison?.method??0),
                new[]{"更新已有姿势","另存为新组","替换选定组"});
            if(EditorGUI.EndChangeCheck())
            {
                comparison=null;
                if(collection) Later(()=>comparison=new CollectionPlan(Library,collection,mode));
            }
            if(comparison==null) return true;
            if(comparison.nonHuman && comparison.groups.SelectMany(g=>g.items).Any(i=>
                new[]{i.incoming.animationClip,i.incoming.beforeAnimationClip,i.incoming.afterAnimationClip}.Any(c=>c && c.humanMotion))) EditorGUILayout.HelpBox("目标不是人形角色。请跳过不适用的肌肉动画。",MessageType.Warning);
            if(mode==CollectionPlan.Method.Replace) EditorGUILayout.HelpBox("用来源组覆盖所选组，未保留的姿势将被移除。",MessageType.Warning);
            if(mode==CollectionPlan.Method.Append) EditorGUILayout.HelpBox("每次确认都会新建独立副本。",MessageType.Warning);
            if(mode==CollectionPlan.Method.Merge) EditorGUILayout.HelpBox("匹配之前导入的姿势，默认保留已有内容，勾选要使用的来源版本。",MessageType.Info);
            changesScroll=EditorGUILayout.BeginScrollView(changesScroll,GUILayout.MaxHeight(450));
            foreach(var row in comparison.groups)
            {
                row.include=EditorGUILayout.ToggleLeft(row.incoming.name+"  ·  "+row.items.Count+" 项",row.include,EditorStyles.boldLabel);
                if(row.conflict) EditorGUILayout.HelpBox("存在同名组，名称不会用于匹配。",MessageType.Warning);
                if(!row.include)continue;
                if(mode==CollectionPlan.Method.Replace)
                {
                    int old=Data.categories.IndexOf(row.local)+1;
                    int dest=EditorGUILayout.Popup("替换目标",old,new[]{"请选择"}.Concat(Data.categories.Select((g,i)=>$"{i+1} · {g.name}")).ToArray());
                    if(dest!=old) comparison.Bind(row,dest==0?null:Data.categories[dest-1]);
                }
                if(row.local!=null && mode==CollectionPlan.Method.Merge)
                {
                    if(row.local.name!=row.incoming.name || row.local.thumbnail!=row.incoming.thumbnail || collection.options.Contains("target"))
                        row.metadata=EditorGUILayout.ToggleLeft($"使用来源组信息（当前 {row.local.name}）",row.metadata);
                    row.order=EditorGUILayout.ToggleLeft("使用来源顺序，保留本地额外项",row.order);
                    foreach(var extra in row.local.poses.Except(row.items.Select(i=>i.local)))
                        GUILayout.Label("仅本地 · "+Name(extra));
                }
                int same=0;
                foreach(var item in row.items)
                {
                    if(string.IsNullOrEmpty(item.difference) && string.IsNullOrEmpty(item.warning) && mode==CollectionPlan.Method.Merge) {same++;continue;}
                    item.take=EditorGUILayout.ToggleLeft(item.Title+"  ·  "+(string.IsNullOrEmpty(item.difference)?"无变化":item.difference),item.take,new GUIStyle(EditorStyles.label){wordWrap=true});
                    if(!string.IsNullOrEmpty(item.warning))
                    {
                        EditorGUILayout.HelpBox(item.warning+"。可换用其他素材或取消勾选。",MessageType.Warning);
                        if(item.warning.Contains("缺少路径"))
                            item.allowMissingPath=EditorGUILayout.ToggleLeft("仍使用原动画，忽略缺失路径",item.allowMissingPath);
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
                if(same>0) GUILayout.Label($"另有 {same} 项相同");
                if(mode==CollectionPlan.Method.Replace && row.local!=null)
                    EditorGUILayout.HelpBox("将移除 "+row.Removed.Count()+" 项\n"+string.Join("、",row.Removed.Select(Name)),MessageType.Warning);
            }
            EditorGUILayout.EndScrollView();
            Choices(collection.options,comparison.settings);
            if(GUILayout.Button(mode==CollectionPlan.Method.Replace?"确认替换选定组":"确认应用"))
                Later(()=>{
                    comparison.Apply();
                    panel=0;notice="已应用姿势库";
                    ResetView();
                });
            return true;
        }
    }
}
