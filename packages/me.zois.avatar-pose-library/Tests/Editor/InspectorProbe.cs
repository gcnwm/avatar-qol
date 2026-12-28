using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using NUnit.Framework;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using Zois.AvatarPoseLibrary;
using Watch=System.Diagnostics.Stopwatch;

namespace Zois.AvatarPoseLibrary.Tests
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;
    public sealed class InspectorProbe : EditorWindow
    {
        internal AvatarPoseLibraryEditor inspector;
        Editor assetEditor;
        GUISkin captureSkin;
        void OnGUI()
        {
            if(!inspector) return;
            if(captureSkin)
            {
                GUI.skin=captureSkin;
                var cache=(EditorStyles[])typeof(EditorStyles).GetField("s_CachedStyles",Static).GetValue(null);
                cache[EditorGUIUtility.isProSkin?1:0]=null;
                var theme=typeof(EditorGUIUtility).GetProperty("skinIndex",Static).GetValue(null);
                typeof(EditorStyles).GetMethod("UpdateSkinCache",Static,null,new[]{typeof(int)},null).Invoke(null,new[]{theme});
            }
            EditorGUI.DrawRect(new Rect(0,0,position.width,position.height),EditorGUIUtility.isProSkin?
                new Color(.22f,.22f,.22f):new Color(.78f,.78f,.78f));
            GUILayout.BeginArea(new Rect(6,6,position.width-12,position.height-12));
            if(assetEditor) assetEditor.OnInspectorGUI(); else inspector.OnInspectorGUI();
            GUILayout.EndArea();
        }

        const BindingFlags Instance=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
        const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static;
        internal void Paint()
        {
            var host=typeof(EditorWindow).GetField("m_Parent",Instance).GetValue(this);
            host.GetType().GetMethod("RepaintImmediately",Instance).Invoke(host,null);
        }

        void Save(string name,int width,int height)
        {
            position=new Rect(20,20,width,height);
            Paint();
            Paint();
            var host=typeof(EditorWindow).GetField("m_Parent",Instance).GetValue(this);
            var rt=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var tex=new Texture2D(width,height,TextureFormat.RGB24,false);
            var previous=RenderTexture.active;
            try
            {
                host.GetType().GetMethod("GrabPixels",Instance).Invoke(host,new object[]{rt,new Rect(0,0,width,height)});
                RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,width,height),0,0);
                var pixels=tex.GetPixels32();
                var output=new Color32[pixels.Length];
                for(int y=0;y<height;y++) Array.Copy(pixels,y*width,output,(height-1-y)*width,width);
                tex.SetPixels32(output);
                tex.Apply();
                Directory.CreateDirectory("InspectorEvidence");
                File.WriteAllBytes($"InspectorEvidence/{name}-{width}.png",tex.EncodeToPNG());
            }
            finally { RenderTexture.active=previous; DestroyImmediate(tex); RenderTexture.ReleaseTemporary(rt); }
        }

        public static void Measure(AvatarPoseLibrary library)
        {
            var win=CreateInstance<InspectorProbe>();
            win.position=new Rect(20,20,450,720);
            win.ShowPopup();
            try
            {
                var timer=Watch.StartNew();
                win.inspector=(AvatarPoseLibraryEditor)Editor.CreateEditor(library);
                var ui=win.inspector;
                win.Paint();
                Debug.Log($"INSPECTOR openMs={timer.Elapsed.TotalMilliseconds:F3} rows={ui.rows.Count}");
                Assert.AreEqual(1020,ui.rows.Count);
                var groups=library.data.categories;
                foreach(int count in new[]{130,500})
                {
                    library.data.categories=Enumerable.Range(0,count/10).Select(i=>new PoseCategory{
                        name="Group "+i, poses=groups[0].poses.Take(10).ToList()}).ToList();
                    ui.Reindex();
                    foreach(bool tiles in new[]{false,true})
                    {
                        ui.grid=tiles;
                        win.Paint();
                        var draws=new double[60];
                        for(int frame=0;frame<draws.Length;frame++)
                        {
                            ui.scroll.y=frame*25;
                            timer.Restart();
                            win.Paint();
                            draws[frame]=timer.Elapsed.TotalMilliseconds;
                        }
                        Array.Sort(draws);
                        Debug.Log($"DRAW count={count} grid={tiles} medianMs={draws[30]:F3} meanMs={draws.Average():F3}");
                    }
                }
                library.data.categories=groups;
                ui.Reindex();
                foreach(bool grid in new[]{false,true})
                {
                    ui.grid=grid;
                    win.Paint();
                    int max=0;
                    double worst=0,sum=0;
                    for(int i=0;i<60;i++)
                    {
                        ui.scroll.y=i*500;
                        timer.Restart();
                        win.Paint();
                        timer.Stop();
                        worst=Math.Max(worst,timer.Elapsed.TotalMilliseconds);
                        sum+=timer.Elapsed.TotalMilliseconds;
                        max=Math.Max(max,ui.visible);
                    }
                    Debug.Log($"INSPECTOR grid={grid} meanMs={sum/60:F3} maxMs={worst:F3} visible={max}");
                    Assert.That(max,Is.InRange(1,40));
                }
                ui.query="姿势 39";
                timer.Restart();
                ui.Reindex();
                win.Paint();
                Debug.Log($"INSPECTOR searchMs={timer.Elapsed.TotalMilliseconds:F3} results={ui.rows.Count}");
                Assert.AreEqual(40,ui.rows.Count);
            }
            finally { DestroyImmediate(win.inspector);win.Close(); }
        }

        public static System.Collections.IEnumerator Events(AvatarPoseLibrary library)
        {
            var win=CreateInstance<InspectorProbe>();
            win.position=new Rect(20,20,450,960);
            win.ShowPopup();
            var ui=win.inspector=(AvatarPoseLibraryEditor)Editor.CreateEditor(library);
            var first=library.data.categories[0];
            var second=library.data.categories[1];
            try
            {
                ui.grid=false;
                win.Paint();
                const float head=AvatarPoseLibraryEditor.HeaderHeight, row=AvatarPoseLibraryEditor.RowHeight;
                Vector2 At(float x,float y)=>new(ui.viewport.x+6+x,ui.viewport.y+6+y);
                void Send(EventType type,Vector2 at,EventModifiers mod=0,int button=0,int clicks=1)=>
                    win.SendEvent(new Event{type=type,mousePosition=at,button=button,modifiers=mod,clickCount=clicks});
                void Click(Vector2 at,EventModifiers mod=0)
                {
                    Send(EventType.MouseDown,at,mod);
                    Send(EventType.MouseUp,at,mod);
                    win.Paint();
                }
                Vector2 Pose(int i,float part=.5f)=>At(70,head+row*(i+part));
                Click(Pose(0));
                Assert.AreEqual(1,ui.selected.Count);
                Click(Pose(1),EventModifiers.Control);
                Assert.AreEqual(2,ui.selected.Count);
                Click(Pose(0));
                Assert.AreSame(first.poses[0],ui.detail);
                Click(Pose(2),EventModifiers.Shift);
                Assert.AreEqual(3,ui.selected.Count);
                Click(Pose(1),EventModifiers.Shift);
                Assert.AreEqual(2,ui.selected.Count,"a shorter range replaces the longer one");
                Click(Pose(2));
                var item=ui.detail;
                void Drag(Vector2 from,Vector2 to)
                {
                    Send(EventType.MouseDown,from);
                    Send(EventType.MouseDrag,from+Vector2.up*8);
                    Send(EventType.MouseDrag,to);
                    win.Paint();
                    Send(EventType.MouseUp,to);
                }
                Drag(Pose(2),Pose(0,.2f));
                yield return null;
                win.Paint();
                Assert.AreSame(item,first.poses[0]);
                Drag(Pose(0),Pose(1,.8f));
                yield return null;
                win.Paint();
                Assert.AreSame(item,first.poses[1],"the lower half of a row inserts after it");
                Drag(Pose(1),At(70,head+row*3+head/2));
                yield return null;
                win.Paint();
                Assert.AreSame(item,second.poses.Last());

                Click(At(70,head/2));
                Assert.IsTrue(ui.groupOptions);
                Assert.AreSame(first,ui.current);
                Assert.Zero(ui.selected.Count);
                int all=ui.rows.Count;
                Click(At(8,head/2));
                Assert.AreEqual(all-first.poses.Count,ui.rows.Count,"the arrow folds one group");
                Click(At(8,head/2));
                Assert.AreEqual(all,ui.rows.Count);
                Click(At(8,head/2),EventModifiers.Alt);
                Assert.AreEqual(library.data.categories.Count,ui.rows.Count,"Alt folds every group");
                Click(At(8,head/2),EventModifiers.Alt);
                Assert.AreEqual(all,ui.rows.Count);

                Click(Pose(0));
                void Key(KeyCode key,EventModifiers mod=0)
                {
                    win.SendEvent(new Event{type=EventType.KeyDown,keyCode=key,modifiers=mod});
                    win.Paint();
                }
                Key(KeyCode.DownArrow);
                Assert.AreSame(first.poses[1],ui.detail);
                Key(KeyCode.DownArrow);
                Assert.AreSame(second.poses[0],ui.detail,"arrows step over the group header");
                Key(KeyCode.UpArrow);
                Assert.AreSame(first.poses[1],ui.detail);
                win.SendEvent(new Event{type=EventType.ValidateCommand,commandName="SelectAll"});
                win.SendEvent(new Event{type=EventType.ExecuteCommand,commandName="SelectAll"});
                Assert.AreEqual(3,ui.selected.Count);

                ui.grid=true;
                win.Paint();
                Click(At(AvatarPoseLibraryEditor.Indent+30,head+40));
                Assert.AreSame(first.poses[0],ui.detail);
                Click(At(ui.viewport.width-30,head+40));
                Assert.Zero(ui.selected.Count,"the blank end of a grid row clears the selection");
                ui.MoveGroup(second,-1);
                Assert.AreEqual("B",library.data.categories[0].name);
                Undo.PerformUndo();
                Assert.AreEqual("A",library.data.categories[0].name);
                Debug.Log("INSPECTOR SendEvent select range reorder transfer fold keyboard grid");
            }
            finally { DestroyImmediate(ui);win.Close(); }
        }

        // The group header stays readable in the middle of a long group and leaves with its last pose.
        public static void Sticky(AvatarPoseLibrary library)
        {
            var win=CreateInstance<InspectorProbe>();
            win.position=new Rect(20,20,450,720);
            win.ShowPopup();
            var ui=win.inspector=(AvatarPoseLibraryEditor)Editor.CreateEditor(library);
            try
            {
                foreach(bool grid in new[]{false,true})
                {
                    ui.grid=grid;
                    ui.scroll=Vector2.zero;
                    win.Paint();
                    ui.scroll.y=300;
                    win.Paint();
                    int hit=ui.Hit(new Vector2(60,ui.scroll.y+4));
                    Assert.IsNull(ui.rows[hit].pose);
                    Assert.AreSame(library.data.categories[0],ui.rows[hit].group);
                    Assert.IsNotNull(ui.rows[ui.Hit(new Vector2(60,ui.scroll.y+60))].pose);
                }
            }
            finally { DestroyImmediate(ui);win.Close(); }
        }
        public static void LegacyIds()
        {
            var scene=UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/M0.unity");
            var lib=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<AvatarPoseLibrary>(true)).Single(l=>l.data.name=="Test");
            string expected=File.ReadAllText("names.txt").Trim();
            void Check(string stage)
            {
                var go=com.hhotatea.avatar_pose_library.logic.ParameterBuilder.BuildPoseParameter(lib.data.UpdateParameter());
                var names=string.Join(",",go.GetComponent<nadena.dev.modular_avatar.core.ModularAvatarParameters>().parameters.Select(p=>p.nameOrPrefix));
                DestroyImmediate(go);
                File.WriteAllText("ids-"+stage+".txt",names);
                Assert.AreEqual(18,names.Split(',').Length);
                Assert.AreEqual(expected,names);
            }
            var editor=Editor.CreateEditor(lib);
            DestroyImmediate(editor);
            Assert.IsFalse(scene.isDirty);
            Check("open");
            foreach(var code in AplText.Codes){lib.data.menuLanguage=code;Check("menu-"+code);}
            lib.data.menuLanguage="";
            const string path="Assets/SavedLibrary.asset";
            var asset=AssetDatabase.LoadAssetAtPath<PoseCollection>(path);
            if(!asset)
            {
                PoseCollection.Ensure(lib.data);
                Check("first");
                var group=lib.data.categories.Single();
                string old=group.localId;
                group.localId=group.poses[0].localId="";
                PoseCollection.Ensure(lib.data);
                Assert.AreNotEqual(old,group.localId);
                Check("second");
                asset=PoseCollection.Save(lib,path,lib.data.categories,Array.Empty<string>());
                Check("saved");
            }
            else
            {
                Assert.IsTrue(asset.snapshot.categories.Single().poses.Single().animationClip);
                lib.data.categories.Clear();
                var plan=new CollectionPlan(lib,asset,CollectionPlan.Method.Merge);
                var entry=plan.groups.Single().items.Single();
                StringAssert.Contains("Face",entry.warning);
                Assert.IsFalse(entry.take);
                entry.allowMissingPath=entry.take=true;
                plan.Apply();
                Check("reopened");
                plan=new CollectionPlan(lib,asset,CollectionPlan.Method.Merge);
                plan.Apply();
                Check("repeated");
            }
        }

        public static void Run()
        {
            var root=new GameObject("截图",typeof(Animator),typeof(VRC.SDK3.Avatars.Components.VRCAvatarDescriptor));
            root.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>().ViewPosition=Vector3.up*1.6f;
            var material=new Material(Shader.Find("Unlit/Color")){color=new Color(.25f,.68f,.97f)};
            void Part(string title,Vector3 center,Vector3 size)
            {
                var body=GameObject.CreatePrimitive(PrimitiveType.Sphere);
                body.name=title;
                body.transform.SetParent(root.transform);
                body.transform.localPosition=center;
                body.transform.localScale=size;
                body.GetComponent<Renderer>().sharedMaterial=material;
            }
            Part("Head",Vector3.up*1.43f,Vector3.one*.38f);
            Part("Body",Vector3.up*.97f,new Vector3(.47f,.64f,.35f));
            foreach(int sign in new[]{-1,1})
            {
                Part("Arm"+sign,new Vector3(sign*.37f,1.02f,0),new Vector3(.18f,.56f,.18f));
                Part("Leg"+sign,new Vector3(sign*.14f,.43f,0),new Vector3(.19f,.62f,.19f));
            }
            var lib=root.AddComponent<AvatarPoseLibrary>();
            lib.isInitialized=true;
            lib.data=new AvatarPoseData{name="日常姿势"};
            var win=CreateInstance<InspectorProbe>();
            win.ShowPopup();
            var skin=typeof(EditorGUIUtility).GetProperty("skinIndex",Static);
            var original=skin.GetValue(null);
            var styles=(EditorStyles[])typeof(EditorStyles).GetField("s_CachedStyles",Static).GetValue(null);
            var saved=styles.ToArray();
            var skins=Resources.FindObjectsOfTypeAll<GUISkin>().Where(s=>s.name=="LightSkin" || s.name=="DarkSkin").ToDictionary(s=>s.name,s=>Instantiate(s));
            void Theme(object index)
            {
                skin.SetValue(null,index);
                styles[(int)index]=null;
                win.captureSkin=skins[(int)index==0?"LightSkin":"DarkSkin"];
                win.Paint();
            }
            var previousChoice=AplText.Choice;
            var clips=Enumerable.Range(0,8).Select(i=>new AnimationClip{name="Pose "+i}).ToArray();
            try
            {
                var ui=win.inspector=(AvatarPoseLibraryEditor)Editor.CreateEditor(lib);
                for(int i=0;i<clips.Length;i++)
                    foreach(int sign in new[]{-1,1})
                    {
                        float angle=(i+1)*.7f+sign;
                        AnimationUtility.SetEditorCurve(clips[i],EditorCurveBinding.FloatCurve("Arm"+sign,typeof(Transform),"m_LocalPosition.y"),
                            AnimationCurve.Constant(0,1,1.2f+.25f*Mathf.Sin(angle)));
                    }
                foreach(var code in AplText.Codes)
                foreach(int theme in new[]{1,0})
                {
                    AplText.Choice=code;
                    Theme(theme);
                    string label=EditorGUIUtility.isProSkin?"dark":"light";
                    Debug.Log("INSPECTOR theme "+label);
                    foreach(int w in theme==1?new[]{300,440,680}:new[]{300,440})
                    {
                        void Shot(string key,int h=690)=>win.Save(code+"-"+label+"-"+key,w,h+90);
                        lib.data.categories.Clear();
                        ui.selected.Clear();ui.scroll=Vector2.zero;ui.query="";ui.notice="";ui.grid=false;ui.groupOptions=false;
                        ui.images.Clear();ui.pending=null;ui.prefix=Strings.Pose;ui.Reindex();
                        Shot("empty",238);
                        var g=new PoseCategory{name="站姿"};
                        var second=new PoseCategory{name="座りポーズ"};
                        lib.data.categories.AddRange(new[]{g,second});
                        var titles=new[]{"挥手","比心","伸懒腰","看向左侧","向前一步","侧坐","抱膝","休息"};
                        for(int i=0;i<8;i++)
                        {
                            var pose=new PoseEntry{name=titles[i],animationClip=clips[i],autoThumbnail=true};
                            (i<5?g:second).poses.Add(pose);
                        }
                        ui.Reindex();
                        ui.Generate(g.poses.Take(4),false,false);
                        ui.notice=Strings.Summary(2,8,0,0,0,0);
                        Shot("list",795);
                        ui.advanced=true;Shot("advanced",1400);ui.advanced=false;
                        g.poses[0].animationClip=null;
                        ui.issues=BuildChecks.Scan(lib);Shot("diagnostics",880);
                        ui.issues=null;g.poses[0].animationClip=clips[0];
                        void Pointer(EventType kind,float y) => win.SendEvent(new Event{
                            type=kind,mousePosition=new Vector2(ui.viewport.x+76,ui.viewport.y+6+y),button=0});
                        ui.grid=false;
                        win.Paint();
                        Pointer(EventType.MouseDown,40);
                        Pointer(EventType.MouseDrag,60);
                        Pointer(EventType.MouseDrag,106);
                        Shot("drag");
                        Pointer(EventType.MouseUp,-200);
                        ui.Deselect();
                        ui.grid=true;
                        ui.notice="";
                        Shot("grid");
                        ui.SelectGroup(g);
                        Shot("group",760);
                        ui.Select(1,false,false);
                        Shot("grid-detail",900);
                        ui.grid=false;
                        Shot("detail",900);
                        ui.Select(3,true,false);
                        Shot("batch",900);
                        ui.Deselect();ui.query="坐";ui.Reindex();
                        Shot("search");
                        ui.query="";ui.Reindex();
                        ui.images[clips[0].GetInstanceID()]=new PreviewService.Frame(DynamicVariables.Settings.Menu.pose.thumbnail,"可能与构建不同，缺少手部道具");
                        ui.images[clips[1].GetInstanceID()]=new PreviewService.Frame(null,"动画读取失败");
                        Shot("warnings");
                        ui.Select(2,false,false);Shot("reason",1150);ui.selected.Clear();ui.Reindex();
                        ui.pending=new FolderImport.Plan{destination=g};
                        ui.pending.missing.Add(g.poses[1]);
                        ui.pending.groups.Add(second);
                        ui.ShowDifferences();
                        Shot("sync",430);
                        ui.pending=null;
                        ui.BeginSave();
                        Shot("save",430);
                        PoseCollection.Ensure(lib.data);
                        var asset=CreateInstance<PoseCollection>();
                        asset.name="日常动作";
                        asset.snapshot=PoseCollection.Copy(lib.data);
                        g.poses[0].name="我的挥手";
                        g.poses[0].tracking.loop=false;
                        g.poses.Add(new PoseEntry{name="本地新增"});
                        ui.collection=asset;
                        ui.panel=2;
                        ui.comparison=new CollectionPlan(lib,asset,CollectionPlan.Method.Merge);
                        Shot("diff",550);
                        ui.comparison=new CollectionPlan(lib,asset,CollectionPlan.Method.Replace);
                        Shot("replace",760);
                        asset.snapshot.categories[0].poses[0].animationClip=null;
                        ui.comparison=new CollectionPlan(lib,asset,CollectionPlan.Method.Merge);
                        Shot("missing",590);
                        win.assetEditor=Editor.CreateEditor(asset);
                        Shot("asset",270);
                        DestroyImmediate(win.assetEditor);
                        DestroyImmediate(asset);
                        ui.panel=0;ui.comparison=null;
                    }
                }
            }
            finally
            {
                AplText.Choice=previousChoice;
                Array.Copy(saved,styles,styles.Length);
                skin.SetValue(null,original);
                typeof(EditorStyles).GetField("s_Current",Static).SetValue(null,saved[(int)original]);
                foreach(var item in skins.Values) DestroyImmediate(item);
                DestroyImmediate(win.inspector);
                win.Close();
                foreach(var clip in clips) DestroyImmediate(clip);
                PreviewService.Clear();
                DestroyImmediate(material);
                DestroyImmediate(root);
            }
        }
    }
}
