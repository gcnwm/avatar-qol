using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using Zois.AvatarPoseLibrary;
using Object = UnityEngine.Object;

namespace com.hhotatea.avatar_pose_library.editor
{
    [CustomEditor(typeof(AvatarPoseLibrary))]
    public sealed partial class AvatarPoseLibraryEditor : Editor
    {
        AvatarPoseLibrary Library => (AvatarPoseLibrary)target;
        AvatarPoseData Data => Library.data;
        internal readonly List<(PoseCategory group, PoseEntry pose)> rows = new();
        internal readonly HashSet<PoseEntry> selected = new();
        internal readonly Dictionary<int,PreviewService.Frame> images = new();
        readonly HashSet<PoseEntry> missing = new();
        readonly HashSet<PoseCategory> collapsed = new();
        internal FolderImport.Plan pending;
        internal PoseCategory current;
        internal PoseEntry detail;
        internal bool grid, advanced, groupOptions, split, automatic, batch;
        internal string query="", notice="", prefix=Strings.Pose;
        internal Vector2 scroll;
        internal int visible;
        Vector2 diffScroll;
        int anchor=-1, version;
        bool queued, resizing, dragging;
        internal Rect viewport;
        Vector2 pointer;
        double lastDrag;
        float height=354;
        int pressed=-1;
        readonly List<PoseEntry> visiblePoses=new();
        readonly HashSet<AnimationClip> deferred=new();
        readonly HashSet<PoseEntry> pendingAutoPoses=new();
        readonly HashSet<AnimationClip> pendingClips = new();
        internal double AutoCoalesceUntil { get; private set; }
        double autoDeadline;
        const double MaxAutoWaitSeconds = 0.2;
        const double AutoCoalesceWindowSeconds=0.05;
        Vector2 savedScroll;
        string lastQuery="";
        PoseCategory focus;
        string[] rememberedIds=Array.Empty<string>();
        AnimationClip[] remembered=Array.Empty<AnimationClip>();
        string[] differences;
        float speed=1;
        const string DragKey="APL.Selected";
        static string Name(PoseEntry p)=>p.GetDisplayName(p.animationClip ? p.animationClip.name : Strings.NoClip);
        static readonly string[] Toggles = {
            "enableHeightParam","enableSpeedParam","enableMirrorParam","enableTrackingParam","enableDeepSync",
            "enablePoseSpace","enableUseCache","enableLocomotionAnimator","enableFxAnimator"
        };
        static Dictionary<string,string> Labels => Strings.Labels;

        void OnEnable()
        {
            automatic=EditorPrefs.GetBool(AplText.Pref+"auto",false);
            grid=EditorPrefs.GetBool(AplText.Pref+"grid",false);
            height=EditorPrefs.GetFloat(AplText.Pref+"height",354);
            Undo.undoRedoPerformed += ResetView;
            var avatar = Library ? Library.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            PreviewService.AttachInspector(this, avatar ? avatar.gameObject : null);
            Reindex();
        }
        void OnDisable()
        {
            Undo.undoRedoPerformed -= ResetView;
            EditorApplication.update -= PumpCoalescedPreview;
            pendingClips.Clear();
            pendingAutoPoses.Clear();
            queued=false;
            PreviewService.DetachInspector(this);
            version++;
        }

        internal void QueuePreview(IEnumerable<PoseEntry> poses)
            => QueuePreview(poses, EditorApplication.timeSinceStartup);

        internal void QueuePreview(IEnumerable<PoseEntry> poses, double now)
        {
            if (poses == null) return;
            bool added = false;
            foreach (var p in poses)
            {
                if (p == null || !p.animationClip) continue;
                pendingAutoPoses.Add(p);
                added |= pendingClips.Add(p.animationClip);
            }
            if (!added) return;
            if (!queued) autoDeadline = now + MaxAutoWaitSeconds;
            AutoCoalesceUntil = Math.Min(autoDeadline, now + AutoCoalesceWindowSeconds);
            if (!queued)
            {
                queued = true;
                EditorApplication.update -= PumpCoalescedPreview;
                EditorApplication.update += PumpCoalescedPreview;
            }
        }

        internal void FlushPendingPreviews(bool progress = false)
        {
            EditorApplication.update -= PumpCoalescedPreview;
            if (pendingAutoPoses.Count == 0)
            {
                queued = false;
                return;
            }
            var batchPoses = pendingAutoPoses.ToArray();
            pendingClips.Clear();
            pendingAutoPoses.Clear();
            queued = false;
            if (!this || !target) return;
            if (AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode) return;
            AplLog.Begin(Library);
            try
            {
                if (automatic || deferred.Count > 0) Generate(batchPoses, false, progress);
            }
            catch (OperationCanceledException) { notice = Strings.Cancelled; }
            catch (Exception e)
            {
                automatic = false;
                deferred.Clear();
                AplLog.Failure(e, Library);
                notice = e.Message;
            }
            Repaint();
        }

        void PumpCoalescedPreview()
        {
            if (!this || !target)
            {
                EditorApplication.update -= PumpCoalescedPreview;
                pendingClips.Clear();
                pendingAutoPoses.Clear();
                queued = false;
                return;
            }
            if (PreviewService.Blocked || EditorApplication.timeSinceStartup < AutoCoalesceUntil) return;
            FlushPendingPreviews(progress: true);
        }
        void ResetView()
        {
            if (!this || !target) return;
            selected.Clear();
            if(Data!=null) for(int i=0;i<remembered.Length;i++)
            {
                var pose=Data.categories.SelectMany(g=>g.poses).FirstOrDefault(p=>!string.IsNullOrEmpty(rememberedIds[i])?p.localId==rememberedIds[i]:p.animationClip==remembered[i] && !selected.Contains(p));
                if(pose!=null) selected.Add(pose);
            }
            missing.Clear();
            pending=null;
            Reindex();
            Repaint();
        }
        internal void Reindex()
        {
            version++;
            var oldAnchor=anchor>=0 && anchor<rows.Count?rows[anchor].pose:null;
            rows.Clear();
            if(lastQuery=="" && query!="") savedScroll=scroll;
            if(lastQuery!="" && query=="") scroll=savedScroll;
            lastQuery=query;
            if (Data?.categories==null) return;
            var remaining=new HashSet<PoseEntry>(Data.categories.SelectMany(g=>g.poses));
            selected.IntersectWith(remaining);
            rememberedIds=selected.Select(p=>p.localId).ToArray();
            remembered=selected.Select(p=>p.animationClip).ToArray();
            detail=selected.Count==1?selected.First():null;
            if(detail!=null) current=Data.categories.First(g=>g.poses.Contains(detail));
            if (!Data.categories.Contains(current)) current=Data.categories.FirstOrDefault();
            foreach (var group in Data.categories)
            {
                bool all = query.Length==0 || Contains(group.name);
                rows.Add((group,null));
                int start=rows.Count;
                if (!collapsed.Contains(group) || query.Length>0)
                    foreach (var pose in group.poses)
                        if (all || Contains(Name(pose)) || (pose.animationClip && Contains(pose.animationClip.name)))
                            rows.Add((group,pose));
                if (!all && rows.Count==start) rows.RemoveAt(start-1);
            }
            anchor=oldAnchor==null?-1:rows.FindIndex(r=>r.pose==oldAnchor);
            bool Contains(string value)=>value?.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        }

        void Later(Action work)
        {
            EditorApplication.delayCall += () => {
                if (!this || !target) return;
                AplLog.Begin(Library);
                try { work(); }
                catch (OperationCanceledException) { notice=Strings.Cancelled; }
                catch (Exception e) { AplLog.Failure(e,Library); notice=e.Message; }
                Repaint();
            };
        }
        void Edit(Action change)
        {
            FolderImport.Edit(Library,change);
            pending=null;
            Reindex();
            Repaint();
        }

        internal void Sync(bool join)
        {
            var others=Library.GetComponentMember().Where(x=>x!=Library).ToArray();
            if (others.Length==0) return;
            var from=join ? others[0] : Library;
            foreach (var to in join ? new[]{Library} : others)
                FolderImport.Edit(to,()=>{
                    foreach (var key in Toggles)
                    {
                        var field=typeof(AvatarPoseData).GetField(key);
                        field.SetValue(to.data,field.GetValue(from.data));
                    }
                });
        }

        internal void Select(int index,bool range,bool toggle)
        {
            if (!toggle && !range) selected.Clear();
            if (range && anchor>=0)
            {
                for(int i=Math.Min(anchor,index);i<=Math.Max(anchor,index);i++)
                    if(rows[i].pose!=null) selected.Add(rows[i].pose);
            }
            else
            {
                var p=rows[index].pose;
                if (!toggle || !selected.Remove(p)) selected.Add(p);
                anchor=index;
            }
            rememberedIds=selected.Select(p=>p.localId).ToArray();
            remembered=selected.Select(p=>p.animationClip).ToArray();
            current=rows[index].group;
            detail=selected.Count==1?selected.First():null;
        }

        internal void ChangeSelection(Action<PoseEntry,int> apply)
        {
            int i=0;
            Edit(()=>{
                foreach(var group in Data.categories)
                    foreach(var pose in group.poses)
                        if(selected.Contains(pose)) apply(pose,++i);
            });
        }
        internal void Move(PoseCategory dest,PoseEntry before)
        {
            if (before!=null && selected.Contains(before)) return;
            Edit(()=>{
                var moving=Data.categories.SelectMany(g=>g.poses).Where(selected.Contains).ToArray();
                foreach(var group in Data.categories) group.poses.RemoveAll(selected.Contains);
                dest.poses.InsertRange(before==null ? dest.poses.Count : dest.poses.IndexOf(before),moving);
            });
        }
        internal void DeleteSelection()=>Edit(()=>{
            foreach(var group in Data.categories) group.poses.RemoveAll(selected.Contains);
        });

        internal void Receive(Object[] items, PoseCategory dest, bool sync)
        {
            var plan=FolderImport.Scan(items,dest,split);
            if(sync)
            {
                pending=plan;
                ShowDifferences();
                diffScroll=Vector2.zero;
                return;
            }
            plan.Apply(Library);
            notice=plan.Summary;
            query="";
            if (dest!=null) collapsed.Remove(dest);
            if(plan.Added>0) focus=dest??plan.groups.First();
            pending=null;
            Reindex();
            if(automatic && plan.Added>0) QueuePreview(plan.Entries);
        }
        internal void ShowDifferences() => differences=pending.Entries.Select(p=>"＋  "+Name(p))
            .Concat(pending.missing.Select(p=>AplText.Get("Keep",Name(p)))).ToArray();

        internal void Confirm()
        {
            missing.RemoveWhere(p=>pending.destination.poses.Contains(p));
            missing.UnionWith(pending.missing);
            pending.Apply(Library);
            notice=AplText.Get("Kept",pending.Summary,pending.missing.Count);
            pending=null;
            Reindex();
        }
        void Folder(PoseCategory dest)
        {
            string path=EditorUtility.OpenFolderPanel(Strings.ChooseFolder,Application.dataPath,"");
            if(string.IsNullOrEmpty(path)) return;
            var relative=FileUtil.GetProjectRelativePath(path);
            if(!AssetDatabase.IsValidFolder(relative)) { notice=Strings.InvalidFolder;return; }
            Receive(new[]{AssetDatabase.LoadMainAssetAtPath(relative)},dest,dest!=null);
        }
        void Drop(Rect rect,PoseCategory group,PoseEntry before=null)
        {
            var e=Event.current;
            if(!rect.Contains(e.mousePosition) || (e.type!=EventType.DragUpdated && e.type!=EventType.DragPerform)) return;
            bool move=ReferenceEquals(DragAndDrop.GetGenericData(DragKey),this);
            if(move && group==null) return;
            DragAndDrop.visualMode=move?DragAndDropVisualMode.Move:DragAndDropVisualMode.Copy;
            if(e.type==EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                var items=DragAndDrop.objectReferences;
                Later(()=>{if(move) Move(group,before); else Receive(items,group,false);});
            }
            e.Use();
        }

        internal void Generate(IEnumerable<PoseEntry> poses,bool force=false,bool progress=true)
        {
            var avatar=Library.GetComponentInParent<VRCAvatarDescriptor>(true);
            if(!avatar || EditorUtility.IsPersistent(avatar)) { notice=Strings.SceneOnly; return; }
            var clips=poses.Where(p=>p?.animationClip).Select(p=>p.animationClip).Distinct().ToArray();
            bool limited=clips.Length>PreviewService.Capacity;
            if(limited)
            {
                deferred.UnionWith(clips);
                clips=visiblePoses.Concat(selected).Select(p=>p.animationClip).Where(c=>c && deferred.Contains(c))
                    .Distinct().Take(PreviewService.Capacity).ToArray();
            }
            var lens=DynamicVariables.GetCameraSettings(Data);
            if(force) { PreviewService.Clear(); images.Clear(); }
            try
            {
                for(int offset=0;offset<clips.Length;offset+=PreviewService.PageSize)
                {
                    var page=clips.Skip(offset).Take(PreviewService.PageSize).ToArray();
                    var result=PreviewService.RenderFrames(avatar,lens,page,i=>progress &&
                        EditorUtility.DisplayCancelableProgressBar(Strings.Generate,i+offset==0?Strings.Preparing:
                            Strings.Progress(offset+i+1,clips.Length),(float)(offset+i)/clips.Length));
                    for(int j=0;j<page.Length;j++) images[page[j].GetInstanceID()]=result[j];
                }
                deferred.ExceptWith(clips);
                notice=limited||deferred.Count>0?Strings.Deferred:clips.Length==0?Strings.EmptyClips:Strings.Processed(clips.Length);
            }
            catch(OperationCanceledException) { notice=Strings.Cancelled; }
            finally { if(progress) EditorUtility.ClearProgressBar(); }
        }

        readonly List<(int start,int count,float y,float height)> lines=new();
        int columns,layoutVersion=-1;
        bool layoutGrid;
        float total;
        internal static float ButtonWidth(string title,GUIStyle style=null) =>
            Mathf.Ceil((style??EditorStyles.miniButton).CalcSize(new GUIContent(title)).x)+10;

        const float HeaderHeight=30, GroupGap=8, RowIndent=14;
        static Color HeaderColor => EditorGUIUtility.isProSkin ?
            new Color(.31f,.31f,.31f) : new Color(.66f,.66f,.66f);

        void GroupHeader(Rect rect,PoseCategory group,bool dropping)
        {
            EditorGUI.DrawRect(rect,dropping?new Color(.21f,.49f,.72f):HeaderColor);
            float sync=ButtonWidth(Strings.Sync), options=ButtonWidth(Strings.Group);
            var right=new Rect(rect.xMax-sync-3,rect.y+3,sync,rect.height-6);
            var left=new Rect(right.x-options-3,right.y,options,right.height);
            var label=new Rect(rect.x+4,rect.y+4,left.x-rect.x-8,EditorGUIUtility.singleLineHeight);
            bool open=!collapsed.Contains(group);
            var style=new GUIStyle(EditorStyles.foldout){fontStyle=FontStyle.Bold,clipping=TextClipping.Clip};
            if(EditorGUI.Foldout(label,open,new GUIContent(group.name+"  ·  "+group.poses.Count,group.name),true,style)!=open)
                Later(()=>{if(!collapsed.Remove(group))collapsed.Add(group);Reindex();});
            if(GUI.Button(left,Strings.Group,EditorStyles.miniButton))
                {current=group;groupOptions=true;Repaint();}
            if(GUI.Button(right,Strings.Sync,EditorStyles.miniButton)) Later(()=>Folder(group));
        }

        void LayoutRows(int cols)
        {
            if(cols==columns && layoutVersion==version && layoutGrid==grid) return;
            layoutGrid=grid;
            layoutVersion=version;
            columns=cols;
            lines.Clear();
            total=0;
            for(int i=0;i<rows.Count;)
            {
                bool header=rows[i].pose==null;
                int n=1;
                if (!header) while(n<cols && i+n<rows.Count && rows[i+n].pose!=null) n++;
                if(header && i>0) total+=GroupGap;
                float h=header?HeaderHeight:grid?130:54;
                lines.Add((i,n,total,h));
                total+=h;
                i+=n;
            }
        }

        void Browser()
        {
            var area=GUILayoutUtility.GetRect(10,height,GUILayout.ExpandWidth(true));
            var handle=GUILayoutUtility.GetRect(10,9,GUILayout.ExpandWidth(true));
            if(Event.current.type==EventType.Layout) return;
            viewport=area;
            EditorGUI.DrawRect(new Rect(handle.center.x-28,handle.y+3,56,3),Color.gray);
            EditorGUIUtility.AddCursorRect(handle,MouseCursor.ResizeVertical);
            var input=Event.current;
            if(input.type==EventType.MouseDown && handle.Contains(input.mousePosition)) { resizing=true;input.Use(); }
            if(resizing && input.type==EventType.MouseDrag) {height=Mathf.Clamp(height+input.delta.y,144,1200);input.Use();Repaint();}
            if(input.rawType==EventType.MouseUp && resizing){resizing=false;EditorPrefs.SetFloat(AplText.Pref+"height",height);}
            visiblePoses.Clear();
            float width=area.width-17;
            LayoutRows(grid?Math.Max(1,(int)(width/114)):1);
            if(focus!=null)
            {
                scroll.y=lines.FirstOrDefault(l=>rows[l.start].group==focus).y;
                focus=null;
            }
            if(input.isMouse) pointer=input.mousePosition;
            if(dragging && input.type==EventType.Repaint)
            {
                double now=EditorApplication.timeSinceStartup;
                float step=360*Mathf.Min(.05f,(float)(now-lastDrag));
                lastDrag=now;
                int direction=pointer.y<area.y+22?-1:pointer.y>area.yMax-22?1:0;
                scroll.y=Mathf.Clamp(scroll.y+step*direction,0,Mathf.Max(0,total-area.height));
                if(direction!=0) Repaint();
            }
            Rect insertion=default;
            var cursor=pointer-area.position+scroll;
            scroll=GUI.BeginScrollView(area,scroll,new Rect(0,0,width,total),false,true);
            visible=0;
            var todo=new List<PoseEntry>();
            var avatar=Library.GetComponentInParent<VRCAvatarDescriptor>(true);
            string lens=avatar ? JsonUtility.ToJson(DynamicVariables.GetCameraSettings(Data)) : "";
            int lo=0,hi=lines.Count;
            while(lo<hi)
            {
                int mid=(lo+hi)/2;
                if(lines[mid].y+lines[mid].height<=scroll.y) lo=mid+1;
                else hi=mid;
            }
            var pinned=lo<lines.Count && rows[lines[lo].start].pose!=null && !dragging
                ? rows[lines[lo].start].group : null;
            float pinnedHeight=22;
            for(int k=lo;k<lines.Count && lines[k].y<scroll.y+area.height;k++)
            {
                var line=lines[k];
                if(pinned!=null && rows[line.start].pose==null)
                    pinnedHeight=Mathf.Min(pinnedHeight,line.y-scroll.y);
                for(int j=0;j<line.count;j++)
                {
                    int i=line.start+j;
                    var (g,p)=rows[i];
                    var rect=new Rect(j*width/columns,line.y,p==null?width:width/columns,line.height-2);
                    if(!grid && p!=null) rect.xMin+=RowIndent;
                    if(dragging && rect.Contains(cursor))
                    {
                        EditorGUI.DrawRect(rect,new Color(.21f,.55f,.93f,.35f));
                        insertion=p==null?new Rect(0,rect.yMax-3,width,3):
                            grid?new Rect(rect.x,rect.y,3,rect.height):new Rect(0,rect.y,width,3);
                    }
                    if(dragging && input.type==EventType.MouseUp && rect.Contains(input.mousePosition))
                    {
                        dragging=false;pressed=-1;
                        Move(g,p);
                        input.Use();
                        GUI.EndScrollView();
                        Repaint();
                        return;
                    }
                    if(pinned!=null && p!=null && rect.y<scroll.y+pinnedHeight &&
                        input.isMouse && input.mousePosition.y<scroll.y+pinnedHeight) continue;
                    Drop(rect,g,p);
                    if(p==null)
                    {
                        GroupHeader(rect,g,dragging && rect.Contains(cursor));
                        continue;
                    }
                    visible++;
                    visiblePoses.Add(p);
                    bool known=images.TryGetValue(p.animationClip ? p.animationClip.GetInstanceID():0,out var frame);
                    if((!known || PreviewService.Stale(frame)) && avatar && PreviewService.TryBorrow(avatar.gameObject,lens,p.animationClip,out var borrowed))
                    {
                        images[p.animationClip.GetInstanceID()]=frame=borrowed;
                        known=true;
                    }
                    string state=!p.animationClip?Strings.NoClip:missing.Contains(p)?Strings.Missing:
                        !known?Strings.Waiting:!frame.Image?(frame.Warning==null?Strings.Waiting:Strings.Failed):
                        PreviewService.Stale(frame)?Strings.Stale:frame.Warning!=null?Strings.Warning:Strings.Ready;
                    if((automatic || deferred.Contains(p.animationClip)) && avatar && !EditorUtility.IsPersistent(avatar) && p.animationClip && (state==Strings.Waiting || (automatic && state==Strings.Stale))) todo.Add(p);
                    if(!dragging && rect.Contains(cursor)) EditorGUI.DrawRect(rect,new Color(.5f,.5f,.5f,.18f));
                    if(selected.Contains(p)) EditorGUI.DrawRect(rect,new Color(.17f,.53f,.87f,.38f));
                    else if(i%2==0) EditorGUI.DrawRect(rect,new Color(.5f,.5f,.5f,.09f));
                    float size=grid?82:46;
                    var tile=new Rect(rect.x+(grid?(rect.width-size)/2:4),rect.y+3,size,size);
                    EditorGUI.DrawRect(tile,new Color(.48f,.48f,.48f,.18f));
                    var texture=frame.Image?frame.Image:!p.autoThumbnail?LegacyIcon.Display(p.thumbnail):null;
                    if(texture) GUI.DrawTexture(tile,texture,ScaleMode.ScaleToFit);
                    else GUI.DrawTexture(tile,DynamicVariables.Settings.Menu.pose.thumbnail,ScaleMode.ScaleToFit);
                    float locate=ButtonWidth(Strings.Locate);
                    var text=new Rect(rect.x+(grid?6:58),rect.y+(grid?86:6),rect.width-(grid?12:62+locate),20);
                    string title=(selected.Contains(p)?"✓ ":"")+Name(p);
                    GUI.Label(text,new GUIContent(title,title),grid?new GUIStyle(EditorStyles.boldLabel){alignment=TextAnchor.MiddleCenter}:EditorStyles.boldLabel);
                    text.y+=19;
                    GUI.Label(text,new GUIContent(state,frame.Warning==null?null:EditorGUIUtility.IconContent(frame.Image?"console.warnicon.sml":"console.erroricon.sml").image,frame.Warning??state),grid?new GUIStyle(EditorStyles.label){alignment=TextAnchor.MiddleCenter}:EditorStyles.label);
                    if(!grid && GUI.Button(new Rect(rect.xMax-locate-1,rect.y+11,locate,26),Strings.Locate,EditorStyles.miniButton))
                        EditorGUIUtility.PingObject(p.animationClip);
                    var e=Event.current;
                    if(!rect.Contains(e.mousePosition)) continue;
                    if(e.type==EventType.MouseDown && e.button==0)
                    {
                        pressed=i;
                        dragging=false;
                        if(!selected.Contains(p) || e.shift || e.control || e.command) Select(i,e.shift,e.control||e.command);
                        e.Use();
                        Repaint();
                    }
                    if(e.type==EventType.MouseUp && pressed==i)
                    {
                        if(!dragging && !e.shift && !e.control && !e.command) Select(i,false,false);
                        pressed=-1;
                        e.Use();
                        Repaint();
                    }
                    if(e.type==EventType.MouseDrag && pressed>=0 && !dragging)
                    {
                        dragging=true;
                        Repaint();
                        e.Use();
                    }
                }
            }
            if(pinned!=null && pinnedHeight>=EditorGUIUtility.singleLineHeight)
            {
                var strip=new Rect(0,scroll.y,width,pinnedHeight);
                EditorGUI.DrawRect(strip,HeaderColor);
                strip.xMin+=RowIndent;
                GUI.Label(strip,pinned.name,EditorStyles.boldLabel);
            }
            if(dragging && insertion.width>0) EditorGUI.DrawRect(insertion,new Color(.28f,.7f,1));
            GUI.EndScrollView();
            if(dragging)
                GUI.Box(new Rect(area.xMax-145,pointer.y>area.center.y?area.y+4:area.yMax-27,125,22),AplText.Get("AvatarPoseLibraryEditor1", selected.Count),EditorStyles.helpBox);
            if(input.rawType==EventType.MouseUp) {dragging=false;pressed=-1;}
            if(todo.Count>0 && !AnimationMode.InAnimationMode() && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                QueuePreview(todo);
            }
        }

        void Fields(SerializedProperty parent,params string[] keys)
        {
            foreach(var key in keys)
            {
                var prop=parent.FindPropertyRelative(key);
                if(key=="name") EditorGUILayout.DelayedTextField(prop,new GUIContent(Labels[key]));
                else if(key=="thumbnail" && !prop.objectReferenceValue && LegacyIcon.Display(parent.propertyPath=="data"?Data.thumbnail:
                    parent.propertyPath.Contains(".poses.")?detail.thumbnail:current.thumbnail) is Texture2D mapped && mapped)
                {
                    EditorGUI.BeginChangeCheck();
                    var next=EditorGUILayout.ObjectField(Labels[key],mapped,typeof(Texture2D),false);
                    if(EditorGUI.EndChangeCheck()) prop.objectReferenceValue=next;
                }
                else if(key=="writeDefaultType")
                {
                    int value=EditorGUILayout.Popup(Labels[key],prop.enumValueIndex,new[]{Strings.Match,Strings.On,Strings.Off});
                    if(value!=prop.enumValueIndex) prop.enumValueIndex=value;
                }
                else EditorGUILayout.PropertyField(prop,new GUIContent(Labels[key]));
            }
        }
        void Settings()
        {
            serializedObject.Update();
            var lib=serializedObject.FindProperty("data");
            bool join=false, sync=false;
            if(!advanced)
            {
                EditorGUI.BeginChangeCheck();
                Fields(lib,"name");
                join=EditorGUI.EndChangeCheck();
            }
            else
            {
                void Section(string key)
                {
                    GUILayout.Space(6);
                    GUILayout.Label(AplText.Get(key),EditorStyles.boldLabel);
                }
                Section("MenuSection");
                Fields(lib,"thumbnail","target","settings");
                MenuOptions(lib);
                Section("SyncSection");
                Fields(lib,"parameterOverride");
                EditorGUI.BeginChangeCheck();
                foreach(var toggle in Toggles)
                {
                    if(toggle=="enableLocomotionAnimator") Section("AnimationSection");
                    Fields(lib,toggle);
                    if(toggle=="enableDeepSync")
                        EditorGUILayout.HelpBox(AplText.Get("DeepHint"),MessageType.None);
                }
                sync=EditorGUI.EndChangeCheck();
                Fields(lib,"writeDefaultType","enableAutoResetAnim","suppressAdditiveAnimator");
                PresetOptions();
                Section("DiagnosticsSection");
                DiagnosticOptions();
            }
            int undo=Undo.GetCurrentGroup();
            if(serializedObject.ApplyModifiedProperties())
            {
                FolderImport.Edit(Library,()=>{});
                if(join || sync) Sync(join);
                Undo.CollapseUndoOperations(undo);
                images.Clear();
            }
        }
        void Detail()
        {
            if(current==null || (!groupOptions && detail==null)) return;
            serializedObject.Update();
            var groups=serializedObject.FindProperty("data.categories");
            int index=Data.categories.IndexOf(current);
            if(index<0) return;
            var group=groups.GetArrayElementAtIndex(index);
            if(groupOptions)
            {
                EditorGUILayout.LabelField(Strings.Group,EditorStyles.boldLabel);
                Fields(group,"name","thumbnail","target");
                if(GUILayout.Button(Strings.GenerateGroup)) Later(()=>Generate(current.poses));
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(Strings.Up) && index>0) Later(()=>Edit(()=>Data.categories.Reverse(index-1,2)));
                if(GUILayout.Button(Strings.Down) && index+1<Data.categories.Count) Later(()=>Edit(()=>Data.categories.Reverse(index,2)));
                if(GUILayout.Button(Strings.DeleteGroup)) Later(()=>{if(EditorUtility.DisplayDialog(Strings.DeleteGroup,current.name,Strings.Delete,Strings.Cancel)) Edit(()=>Data.categories.Remove(current));});
                if(GUILayout.Button(Strings.Done)) groupOptions=false;
                GUILayout.EndHorizontal();
            }
            int pos=current.poses.IndexOf(detail);
            if(detail!=null && pos>=0)
            {
                var item=group.FindPropertyRelative("poses").GetArrayElementAtIndex(pos);
                EditorGUILayout.LabelField(Strings.Details,EditorStyles.boldLabel);
                if(detail.animationClip && images.TryGetValue(detail.animationClip.GetInstanceID(),out var status) && status.Warning!=null)
                    EditorGUILayout.HelpBox(status.Warning,status.Image?MessageType.Warning:MessageType.Error);
                Fields(item,"name","animationClip","autoThumbnail","thumbnail");
                EditorGUILayout.HelpBox(AplText.Get("IconHint"),MessageType.None);
                if(detail.animationClip && images.TryGetValue(detail.animationClip.GetInstanceID(),out var frame) && frame.Image &&
                    GUILayout.Button(AplText.Get("SaveIcon")))
                {
                    var path=EditorUtility.SaveFilePanelInProject(AplText.Get("SaveIcon"),"Pose","png",AplText.Get("SavePath"));
                    var pose=detail;
                    if(path!="")Later(()=>SaveIcon(Library,pose,frame.Image,path));
                }
                var tracking=item.FindPropertyRelative("tracking");
                Fields(tracking,"loop","motionSpeed");
                Fields(item,"beforeAnimationClip","afterAnimationClip","audioClip","target");
                EditorGUILayout.LabelField(Strings.Tracking,EditorStyles.boldLabel);
                Fields(tracking,"head","arm","foot","finger","locomotion","fx");
                if(GUILayout.Button(Strings.LocateClip)) EditorGUIUtility.PingObject(detail.animationClip);
            }
            if(serializedObject.ApplyModifiedProperties()) { FolderImport.Edit(Library,()=>{}); if(query.Length>0) Later(Reindex); }
        }

        void Batch()
        {
            if(selected.Count==0) return;
            GUILayout.BeginHorizontal();
            GUILayout.Label(Strings.Selected(selected.Count));
            if(GUILayout.Button(Strings.Batch)) batch=!batch;
            if(GUILayout.Button(Strings.Delete)) Later(DeleteSelection);
            if(GUILayout.Button(Strings.Deselect)) Later(()=>{selected.Clear();remembered=Array.Empty<AnimationClip>();detail=null;});
            GUILayout.EndHorizontal();
            if(!batch)return;
            GUILayout.BeginHorizontal();
            prefix=EditorGUILayout.TextField(prefix,GUILayout.MinWidth(36));
            if(GUILayout.Button(Strings.Rename)) Later(()=>ChangeSelection((p,i)=>p.name=prefix+i.ToString("00")));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            speed=EditorGUILayout.FloatField(speed,GUILayout.MinWidth(36));
            if(GUILayout.Button(Strings.SetSpeed)) Later(()=>ChangeSelection((p,i)=>p.tracking.motionSpeed=speed));
            GUILayout.EndHorizontal();
            foreach(string field in new[]{"loop","autoThumbnail","head","arm","foot","finger","locomotion","fx"})
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(Labels[field],EditorStyles.wordWrappedLabel,GUILayout.MinWidth(30),GUILayout.ExpandWidth(true));
                foreach(bool value in new[]{true,false})
                    if(GUILayout.Button(value?Strings.EnableAll:Strings.DisableAll,GUILayout.Width(ButtonWidth(value?Strings.EnableAll:Strings.DisableAll,GUI.skin.button))))
                        Later(()=>ChangeSelection((p,i)=>{
                            if(field=="autoThumbnail") p.autoThumbnail=value;
                            else typeof(TrackingSetting).GetField(field).SetValue(p.tracking,value);
                        }));
                GUILayout.EndHorizontal();
            }
        }

        public override void OnInspectorGUI()
        {
            float old=EditorGUIUtility.labelWidth;
            try { EditorGUIUtility.labelWidth=146; Draw(); }
            finally { EditorGUIUtility.labelWidth=old; }
        }
        void Draw()
        {
            DrawContent();
            var choice=PickLanguage(AplText.Choice,false);
            if(choice!=AplText.Choice){AplText.Choice=choice;issues=null;notice="";Repaint();}
        }
        void DrawContent()
        {
            if(!Library.isInitialized || Data==null)
            {
                EditorGUILayout.HelpBox(Strings.Welcome,MessageType.Info);
                if(GUILayout.Button(Strings.Initialize)) Edit(()=>{
                    Library.data??=new AvatarPoseData();
                    if(string.IsNullOrEmpty(Data.name) && Data.categories.Count==0 && !Data.thumbnail)
                    {
                        Data.name=DynamicVariables.Settings.Menu.main.title;
                        Data.thumbnail=DynamicVariables.Settings.Menu.main.thumbnail;
                    }
                    Library.isInitialized=true;
                });
                return;
            }
            GUILayout.BeginHorizontal();
            if(advanced)
            {
                if(GUILayout.Button(AplText.Get("Back"),EditorStyles.miniButton,GUILayout.Width(ButtonWidth(AplText.Get("Back")))))
                    Later(()=>advanced=false);
                GUILayout.Label(Strings.Advanced,EditorStyles.boldLabel);
                GUILayout.EndHorizontal();
                if(notice!="") EditorGUILayout.HelpBox(notice,MessageType.None);
                Settings();
                return;
            }
            GUILayout.Label(Strings.Title(Data.categories.Count),EditorStyles.boldLabel);
            if(GUILayout.Button(AplText.Get("Check"),EditorStyles.miniButton,GUILayout.Width(ButtonWidth(AplText.Get("Check")))))issues=BuildChecks.Scan(Library);
            if(GUILayout.Button(Strings.Advanced,EditorStyles.miniButton,GUILayout.Width(ButtonWidth(Strings.Advanced)))) Later(()=>advanced=true);
            GUILayout.EndHorizontal();

            Diagnostics();
            if(CollectionPanel()) return;
            Settings();
            var drop=EditorGUILayout.GetControlRect(false,40);
            GUI.Box(drop,GUIContent.none,EditorStyles.helpBox);
            GUI.Label(drop,Strings.Drop,new GUIStyle(EditorStyles.boldLabel){alignment=TextAnchor.MiddleCenter});
            Drop(drop,null);
            split=GUILayout.Toggle(split,Strings.Split);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Strings.Pick)) Later(()=>Folder(null));
            if(GUILayout.Button(Strings.CreateGroup)) Later(()=>Edit(()=>Data.categories.Add(new PoseCategory{name=Strings.NewGroup})));
            GUILayout.EndHorizontal();
            if(notice!="") EditorGUILayout.HelpBox(notice,MessageType.None);
            if(pending!=null)
            {
                EditorGUILayout.LabelField(AplText.Get("SyncTitle",pending.destination.name),EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(Strings.Changes(pending.Added,pending.missing.Count),MessageType.Info);
                diffScroll=EditorGUILayout.BeginScrollView(diffScroll,GUILayout.Height(90));
                foreach(string line in differences) GUILayout.Label(line);
                EditorGUILayout.EndScrollView();
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(Strings.Cancel)) pending=null;
                if(GUILayout.Button(Strings.Append)) Later(Confirm);
                GUILayout.EndHorizontal();
                return;
            }
            if(Data.categories.Count==0) return;
            GUILayout.Space(4);
            if(GUILayout.Button(Strings.Generate)) Later(()=>Generate(selected.Count>0?selected:rows.Select(r=>r.pose)));
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Strings.Refresh)) Later(()=>Generate(rows.Select(r=>r.pose),true));
            if(GUILayout.Button(Strings.Clear)) { PreviewService.Clear(); images.Clear();deferred.Clear();notice=""; }
            GUILayout.EndHorizontal();
            var auto=GUILayout.Toggle(automatic,Strings.Auto,new GUIStyle(EditorStyles.toggle){wordWrap=true});
            if(auto!=automatic)EditorPrefs.SetBool(AplText.Pref+"auto",automatic=auto);
            if(AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox(Strings.Playing,MessageType.Info);
            GUILayout.BeginHorizontal();
            string next=EditorGUILayout.TextField(query,EditorStyles.toolbarSearchField,GUILayout.MinWidth(40));
            if(next!=query) { query=next; Later(Reindex); }
            var nextGrid=GUILayout.Toolbar(grid?1:0,new[]{Strings.List,Strings.Grid},GUILayout.Width(2*Mathf.Max(ButtonWidth(Strings.List,GUI.skin.button),ButtonWidth(Strings.Grid,GUI.skin.button))))==1;
            if(nextGrid!=grid)EditorPrefs.SetBool(AplText.Pref+"grid",grid=nextGrid);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Strings.SelectAll)) Later(()=>{selected.UnionWith(rows.Where(r=>r.pose!=null).Select(r=>r.pose));detail=null;});
            if(GUILayout.Button(Strings.Expand)) Later(()=>{collapsed.Clear();Reindex();});
            if(GUILayout.Button(Strings.Collapse)) Later(()=>{collapsed.UnionWith(Data.categories);Reindex();});
            GUILayout.EndHorizontal();
            if(rows.Count==0) GUILayout.Label(Strings.NoResults);
            else Browser();
            Batch();
            Detail();
            EditorGUILayout.HelpBox(Strings.Hint,MessageType.None);
        }
    }
}
