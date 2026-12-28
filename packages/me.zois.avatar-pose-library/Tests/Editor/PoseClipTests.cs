using System;
using System.Collections.Generic;
using System.Linq;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace Zois.AvatarPoseLibrary.Tests
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;

    public class PoseClipTests
    {
        static readonly EditorCurveBinding Slot =
            EditorCurveBinding.PPtrCurve("Face", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]");

        readonly List<Object> owned = new();
        GameObject root;
        AvatarPoseData data;
        PoseEntry pose;
        Material original, swapped;
        string folder;

        [SetUp]
        public void Setup()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "PoseClipTest" + Guid.NewGuid().ToString("N")));
            original = Paint("Original");
            swapped = Paint("Swapped");
            root = new GameObject("Robot", typeof(Animator), typeof(VRCAvatarDescriptor));
            owned.Add(root);

            var mesh = new Mesh { name = "Face" };
            owned.Add(mesh);
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 3).ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity };
            var delta = new[] { Vector3.up, Vector3.up, Vector3.up };
            mesh.AddBlendShapeFrame("Smile", 100, delta, null, null);
            mesh.AddBlendShapeFrame("Extra", 100, delta, null, null);
            var face = new GameObject("Face", typeof(SkinnedMeshRenderer));
            face.transform.SetParent(root.transform, false);
            var skin = face.GetComponent<SkinnedMeshRenderer>();
            skin.bones = new[] { root.transform };
            skin.rootBone = root.transform;
            skin.sharedMesh = mesh;
            skin.sharedMaterial = original;
            skin.SetBlendShapeWeight(0, 10f);
            skin.SetBlendShapeWeight(1, 10f);

            pose = new PoseEntry { name = "P1", autoThumbnail = false };
            var library = new GameObject("Library");
            library.transform.SetParent(root.transform, false);
            data = library.AddComponent<AvatarPoseLibrary>().data = new AvatarPoseData
            {
                name = "Clips",
                writeDefaultType = WriteDefaultType.OverrideFalse,
                categories = { new PoseCategory { name = "G", poses = { pose } } },
            };
        }

        [TearDown]
        public void Clean()
        {
            foreach (var item in owned) if (item) Object.DestroyImmediate(item);
            owned.Clear();
            AssetDatabase.DeleteAsset(folder);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MaterialSwapReachesBuildAndReset(bool cache)
        {
            data.enableUseCache = cache;
            pose.beforeAnimationClip = Clip("Before", "Extra", 80f, true);
            pose.animationClip = Clip("Main", "Smile", 50f, true);
            pose.afterAnimationClip = Clip("After", "Extra", 80f, true);
            string key = AvatarPoseData.Combine(new[] { data }).Single().ToHash();
            try
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    var avatar = Build();
                    foreach (var state in new[] { "Before_1", "Pose_1", "After_1" })
                        Assert.AreEqual(swapped, Swap(BuildFixture.Motion(avatar, state)), state);
                    Assert.AreEqual(original, Swap(BuildFixture.Motion(avatar, "Reset")));
                }
            }
            finally
            {
                new CacheSave(key).Delete();
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PoseWithoutMainClipKeepsMaterialSwap(bool before)
        {
            var clip = Clip("Only", "Extra", 80f, false);
            AnimationUtility.SetObjectReferenceCurve(clip, Slot, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = before ? original : swapped },
                new ObjectReferenceKeyframe { time = 1f, value = before ? swapped : original },
            });
            if (before) pose.beforeAnimationClip = clip;
            else pose.afterAnimationClip = clip;
            Assert.AreEqual(swapped, Swap(BuildFixture.Motion(Build(), "Pose_1")));
        }

        static Object Swap(AnimationClip clip) =>
            AnimationUtility.GetObjectReferenceCurve(clip, Slot)?.FirstOrDefault().value;

        GameObject Build()
        {
            var copy = BuildFixture.Build(root);
            owned.Add(copy);
            return copy;
        }

        Material Paint(string name)
        {
            var material = new Material(Shader.Find("Unlit/Color")) { name = name };
            AssetDatabase.CreateAsset(material, $"{folder}/{name}.mat");
            return material;
        }

        AnimationClip Clip(string name, string shape, float value, bool swap)
        {
            var clip = new AnimationClip { name = name };
            BuildFixture.SetShape(clip, shape, value);
            if (swap)
                AnimationUtility.SetObjectReferenceCurve(clip, Slot,
                    new[] { new ObjectReferenceKeyframe { time = 0f, value = swapped } });
            AssetDatabase.CreateAsset(clip, $"{folder}/{name}.anim");
            return clip;
        }
    }
}
