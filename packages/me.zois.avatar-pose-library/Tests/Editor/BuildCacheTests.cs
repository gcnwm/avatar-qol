using System;
using System.Collections.Generic;
using System.Linq;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace Zois.AvatarPoseLibrary.Tests
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;

    public class BuildCacheTests
    {
        readonly List<GameObject> owned = new();
        GameObject root;
        AvatarPoseData data;
        PoseEntry pose;
        string folder, cacheKey;

        [SetUp]
        public void Setup()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "BuildCacheTest" + Guid.NewGuid().ToString("N")));
            root = new GameObject("Robot", typeof(Animator), typeof(VRCAvatarDescriptor));
            owned.Add(root);
            new GameObject("Face", typeof(SkinnedMeshRenderer)).transform.SetParent(root.transform, false);
            pose = new PoseEntry
            {
                name = "P1",
                autoThumbnail = false,
                beforeAnimationClip = Clip("Before"),
                animationClip = Clip("Main"),
                afterAnimationClip = Clip("After"),
            };
            var library = new GameObject("Library");
            library.transform.SetParent(root.transform, false);
            data = library.AddComponent<AvatarPoseLibrary>().data = new AvatarPoseData
            {
                name = "Cache",
                enableUseCache = true,
                menuLanguage = "en",
                categories = { new PoseCategory { name = "G", poses = { pose } } },
            };
            cacheKey = Combined().ToHash();
            new CacheSave(cacheKey).Delete();
        }

        [TearDown]
        public void Clean()
        {
            if (!string.IsNullOrEmpty(cacheKey)) new CacheSave(cacheKey).Delete();
            foreach (var item in owned) if (item) Object.DestroyImmediate(item);
            owned.Clear();
            AssetDatabase.DeleteAsset(folder);
        }

        [TestCase("Before_1", true)]
        [TestCase("Pose_1", true)]
        [TestCase("After_1", true)]
        [TestCase("Pose_1", false)]
        public void EditedClipReachesBuild(string state, bool save)
        {
            Assert.AreEqual(20f, Shape(Build(), state), 1e-3f);
            var clip = state == "Before_1" ? pose.beforeAnimationClip
                : state == "After_1" ? pose.afterAnimationClip : pose.animationClip;
            SetShape(clip, 70f);
            if (save)
            {
                EditorUtility.SetDirty(clip);
                AssetDatabase.SaveAssets();
            }
            Assert.AreEqual(70f, Shape(Build(), state), 1e-3f);
            Assert.AreEqual(!save, EditorUtility.IsDirty(clip), "a build must not save the user's clip");
            Assert.AreEqual(cacheKey, Combined().ToHash(), "parameter names must not change");
        }

        [Test]
        public void MenuLanguageReachesBuild()
        {
            CollectionAssert.Contains(Labels(Build()), AplText.Raw("en", "Menusetting"));
            data.menuLanguage = "ja";
            CollectionAssert.Contains(Labels(Build()), AplText.Raw("ja", "Menusetting"));
            Assert.AreEqual(cacheKey, Combined().ToHash(), "parameter names must not change");
        }

        [Test]
        public void UnchangedBuildReusesCache()
        {
            Build();
            var first = Cached();
            Assert.IsTrue(first, "first build must save a cache");
            Build();
            Assert.AreSame(first, Cached(), "second build must not rewrite the cache");
        }

        Object Cached() => new CacheSave(cacheKey, CacheSave.ContentKey(Combined())).LoadRawAsset();

        AvatarPoseData Combined() => AvatarPoseData.Combine(new[] { data }).Single();

        AnimationClip Clip(string name)
        {
            var clip = new AnimationClip { name = name };
            SetShape(clip, 20f);
            AssetDatabase.CreateAsset(clip, $"{folder}/{name}.anim");
            AssetDatabase.SaveAssets();
            return clip;
        }

        static readonly EditorCurveBinding Binding =
            EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile");

        static void SetShape(AnimationClip clip, float value) =>
            AnimationUtility.SetEditorCurve(clip, Binding, AnimationCurve.Constant(0f, 1f, value));

        VRCAvatarDescriptor Build()
        {
            var copy = Object.Instantiate(root);
            owned.Add(copy);
            using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);
            return copy.GetComponent<VRCAvatarDescriptor>();
        }

        static float Shape(VRCAvatarDescriptor avatar, string state)
        {
            var fx = (AnimatorController)avatar.baseAnimationLayers
                .Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
            var clip = (AnimationClip)fx.layers
                .Single(l => l.name.StartsWith(ConstVariables.FxAnimatorPrefix + "_", StringComparison.Ordinal))
                .stateMachine.states.Single(s => s.state.name == state).state.motion;
            return AnimationUtility.GetEditorCurve(clip, Binding).Evaluate(0f);
        }

        static List<string> Labels(VRCAvatarDescriptor avatar)
        {
            var labels = new List<string>();
            void Read(VRCExpressionsMenu menu)
            {
                if (!menu) return;
                foreach (var control in menu.controls)
                {
                    labels.Add(control.name);
                    Read(control.subMenu);
                }
            }
            Read(avatar.expressionsMenu);
            return labels;
        }
    }
}
