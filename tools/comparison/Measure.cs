using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using Watch = System.Diagnostics.Stopwatch;

public static partial class Comparison
{
    [Serializable]
    sealed class TimingSample
    {
        public int count;
        public double previewMs, buildMs;
    }

    // Use the same synthetic rig and capture code as the package tests. This assembly
    // must also compile in the reference project, where those tests are absent.
    public static void Measure()
    {
        int count = int.Parse(File.ReadAllText("size.txt"));
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var type = Type.GetType("Zois.AvatarPoseLibrary.Tests.PreviewTests, com.hhotatea.avatar-pose-library.Tests.Editor", true);
        var suite = Activator.CreateInstance(type);
        object Call(string name, params object[] args) => type.GetMethod(name, flags).Invoke(suite, args);
        object Field(string name) => type.GetField(name, flags).GetValue(suite);
        var service = typeof(DynamicVariables).Assembly.GetType("com.hhotatea.avatar_pose_library.editor.PreviewService", true);
        int Shots() => (int)service.GetProperty("Shots").GetValue(null);
        try
        {
            Call("Setup");
            Call("HumanSetup", false);
            var root = (GameObject)Field("root");
            for (int i = 0; i < 380; ++i) Call("Child", "Extra" + i, null);
            for (int i = 0; i < 26; ++i) Call("Part", root.transform, Vector3.up * .8f, Vector3.one * .1f, Color.green);
            for (int i = 0; i < 15; ++i) Call("Patch", "Patch" + i, root.transform, Color.blue, .1f + i * .05f);
            var group = new PoseCategory { name = "Stress" };
            root.AddComponent<AvatarPoseLibrary>().data = new AvatarPoseData { name = "Lab", categories = { group } };
            var clips = Enumerable.Range(0, count).Select(i => (AnimationClip)Call("Muscle", i)).ToArray();
            for (int i = 0; i < count; ++i)
            {
                clips[i].name = "Pose" + i;
                group.poses.Add(new PoseEntry { name = i == 0 ? "Sample" : "P" + i, animationClip = clips[i], autoThumbnail = true });
            }

            var render = service.GetMethod("Render");
            var avatar = Field("avatar");
            var lens = Field("lens");
            int before = Shots();
            var timer = Watch.StartNew();
            for (int i = 0; i < count; i += 128)
            {
                var batch = clips.Skip(i).Take(128).ToArray();
                var images = (Texture2D[])render.Invoke(null, new object[] { avatar, lens, batch, null, false });
                Require(images.Length == batch.Length && images.All(x => x), "missing preview");
            }
            double preview = timer.Elapsed.TotalMilliseconds;
            Require(Shots() - before == count, "unexpected shot count");
            service.GetMethod("Clear").Invoke(null, null);
            timer.Restart();
            var icon = (Texture2D)Call("Build", false, clips[0]);
            double build = timer.Elapsed.TotalMilliseconds;
            Require(icon, "missing build icon");
            File.WriteAllText("sample.json", JsonUtility.ToJson(new TimingSample
            {
                count = count, previewMs = preview, buildMs = build
            }));
        }
        finally { Call("Cleanup"); }
    }
}
