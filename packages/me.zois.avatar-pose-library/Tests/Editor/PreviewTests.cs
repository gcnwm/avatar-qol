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
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;
using Watch = System.Diagnostics.Stopwatch;
using Service = com.hhotatea.avatar_pose_library.editor.PreviewService;

namespace Gcnwm.Tests
{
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
        public void Compare(string variant)
        {
            var clip = Pose(100);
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
            var actual = preview.GetPixels32();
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
            if (Optimizer != null || variant == "BlendshapeSync") Assert.Greater(oldHighDiff,0);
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
                if (pixels.TryGetValue(i,out var previous)) CollectionAssert.AreEqual(previous,image.GetPixels32());
                pixels[i] = image.GetPixels32();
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
            Assert.Throws<InvalidOperationException>(()=>Service.Render(avatar,lens,clips));
            Assert.Zero(Service.Bytes);
        }

        static string Counts() => string.Join(",",new[] {typeof(Texture2D),typeof(RenderTexture),typeof(Mesh),
            typeof(Material),typeof(GameObject)}.Select(t => Resources.FindObjectsOfTypeAll(t).Length));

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
                Assert.Zero(Service.Bytes);
            }
            Log("after " + Counts());
            Assert.AreEqual(counts,Counts());
            Assert.AreSame(main,Camera.main);
            Assert.AreEqual(dirty,root.scene.isDirty);
            Assert.IsTrue(mesh);
            Assert.AreSame(mesh,root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh);
            Assert.Throws<InvalidOperationException>(() => Service.Render(avatar,lens,clips,j=>j == 1 ? throw new InvalidOperationException() : false));
            Assert.Zero(Service.Bytes);
        }
    }
}
