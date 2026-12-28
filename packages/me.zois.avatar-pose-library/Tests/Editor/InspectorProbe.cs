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
                    Assert.That(max,Is.InRange(1,18));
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
            try
            {
                win.Paint();
                void Send(EventType type,int y,EventModifiers mod=0,int x=70)
                {
                    win.SendEvent(new Event{type=type,mousePosition=new Vector2(x,ui.viewport.y+6+y),button=0,modifiers=mod});
                }
                void Click(int y,EventModifiers mod=0)
                {
                    Send(EventType.MouseDown,y,mod);
                    Send(EventType.MouseUp,y,mod);
                    win.Paint();
                }
                Click(48);
                Assert.AreEqual(1,ui.selected.Count);
                win.SendEvent(new Event{type=EventType.KeyDown,keyCode=KeyCode.LeftControl,modifiers=EventModifiers.Control});
                Click(102,EventModifiers.Control);
                Assert.AreEqual(2,ui.selected.Count);
                Click(48);
                Assert.AreSame(library.data.categories[0].poses[0],ui.detail);
                Click(156,EventModifiers.Shift);
                Assert.AreEqual(3,ui.selected.Count);
                Click(156);
                var item=ui.detail;
                void Drag(int from,int to)
                {
                    Send(EventType.MouseDown,from);
                    Send(EventType.MouseDrag,from+8);
                    Send(EventType.MouseDrag,to);
                    Send(EventType.MouseUp,to);
                }
                Drag(156,48);
                yield return null;
                win.Paint();
                Assert.AreSame(item,library.data.categories[0].poses[0]);
                Drag(48,204);
                yield return null;
                win.Paint();
                Assert.AreSame(item,library.data.categories[1].poses.Last());
                int optionsX=(int)(ui.viewport.width-17-AvatarPoseLibraryEditor.ButtonWidth(Strings.Sync)-15);
                Send(EventType.MouseDown,12,0,optionsX);
                Send(EventType.MouseUp,12,0,optionsX);
                yield return null;
                Assert.IsTrue(ui.groupOptions);
                Debug.Log("INSPECTOR SendEvent click ctrl shift reorder transfer button");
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
                    foreach(int w in theme==1?new[]{300,450,800}:new[]{300,450})
                    {
                        void Shot(string key,int h=690)=>win.Save(code+"-"+label+"-"+key,w,h+90);
                        lib.data.categories.Clear();
                        ui.selected.Clear();ui.scroll=Vector2.zero;ui.query="";ui.notice="";ui.grid=false;ui.batch=false;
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
                        foreach(var key in new[]{"Locate","Group","Sync","Check","Advanced","Back"})
                        {
                            var text=AplText.Get(key);
                            Assert.GreaterOrEqual(AvatarPoseLibraryEditor.ButtonWidth(text),
                                EditorStyles.miniButton.CalcSize(new GUIContent(text)).x+6,key);
                        }
                        Assert.Less(AvatarPoseLibraryEditor.ButtonWidth(Strings.Group)+AvatarPoseLibraryEditor.ButtonWidth(Strings.Sync)+90,w-30);
                        ui.advanced=true;Shot("advanced",1400);ui.advanced=false;
                        g.poses[0].animationClip=null;
                        ui.issues=BuildChecks.Scan(lib);Shot("diagnostics",880);
                        ui.issues=null;g.poses[0].animationClip=clips[0];
                        void Pointer(EventType kind,int y) => win.SendEvent(new Event{
                            type=kind,mousePosition=new Vector2(70,ui.viewport.y+6+y),button=0});
                        Pointer(EventType.MouseDown,48);
                        Pointer(EventType.MouseDrag,156);
                        Shot("drag");
                        Pointer(EventType.MouseUp,-10);
                        ui.selected.Clear();
                        ui.detail=null;
                        ui.grid=true;
                        Shot("grid");
                        ui.grid=false;
                        ui.notice="";
                        ui.Select(1,false,false);
                        Shot("detail",1330);
                        ui.Select(3,true,false);
                        ui.batch=true;
                        Shot("batch",1080);
                        ui.batch=false;ui.selected.Clear();ui.query="坐";ui.Reindex();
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
