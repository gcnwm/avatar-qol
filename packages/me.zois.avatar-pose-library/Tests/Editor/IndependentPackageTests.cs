using NUnit.Framework;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;

namespace Gcnwm.Tests
{
    public sealed class IndependentPackageTests
    {
        [Test]
        public void ImportFolderAndRenderGroup()
        {
            var root = new GameObject("Fixture", typeof(Animator), typeof(VRCAvatarDescriptor));
            var library = root.AddComponent<AvatarPoseLibrary>();
            library.data = new AvatarPoseData();
            library.isInitialized = true;
            var frames = new List<(string, Texture2D)>();
            var guid = AssetDatabase.CreateFolder("Assets", "APLTest" + System.Guid.NewGuid().ToString("N"));
            var folder = AssetDatabase.GUIDToAssetPath(guid);
            Assert.IsTrue(folder.StartsWith("Assets/APLTest"));
            try
            {
                var clip = new AnimationClip();
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Transform),
                    "m_LocalPosition.x"), AnimationCurve.Linear(0, 0, 1, 1));
                AssetDatabase.CreateAsset(clip, folder + "/Example.anim");
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
                var import = System.Type.GetType("Gcnwm.AplFolderImport.FolderImport, Gcnwm.AplFolderImport.Editor", true);
                import.GetMethod("Import", flags).Invoke(null, new object[] { library, new[] { folder } });
                var group = library.data.categories[0];
                Assert.AreEqual(clip, group.poses[0].animationClip);
                var preview = import.Assembly.GetType("Gcnwm.AplFolderImport.GroupPreview", true);
                preview.GetMethod("RenderGroup", flags).Invoke(null, new object[] {
                    root.GetComponent<VRCAvatarDescriptor>(), library.data, group, frames });
                Assert.AreEqual(1, frames.Count);
                Assert.AreEqual(64, frames[0].Item2.width);
                Assert.IsTrue(library);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                foreach (var frame in frames) Object.DestroyImmediate(frame.Item2);
                Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void MissingPresetReportsConfigurationPath()
        {
            var field = typeof(DynamicVariables).GetField("cachedSettings", BindingFlags.NonPublic | BindingFlags.Static);
            var original = DynamicVariables.Settings;
            var copy = Object.Instantiate(original);
            try
            {
                copy.settingsPresets = null;
                field.SetValue(null, copy);
                var error = Assert.Throws<System.InvalidOperationException>(() => _ = DynamicVariables.Settings);
                StringAssert.Contains("Defaults/Library.asset", error.Message);
            }
            finally
            {
                field.SetValue(null, original);
                Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void ScriptIdentityIsStable()
        {
            Assert.AreEqual(typeof(AvatarPoseLibrary), AssetDatabase.LoadAssetAtPath<MonoScript>(
                AssetDatabase.GUIDToAssetPath("50a4ff4bbe9d7e94d87e1d2b7eb12833")).GetClass());
            Assert.AreEqual("com.hhotatea.avatar_pose_library.editor.DataConvertPlugin", typeof(DataConvertPlugin).FullName);
        }

        [Test]
        public void DefaultsMatchBaseline()
        {
            var s = DynamicVariables.Settings;
            Assert.AreEqual(3f, s.minMaxHeight);
            Assert.AreEqual(.3f, s.paramRate);
            Assert.AreEqual(.05f, s.audioVolume);
            Assert.AreEqual(64, s.texSize);
            Assert.AreEqual(.8f, s.cameraBoth.cameraDistance);
            Assert.AreEqual(15f, s.cameraFx.fieldOfView);
            Assert.AreEqual(.1f, s.cameraLocomotion.cameraTarget.y);
            foreach (var field in typeof(MenuContext).GetFields())
                if (field.FieldType == typeof(MenuContext.MenuItem))
                    Assert.IsTrue(((MenuContext.MenuItem)field.GetValue(s.Menu)).thumbnail, field.Name);
        }

        [TestCase(0, "11111111")]
        [TestCase(1, "00001001")]
        [TestCase(2, "11111110")]
        [TestCase(3, "00010011")]
        public void PresetMatchesBaseline(int index, string expected)
        {
            var d = new AvatarPoseData();
            DynamicVariables.Settings.SettingsPresets[index].Apply(d);
            var actual = new[] { d.enableHeightParam, d.enableSpeedParam, d.enableMirrorParam,
                d.enableTrackingParam, d.enableDeepSync, d.enablePoseSpace, d.enableLocomotionAnimator, d.enableFxAnimator };
            for (int i = 0; i < actual.Length; i++) Assert.AreEqual(expected[i] == '1', actual[i]);
        }
    }
}
