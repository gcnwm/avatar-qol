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

    }
}
