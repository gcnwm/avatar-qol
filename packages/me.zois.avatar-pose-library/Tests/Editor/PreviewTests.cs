using Zois.AvatarPoseLibrary;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.logic;
using com.hhotatea.avatar_pose_library.model;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;
using Watch = System.Diagnostics.Stopwatch;
using Service = com.hhotatea.avatar_pose_library.editor.PreviewService;

namespace Zois.AvatarPoseLibrary.Tests
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;
    public class PreviewTests
    {
        readonly List<Object> owned = new();
        GameObject root;
        VRCAvatarDescriptor avatar;
        CameraSettings lens;
        static Type Optimizer => Type.GetType("Anatawa12.AvatarOptimizer.TraceAndOptimize, com.anatawa12.avatar-optimizer.runtime");
        static string Mode => Optimizer == null ? "plain" : "AAO";
        static void Log(string message) => Debug.Log("PREVIEW " + Mode + " " + message);

        T Own<T>(T item) where T : Object { owned.Add(item); return item; }

        GameObject Child(string name, Transform parent = null)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent ? parent : root.transform, false);
            return obj;
        }

        Material Paint(Color color) => Own(new Material(Shader.Find("Unlit/Color")) { color = color });

        void Part(Transform parent, Vector3 pos, Vector3 scale, Color color)
        {
            var obj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = pos;
            obj.transform.localScale = scale;
            obj.GetComponent<Renderer>().sharedMaterial = Paint(color);
        }

        SkinnedMeshRenderer Patch(string name, Transform bone, Color color, float y)
        {
            var skin = Child(name).AddComponent<SkinnedMeshRenderer>();
            var m = Own(new Mesh { name = name });
            m.vertices = new[] { new Vector3(-.24f,y,.29f), new Vector3(.24f,y,.29f),
                new Vector3(-.24f,y+.075f,.29f), new Vector3(.24f,y+.075f,.29f) };
            m.triangles = new[] { 0,1,2,2,1,3 };
            m.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 },4).ToArray();
            m.bindposes = new[] { bone.worldToLocalMatrix * skin.transform.localToWorldMatrix };
            m.AddBlendShapeFrame("Smile",100,new[] { Vector3.zero, Vector3.zero, Vector3.up*.14f, Vector3.up*.14f },null,null);
            skin.bones = new[] { bone };
            skin.rootBone = bone;
            skin.sharedMesh = m;
            skin.sharedMaterial = Paint(color);
            skin.updateWhenOffscreen = true;
            return skin;
        }

        [SetUp]
        public void Setup()
        {
            Service.Clear();
            root = Own(new GameObject("Robot",typeof(Animator),typeof(VRCAvatarDescriptor)));
            avatar = root.GetComponent<VRCAvatarDescriptor>();
            avatar.ViewPosition = Vector3.up * 1.65f;
            lens = JsonUtility.FromJson<CameraSettings>(JsonUtility.ToJson(DynamicVariables.Settings.cameraBoth));
            Part(root.transform, Vector3.up * .86f, new Vector3(.78f,1,.44f), new Color(.1f,.3f,.65f));
            Part(root.transform, Vector3.up * 1.55f, new Vector3(.84f,.76f,.48f), new Color(1,.66f,.23f));
            foreach (int sign in new[] {-1,1})
            {
                Part(root.transform,new Vector3(.14f*sign,1.65f,.24f),new Vector3(.08f,.13f,.05f),Color.black);
                Part(root.transform,new Vector3(.2f*sign,.4f,0),new Vector3(.22f,.47f,.26f),Color.cyan);
            }
            Patch("Face",root.transform,new Color(.65f,.02f,.13f),1.32f);
        }

        [TearDown]
        public void Cleanup()
        {
            Service.Clear();
            foreach (var obj in owned) if (obj) Object.DestroyImmediate(obj);
            owned.Clear();
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator DelayedPreviewEvents()
        {
            var clip=Pose(50);
            var other=Pose(20);
            Child("Accessory").AddComponent<ModularAvatarParameters>();
            var lib=root.AddComponent<AvatarPoseLibrary>();
            lib.isInitialized=true;
            lib.data=new AvatarPoseData { name="Test",categories={new PoseCategory {name="Group",poses={
                new PoseEntry {animationClip=clip},new PoseEntry {animationClip=other}}}}};
            var win=ScriptableObject.CreateInstance<InspectorProbe>();
            win.position=new Rect(30,30,450,820);
            win.ShowPopup();
            var ui=win.inspector=(AvatarPoseLibraryEditor)Editor.CreateEditor(lib);
            ui.automatic=false;
            for(int i=0;i<6;i++) yield return null;
            void Events(ref ObjectChangeEventStream stream)
            {
                for(int i=0;i<Math.Min(5,stream.length);i++)
                    Log($"delayed event {stream.GetEventType(i)} count={stream.length}");
            }
            void Project()=>Log("delayed projectChanged");
            ObjectChangeEvents.changesPublished+=Events;
            EditorApplication.projectChanged+=Project;
            try
            {
                var unrelated=Own(new GameObject("Other"));
                for(int pass=0;pass<8;pass++)
                {
                    int shots=Service.Shots,bakes=Service.Bakes;
                    Log($"delayed pass={pass}");
                    switch(pass)
                    {
                        case 0: ui.automatic=true; break;
                        case 1: Service.Clear(); ui.images.Clear(); break;
                        case 2:
                            Undo.RecordObject(unrelated.transform,"Move");
                            unrelated.transform.localPosition=Vector3.right;
                            Undo.FlushUndoRecordObjects();
                            break;
                        case 3:
                            var path=AssetDatabase.GenerateUniqueAssetPath("Assets/Unrelated.txt");
                            try { File.WriteAllText(path,"test"); AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport); }
                            finally { AssetDatabase.DeleteAsset(path); }
                            break;
                        case 4:
                            root.transform.localPosition+=Vector3.right;
                            Service.Schedule(EditorApplication.timeSinceStartup);
                            break;
                        case 6:
                            ui.automatic=false;
                            root.transform.localPosition+=Vector3.up;
                            Service.Schedule(EditorApplication.timeSinceStartup);
                            break;
                        case 7: ui.automatic=true; break;
                        case 5:
                            AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("Face",typeof(SkinnedMeshRenderer),
                                "blendShape.Smile"),AnimationCurve.Constant(0,1,70));
                            break;
                    }
                    double until=EditorApplication.timeSinceStartup+1.6;
                    do { win.Paint(); yield return null; } while(EditorApplication.timeSinceStartup<until);
                    Log($"delayed pass={pass} stale={Service.PossiblyStale} bakes={Service.Bakes-bakes} shots={Service.Shots-shots}");
                    Assert.AreEqual(pass==6,Service.PossiblyStale);
                    Assert.AreEqual(pass<2 || pass==4 || pass==7 ? 2 : pass==5 ? 1 : 0,Service.Shots-shots);
                    Assert.AreEqual(pass<2 || pass==4 || pass==7 ? 1 : 0,Service.Bakes-bakes);
                    foreach(var c in new[]{clip,other}) Assert.AreEqual(pass==6,Service.Stale(ui.images[c.GetInstanceID()]));
                }
            }
            finally
            {
                ObjectChangeEvents.changesPublished-=Events;
                EditorApplication.projectChanged-=Project;
                Object.DestroyImmediate(ui); win.Close();
            }
        }

        void UseLitFaces()
        {
            var standard=Own(new Material(Shader.Find("Standard")));
            // Flat faces isolate lighting changes from interpolated sphere normals.
            var cube=Own(GameObject.CreatePrimitive(PrimitiveType.Cube));
            foreach(var filter in root.GetComponentsInChildren<MeshFilter>())
                filter.sharedMesh=cube.GetComponent<MeshFilter>().sharedMesh;
            cube.SetActive(false);
            foreach(var renderer in root.GetComponentsInChildren<Renderer>())
                renderer.sharedMaterial=standard;
        }

        AnimationClip Pose(int i)
        {
            var clip = Own(new AnimationClip { name = "Expression" + i });
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Face",typeof(SkinnedMeshRenderer),
                "blendShape.Smile"), AnimationCurve.Constant(0,1,i));
            return clip;
        }

        static Texture2D Find(VRCExpressionsMenu menu)
        {
            foreach (var c in menu.controls)
            {
                if (c.name == "Sample") return c.icon;
                if (c.subMenu && Find(c.subMenu) is Texture2D icon) return icon;
            }
            return null;
        }

        Texture2D Build(bool legacy, AnimationClip clip)
        {
            var copy = Object.Instantiate(root);
            copy.SetActive(true);
            try
            {
                if (legacy) Object.DestroyImmediate(copy.GetComponent<AvatarPoseLibrary>());
                using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);
                if (!legacy) return Own(Find(copy.GetComponent<VRCAvatarDescriptor>().expressionsMenu));
                using var camera = new ThumbnailGenerator(copy);
                return Own(camera.Capture(clip,lens));
            }
            finally { Object.DestroyImmediate(copy); }
        }

        [TestCase("MergeArmature")]
        [TestCase("BoneProxy")]
        [TestCase("BlendshapeSync")]
        [TestCase("Smile")]
        [TestCase("HumanMergeArmature")]
        [TestCase("HumanBoneProxy")]
        public void Compare(string variant)
        {
            var human = variant.StartsWith("Human");
            var clip = human ? HumanSetup() : Pose(100);
            if (!human)
            {
            var bone = Child("Rig");
            var hand = Child("Hand",bone.transform);
            hand.transform.localPosition = new Vector3(.45f,.9f,0);
            Part(hand.transform,Vector3.zero,Vector3.one*.26f,Color.yellow);
            AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("Rig/Hand",typeof(Transform),
                "m_LocalPosition.y"),AnimationCurve.Constant(0,1,1.34f));
            AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("Rig/Hand",typeof(Transform),
                "m_LocalPosition.x"),AnimationCurve.Constant(0,1,.49f));
            if (variant == "MergeArmature")
            {
                var outfit = Child("Sleeve");
                var wrist = Child("Hand",outfit.transform);
                wrist.transform.localPosition = hand.transform.localPosition;
                Part(wrist.transform,Vector3.down*.17f,new Vector3(.25f,.24f,.28f),Color.magenta);
                outfit.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(bone);
            }
            if (variant == "BoneProxy")
            {
                var hat = Child("Charm");
                Part(hat.transform,Vector3.up*.19f,Vector3.one*.17f,Color.green);
                var proxy = hat.AddComponent<ModularAvatarBoneProxy>();
                proxy.attachmentMode = BoneProxyAttachmentMode.AsChildAtRoot;
                proxy.target = hand.transform;
            }
            if (variant == "BlendshapeSync")
            {
                var sync = Patch("Badge",root.transform,Color.cyan,.8f).gameObject.AddComponent<ModularAvatarBlendshapeSync>();
                var reference = new AvatarObjectReference();
                reference.Set(root.transform.Find("Face").gameObject);
                sync.Bindings.Add(new BlendshapeBinding { ReferenceMesh=reference, Blendshape="Smile", LocalBlendshape="Smile" });
            }
            }
            else
            {
                var wrist = root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftHand);
                var outfit = Child("Sleeve");
                if (variant.EndsWith("MergeArmature"))
                {
                    var cuff = Child(wrist.name, outfit.transform);
                    cuff.transform.position = wrist.position;
                    Part(cuff.transform,Vector3.right*.08f,new Vector3(.24f,.19f,.19f),Color.magenta);
                    outfit.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(wrist.parent.gameObject);
                }
                else
                {
                    Part(outfit.transform,Vector3.up*.12f,Vector3.one*.19f,Color.green);
                    var proxy = outfit.AddComponent<ModularAvatarBoneProxy>();
                    proxy.attachmentMode = BoneProxyAttachmentMode.AsChildAtRoot;
                    proxy.target = wrist;
                }
                root.transform.SetPositionAndRotation(new Vector3(2,0,3),Quaternion.Euler(0,18,0));
                root.transform.localScale = Vector3.one*.85f;
                root.SetActive(false);
            }
            var library = root.AddComponent<AvatarPoseLibrary>();
            library.data = new AvatarPoseData { name="Test", categories = { new PoseCategory {
                name="Group", poses={ new PoseEntry { name="Sample", animationClip=clip,autoThumbnail=true } } } } };
            if (Optimizer != null) root.AddComponent(Optimizer);
            var old = Build(true,clip);
            var build = Build(false,clip);
            var field = typeof(DynamicVariables).GetField("cachedSettings",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var original = DynamicVariables.Settings;
            var high = Own(Object.Instantiate(original));
            high.texSize = 256;
            Texture2D sameSize, oldHigh;
            field.SetValue(null, high);
            try { oldHigh = Build(true,clip); sameSize = Build(false, clip); }
            finally { field.SetValue(null,original); }
            var preview = Service.Render(avatar,lens,new[] {clip})[0];
            Assert.IsTrue(build);
            var strip = Own(new Texture2D(768,256,TextureFormat.RGBA32,false));
            var expected = build.GetPixels32();
            var prior = old.GetPixels32();
            var actual = Pixels(preview);
            int different = 0, previous = 0, opaque = 0;
            long error = 0;
            for (int y=0;y<256;y++)
            for (int x=0;x<256;x++)
            {
                int k = y/4*64+x/4;
                var pixel = actual[y*256+x];
                strip.SetPixel(x,y,prior[k]);
                strip.SetPixel(x+256,y,pixel);
                strip.SetPixel(x+512,y,expected[k]);
                if (x%4!=2 || y%4!=2) continue;
                if (pixel.a>0) opaque++;
                var b = expected[k];
                if (!prior[k].Equals(b)) previous++;
                if (!pixel.Equals(b)) different++;
                error += Math.Abs(pixel.r-b.r)+Math.Abs(pixel.g-b.g)+Math.Abs(pixel.b-b.b)+Math.Abs(pixel.a-b.a);
            }
            strip.Apply();
            if (Application.isBatchMode)
            {
                Directory.CreateDirectory("PreviewEvidence");
                File.WriteAllBytes($"PreviewEvidence/{variant}-{Mode}-old-preview-build.png",strip.EncodeToPNG());
                strip.SetPixels32(0,0,256,256,oldHigh.GetPixels32());
                strip.SetPixels32(512,0,256,256,sameSize.GetPixels32());
                strip.Apply();
                File.WriteAllBytes($"PreviewEvidence/{variant}-{Mode}-256-old-preview-build.png",strip.EncodeToPNG());
            }
            Log($"{variant} oldDiff={previous} previewDiff={different} opaque={opaque} MAE={error/16384.0:F4}");
            Assert.Greater(opaque,200);
            int equalSizeDiff = actual.Zip(sameSize.GetPixels32(), (a,b)=>a.Equals(b)).Count(x=>!x);
            int oldHighDiff = oldHigh.GetPixels32().Zip(sameSize.GetPixels32(),(a,b)=>a.Equals(b)).Count(x=>!x);
            Log($"{variant} oldHighDiff={oldHighDiff} equalSizeDiff={equalSizeDiff}");
            if (!human && (Optimizer != null || variant == "BlendshapeSync")) Assert.Greater(oldHighDiff,0);
            Assert.Zero(equalSizeDiff);
        }

        [Test]
        public void CacheAndOrder()
        {
            var clips = Enumerable.Range(1,85).Select(Pose).ToArray();
            var legacy = Object.Instantiate(root);
            var timer = Watch.StartNew();
            using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(legacy);
            var oldBake = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            using (var camera = new ThumbnailGenerator(legacy))
            {
                var images = clips.Select(c => camera.Capture(c,lens)).ToArray();
                timer.Stop();
                Log($"legacy runtimeBytes={images.Sum(x=>UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(x))}");
                foreach (var image in images) Object.DestroyImmediate(image);
            }
            Log($"old85 bake={oldBake:F2} capture={timer.Elapsed.TotalMilliseconds:F2} bytes={85*64*64*4}");
            Object.DestroyImmediate(legacy);
            int bakes = Service.Bakes, shots = Service.Shots;
            var first = Service.Render(avatar,lens,clips);
            Log($"preview runtimeBytes={first.Sum(x=>UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(x))}");
            Log($"85 bake={Service.BakeMs:F2} capture={Service.CaptureMs:F2} bytes={Service.Bytes}");
            Service.Render(avatar,lens,clips);
            Assert.AreEqual(1,Service.Bakes-bakes);
            Assert.AreEqual(85,Service.Shots-shots);
            Service.Render(avatar,lens,clips.Reverse().ToArray());
            Assert.AreEqual(85,Service.Shots-shots);
            Log($"cold+warm+reverse bakes={Service.Bakes-bakes} shots={Service.Shots-shots}");
            AnimationUtility.SetEditorCurve(clips[0],AnimationUtility.GetCurveBindings(clips[0])[0],AnimationCurve.Constant(0,1,100));
            Service.Render(avatar,lens,clips);
            Assert.AreEqual(86,Service.Shots-shots);
            Log($"curve bakes={Service.Bakes-bakes} shots={Service.Shots-shots}");
            lens.cameraDistance += .1f;
            Service.Render(avatar,lens,new[]{clips[1]});
            Assert.AreEqual(1,Service.Bakes-bakes);
            var pixels = new Dictionary<int,Color32[]>();
            foreach (var i in new[]{0,1,0,0,1,2,2,1,0})
            {
                var image = Service.Render(avatar,lens,new[]{Own(Object.Instantiate(clips[i]))})[0];
                if (pixels.TryGetValue(i,out var previous)) CollectionAssert.AreEqual(previous,Pixels(image));
                pixels[i] = Pixels(image);
            }
            Assert.AreEqual(1,Service.Bakes-bakes);
        }

        [Test]
        public void EvictOldestWithoutRebaking()
        {
            var clips = Enumerable.Range(1,Service.PageSize).Select(Pose).ToArray();
            int start = Service.Bakes;
            var first = Service.Render(avatar,lens,clips)[0];
            for (int i = 0; i < 5 && first; i++)
            {
                lens.cameraDistance += .01f;
                Service.Render(avatar,lens,clips);
                Assert.LessOrEqual(Service.Bytes,128L*1024*1024);
            }
            Assert.IsFalse(first);
            Assert.AreEqual(start+1,Service.Bakes);
        }

        [Test]
        public void DependenciesAndGuards()
        {
            var clips = new[] { Pose(20) };
            Service.Render(avatar,lens,clips);
            int count = Service.Bakes;
            var bone = Child("Rig");
            Service.Render(avatar,lens,clips);
            bone.transform.localPosition = Vector3.up;
            Service.Render(avatar,lens,clips);
            Assert.AreEqual(count+2,Service.Bakes);
            AnimationMode.StartAnimationMode();
            try
            {
                Assert.Throws<InvalidOperationException>(()=>Service.Render(avatar,lens,clips));
                Assert.IsTrue(AnimationMode.InAnimationMode());
            }
            finally { AnimationMode.StopAnimationMode(); }
            AnimationUtility.SetEditorCurve(clips[0], EditorCurveBinding.FloatCurve("Face",typeof(SkinnedMeshRenderer),
                "blendShape.Missing"), AnimationCurve.Constant(0,1,1));
            Assert.IsNull(Service.RenderFrames(avatar,lens,clips)[0].Warning);
            Assert.Positive(Service.Bytes);
        }

        static string Counts() => string.Join(",",new[] {typeof(Texture2D),typeof(RenderTexture),typeof(Mesh),
            typeof(Material),typeof(GameObject)}.Select(t => Resources.FindObjectsOfTypeAll(t).Length));

        [Test]
        public void SharedRuntimeAssets()
        {
            var renderer=root.GetComponentInChildren<MeshRenderer>();
            var mesh=root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;
            var tex=Own(new Texture2D(8,8));
            var material=Own(new Material(Shader.Find("Unlit/Texture")));
            material.mainTexture=tex;
            renderer.sharedMaterials=new[]{material,material};
            var controller=Own(new UnityEditor.Animations.AnimatorController());
            controller.AddLayer("Runtime");
            var animator=root.GetComponent<Animator>();
            animator.runtimeAnimatorController=controller;
            var before=EditorJsonUtility.ToJson(controller);
            Service.Render(avatar,lens,new[]{Pose(20)});
            var copies=(HashSet<Object>)typeof(Service).GetField("copies",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null);
            var assets=copies.ToArray();
            Assert.AreEqual(assets.Length,assets.Distinct().Count());
            Service.Clear();
            Assert.AreSame(controller,animator.runtimeAnimatorController);
            Assert.AreEqual(before,EditorJsonUtility.ToJson(controller));
            Assert.AreSame(mesh,root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh);
            Assert.AreSame(material,renderer.sharedMaterials[1]);
            Assert.AreSame(tex,material.mainTexture);
            Assert.IsTrue(assets.All(x=>!x));
        }

        [Test]
        public void CleanupOnCancellation()
        {
            if (Optimizer != null) root.AddComponent(Optimizer);
            var clips = new[] { Pose(90),Pose(10) };
            var mainObject = Own(new GameObject("OriginalCamera",typeof(Camera)));
            mainObject.tag = "MainCamera";
            var mesh = root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;
            var main = Camera.main;
            bool dirty = root.scene.isDirty;
            Service.Render(avatar,lens,clips);
            Service.Clear();
            string counts = Counts();
            Log("before " + counts);
            for(int i=0;i<20;i++)
            {
                Service.Render(avatar,lens,clips,refresh:true);
                Assert.Throws<OperationCanceledException>(() => Service.Render(avatar,lens,clips,j=>j==1,true));
                Assert.Positive(Service.Bytes);
                Service.Clear();
            }
            Log("after " + Counts());
            Assert.AreEqual(counts,Counts());
            Assert.AreSame(main,Camera.main);
            Assert.AreEqual(dirty,root.scene.isDirty);
            Assert.IsTrue(mesh);
            Assert.AreSame(mesh,root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh);
            Assert.Throws<InvalidOperationException>(() => Service.Render(avatar,lens,clips,j=>j == 1 ? throw new InvalidOperationException() : false));
            Assert.Positive(Service.Bytes);
        }

        static Color32[] Pixels(Texture2D image)
        {
            Assert.IsFalse(image.isReadable);
            var request=UnityEngine.Rendering.AsyncGPUReadback.Request(image,0);
            request.WaitForCompletion();
            Assert.IsFalse(request.hasError);
            return request.GetData<Color32>().ToArray();
        }

        [TestCase(false,0f)]
        [TestCase(true,0f)]
        [TestCase(false,1f)]
        [TestCase(true,1f)]
        public void YawMatchesAnimationMode(bool keep, float duration)
        {
            HumanSetup();
            root.transform.SetPositionAndRotation(new Vector3(14.4f,0,2),Quaternion.Euler(0,17,0));
            var clip = Own(new AnimationClip());
            void Bind(string property, float value, float change=0)
            {
                var curve = duration==0 ? new AnimationCurve(new Keyframe(0,value))
                    : AnimationCurve.Linear(0,value,duration,value+change);
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("",typeof(Animator),property),curve);
            }
            root.GetComponent<Animator>().applyRootMotion=true;
            var q = Quaternion.Euler(0,43,0);
            for(int i=0;i<4;i++) Bind("MotionQ."+"xyzw"[i],q[i]);
            Bind("MotionT.x",.2f);
            Bind("MotionT.y",0);
            Bind("MotionT.z",.3f);
            for(int i=0;i<4;i++) Bind("RootQ."+"xyzw"[i],q[i]);
            Bind("RootT.x",.2f);
            Bind("RootT.y",1);
            Bind("RootT.z",.3f);
            Bind("Left Arm Down-Up",.4f,.009f);
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.keepOriginalOrientation=keep;
            settings.loopBlendOrientation=true;
            AnimationUtility.SetAnimationClipSettings(clip,settings);
            Assert.AreEqual(duration,clip.length);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var type = typeof(ThumbnailGenerator);
            (Matrix4x4[], Color32[]) Capture(bool reference)
            {
                var copy = Object.Instantiate(root);
                try
                {
                    using var generator = new ThumbnailGenerator(copy,256);
                    var camera = (Camera)type.GetField("camera",flags).GetValue(generator);
                    Matrix4x4[] matrices=null;
                    void Record(Camera c)
                    {
                        if (c==camera) matrices=copy.GetComponentsInChildren<Transform>(true)
                            .Select(t=>t.localToWorldMatrix).ToArray();
                    }
                    Camera.onPreCull+=Record;
                    try
                    {
                        if (!reference)
                        {
                            var texture=Own(generator.Capture(clip,lens));
                            Assert.AreEqual(root.transform.position,copy.transform.position);
                            Assert.AreEqual(root.transform.rotation,copy.transform.rotation);
                            return (matrices,texture.GetPixels32());
                        }
                        copy.SetActive(true);
                        AnimationMode.StartAnimationMode();
                        try
                        {
                            AnimationMode.BeginSampling();
                            try { AnimationMode.SampleAnimationClip(copy,clip,0); }
                            finally { AnimationMode.EndSampling(); }
                            type.GetMethod("ApplyCameraPos",flags).Invoke(generator,new object[]{lens});
                            camera.Render();
                            return (matrices,Own((Texture2D)type.GetMethod("ReadRenderTextureToTexture2D",System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{camera.targetTexture})).GetPixels32());
                        }
                        finally { AnimationMode.StopAnimationMode(); }
                    }
                    finally { Camera.onPreCull-=Record; }
                }
                finally { Object.DestroyImmediate(copy); }
            }
            var (expected,pixels)=Capture(true);
            var (actual,icon)=Capture(false);
            var diff=pixels.Zip(icon,(x,y)=>!x.Equals(y)).Count(x=>x);
            var bones=expected.Zip(actual,(x,y)=>x!=y).Count(x=>x);
            Log($"yaw keep={keep} length={duration} root={expected[0].rotation.eulerAngles}/{actual[0].rotation.eulerAngles} position={expected[0].GetColumn(3)}/{actual[0].GetColumn(3)} transforms={bones}/{expected.Length} pixels={diff}");
            Assert.AreEqual(expected.Length,actual.Length);
            var preview=Pixels(Service.Render(avatar,lens,new[]{clip})[0]);
            Assert.Zero(pixels.Zip(preview,(x,y)=>!x.Equals(y)).Count(x=>x),"preview");
            Assert.Zero(bones);
            Assert.Zero(diff);
        }

        Color32[] Single(AnimationClip clip)
        {
            var copy = Object.Instantiate(root);
            try
            {
                var links = new ShapeLinks();
                links.Read(copy);
                using var generator = new ThumbnailGenerator(copy,256,links);
                return Own(generator.Capture(clip,lens)).GetPixels32();
            }
            finally { Object.DestroyImmediate(copy); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LimbPixelsMatchIndependentCaptures(bool musclesOnly)
        {
            HumanSetup();
            var limb = root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var patch = Patch("Sleeve",limb,Color.magenta,1.32f);
            patch.updateWhenOffscreen = false;
            var reference = new AvatarObjectReference();
            reference.Set(root.transform.Find("Face").gameObject);
            patch.gameObject.AddComponent<ModularAvatarBlendshapeSync>().Bindings.Add(
                new BlendshapeBinding { ReferenceMesh = reference, Blendshape = "Smile", LocalBlendshape = "Smile" });
            var vertices = patch.sharedMesh.vertices;
            patch.sharedMesh.vertices = vertices.Select(v => v + Vector3.left*.36f).ToArray();
            patch.localBounds = new Bounds(Vector3.zero,Vector3.one*5);
            var clips = Enumerable.Range(0,131).Select(i => {
                var c = Muscle(i%3*55);
                foreach(var binding in AnimationUtility.GetCurveBindings(c))
                    if(binding.type==typeof(Animator) && binding.propertyName.Contains(" ") && binding.propertyName!="Left Arm Down-Up")
                        AnimationUtility.SetEditorCurve(c,binding,null);
                if (!musclesOnly) AnimationUtility.SetEditorCurve(c,EditorCurveBinding.FloatCurve("Face",typeof(SkinnedMeshRenderer),
                    "material._Color.r"),AnimationCurve.Constant(0,1,.6f));
                AnimationUtility.SetEditorCurve(c,EditorCurveBinding.FloatCurve("",typeof(Animator),
                    "LeftHand.Index.1 Stretched"),AnimationCurve.Constant(0,1,.4f));
                AnimationUtility.SetEditorCurve(c,EditorCurveBinding.FloatCurve("Face",typeof(SkinnedMeshRenderer),
                    "blendShape.Smile"),AnimationCurve.Constant(0,1,i%3*45));
                return c;
            }).ToArray();
            var preview = new List<Texture2D>();
            var timer = Watch.StartNew();
            foreach (int offset in new[]{0,128})
                preview.AddRange(Service.Render(avatar,lens,clips.Skip(offset).Take(128).ToArray()));
            var previewMs = timer.Elapsed.TotalMilliseconds;
            var build = new Texture2D[clips.Length];
            var copy = Object.Instantiate(root);
            timer.Restart();
            try
            {
                var links = new ShapeLinks();
                links.Read(copy);
                using var generator = new ThumbnailGenerator(copy,256,links);

                Assert.IsFalse(copy.transform.Find("Sleeve").GetComponent<SkinnedMeshRenderer>().forceMatrixRecalculationPerRender);
                generator.CaptureBatchReadable(clips,lens,(i,t)=>build[i]=Own(t),(i,e)=>throw e);
            }
            finally { Object.DestroyImmediate(copy); }
            var buildMs = timer.Elapsed.TotalMilliseconds;
            Assert.IsFalse(patch.forceMatrixRecalculationPerRender);
            int p = 0, b = 0;
            for (int i=0;i<clips.Length;i++)
            {
                var expected = Single(clips[i]);
                if(i==0) Assert.IsTrue(expected.Any(pixel=>pixel.r>200 && pixel.b>200 && pixel.g<50));
                var a = Pixels(preview[i]);
                var c = build[i].GetPixels32();
                int dp=0, db=0;
                for(int j=0;j<expected.Length;j++)
                {
                    if(!a[j].Equals(expected[j])) dp++;
                    if(!c[j].Equals(expected[j])) db++;
                }
                if(i<3 || i>=128) Log($"limb musclesOnly={musclesOnly} index={i} previewDiff={dp} buildDiff={db}");
                p+=dp; b+=db;
            }
            Log($"limb musclesOnly={musclesOnly} previewMs={previewMs:F2} buildMs={buildMs:F2} previewDiff={p} buildDiff={b}");
            Assert.Zero(p+b);
        }

        [Test]
        public void QualityChangeRefreshesPreviewAndKeepsAtlasTilesSeparate()
        {
            int original = QualitySettings.antiAliasing;
            var copy = Object.Instantiate(root);
            try
            {
                var clips = new[] { Pose(0), Pose(100), Pose(30), Pose(75) };
                QualitySettings.antiAliasing = 0;
                var aliased = Pixels(Service.Render(avatar,lens,clips)[0]);
                int shots = Service.Shots;
                QualitySettings.antiAliasing = 4;
                var images = Service.Render(avatar,lens,clips);
                Assert.AreEqual(shots + clips.Length, Service.Shots);
                Assert.IsFalse(aliased.SequenceEqual(Pixels(images[0])));
                var icons = new Texture2D[clips.Length];
                using var generator = new ThumbnailGenerator(copy,256);
                generator.CaptureBatchReadable(clips,lens,(i,t)=>icons[i]=Own(t),(i,e)=>throw e);
                for (int i=0; i<clips.Length; i++)
                {
                    var expected = Single(clips[i]);
                    Assert.IsTrue(expected.SequenceEqual(Pixels(images[i])), "Preview " + i);
                    Assert.IsTrue(expected.SequenceEqual(icons[i].GetPixels32()), "Tile " + i);
                }
            }
            finally
            {
                QualitySettings.antiAliasing = original;
                Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void SkyboxAmbientMatchesUpdatedEnvironment()
        {
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var previous=RenderSettings.ambientProbe;
            var modeBefore=RenderSettings.ambientMode;
            var intensity=RenderSettings.ambientIntensity;
            var color=RenderSettings.ambientLight;
            try
            {
                UseLitFaces();
                var clip=Pose(20);
                Assert.IsTrue(RenderSettings.skybox);
                RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Skybox;
                RenderSettings.ambientProbe=default;
                var dirty=scene.isDirty;
                var before=Single(clip);
                var first=RenderSettings.ambientProbe;
                DynamicGI.UpdateEnvironment();
                var expected=Single(clip);
                var probe=RenderSettings.ambientProbe;
                int diff=before.Zip(expected,(a,b)=>!a.Equals(b)).Count(x=>x);
                Log($"ambient first={first[0,0]} updated={probe[0,0]},{probe[1,0]},{probe[2,0]} pixels={diff} dirty={dirty}/{scene.isDirty}");
                Assert.Greater(probe[0,0],0);
                Assert.Zero(diff);
                Assert.AreEqual(dirty,scene.isDirty);
                RenderSettings.ambientProbe=default;
                var preview=Pixels(Service.Render(avatar,lens,new[]{clip})[0]);
                Log($"ambient preview diff={preview.Zip(expected,(x,y)=>!x.Equals(y)).Count(x=>x)} center={expected[32896]}/{preview[32896]}");
                Assert.True(expected.SequenceEqual(preview));
                int shots=Service.Shots,bakes=Service.Bakes;
                for(int i=0;i<3;i++)
                {
                    Service.NotifyAssetsChanged();
                    Assert.True(Service.Recheck(EditorApplication.timeSinceStartup+1));
                    Assert.False(Service.PossiblyStale);
                    Service.Render(avatar,lens,new[]{clip});
                }
                Assert.AreEqual(shots,Service.Shots);
                Assert.AreEqual(bakes,Service.Bakes);
                foreach(var mode in new[]{UnityEngine.Rendering.AmbientMode.Flat,UnityEngine.Rendering.AmbientMode.Trilight,UnityEngine.Rendering.AmbientMode.Skybox})
                {
                    RenderSettings.ambientMode=mode;
                    RenderSettings.ambientLight=Color.black;
                    RenderSettings.ambientIntensity=0;
                    RenderSettings.ambientProbe=default;
                    var untouched=RenderSettings.ambientProbe;
                    var black=Single(clip);
                    Assert.AreEqual(untouched,RenderSettings.ambientProbe,mode.ToString());
                    Assert.True(black.SequenceEqual(Pixels(Service.Render(avatar,lens,new[]{clip})[0])));
                }
            }
            finally
            {
                Service.Clear();
                RenderSettings.ambientLight=color;
                RenderSettings.ambientMode=modeBefore;
                RenderSettings.ambientIntensity=intensity;
                RenderSettings.ambientProbe=previous;
            }
        }

        [Test]
        public void LitPreviewTracksSceneLight()
        {
            var light = Own(new GameObject("Sun")).AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(25,180,0);
            light.intensity = 2;
            UseLitFaces();
            var clip = Pose(20);
            Color32[] Photo() => Pixels(Service.Render(avatar,lens,new[]{clip})[0]);
            var before = Single(clip);
            var first = Photo();
            light.color = Color.red;
            light.transform.rotation = Quaternion.Euler(25,0,0);
            var after = Single(clip);
            var second = Photo();
            Log($"lighting mismatch={before.Where((c,i)=>!first[i].Equals(c)).Count()}/{after.Where((c,i)=>!second[i].Equals(c)).Count()} center={before[32896]}/{first[32896]} {after[32896]}/{second[32896]}");
            Assert.IsFalse(before.SequenceEqual(after));
            Assert.IsTrue(first.SequenceEqual(before) && second.SequenceEqual(after));
            light.enabled = false;
            Assert.IsTrue(Photo().SequenceEqual(Single(clip)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void IdleMatchesOfficialInsertionAndLoopSampling(bool optimized)
        {
            HumanSetup();
            var input = Own(new AnimationClip());
            var expected = Own(new AnimationClip { wrapMode=WrapMode.Loop });
            var settings = AnimationUtility.GetAnimationClipSettings(input);
            settings.loopTime=true;
            AnimationUtility.SetAnimationClipSettings(expected,settings);
            var binding = EditorCurveBinding.FloatCurve("",typeof(Animator),"Chest Front-Back");
            AnimationUtility.SetEditorCurve(input,binding,AnimationCurve.Constant(0,0,.2f));
            var curve = new AnimationCurve();
            curve.AddKey(0,.2f);
            curve.AddKey(15,.2f);
            for(float time=.5f;time<15;time+=.5f)
                curve.AddKey(time,.2f+(Mathf.PerlinNoise(time*.1f,10)-.5f)*.6f);
            expected.SetCurve("",typeof(Animator),binding.propertyName,curve);
            var result = Own(optimized ? MotionBuilder.CreateIdleClipFromAnalysis(
                new MotionBuilder.ClipAnalysisCache().Get(input),.6f,"Idle") : MotionBuilder.IdleAnimation(input,.6f));
            curve = AnimationUtility.GetEditorCurve(expected,binding);
            var actual = AnimationUtility.GetEditorCurve(result,binding);
            var animator = root.GetComponent<Animator>();
            float[] Sample(AnimationClip clip)
            {
                var graph = UnityEngine.Playables.PlayableGraph.Create();
                try
                {
                    var output = UnityEngine.Animations.AnimationPlayableOutput.Create(graph,"Motion",animator);
                    var playable = UnityEngine.Animations.AnimationClipPlayable.Create(graph,clip);
                    output.SetSourcePlayable(playable);
                    using var handler = new HumanPoseHandler(animator.avatar,root.transform);
                    var pose = new HumanPose();
                    var values = new List<float>();
                    foreach(var time in new[]{.125,.375,.75,3.25,14.875,15.125,17.75,30.375})
                    {
                        playable.SetTime(time);
                        graph.Evaluate(0);
                        handler.GetHumanPose(ref pose);
                        values.AddRange(pose.muscles);
                    }
                    return values.ToArray();
                }
                finally { graph.Destroy(); }
            }
            var a = Sample(expected);
            var b = Sample(result);
            var delta = a.Zip(b,(x,y)=>Mathf.Abs(x-y)).Max();
            var first = AnimationUtility.GetAnimationClipSettings(expected);
            var second = AnimationUtility.GetAnimationClipSettings(result);
            Log($"idle optimized={optimized} tangent={curve[1].inTangent:R}/{actual[1].inTangent:R} stop={first.stopTime}/{second.stopTime} muscleDelta={delta:R}");
            Assert.Greater(a.Max()-a.Min(),.01f);
            Assert.LessOrEqual(delta,1e-6f);
            Assert.AreEqual(JsonUtility.ToJson(first),JsonUtility.ToJson(second));
            Assert.AreEqual(curve.length,actual.length);
            for(int i=0;i<curve.length;i++)
            {
                Assert.AreEqual(curve[i],actual[i]);
                Assert.AreEqual(AnimationUtility.GetKeyLeftTangentMode(curve,i),AnimationUtility.GetKeyLeftTangentMode(actual,i));
                Assert.AreEqual(AnimationUtility.GetKeyRightTangentMode(curve,i),AnimationUtility.GetKeyRightTangentMode(actual,i));
            }
        }

        AnimationClip HumanSetup(bool alternate = false)
        {
            var bones = new List<Transform> { root.transform };
            Transform Bone(string name, Transform parent, float x, float y, float z=0)
            {
                var t = Child(alternate ? "B_"+name : name,parent).transform;
                if (alternate && name.EndsWith("UpperArm")) t.localRotation = Quaternion.Euler(0,0,4);
                if (alternate && name.EndsWith("LowerArm")) x *= 1.22f;
                t.localPosition = new Vector3(x,y,z);
                bones.Add(t);
                return t;
            }
            var hips = Bone("Hips",alternate ? Bone("Pivot",root.transform,0,0) : root.transform,0,.95f);
            var chest = Bone("Chest",Bone("Spine",hips,0,.16f),0,.22f);
            var head = Bone("Head",Bone("Neck",chest,0,.18f),0,.12f);
            Part(head,Vector3.forward*.24f,Vector3.one*.12f,Color.red);
            foreach (var side in new[]{"Left","Right"})
            {
                int s = side=="Left" ? -1 : 1;
                var thigh = Bone(side+"UpperLeg",hips,s*.1f,-.05f);
                var calf = Bone(side+"LowerLeg",thigh,0,-.42f,.02f);
                Bone(side+"Toes",Bone(side+"Foot",calf,0,-.41f,-.02f),0,0,.15f);
                var shoulder = Bone(side+"Shoulder",chest,s*.08f,.11f);
                var upper = Bone(side+"UpperArm",shoulder,s*.12f,0);
                var lower = Bone(side+"LowerArm",upper,s*.29f,0,-.01f);
                var hand = Bone(side+"Hand",lower,s*.26f,0,.01f);
                foreach (var arm in new[]{upper,lower})
                    Part(arm,Vector3.right*s*.13f,new Vector3(.33f,.14f,.14f),Color.blue);
                Part(hand,Vector3.zero,Vector3.one*.17f,Color.yellow);
            }
            var desc = new HumanDescription {
                skeleton=bones.Select(t=>new SkeletonBone { name=t.name,position=t.localPosition,
                    rotation=t.localRotation,scale=t.localScale }).ToArray(),
                human=bones.Skip(alternate ? 2 : 1).Select(t=>new HumanBone { boneName=t.name,humanName=alternate ? t.name.Substring(2) : t.name,
                    limit=new HumanLimit {useDefaultValues=true} }).ToArray(),
                upperArmTwist=.5f,lowerArmTwist=.5f,upperLegTwist=.5f,lowerLegTwist=.5f,armStretch=.05f,legStretch=.05f
            };
            var rig = Own(AvatarBuilder.BuildHumanAvatar(root,desc));
            Assert.IsTrue(rig.isValid && rig.isHuman);
            var animator = root.GetComponent<Animator>();
            animator.avatar = rig;
            animator.Rebind();
            Assert.AreSame(head,animator.GetBoneTransform(HumanBodyBones.Head));
            return Muscle(1);
        }

        // Without the fix this crashes Unity instead of failing.
        [Test]
        public void BuildIconsWithRootController()
        {
            var clip=HumanSetup();
            root.AddComponent<AvatarPoseLibrary>().data=new AvatarPoseData{categories={new PoseCategory{name="Group",
                poses={new PoseEntry{name="Sample",autoThumbnail=true,animationClip=clip}}}}};
            var expected=Build(false,clip).GetPixels32();
            var controller=Own(new UnityEditor.Animations.AnimatorController{name="Root"});
            controller.AddLayer("Root");
            controller.layers[0].stateMachine.AddState("Idle").motion=clip;
            root.GetComponent<Animator>().runtimeAnimatorController=controller;
            CollectionAssert.AreEqual(expected,Build(false,clip).GetPixels32());
        }

        [Test]
        public void TransferBody()
        {
            var clip=HumanSetup();
            for(int i=0;i<28;i++) Child("Extra"+i);
            var folder=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets","Transfer"+Guid.NewGuid().ToString("N")));
            try
            {
                var persistent=Object.Instantiate(clip);
                AssetDatabase.CreateAsset(persistent,folder+"/Pose.anim");
                var lib=root.AddComponent<AvatarPoseLibrary>();
                lib.data=new AvatarPoseData{categories={new PoseCategory{name="Hand",poses={new PoseEntry{animationClip=persistent}}}}};
                var asset=PoseCollection.Save(lib,folder+"/Poses.asset",lib.data.categories,Array.Empty<string>());
                var strip=Own(new Texture2D(512,256,TextureFormat.RGBA32,false));
                var left=Pixels(Service.Render(avatar,lens,new[]{persistent})[0]);
                Setup();
                HumanSetup(true);
                for(int i=0;i<28;i++) Child("Extra"+i);
                var other=root;
                var dest=other.AddComponent<AvatarPoseLibrary>();
                dest.data=new AvatarPoseData();
                other.transform.localScale=Vector3.one*.83f;
                var chest=other.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Chest);
                Part(chest,Vector3.down*.18f,new Vector3(1.08f,.96f,.66f),Color.magenta);
                Part(chest,Vector3.down*.45f,new Vector3(1.15f,.43f,.68f),Color.green);
                var plan=new CollectionPlan(dest,asset,CollectionPlan.Method.Merge);
                Assert.IsFalse(plan.nonHuman);
                plan.Apply();
                var applied=dest.data.categories.Single().poses.Single().animationClip;
                Assert.AreSame(persistent,applied);
                var right=Pixels(Service.Render(other.GetComponent<VRCAvatarDescriptor>(),lens,new[]{applied})[0]);
                Assert.Greater(right.Count(c=>c.r>220 && c.b>220 && c.g<20),500);
                var entry=dest.data.categories.Single().poses.Single();
                entry.name="Sample";
                entry.autoThumbnail=true;
                var settings=DynamicVariables.Settings;
                var size=settings.texSize;
                try
                {
                    settings.texSize=256;
                    CollectionAssert.AreEqual(right, Build(false,applied).GetPixels32());
                }
                finally { settings.texSize=size; }
                strip.SetPixels32(0,0,256,256,left);
                strip.SetPixels32(256,0,256,256,right);
                strip.Apply();
                if(Application.isBatchMode) File.WriteAllBytes("Transfer-"+Mode+".png",strip.EncodeToPNG());
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }
        AnimationClip Muscle(int i)
        {
            var clip = Own(new AnimationClip());
            void Curve(string key,float v,Type type=null,string path="") =>
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,type??typeof(Animator),key),
                    AnimationCurve.Constant(0,1,v));
            foreach (var name in HumanTrait.MuscleName)
                Curve(name,name=="Left Arm Down-Up" ? .6f-i*.01f : name=="Head Turn Left-Right" ? .2f : 0);
            foreach (var axis in "xyz") { Curve("RootT."+axis,axis=='y'?1:0); Curve("RootQ."+axis,0); }
            Curve("RootQ.w",1);
            for(int k=0;k<28;k++) Curve("m_LocalPosition.y",0,typeof(Transform),"Extra"+k);
            return clip;
        }

        [Test]
        public void FullRequest()
        {
            var a = HumanSetup();
            var b = Muscle(80);
            var aba = Service.Render(avatar,lens,new[]{a,b,Own(Object.Instantiate(a))});
            CollectionAssert.AreEqual(Pixels(aba[0]),Pixels(aba[2]));
            Assert.IsFalse(Pixels(aba[0]).SequenceEqual(Pixels(aba[1])));
            for(int i=0;i<380;i++) Child("Extra"+i);
            for(int i=0;i<26;i++) Part(root.transform,Vector3.zero,Vector3.one*.01f,Color.red);
            var clips = Enumerable.Range(1,85).Select(Muscle).ToArray();
            Log($"scale components={root.GetComponentsInChildren<Component>().Length} transforms={root.GetComponentsInChildren<Transform>().Length} renderers={root.GetComponentsInChildren<Renderer>().Length} triangles={root.GetComponentsInChildren<MeshFilter>().Sum(f=>f.sharedMesh.triangles.Length/3)} curves={AnimationUtility.GetCurveBindings(clips[0]).Length}");
            double Measure(string label,int expected)
            {
                int shots = Service.Shots;
                var time = Watch.StartNew();
                var frames = Service.RenderFrames(avatar,lens,clips);
                time.Stop();
                Log($"{label} totalMs={time.Elapsed.TotalMilliseconds:F2} shots={Service.Shots-shots}");
                Assert.IsTrue(frames.All(f=>f.Image),frames[0].Warning);
                Assert.AreEqual(expected,Service.Shots-shots);
                return time.Elapsed.TotalMilliseconds;
            }
            Measure("cold",85);
            double warm = Measure("warm",0);
            Service.NotifyAssetsChanged();
            var timer=Watch.StartNew();
            Assert.True(Service.Recheck(EditorApplication.timeSinceStartup+1));
            Log($"settled recheck ms={timer.Elapsed.TotalMilliseconds:F3}");
            Measure("unrelated import",0);
            int checks=0;
            for(int i=0;i<200;i++)
            {
                double now=i*.01;
                Service.Schedule(now);
                if(Service.Recheck(now)) checks++;
            }
            Assert.AreEqual(2,checks);
            Assert.True(Service.Recheck(3));
            AnimationUtility.SetEditorCurve(clips[0],EditorCurveBinding.FloatCurve("",typeof(Animator),"Left Arm Down-Up"),AnimationCurve.Constant(0,1,.99f));
            Measure("edit",1);
            var library = root.AddComponent<AvatarPoseLibrary>();
            library.data = new AvatarPoseData { name="Renamed" };
            Array.Reverse(clips);
            Measure("sort",0);
            Assert.Less(warm,50);
        }


        [Test]
        public void ResumeAndIsolate()
        {
            var clips = new[]{Pose(10),Pose(20),Pose(30)};
            int start = Service.Shots;
            Assert.Throws<OperationCanceledException>(()=>Service.Render(avatar,lens,clips,j=>j==2));
            Assert.AreEqual(start+2,Service.Shots);
            var result = LoggingTests.MissingClip(()=>Service.RenderFrames(avatar,lens,new[]{clips[0],null,clips[2]}));
            Assert.IsTrue(result[0].Image && result[1].Failed && result[2].Image);
            Service.Render(avatar,lens,clips);
            Assert.AreEqual(start+3,Service.Shots);
            int baked = Service.Bakes;
            typeof(Service).GetMethod("ReleaseScene",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).Invoke(null,null);
            var library = root.AddComponent<AvatarPoseLibrary>();
            var window = UnityEditor.Editor.CreateEditor(library);
            Object.DestroyImmediate(window);
            Service.Render(avatar,lens,clips);
            Assert.AreEqual(baked,Service.Bakes);
            Assert.AreEqual(start+3,Service.Shots);
            Object.DestroyImmediate(root);
            typeof(Service).GetMethod("Maintain",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).Invoke(null,null);
            Assert.Zero(Service.Bytes);
        }

        [Test]
        public void DependencyEdits()
        {
            var clips = new[]{Pose(40)};
            var skin = root.GetComponentInChildren<SkinnedMeshRenderer>();
            var bone = Child("Wrist");
            var accessory = Child("Charm");
            var proxy = accessory.AddComponent<ModularAvatarBoneProxy>();
            proxy.target = bone.transform;
            Service.Render(avatar,lens,clips);
            void Check(Action edit,string what)
            {
                int count = Service.Bakes;
                edit();
                Assert.IsTrue(Service.Render(avatar,lens,clips)[0],what);
                Assert.AreEqual(count+1,Service.Bakes,what);
            }
            Check(()=>skin.enabled=false,"clothes");
            Check(()=>bone.transform.localPosition=Vector3.up,"bone");
            Check(()=>proxy.attachmentMode=BoneProxyAttachmentMode.AsChildAtRoot,"MA");
            Check(()=>skin.sharedMaterial.color=Color.white,"material");
            Check(()=>{
                var v = skin.sharedMesh.vertices;
                v[0] += Vector3.right;
                skin.sharedMesh.vertices=v;
            },"mesh");
        }

        [Test]
        public void PreserveIcon()
        {
            var clip = Pose(25);
            var icon = Own(new Texture2D(8,8));
            icon.SetPixels(Enumerable.Repeat(Color.black,64).ToArray());
            icon.SetPixel(0,0,Color.magenta);
            icon.Apply();
            var library = root.AddComponent<AvatarPoseLibrary>();
            library.data = new AvatarPoseData { name="Test", categories = { new PoseCategory {
                name="Group", poses={ new PoseEntry { name="Sample", animationClip=clip,autoThumbnail=true,thumbnail=icon } } } } };
            AnimationMode.StartAnimationMode();
            try
            {
                var built = Build(false,clip);
                Assert.AreEqual(icon.width,built.width);
                CollectionAssert.AreEqual(icon.GetPixels32(),built.GetPixels32());
                Assert.IsTrue(AnimationMode.InAnimationMode());
            }
            finally { AnimationMode.StopAnimationMode(); }
        }


        [Test]
        public void TargetStatus()
        {
            var foreign = Pose(20);
            var removed = Pose(30);
            var moved = Pose(40);
            var tag = Child("Removed");
            tag.tag = "EditorOnly";
            var proxy = Child("Moved").AddComponent<ModularAvatarBoneProxy>();
            proxy.attachmentMode = BoneProxyAttachmentMode.AsChildAtRoot;
            proxy.target = Child("Bone").transform;
            Part(proxy.transform,Vector3.up,Vector3.one*.2f,Color.green);
            void Bind(AnimationClip c,string path) => AnimationUtility.SetEditorCurve(c,
                EditorCurveBinding.FloatCurve(path,typeof(Transform),"m_LocalPosition.x"),AnimationCurve.Constant(0,1,.1f));
            Bind(foreign,"OtherAvatar");
            Bind(removed,"Removed");
            Bind(moved,"Moved");
            var clips = new[]{foreign,removed,moved};
            var frames = Service.RenderFrames(avatar,lens,clips);
            Assert.IsTrue(frames.All(f=>f.Image));
            Assert.IsNull(frames[0].Warning);
            StringAssert.Contains("Removed",frames[1].Warning);
            Assert.IsNull(frames[2].Warning);
            int shots = Service.Shots;
            Assert.AreEqual(frames[1].Warning,Service.RenderFrames(avatar,lens,clips)[1].Warning);
            Assert.AreEqual(shots,Service.Shots);
        }

        [Test]
        public void SingleHopSync()
        {
            var b = Patch("B",root.transform,Color.blue,.6f);
            var c = Patch("C",root.transform,Color.green,.4f);
            void Link(GameObject from, GameObject to)
            {
                var sync = to.AddComponent<ModularAvatarBlendshapeSync>();
                var reference = new AvatarObjectReference();
                reference.Set(from);
                sync.Bindings.Add(new BlendshapeBinding {ReferenceMesh=reference,Blendshape="Smile",LocalBlendshape="Smile"});
            }
            Link(root.transform.Find("Face").gameObject,b.gameObject);
            Link(b.gameObject,c.gameObject);
            var links = new ShapeLinks();
            links.Read(root);
            root.transform.Find("Face").GetComponent<SkinnedMeshRenderer>().SetBlendShapeWeight(0,80);
            typeof(ShapeLinks).GetMethod("Apply",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(links,null);
            Assert.AreEqual(80,b.GetBlendShapeWeight(0));
            Assert.Zero(c.GetBlendShapeWeight(0));
        }


        [Test]
        public void FailedPreparationStopsBatch()
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var field = typeof(Service).GetField("prepare",flags);
            var original = field.GetValue(null);
            var first = Pose(5);
            var image = Service.Render(avatar,lens,new[]{first})[0];
            typeof(Service).GetMethod("ReleaseScene",flags).Invoke(null,null);
            int attempts = 0;
            try
            {
                field.SetValue(null,(Action<GameObject>)(_ => { attempts++; throw new InvalidOperationException("prepare"); }));
                Assert.Throws<InvalidOperationException>(()=>Service.RenderFrames(avatar,lens,Enumerable.Range(1,85).Select(Pose).ToArray()));
                Assert.AreEqual(1,attempts);
                Assert.AreSame(image,Service.Render(avatar,lens,new[]{first})[0]);
            }
            finally { field.SetValue(null,original); }
            Service.Render(avatar,lens,new[]{Pose(11)});
            int count = Service.Bakes;
            var frames = LoggingTests.MissingClip(()=>Service.RenderFrames(avatar,lens,new[]{null,Pose(12)}));
            Assert.IsTrue(frames[0].Failed && frames[1].Image);
            Assert.AreEqual(count,Service.Bakes);
        }

        [Test]
        public void AnimatedPropertiesDoNotLeakAcrossPoses()
        {
            var plain = HumanSetup();
            var body = root.GetComponentsInChildren<MeshRenderer>()[0];
            var bodyPath = AnimationUtility.CalculateTransformPath(body.transform, root.transform);

            // 1. Material color animation on MeshRenderer
            var matClip = Own(Object.Instantiate(plain));
            foreach (var c in "rgba")
                AnimationUtility.SetEditorCurve(matClip,
                    EditorCurveBinding.FloatCurve(bodyPath, typeof(MeshRenderer), "material._Color." + c),
                    AnimationCurve.Constant(0, 1, c == 'b' ? 0 : 1));

            // 2. Light intensity & enabled animation (with a lit cube so it affects pixels)
            var litObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            litObj.name = "LitSphere";
            litObj.transform.SetParent(root.transform, false);
            litObj.transform.localPosition = new Vector3(0, 1.15f, 0.25f);
            litObj.transform.localScale = Vector3.one * 0.35f;
            var litMat = Own(new Material(Shader.Find("Standard")) { color = Color.white });
            litObj.GetComponent<Renderer>().sharedMaterial = litMat;

            var lightObj = Child("Lamp");
            lightObj.transform.localPosition = new Vector3(0, 1.3f, 1.0f);
            var lamp = lightObj.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.range = 5f;
            lamp.color = Color.red;
            lamp.intensity = 0f;
            lamp.enabled = false;
            var lightClip = Own(Object.Instantiate(plain));
            AnimationUtility.SetEditorCurve(lightClip,
                EditorCurveBinding.FloatCurve("Lamp", typeof(Light), "m_Enabled"),
                AnimationCurve.Constant(0, 1, 1));
            AnimationUtility.SetEditorCurve(lightClip,
                EditorCurveBinding.FloatCurve("Lamp", typeof(Light), "m_Intensity"),
                AnimationCurve.Constant(0, 1, 10));

            // 3. ParentConstraint weight & enabled animation
            var anchorA = Child("AnchorA").transform;
            anchorA.localPosition = new Vector3(0, 1.1f, 0.3f);
            var anchorB = Child("AnchorB").transform;
            anchorB.localPosition = new Vector3(0.45f, 1.4f, 0.3f);
            var constrained = GameObject.CreatePrimitive(PrimitiveType.Cube);
            constrained.name = "ConstrainedProp";
            constrained.transform.SetParent(root.transform, false);
            constrained.transform.localPosition = anchorA.localPosition;
            constrained.transform.localScale = Vector3.one * 0.2f;
            constrained.GetComponent<Renderer>().sharedMaterial = Paint(Color.green);
            var constraint = constrained.AddComponent<UnityEngine.Animations.ParentConstraint>();
            constraint.AddSource(new UnityEngine.Animations.ConstraintSource { sourceTransform = anchorB, weight = 1f });
            constraint.constraintActive = true;
            constraint.weight = 0f;
            constraint.enabled = false;
            var constraintClip = Own(Object.Instantiate(plain));
            AnimationUtility.SetEditorCurve(constraintClip,
                EditorCurveBinding.FloatCurve("ConstrainedProp", typeof(UnityEngine.Animations.ParentConstraint), "m_Enabled"),
                AnimationCurve.Constant(0, 1, 1));
            AnimationUtility.SetEditorCurve(constraintClip,
                EditorCurveBinding.FloatCurve("ConstrainedProp", typeof(UnityEngine.Animations.ParentConstraint), "m_Weight"),
                AnimationCurve.Constant(0, 1, 1));

            // 4. Component.enabled on an AudioSource + ParticleSystem emission property
            var fxObj = Child("FxNode");
            var ps = fxObj.AddComponent<ParticleSystem>();
            var emission = ps.emission;
            emission.enabled = false;
            var audioSrc = fxObj.AddComponent<AudioSource>();
            audioSrc.enabled = false;
            var miscClip = Own(Object.Instantiate(plain));
            AnimationUtility.SetEditorCurve(miscClip,
                EditorCurveBinding.FloatCurve("FxNode", typeof(AudioSource), "m_Enabled"),
                AnimationCurve.Constant(0, 1, 1));
            AnimationUtility.SetEditorCurve(miscClip,
                EditorCurveBinding.FloatCurve("FxNode", typeof(ParticleSystem), "EmissionModule.enabled"),
                AnimationCurve.Constant(0, 1, 1));

            Service.Clear();
            var baseline = Pixels(Service.Render(avatar, lens, new[] { plain })[0]);

            // Render sequence mixing PlayableGraph clips and AnimationMode-fallback clips in one batch
            Service.Clear();
            var plain2 = Own(Object.Instantiate(plain));
            var plain3 = Own(Object.Instantiate(plain));
            var plain4 = Own(Object.Instantiate(plain));
            var plain5 = Own(Object.Instantiate(plain));
            var batch = Service.Render(avatar, lens, new[] { plain, matClip, plain2, lightClip, plain3, constraintClip, plain4, miscClip, plain5 });

            int Diff(Texture2D tex) => Pixels(tex).Zip(baseline, (a, b) => a.Equals(b) ? 0 : 1).Sum();
            Log($"property baseline diff={Diff(batch[0])}/{Diff(batch[2])}");
            Assert.Greater(Diff(batch[1]), 100, "material._Color animation must visibly affect its own frame");
            Assert.Zero(Diff(batch[2]), "material._Color must not leak into the following pose");
            Assert.Zero(Diff(batch[4]), "Light animation must not leak into the following pose");
            Assert.Zero(Diff(batch[6]), "ParentConstraint animation must not leak into the following pose");
            Assert.Zero(Diff(batch[8]), "Component.enabled / ParticleSystem animation must not leak into the following pose");
            Assert.IsFalse(lamp.enabled, "Source Light must remain untouched");
            Assert.IsFalse(constraint.enabled, "Source ParentConstraint must remain untouched");
            Assert.IsFalse(audioSrc.enabled, "Source AudioSource must remain untouched");

            // Also verify build-time ThumbnailGenerator.CaptureBatchReadable does not leak
            var copy = Own(Object.Instantiate(root));
            using var gen = new ThumbnailGenerator(copy, 64);
            var captured = new Texture2D[3];
            gen.CaptureBatchReadable(new[] { plain, matClip, plain2 }, lens,
                (idx, tex) => captured[idx] = Own(tex),
                (idx, ex) => Assert.Fail(ex.ToString()));
            CollectionAssert.AreEqual(captured[0].GetPixels32(), captured[2].GetPixels32(),
                "CaptureBatchReadable must not leak material._Color to the following pose");
        }

        [Test]
        public void FingerprintDetectsBonesAndRendererFieldChanges()
        {
            var clip = HumanSetup();
            var hips = root.transform.Find("Hips");
            var skin = Patch("SkinnedProp", root.transform, Color.magenta, 1.0f);
            var meshRenderer = root.GetComponentsInChildren<MeshRenderer>()[0];
            var animator = root.GetComponent<Animator>();

            Service.Render(avatar, lens, new[] { clip });

            void Check(Action edit, string what)
            {
                int before = Service.Bakes;
                edit();
                Assert.IsTrue(Service.Render(avatar, lens, new[] { clip })[0], what);
                Assert.AreEqual(before + 1, Service.Bakes, what);
            }

            Check(() => skin.bones = new[] { hips }, "SkinnedMeshRenderer.bones");
            Check(() => skin.quality = SkinQuality.Bone1, "SkinnedMeshRenderer.quality");
            Check(() => skin.localBounds = new Bounds(Vector3.up, Vector3.one * 2f), "SkinnedMeshRenderer.localBounds");
            Check(() => meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off, "MeshRenderer.shadowCastingMode");
            Check(() => animator.cullingMode = AnimatorCullingMode.CullCompletely, "Animator.cullingMode");
        }

        [Test]
        public void IdleSceneRetainedWhileInspectorOpenAndReleasedOnCloseOrAvatarChange()
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var lastUseField = typeof(Service).GetField("lastUse", flags);
            var templateField = typeof(Service).GetField("template", flags);
            var maintainMethod = typeof(Service).GetMethod("Maintain", flags);

            var lib = root.AddComponent<AvatarPoseLibrary>();
            lib.isInitialized = true;
            lib.data = new AvatarPoseData { name = "IdleTest" };
            var ui = (AvatarPoseLibraryEditor)Editor.CreateEditor(lib);
            try
            {
                var clipA = Pose(15);
                var clipB = Pose(30);
                int bakes0 = Service.Bakes;
                Service.Render(avatar, lens, new[] { clipA });
                Assert.AreEqual(bakes0 + 1, Service.Bakes);
                Assert.IsNotNull(templateField.GetValue(null));
                Assert.Greater(Service.PreparedSceneBytes, 0L);
                Assert.LessOrEqual(Service.PreparedSceneBytes, Service.IdleSceneBudget);

                // Simulate >60s idle while Inspector is still showing this avatar -> must keep prepared scene
                lastUseField.SetValue(null, EditorApplication.timeSinceStartup - 120.0);
                maintainMethod.Invoke(null, null);
                Assert.IsNotNull(templateField.GetValue(null), "Prepared scene must stay alive while Inspector shows this avatar");

                // Adding a new pose after >60s idle must not rebake
                Service.Render(avatar, lens, new[] { clipB });
                Assert.AreEqual(bakes0 + 1, Service.Bakes, "Should reuse kept prepared scene without rebaking");

                // Switching Inspector to another avatar must release the old avatar's prepared scene
                var otherRoot = Own(new GameObject("OtherAvatar", typeof(Animator), typeof(VRCAvatarDescriptor)));
                var otherLib = otherRoot.AddComponent<AvatarPoseLibrary>();
                otherLib.isInitialized = true;
                otherLib.data = new AvatarPoseData { name = "Other" };
                var otherUi = (AvatarPoseLibraryEditor)Editor.CreateEditor(otherLib);
                try
                {
                    Object.DestroyImmediate(ui);
                    ui = null;
                    Assert.IsNull(templateField.GetValue(null), "Prepared scene must release when Inspector closes / switches avatar");
                }
                finally
                {
                    if (otherUi) Object.DestroyImmediate(otherUi);
                }
            }
            finally
            {
                if (ui) Object.DestroyImmediate(ui);
            }
        }

        [Test]
        public void RepaintsAndContinuousImportsCannotStarvePreview()
        {
            var lib = root.AddComponent<AvatarPoseLibrary>();
            lib.isInitialized = true;
            lib.data = new AvatarPoseData();
            var ui = (AvatarPoseLibraryEditor)Editor.CreateEditor(lib);
            try
            {
                var pose = new PoseEntry { animationClip = Pose(0) };
                ui.QueuePreview(new[] { pose }, 10);
                for (int i = 1; i <= 4; i++)
                    ui.QueuePreview(new[] { pose, new PoseEntry { animationClip = pose.animationClip } }, 10 + .01 * i);
                Assert.AreEqual(10.05, ui.AutoCoalesceUntil, 1e-6);
                for (int i = 1; i <= 5; i++)
                {
                    ui.QueuePreview(new[] { new PoseEntry { animationClip = Pose(i) } }, 10 + .04 * i);
                    Assert.AreEqual(Math.Min(10.2, 10.05 + .04 * i), ui.AutoCoalesceUntil, 1e-6);
                }
            }
            finally { Object.DestroyImmediate(ui); }
        }

        [Test]
        public void RapidSuccessionClipsCoalesceIntoOnePreviewRequest()
        {
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "Coalesce" + Guid.NewGuid().ToString("N")));
            AvatarPoseLibraryEditor ui = null;
            try
            {
                var clips = Enumerable.Range(0, 5).Select(i =>
                {
                    var c = new AnimationClip { name = "Burst" + i };
                    AnimationUtility.SetEditorCurve(c,
                        EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile"),
                        AnimationCurve.Constant(0, 1, i * 20));
                    AssetDatabase.CreateAsset(c, $"{folder}/Burst{i}.anim");
                    return c;
                }).ToArray();
                AssetDatabase.SaveAssets();

                var lib = root.AddComponent<AvatarPoseLibrary>();
                lib.isInitialized = true;
                lib.data = new AvatarPoseData { name = "Burst" };
                ui = (AvatarPoseLibraryEditor)Editor.CreateEditor(lib);
                ui.automatic = true;
                var group = new PoseCategory { name = "G" };
                lib.data.categories.Add(group);

                int callsBefore = Service.RenderCalls;
                int bakesBefore = Service.Bakes;
                for (int i = 0; i < clips.Length; i++)
                {
                    ui.Receive(new Object[] { clips[i] }, group, false);
                }
                ui.FlushPendingPreviews(progress: false);

                Assert.AreEqual(callsBefore + 1, Service.RenderCalls, "Five rapid clips must coalesce into a single RenderFrames call");
                Assert.AreEqual(bakesBefore + 1, Service.Bakes);
                for (int i = 0; i < clips.Length; i++)
                {
                    Assert.IsTrue(ui.images.TryGetValue(clips[i].GetInstanceID(), out var frame) && frame.Image,
                        $"Missing preview image for clip {i}");
                }
            }
            finally
            {
                if (ui) Object.DestroyImmediate(ui);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void ShortcutsInvalidateOnEditUndoReimportAndExternalMaterialEdit()
        {
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "Inv" + Guid.NewGuid().ToString("N")));
            AvatarPoseLibraryEditor ui = null;
            try
            {
                var matPath = folder + "/Tint.mat";
                var persistentMat = new Material(Shader.Find("Unlit/Color")) { color = Color.blue };
                AssetDatabase.CreateAsset(persistentMat, matPath);

                var clipPath = folder + "/Pose.anim";
                var persistentClip = new AnimationClip { name = "PersistentPose" };
                AnimationUtility.SetEditorCurve(persistentClip,
                    EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile"),
                    AnimationCurve.Constant(0, 1, 0));
                AssetDatabase.CreateAsset(persistentClip, clipPath);
                AssetDatabase.SaveAssets();

                var body = root.GetComponentsInChildren<MeshRenderer>()[0];
                body.sharedMaterial = persistentMat;

                var lib = root.AddComponent<AvatarPoseLibrary>();
                lib.isInitialized = true;
                lib.data = new AvatarPoseData { name = "InvTest" };
                ui = (AvatarPoseLibraryEditor)Editor.CreateEditor(lib);

                var basePixels = Pixels(Service.Render(avatar, lens, new[] { persistentClip })[0]);

                // 1. Avatar edit (move object) + 2. Undo
                Undo.IncrementCurrentGroup();
                Undo.RecordObject(body.transform, "Move Body");
                body.transform.localPosition += Vector3.right * 0.4f;
                int bakesBeforeMove = Service.Bakes;
                var movedPixels = Pixels(Service.Render(avatar, lens, new[] { persistentClip })[0]);
                Assert.AreEqual(bakesBeforeMove + 1, Service.Bakes, "Moving object must trigger rebake");
                Assert.Greater(basePixels.Zip(movedPixels, (a, b) => a.Equals(b) ? 0 : 1).Sum(), 100, "Moved object must change preview pixels");

                int bakesBeforeUndo = Service.Bakes;
                Undo.PerformUndo();
                var undonePixels = Pixels(Service.Render(avatar, lens, new[] { persistentClip })[0]);
                Assert.AreEqual(bakesBeforeUndo + 1, Service.Bakes, "Undo must trigger rebake");
                CollectionAssert.AreEqual(basePixels, undonePixels, "Undo must restore original preview pixels");

                // 3. External material edit (direct property mutation outside Inspector)
                int bakesBeforeMat = Service.Bakes;
                persistentMat.color = Color.yellow;
                var yellowPixels = Pixels(Service.Render(avatar, lens, new[] { persistentClip })[0]);
                Assert.AreEqual(bakesBeforeMat + 1, Service.Bakes, "Material edit outside Inspector must trigger rebake");
                Assert.Greater(basePixels.Zip(yellowPixels, (a, b) => a.Equals(b) ? 0 : 1).Sum(), 100, "Material edit must change preview pixels");

                // 4. Asset reimport on disk (.mat and .anim)
                EditorUtility.SetDirty(persistentMat);
                AssetDatabase.SaveAssets();
                var matYaml = File.ReadAllText(matPath);
                var updatedYaml = System.Text.RegularExpressions.Regex.Replace(
                    matYaml,
                    @"_Color:\s*\{r:\s*[^,]+,\s*g:\s*[^,]+,\s*b:\s*[^,]+,\s*a:\s*[^}]+\}",
                    "_Color: {r: 0, g: 1, b: 0, a: 1}");
                File.WriteAllText(matPath, updatedYaml);
                int bakesBeforeReimport = Service.Bakes;
                AssetDatabase.ImportAsset(matPath, ImportAssetOptions.ForceSynchronousImport);
                var greenPixels = Pixels(Service.Render(avatar, lens, new[] { persistentClip })[0]);
                Assert.AreEqual(bakesBeforeReimport + 1, Service.Bakes, "Material asset reimport must trigger rebake");
                Assert.Greater(yellowPixels.Zip(greenPixels, (a, b) => a.Equals(b) ? 0 : 1).Sum(), 100, "Reimported material must change preview pixels");

                // Clip reimport after disk edit
                int shotsBeforeClipEdit = Service.Shots;
                AnimationUtility.SetEditorCurve(persistentClip,
                    EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile"),
                    AnimationCurve.Constant(0, 1, 100));
                EditorUtility.SetDirty(persistentClip);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(clipPath, ImportAssetOptions.ForceSynchronousImport);
                var smilingPixels = Pixels(Service.Render(avatar, lens, new[] { persistentClip })[0]);
                Assert.AreEqual(shotsBeforeClipEdit + 1, Service.Shots, "Clip asset reimport must re-render clip");
                Assert.Greater(greenPixels.Zip(smilingPixels, (a, b) => a.Equals(b) ? 0 : 1).Sum(), 10, "Reimported clip must update preview pixels");
            }
            finally
            {
                if (ui) Object.DestroyImmediate(ui);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void DressedAvatarUnifiedBuildRemapsMergeArmatureBoneProxyBlendshapeSyncAndParameters()
        {
            HumanSetup();
            var hips = root.transform.Find("Hips");
            var outfit = Child("Outfit");
            var arm = Child("Armature", outfit.transform);
            var outfitHips = Child("Hips", arm.transform).transform;
            outfitHips.SetPositionAndRotation(hips.position, hips.rotation);
            var outfitProp = Child("Ribbon", outfitHips).transform;
            Part(outfitProp, Vector3.zero, Vector3.one * 0.1f, Color.magenta);
            arm.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(root);

            var proxyObj = Child("Charm");
            var proxy = proxyObj.AddComponent<ModularAvatarBoneProxy>();
            proxy.attachmentMode = BoneProxyAttachmentMode.AsChildAtRoot;
            proxy.target = hips;
            Part(proxyObj.transform, Vector3.zero, Vector3.one * 0.1f, Color.green);

            var badge = Patch("Badge", root.transform, Color.cyan, 0.8f);
            var sync = badge.gameObject.AddComponent<ModularAvatarBlendshapeSync>();
            var refMesh = new AvatarObjectReference();
            refMesh.Set(root.transform.Find("Face").gameObject);
            sync.Bindings.Add(new BlendshapeBinding { ReferenceMesh = refMesh, Blendshape = "Smile", LocalBlendshape = "Smile" });

            var clip = Own(new AnimationClip { name = "DressedPose" });
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Outfit/Armature/Hips/Ribbon", typeof(Transform), "m_LocalPosition.x"),
                AnimationCurve.Constant(0, 1, 0.25f));
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Charm", typeof(Transform), "m_LocalPosition.y"),
                AnimationCurve.Constant(0, 1, 0.5f));
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile"),
                AnimationCurve.Constant(0, 1, 85f));

            var libHost = Child("LibHost");
            var maParams = libHost.AddComponent<ModularAvatarParameters>();
            var lib = libHost.AddComponent<AvatarPoseLibrary>();
            lib.data = new AvatarPoseData
            {
                name = "Dressed",
                categories = { new PoseCategory { name = "G", poses = { new PoseEntry { name = "P1", animationClip = clip, autoThumbnail = false } } } }
            };
            var updated = lib.data.UpdateParameter();
            string origPoseParam = updated.Parameters.Single();
            maParams.parameters.Add(new ParameterConfig
            {
                nameOrPrefix = origPoseParam,
                remapTo = "RenamedPoseParam",
                syncType = ParameterSyncType.Int,
            });

            var copy = Own(Object.Instantiate(root));
            copy.SetActive(true);
            using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);

            var desc = copy.GetComponent<VRCAvatarDescriptor>();
            var fxLayer = desc.baseAnimationLayers.Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
            var fxCtrl = fxLayer.animatorController as UnityEditor.Animations.AnimatorController;
            Assert.IsNotNull(fxCtrl);
            Assert.IsTrue(fxCtrl.parameters.Any(p => p.name == "RenamedPoseParam"),
                "FX controller must contain remapped parameter from ancestor ModularAvatarParameters");

            var poseFxClips = fxCtrl.layers
                .SelectMany(l => l.stateMachine.states)
                .Select(s => s.state.motion as AnimationClip)
                .Where(c => c != null && c.name.Contains("DressedPose"))
                .ToArray();
            Assert.IsNotEmpty(poseFxClips);
            var movedRibbon = copy.GetComponentsInChildren<Transform>(true).Single(t => t.name.StartsWith("Ribbon", StringComparison.Ordinal));
            var expectedRibbonPath = AnimationUtility.CalculateTransformPath(movedRibbon, copy.transform);
            StringAssert.StartsWith("Hips/Ribbon", expectedRibbonPath);
            var allBindings = poseFxClips.SelectMany(AnimationUtility.GetCurveBindings).ToArray();
            Assert.IsTrue(allBindings.Any(b => b.path == expectedRibbonPath && b.propertyName == "m_LocalPosition.x"),
                $"MergeArmature child curve must be remapped to {expectedRibbonPath}");
            Assert.IsTrue(allBindings.Any(b => b.path == "Hips/Charm" && b.propertyName == "m_LocalPosition.y"),
                "BoneProxy object curve must be remapped to Hips/Charm");
            Assert.IsTrue(allBindings.Any(b => b.path == "Badge" && b.propertyName == "blendShape.Smile"),
                "BlendshapeSync target Badge must receive synced blendShape.Smile curve");
        }

        [Test]
        public void DressedAvatarLayerOrderRespectsPriorityAndHierarchy()
        {
            HumanSetup();

            UnityEditor.Animations.AnimatorController MakeSingleLayerController(string layerName)
            {
                var c = Own(new UnityEditor.Animations.AnimatorController { name = layerName });
                var sm = Own(new UnityEditor.Animations.AnimatorStateMachine { name = layerName });
                var st = Own(new UnityEditor.Animations.AnimatorState { name = layerName + "State", writeDefaultValues = true });
                sm.states = new[] { new UnityEditor.Animations.ChildAnimatorState { state = st } };
                sm.defaultState = st;
                c.layers = new[]
                {
                    new UnityEditor.Animations.AnimatorControllerLayer
                    {
                        name = layerName,
                        defaultWeight = 1f,
                        stateMachine = sm,
                    }
                };
                return c;
            }

            void AddMergedAnimator(string name, int priority)
            {
                var host = Child("Merge" + name);
                var ma = host.AddComponent<ModularAvatarMergeAnimator>();
                ma.animator = MakeSingleLayerController(name + "Layer");
                ma.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
                ma.pathMode = MergeAnimatorPathMode.Absolute;
                ma.layerPriority = priority;
                ma.matchAvatarWriteDefaults = true;
            }

            AddMergedAnimator("Early", 0);
            AddMergedAnimator("Before", 1);

            var libHost = Child("Library");
            var lib = libHost.AddComponent<AvatarPoseLibrary>();
            lib.data = new AvatarPoseData
            {
                name = "OrderTest",
                categories = { new PoseCategory { name = "G", poses = { new PoseEntry { name = "P1", animationClip = Pose(50), autoThumbnail = false } } } }
            };

            AddMergedAnimator("Same", 1);
            AddMergedAnimator("Late", 2);

            var copy = Own(Object.Instantiate(root));
            copy.SetActive(true);
            using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);

            var desc = copy.GetComponent<VRCAvatarDescriptor>();
            var fxCtrl = desc.baseAnimationLayers.Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as UnityEditor.Animations.AnimatorController;
            Assert.IsNotNull(fxCtrl);

            var names = fxCtrl.layers.Select(l => l.name).ToList();
            int idxEarly = names.IndexOf("EarlyLayer");
            int idxBefore = names.IndexOf("BeforeLayer");
            int idxParam = names.FindIndex(n => n.StartsWith(ConstVariables.ParamAnimatorPrefix + "_", StringComparison.Ordinal));
            int idxFx = names.FindIndex(n => n.StartsWith(ConstVariables.FxAnimatorPrefix + "_", StringComparison.Ordinal));
            int idxSame = names.IndexOf("SameLayer");
            int idxLate = names.IndexOf("LateLayer");

            Assert.GreaterOrEqual(idxEarly, 0);
            Assert.Greater(idxBefore, idxEarly, "Priority 1 BeforeLayer must come after priority 0 EarlyLayer");
            Assert.Greater(idxParam, idxBefore, "APL priority-1 layers must come after hierarchy-earlier BeforeLayer");
            Assert.Greater(idxFx, idxParam, "APL FX layer must follow APL Param layer");
            Assert.Greater(idxSame, idxFx, "Hierarchy-later priority-1 SameLayer must come after APL layers");
            Assert.Greater(idxLate, idxSame, "Priority 2 LateLayer must come after priority 1 layers");
        }

        [Test]
        public void DressedAvatarReactiveComponentFollowsPoseActiveToggle()
        {
            HumanSetup();
            var hat = Patch("Hat", root.transform, Color.yellow, 1.5f);
            var faceRef = new AvatarObjectReference();
            faceRef.Set(root.transform.Find("Face").gameObject);
            hat.gameObject.AddComponent<ModularAvatarShapeChanger>().Shapes = new List<ChangedShape>
            {
                new ChangedShape { Object = faceRef, ShapeName = "Smile", ChangeType = ShapeChangeType.Set, Value = 70f }
            };

            var toggle = Child("HatToggle");
            toggle.AddComponent<ModularAvatarMenuInstaller>();
            var item = toggle.AddComponent<ModularAvatarMenuItem>();
            item.Control = new VRCExpressionsMenu.Control
            {
                name = "Hat",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                value = 1f,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "HatParam" },
            };
            var hatRef = new AvatarObjectReference();
            hatRef.Set(hat.gameObject);
            toggle.AddComponent<ModularAvatarObjectToggle>().Objects = new List<ToggledObject>
            {
                new ToggledObject { Object = hatRef, Active = false }
            };

            var poseClip = Own(new AnimationClip { name = "HideHatPose" });
            AnimationUtility.SetEditorCurve(poseClip,
                EditorCurveBinding.FloatCurve("Hat", typeof(GameObject), "m_IsActive"),
                AnimationCurve.Constant(0, 1, 0f));

            var lib = Child("Library").AddComponent<AvatarPoseLibrary>();
            lib.data = new AvatarPoseData
            {
                name = "ReactiveTest",
                categories = { new PoseCategory { name = "G", poses = { new PoseEntry { name = "HideHat", animationClip = poseClip, autoThumbnail = false } } } }
            };

            var copy = Own(Object.Instantiate(root));
            copy.SetActive(true);
            using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);

            var desc = copy.GetComponent<VRCAvatarDescriptor>();
            var fxCtrl = desc.baseAnimationLayers.Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as UnityEditor.Animations.AnimatorController;
            Assert.IsNotNull(fxCtrl);

            var fxLayerIdx = Array.FindIndex(fxCtrl.layers, l => l.name.StartsWith(ConstVariables.FxAnimatorPrefix + "_", StringComparison.Ordinal));
            var rcLayerIdx = Array.FindIndex(fxCtrl.layers, l => l.name.StartsWith("MA/RC Effect:", StringComparison.Ordinal));
            Assert.GreaterOrEqual(fxLayerIdx, 0);
            Assert.Greater(rcLayerIdx, fxLayerIdx, "MA/RC Effect layers must evaluate after APL FX layer");

            var poseFxClip = fxCtrl.layers[fxLayerIdx].stateMachine.states
                .Select(s => s.state.motion as AnimationClip)
                .FirstOrDefault(c => c != null && c.name.Contains("HideHatPose"));
            Assert.IsNotNull(poseFxClip);

            var bindings = AnimationUtility.GetCurveBindings(poseFxClip);
            var proxyBinding = bindings.FirstOrDefault(b =>
                b.type == typeof(Animator) &&
                b.propertyName.StartsWith("__MA/ActiveSelfProxy/Hat", StringComparison.Ordinal));
            Assert.IsFalse(string.IsNullOrEmpty(proxyBinding.propertyName),
                "Pose FX clip must receive Modular Avatar's __MA/ActiveSelfProxy curve when toggling a reactive object");
            var proxyCurve = AnimationUtility.GetEditorCurve(poseFxClip, proxyBinding);
            Assert.AreEqual(0f, proxyCurve.Evaluate(0f), 1e-4f, "ActiveSelfProxy curve must reflect Hat being hidden by the pose");
        }

        [Test]
        public void DressedAvatarCachedBuildRemapsAndMatchesWriteDefaults()
        {
            HumanSetup();
            var hips = root.transform.Find("Hips");
            var outfit = Child("Outfit");
            var arm = Child("Armature", outfit.transform);
            var outfitHips = Child("Hips", arm.transform).transform;
            outfitHips.SetPositionAndRotation(hips.position, hips.rotation);
            var skirt = Child("Skirt", outfitHips).transform;
            Part(skirt, Vector3.zero, Vector3.one * 0.1f, Color.magenta);
            arm.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(root);

            var cloth = Patch("Cloth", outfitHips, Color.cyan, 0.8f);
            var sync = cloth.gameObject.AddComponent<ModularAvatarBlendshapeSync>();
            var refMesh = new AvatarObjectReference();
            refMesh.Set(root.transform.Find("Face").gameObject);
            sync.Bindings.Add(new BlendshapeBinding
            {
                ReferenceMesh = refMesh,
                Blendshape = "Smile",
                LocalBlendshape = "Smile",
                RemapCurveIsValid = true,
                RemapCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(20f, 80f), new Keyframe(100f, 100f)),
            });

            var follow = Child("Follow").AddComponent<UnityEngine.Animations.ParentConstraint>();
            follow.AddSource(new UnityEngine.Animations.ConstraintSource { sourceTransform = hips, weight = 1f });
            follow.constraintActive = true;
            root.AddComponent<ModularAvatarConvertConstraints>();

            // Give the avatar an explicit WD=True FX controller so MatchAvatar must set WD=True.
            var avatarFx = Own(new UnityEditor.Animations.AnimatorController { name = "AvatarFxWDOn" });
            var avatarSm = Own(new UnityEditor.Animations.AnimatorStateMachine { name = "AvatarLayer" });
            var avatarState = Own(new UnityEditor.Animations.AnimatorState { name = "Base", writeDefaultValues = true });
            avatarSm.states = new[] { new UnityEditor.Animations.ChildAnimatorState { state = avatarState } };
            avatarSm.defaultState = avatarState;
            avatarFx.layers = new[] { new UnityEditor.Animations.AnimatorControllerLayer { name = "AvatarLayer", defaultWeight = 1f, stateMachine = avatarSm } };
            avatar.customizeAnimationLayers = true;
            avatar.baseAnimationLayers = new[]
            {
                VRCAvatarDescriptor.AnimLayerType.Base,
                VRCAvatarDescriptor.AnimLayerType.Additive,
                VRCAvatarDescriptor.AnimLayerType.Gesture,
                VRCAvatarDescriptor.AnimLayerType.Action,
                VRCAvatarDescriptor.AnimLayerType.FX,
            }.Select(t => new VRCAvatarDescriptor.CustomAnimLayer
            {
                type = t,
                isDefault = t != VRCAvatarDescriptor.AnimLayerType.FX,
                animatorController = t == VRCAvatarDescriptor.AnimLayerType.FX ? avatarFx : null,
            }).ToArray();

            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "CacheTest" + Guid.NewGuid().ToString("N")));
            string cacheKey = null;
            try
            {
                var clip = new AnimationClip { name = "CachedDressedPose" };
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("Outfit/Armature/Hips/Skirt", typeof(Transform), "m_LocalPosition.y"),
                    AnimationCurve.Linear(0f, 0f, 1f, 1f));
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile"),
                    AnimationCurve.Linear(0f, 0f, 1f, 100f));
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("Follow", typeof(UnityEngine.Animations.ParentConstraint), "m_Weight"),
                    AnimationCurve.Linear(0f, 0f, 1f, 1f));
                AssetDatabase.CreateAsset(clip, $"{folder}/CachedDressedPose.anim");
                AssetDatabase.SaveAssets();

                var lib = Child("Library").AddComponent<AvatarPoseLibrary>();
                lib.data = new AvatarPoseData
                {
                    name = "CachedDressed",
                    enableUseCache = true,
                    writeDefaultType = WriteDefaultType.MatchAvatar,
                    categories = { new PoseCategory { name = "G", poses = { new PoseEntry { name = "P1", animationClip = clip, autoThumbnail = false } } } }
                };

                var combined = AvatarPoseData.Combine(new[] { lib.data }).Single();
                cacheKey = combined.ToHash();
                new CacheSave(cacheKey).Delete();

                for (int pass = 0; pass < 2; pass++)
                {
                    string phase = pass == 0 ? "cache-first" : "cache-second";
                    var copy = Own(Object.Instantiate(root));
                    copy.SetActive(true);
                    using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);

                    var desc = copy.GetComponent<VRCAvatarDescriptor>();
                    var fxCtrl = desc.baseAnimationLayers.Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController as UnityEditor.Animations.AnimatorController;
                    Assert.IsNotNull(fxCtrl, phase);

                    var aplFxLayer = fxCtrl.layers.Single(l => l.name.StartsWith(ConstVariables.FxAnimatorPrefix + "_", StringComparison.Ordinal));
                    var poseState = aplFxLayer.stateMachine.states.Select(s => s.state).Single(s => s.name == "Pose_1");
                    Assert.IsTrue(poseState.writeDefaultValues, $"{phase}: MatchAvatar must set pose state WD=True");

                    var poseFxClip = poseState.motion as AnimationClip;
                    Assert.IsNotNull(poseFxClip, phase);
                    var bindings = AnimationUtility.GetCurveBindings(poseFxClip);

                    var movedSkirt = copy.GetComponentsInChildren<Transform>(true).Single(t => t.name.StartsWith("Skirt", StringComparison.Ordinal));
                    var expectedSkirtPath = AnimationUtility.CalculateTransformPath(movedSkirt, copy.transform);
                    Assert.IsTrue(bindings.Any(b => b.path == expectedSkirtPath && b.propertyName == "m_LocalPosition.y"),
                        $"{phase}: MergeArmature path must be remapped to {expectedSkirtPath}");

                    var syncBinding = bindings.FirstOrDefault(b => b.path == "Cloth" && b.propertyName == "blendShape.Smile");
                    Assert.IsFalse(string.IsNullOrEmpty(syncBinding.propertyName), $"{phase}: BlendshapeSync curve missing on Cloth");
                    var syncCurve = AnimationUtility.GetEditorCurve(poseFxClip, syncBinding);
                    Assert.AreEqual(80f, syncCurve.Evaluate(0.2f), 1.5f, $"{phase}: curved RemapCurve must map 20 -> 80 at t=0.2");

                    Assert.IsTrue(bindings.Any(b => b.path == "Follow" && b.type.Name == "VRCParentConstraint"),
                        $"{phase}: ParentConstraint curve must be converted to VRCParentConstraint");
                    Assert.IsFalse(bindings.Any(b => b.path == "Follow" && b.type == typeof(UnityEngine.Animations.ParentConstraint)),
                        $"{phase}: old Unity ParentConstraint curve must be replaced");
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(cacheKey)) new CacheSave(cacheKey).Delete();
                AssetDatabase.DeleteAsset(folder);
            }
        }

    }
}
