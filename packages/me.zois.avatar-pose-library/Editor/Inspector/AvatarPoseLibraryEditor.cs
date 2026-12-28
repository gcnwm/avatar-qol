using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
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
        internal bool advanced, groupOptions, split, automatic;
        internal string query="", notice="", prefix;
        internal Vector2 scroll;
        internal int visible;
        Vector2 diffScroll;
        int anchor=-1, version;
        bool queued;
        internal Rect viewport;
        SearchField search;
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
        static string Name(PoseEntry p)=>p.GetDisplayName(p.animationClip ? p.animationClip.name : Strings.NoClip);
        static readonly string[] Toggles = {
            "enableHeightParam","enableSpeedParam","enableMirrorParam","enableTrackingParam","enableDeepSync",
            "enablePoseSpace","enableUseCache","enableLocomotionAnimator","enableFxAnimator"
        };
        static Dictionary<string,string> Labels => Strings.Labels;

        void OnEnable()
        {
            automatic=EditorPrefs.GetBool(AplText.Pref+"auto",false);
            zoom=EditorPrefs.GetFloat(AplText.Pref+"zoom",.4f);
            height=EditorPrefs.GetFloat(AplText.Pref+"height",420);
            search=new SearchField();
            prefix??=Strings.Pose;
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
            var oldCursor=cursor>=0 && cursor<rows.Count?rows[cursor].pose:null;
            rows.Clear();
            if(lastQuery=="" && query!="") savedScroll=scroll;
            if(lastQuery!="" && query=="") scroll=savedScroll;
            lastQuery=query;
            if (Data?.categories==null) return;
            var remaining=new HashSet<PoseEntry>(Data.categories.SelectMany(g=>g.poses));
            selected.IntersectWith(remaining);
            Remember();
            if(detail!=null) current=Data.categories.First(g=>g.poses.Contains(detail));
            if (!Data.categories.Contains(current)) {current=Data.categories.FirstOrDefault();groupOptions=false;}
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
            cursor=oldCursor==null?-1:rows.FindIndex(r=>r.pose==oldCursor);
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
            notice="";
            if (!toggle) selected.Clear();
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
            cursor=index;
            groupOptions=false;
            current=rows[index].group;
            Remember();
        }

        void Remember()
        {
            rememberedIds=selected.Select(p=>p.localId).ToArray();
            remembered=selected.Select(p=>p.animationClip).ToArray();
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
                else EditorGUILayout.PropertyField(prop,new GUIContent(Labels[key],key=="autoThumbnail"?AplText.Get("IconHint"):""));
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
                void Heading(string key)
                {
                    GUILayout.Space(6);
                    GUILayout.Label(AplText.Get(key),EditorStyles.boldLabel);
                }
                Heading("MenuSection");
                Fields(lib,"thumbnail","target","settings");
                MenuOptions(lib);
                Heading("SyncSection");
                Fields(lib,"parameterOverride");
                EditorGUI.BeginChangeCheck();
                foreach(var toggle in Toggles)
                {
                    if(toggle=="enableLocomotionAnimator") Heading("AnimationSection");
                    Fields(lib,toggle);
                    if(toggle=="enableDeepSync")
                        EditorGUILayout.HelpBox(AplText.Get("DeepHint"),MessageType.None);
                }
                sync=EditorGUI.EndChangeCheck();
                Fields(lib,"writeDefaultType","enableAutoResetAnim","suppressAdditiveAnimator");
                PresetOptions();
                Heading("DiagnosticsSection");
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
            if(current==null) return;
            int index=Data.categories.IndexOf(current);
            if(index<0) return;
            int pos=detail==null?-1:current.poses.IndexOf(detail);
            if(pos<0 && !groupOptions) return;
            serializedObject.Update();
            var group=serializedObject.FindProperty("data.categories").GetArrayElementAtIndex(index);
            if(pos<0) GroupDetail(group,index);
            else PoseDetail(group.FindPropertyRelative("poses").GetArrayElementAtIndex(pos));
            if(serializedObject.ApplyModifiedProperties()) { FolderImport.Edit(Library,()=>{}); if(query.Length>0) Later(Reindex); }
        }

        void GroupDetail(SerializedProperty group,int index)
        {
            var target=current;
            EditorGUILayout.LabelField(Strings.Group,EditorStyles.boldLabel);
            Fields(group,"name","thumbnail","target");
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Strings.GenerateGroup)) Later(()=>Generate(target.poses));
            if(GUILayout.Button(Strings.Sync,GUILayout.ExpandWidth(false))) Later(()=>Folder(target));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            using(new EditorGUI.DisabledScope(index==0))
                if(GUILayout.Button(Strings.Up)) Later(()=>MoveGroup(target,-1));
            using(new EditorGUI.DisabledScope(index+1>=Data.categories.Count))
                if(GUILayout.Button(Strings.Down)) Later(()=>MoveGroup(target,1));
            if(GUILayout.Button(Strings.DeleteGroup)) Later(()=>DeleteGroup(target));
            GUILayout.EndHorizontal();
        }

        void PoseDetail(SerializedProperty item)
        {
            float view=EditorGUIUtility.currentViewWidth, size=view<380?72:104;
            var pose=detail;
            var clip=pose.animationClip;
            PreviewService.Frame frame=default;
            if(clip) images.TryGetValue(clip.GetInstanceID(),out frame);
            EditorGUILayout.LabelField(Strings.Details,EditorStyles.boldLabel);
            if(frame.Warning!=null) EditorGUILayout.HelpBox(frame.Warning,frame.Image?MessageType.Warning:MessageType.Error);
            GUILayout.BeginHorizontal();
            var tile=GUILayoutUtility.GetRect(size,size,GUILayout.ExpandWidth(false));
            if(Event.current.type==EventType.Repaint)
            {
                Skin.Back.Draw(tile,false,false,false,false);
                Picture(tile,frame.Image?frame.Image:!pose.autoThumbnail?LegacyIcon.Display(pose.thumbnail):null);
            }
            GUILayout.Space(4);
            GUILayout.BeginVertical();
            float old=EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth=Mathf.Clamp((view-size-40)*.42f,92,130);
            Fields(item,"name","animationClip","autoThumbnail");
            if(!pose.autoThumbnail) Fields(item,"thumbnail");
            EditorGUIUtility.labelWidth=old;
            GUILayout.BeginHorizontal();
            using(new EditorGUI.DisabledScope(!clip))
                if(GUILayout.Button(Strings.LocateClip,EditorStyles.miniButton)) EditorGUIUtility.PingObject(clip);
            GUILayout.EndHorizontal();
            if(frame.Image && GUILayout.Button(new GUIContent(AplText.Get("SaveIcon"),AplText.Get("IconHint")),EditorStyles.miniButton))
            {
                var path=EditorUtility.SaveFilePanelInProject(AplText.Get("SaveIcon"),"Pose","png",AplText.Get("SavePath"));
                if(path!="")Later(()=>SaveIcon(Library,pose,frame.Image,path));
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            var tracking=item.FindPropertyRelative("tracking");
            Fields(tracking,"loop","motionSpeed");
            Fields(item,"beforeAnimationClip","afterAnimationClip","audioClip","target");
            if(!Section("tracking",Strings.Tracking)) return;
            EditorGUI.indentLevel++;
            Fields(tracking,"head","arm","foot","finger","locomotion","fx");
            EditorGUI.indentLevel--;
        }

        static bool Section(string key,string title)
        {
            bool open=SessionState.GetBool(AplText.Pref+key,false);
            bool next=EditorGUILayout.Foldout(open,title,true);
            if(next!=open) SessionState.SetBool(AplText.Pref+key,next);
            return next;
        }

        static readonly string[] Shared={"loop","autoThumbnail","head","arm","foot","finger","locomotion","fx"};
        static bool Read(PoseEntry pose,string field)=>field=="autoThumbnail"?pose.autoThumbnail:
            (bool)typeof(TrackingSetting).GetField(field).GetValue(pose.tracking);

        // Several poses: the same mixed-value fields Unity shows for several objects.
        void Batch()
        {
            if(selected.Count<2) return;
            GUILayout.BeginHorizontal();
            GUILayout.Label(Strings.Selected(selected.Count),EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if(GUILayout.Button(Strings.Deselect,EditorStyles.miniButton)) Later(Deselect);
            if(GUILayout.Button(Strings.Delete,EditorStyles.miniButton)) Later(DeleteSelection);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            prefix=EditorGUILayout.TextField(AplText.Get("Prefix"),prefix);
            if(GUILayout.Button(Strings.Rename,EditorStyles.miniButton,GUILayout.ExpandWidth(false)))
                Later(()=>ChangeSelection((p,i)=>p.name=prefix+i.ToString("00")));
            GUILayout.EndHorizontal();

            float first=selected.First().tracking.motionSpeed;
            EditorGUI.showMixedValue=selected.Any(p=>p.tracking.motionSpeed!=first);
            EditorGUI.BeginChangeCheck();
            float speed=EditorGUILayout.DelayedFloatField(Labels["motionSpeed"],first);
            if(EditorGUI.EndChangeCheck()) Later(()=>ChangeSelection((p,i)=>p.tracking.motionSpeed=speed));
            foreach(string field in Shared)
            {
                bool value=Read(selected.First(),field);
                EditorGUI.showMixedValue=selected.Any(p=>Read(p,field)!=value);
                EditorGUI.BeginChangeCheck();
                bool next=EditorGUILayout.Toggle(Labels[field],value);
                if(EditorGUI.EndChangeCheck())
                    Later(()=>ChangeSelection((p,i)=>{
                        if(field=="autoThumbnail") p.autoThumbnail=next;
                        else typeof(TrackingSetting).GetField(field).SetValue(p.tracking,next);
                    }));
            }
            EditorGUI.showMixedValue=false;
        }

        public override void OnInspectorGUI()
        {
            float old=EditorGUIUtility.labelWidth;
            try { EditorGUIUtility.labelWidth=Mathf.Clamp(EditorGUIUtility.currentViewWidth*.38f,110,220); DrawContent(); }
            finally { EditorGUIUtility.labelWidth=old; EditorGUI.showMixedValue=false; }
        }

        void Toolbar()
        {
            GUILayout.BeginHorizontal(EditorStyles.toolbar);
            var plus=EditorGUIUtility.IconContent("Toolbar Plus");
            var add=GUILayoutUtility.GetRect(plus,EditorStyles.toolbarDropDown,GUILayout.Width(34));
            if(EditorGUI.DropdownButton(add,plus,FocusType.Passive,EditorStyles.toolbarDropDown)) AddMenu().DropDown(add);
            bool some=selected.Count>1;
            var generate=new GUIContent(some?AplText.Get("GenerateSelected",selected.Count):Strings.Generate);
            if(GUILayout.Button(generate,EditorStyles.toolbarButton,GUILayout.ExpandWidth(false)))
                Later(()=>Generate(some?selected:rows.Select(r=>r.pose)));
            string next=search.OnToolbarGUI(query,GUILayout.MinWidth(40));
            if(next!=query) { query=next; Later(Reindex); }
            // The icon replaces the word when the search field would get too small.
            var settings=new GUIContent(Strings.Advanced);
            float used=EditorStyles.toolbarButton.CalcSize(generate).x+EditorStyles.toolbarButton.CalcSize(settings).x+34+24;
            if(EditorGUIUtility.currentViewWidth-used<110)
                settings=new GUIContent(EditorGUIUtility.IconContent("SettingsIcon").image,Strings.Advanced);
            if(GUILayout.Button(settings,EditorStyles.toolbarButton,GUILayout.ExpandWidth(false))) Later(()=>{advanced=true;notice="";});
            var dots=EditorGUIUtility.IconContent("_Menu");
            var more=GUILayoutUtility.GetRect(dots,EditorStyles.toolbarButton,GUILayout.Width(24));
            if(EditorGUI.DropdownButton(more,dots,FocusType.Passive,EditorStyles.toolbarButton)) MoreMenu().DropDown(more);
            GUILayout.EndHorizontal();
        }

        internal GenericMenu AddMenu()
        {
            var menu=new GenericMenu();
            Add(menu,Strings.CreateGroup,()=>Later(CreateGroup));
            Add(menu,Strings.Pick,()=>Later(()=>Folder(null)));
            Add(menu,Strings.Split,()=>split=!split,on:split);
            menu.AddSeparator("");
            Add(menu,AplText.Get("CollectionPanel3"),()=>Later(BeginApply));
            return menu;
        }

        internal GenericMenu MoreMenu()
        {
            var menu=new GenericMenu();
            bool any=Data.categories.Count>0;
            Add(menu,Strings.Auto,()=>EditorPrefs.SetBool(AplText.Pref+"auto",automatic=!automatic),on:automatic);
            Add(menu,Strings.Refresh,()=>Later(()=>Generate(rows.Select(r=>r.pose),true)),any);
            Add(menu,Strings.Clear,()=>{PreviewService.Clear();images.Clear();deferred.Clear();notice="";Repaint();});
            menu.AddSeparator("");
            Add(menu,Strings.SelectAll,()=>{SelectAll();Repaint();},any);
            Add(menu,Strings.Expand,()=>Later(()=>{collapsed.Clear();Reindex();}),any);
            Add(menu,Strings.Collapse,()=>Later(()=>{collapsed.UnionWith(Data.categories);Reindex();}),any);
            menu.AddSeparator("");
            Add(menu,AplText.Get("Check"),()=>{issues=BuildChecks.Scan(Library);Repaint();});
            Add(menu,AplText.Get("CollectionPanel2"),()=>Later(BeginSave),any);
            return menu;
        }

        void CreateGroup()
        {
            Edit(()=>Data.categories.Add(new PoseCategory{name=Strings.NewGroup}));
            SelectGroup(Data.categories.Last());
            focus=current;
        }

        void Language()
        {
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
                Language();
                return;
            }
            if(advanced)
            {
                GUILayout.BeginHorizontal(EditorStyles.toolbar);
                if(GUILayout.Button("‹ "+AplText.Get("Back"),EditorStyles.toolbarButton,GUILayout.ExpandWidth(false))) Later(()=>{advanced=false;notice="";});
                GUILayout.Label(Strings.Advanced,EditorStyles.boldLabel);
                GUILayout.EndHorizontal();
                if(notice!="") EditorGUILayout.HelpBox(notice,MessageType.None);
                Settings();
                Language();
                return;
            }
            if(CollectionPanel()) return;
            Settings();
            Toolbar();
            Diagnostics();
            bool list=Data.categories.Count>0 && pending==null;
            if(notice!="" && !(list && rows.Count>0 && ShortNotice)) EditorGUILayout.HelpBox(notice,MessageType.None);
            if(pending!=null)
            {
                Differences();
                return;
            }
            if(AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox(Strings.Playing,MessageType.Info);
            if(!list)
            {
                Empty();
                return;
            }
            if(rows.Count==0) GUILayout.Label(Strings.NoResults);
            else Browser();
            GUILayout.Space(4);
            Batch();
            Detail();
            if(selected.Count==0 && !groupOptions) EditorGUILayout.HelpBox(Strings.Hint,MessageType.None);
        }

        void Empty()
        {
            var area=EditorGUILayout.GetControlRect(false,72);
            GUI.Label(area,Strings.Drop,new GUIStyle(EditorStyles.helpBox){alignment=TextAnchor.MiddleCenter,fontSize=EditorStyles.label.fontSize});
            var e=Event.current;
            if((e.type==EventType.DragUpdated || e.type==EventType.DragPerform) && area.Contains(e.mousePosition)) Receive((PoseCategory)null);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Strings.Pick)) Later(()=>Folder(null));
            if(GUILayout.Button(Strings.CreateGroup)) Later(CreateGroup);
            GUILayout.EndHorizontal();
        }

        void Differences()
        {
            EditorGUILayout.LabelField(AplText.Get("SyncTitle",pending.destination.name),EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(Strings.Changes(pending.Added,pending.missing.Count),MessageType.Info);
            diffScroll=EditorGUILayout.BeginScrollView(diffScroll,GUILayout.Height(90));
            foreach(string line in differences) GUILayout.Label(line);
            EditorGUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Strings.Cancel)) Later(()=>pending=null);
            if(GUILayout.Button(Strings.Append)) Later(Confirm);
            GUILayout.EndHorizontal();
        }
    }
}
