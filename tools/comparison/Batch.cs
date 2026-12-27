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
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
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
                case "tests":
                    api = ScriptableObject.CreateInstance<TestRunnerApi>();
                    api.RegisterCallbacks(new Batch());
                    api.Execute(new ExecutionSettings(new Filter {
                        testMode = TestMode.EditMode,
                        assemblyNames = new[] { "com.hhotatea.avatar-pose-library.Tests.Editor" }
                    }));
                    return;
                case "create": Comparison.Create(); break;
                case "legacy": Comparison.Legacy(); break;
                case "plain":
                case "aao": Comparison.Build(); break;
                default: throw new ArgumentException(stage);
            }
            Finish();
        }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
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
    public void RunStarted(ITestAdaptor tests) {}
    public void TestStarted(ITestAdaptor test) {}
    public void TestFinished(ITestResultAdaptor result) {}
}
