using System;
using System.IO;
using System.Linq;
using System.Xml;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

[InitializeOnLoad]
public sealed class Batch : ICallbacks
{
    const string Key = "Comparison.Stage";
    static double idleSince;
    static TestRunnerApi api;

    static Batch()
    {
        CompilationPipeline.compilationStarted += _ => Mark("compile started");
        CompilationPipeline.compilationFinished += _ => Mark("compile finished");
        if (SessionState.GetString(Key, "") != "") Resume();
    }

    static void Mark(string message)
    {
        idleSince = EditorApplication.timeSinceStartup;
        Debug.Log("Comparison " + message);
    }

    public static void Start()
    {
        string[] args = Environment.GetCommandLineArgs();
        SessionState.SetString(Key, args[Array.IndexOf(args, "-stage") + 1]);
        Resume();
    }

    static void Resume()
    {
        Mark("waiting for SDK configuration");
        idleSince = -1;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        // Count from the first update. Loading alone can outlast the wait, and leaving
        // play mode before the first delayCall makes other packages fail.
        if (idleSince < 0) idleSince = EditorApplication.timeSinceStartup;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            idleSince = EditorApplication.timeSinceStartup;
            return;
        }
        if (EditorApplication.timeSinceStartup - idleSince < 3) return;
        EditorApplication.update -= Tick;
        var stage = SessionState.GetString(Key, "");
        SessionState.EraseString(Key);
        try
        {
            if (EditorUtility.scriptCompilationFailed) throw new Exception("Script compilation failed");
            Mark("idle " + stage);
            switch (stage)
            {
                case "exit":
                    Debug.Log("Comparison finished compiling=false updating=false");
                    EditorApplication.Exit(0);
                    return;
                case "lifecycle":
                case "reloaded":
                case "playing":
                case "stopped":
                    if (Lifecycle(stage)) return;
                    break;
                case "ids":
                case "reopen":
                    Type.GetType("Zois.AvatarPoseLibrary.Tests.InspectorProbe, com.hhotatea.avatar-pose-library.Tests.Editor",true)
                        .GetMethod("LegacyIds").Invoke(null,null);
                    break;
                case "ui":
                    Type.GetType("Zois.AvatarPoseLibrary.Tests.InspectorProbe, com.hhotatea.avatar-pose-library.Tests.Editor",true)
                        .GetMethod("Run").Invoke(null,null);
                    break;
                case "tests":
                    api = ScriptableObject.CreateInstance<TestRunnerApi>();
                    api.RegisterCallbacks(new Batch());
                    api.Execute(new ExecutionSettings(new Filter {
                        testMode = TestMode.EditMode,
                        assemblyNames = new[] { "com.hhotatea.avatar-pose-library.Tests.Editor" }
                    }));
                    return;
                case "seed": case "old": case "open": case "edit": case "again":
                case "back": case "restored": case "late":
                    typeof(Comparison).GetMethod("Upgrade").Invoke(null, new object[] { stage });
                    break;
                case "measure": Comparison.Measure(); break;
                case "create": Comparison.Create(); Dressed.Create(); break;
                case "dressed": Dressed.Run(); break;
                case "legacy": Comparison.Legacy(); break;
                case "plain":
                case "aao": Comparison.Build(); break;
                default: throw new ArgumentException(stage);
            }
            Finish();
        }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    static bool Lifecycle(string stage)
    {
        var type = typeof(com.hhotatea.avatar_pose_library.editor.DynamicVariables).Assembly.GetType(
            "com.hhotatea.avatar_pose_library.editor.PreviewService", true);
        long Bytes() => (long)type.GetProperty("Bytes").GetValue(null);
        void Verify(string step)
        {
            if (Bytes() != 0 || EditorUtility.InstanceIDToObject(SessionState.GetInt("previewId", 0)))
                throw new Exception("Preview survived " + step);
            Debug.Log("Lifecycle cleared " + step);
        }
        if (stage == "playing")
        {
            if (!EditorApplication.isPlaying) throw new Exception("Did not enter play");
            Verify("play");
            SessionState.SetString(Key, "stopped");
            EditorApplication.ExitPlaymode();
            Resume();
            return true;
        }
        if (stage == "stopped")
        {
            if (EditorApplication.isPlaying) throw new Exception("Did not leave play");
            Verify("stop");
            return false;
        }
        if (stage == "reloaded") Verify("reload");
        var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Input/Avatar.unity");
        var avatar = scene.GetRootGameObjects().Single().GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
        foreach (var library in avatar.GetComponentsInChildren<com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary>())
        {
            var json = EditorJsonUtility.ToJson(library);
            var editor = Editor.CreateEditor(library);
            UnityEngine.Object.DestroyImmediate(editor);
            if (scene.isDirty || EditorJsonUtility.ToJson(library) != json)
                throw new Exception("Opening the Inspector changed scene data");
        }
        Debug.Log("Inspector clean on scene open");
        void Render()
        {
            var result = (Texture2D[])type.GetMethod("Render").Invoke(null, new object[] { avatar,
                com.hhotatea.avatar_pose_library.editor.DynamicVariables.Settings.cameraBoth,
                new[] { AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Input/Pose0.anim") }, null, false });
            SessionState.SetInt("previewId", result[0].GetInstanceID());
            if (Bytes() == 0 || scene.isDirty) throw new Exception("Invalid preview or dirty source");
        }
        Render();
        if (stage == "lifecycle")
        {
            var other = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(other);
            Verify("scene");
            UnityEditor.SceneManagement.EditorSceneManager.CloseScene(other, true);
            Render();
            SessionState.SetString(Key, "reloaded");
            EditorUtility.RequestScriptReload();
        }
        else
        {
            SessionState.SetString(Key, "playing");
            EditorApplication.EnterPlaymode();
        }
        return true;
    }

    static void Finish()
    {
        SessionState.SetString(Key, "exit");
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Resume();
    }

    public void RunFinished(ITestResultAdaptor result)
    {
        try
        {
            using (var writer = XmlWriter.Create("tests.xml", new XmlWriterSettings { Indent = true }))
                result.ToXml().WriteTo(writer);
            Debug.Log($"Comparison passed={result.PassCount} failed={result.FailCount}");
            Finish();
        }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }
    public void RunStarted(ITestAdaptor tests)
    {
        File.WriteAllLines("discovered.txt", Leaves(tests)
            .Select(t => t.FullName));
    }

    static System.Collections.Generic.IEnumerable<ITestAdaptor> Leaves(ITestAdaptor test)
    {
        if (test.IsTestAssembly && !test.Name.StartsWith("com.hhotatea.avatar-pose-library.Tests.Editor")) yield break;
        if (!test.IsSuite) yield return test;
        else foreach (var child in test.Children)
            foreach (var item in Leaves(child)) yield return item;
    }
    public void TestStarted(ITestAdaptor test) {}
    public void TestFinished(ITestResultAdaptor result) {}
}
