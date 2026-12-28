using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using NUnit.Framework;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using Object=UnityEngine.Object;

namespace Zois.AvatarPoseLibrary.Tests
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;
    public class LoggingTests : ILogHandler
    {
        ILogHandler upstream;
        internal static T MissingClip<T>(Func<T> run)
        {
            var capture=new LoggingTests {upstream=Debug.unityLogger.logHandler};
            Debug.unityLogger.logHandler=capture;
            try
            {
                var result=run();
                Assert.AreEqual(1,capture.count);
                StringAssert.StartsWith("[APL] System.ArgumentException",capture.message);
                StringAssert.Contains("RenderFrames",capture.message);
                return result;
            }
            finally { Debug.unityLogger.logHandler=capture.upstream; }
        }
        int count;
        Object context;
        string message;
        public void LogException(Exception error,Object target) => Assert.Fail(error.ToString());
        public void LogFormat(LogType type,Object target,string format,params object[] args)
        {
            var text=string.Format(format,args);
            if(!text.StartsWith("[APL] ") || (upstream!=null && type!=LogType.Error))
            {
                upstream?.LogFormat(type,target,format,args);
                return;
            }
            count++;
            context=target;
            message=text;
        }

        [Test]
        public void PrefixStackContextAndCancellation()
        {
            var handler=Debug.unityLogger.logHandler;
            var go=new GameObject("Context");
            var lib=go.AddComponent<AvatarPoseLibrary>();
            count=0;
            try
            {
                Debug.unityLogger.logHandler=this;
                AplLog.Begin(lib);
                AplLog.Failure(new OperationCanceledException(),lib);
                Assert.Zero(count);
                try { throw new InvalidOperationException("动作 #1"); }
                catch(Exception ex)
                {
                    AplLog.Failure(ex,lib);
                    AplLog.Failure(ex,lib);
                    Assert.AreEqual(1,count);
                    Assert.AreSame(lib,context);
                    StringAssert.StartsWith("[APL] ",message);
                    StringAssert.Contains(ex.ToString(),message);
                    StringAssert.Contains(nameof(PrefixStackContextAndCancellation),message);
                    AplLog.Begin(lib);
                    AplLog.Failure(ex,lib);
                    Assert.AreEqual(2,count);
                    AplLog.WarnException("icon",ex,lib);
                    var recent=AplLog.Recent().ToArray();
                    StringAssert.Contains("[Warning] icon",recent.Last());
                    StringAssert.Contains(ex.ToString(),recent.Last());
                    StringAssert.Contains("[Error]",recent[recent.Length-2]);
                    AplLog.WarnException("skip",new OperationCanceledException(),lib);
                    CollectionAssert.AreEqual(recent,AplLog.Recent());
                }
            }
            finally {Debug.unityLogger.logHandler=handler;Object.DestroyImmediate(go);}
        }

        [Test]
        public void ReportPreservesNamesAndPaths()
        {
            var go=new GameObject("角色 #1 & A");
            var clip=new AnimationClip{name="动画 + [A]"};
            bool had=EditorPrefs.HasKey(AplLog.Preference),old=AplLog.Verbose;
            try
            {
                EditorPrefs.DeleteKey(AplLog.Preference);
                Assert.False(AplLog.Verbose);
                var lib=go.AddComponent<AvatarPoseLibrary>();
                lib.data=new AvatarPoseData{name="库 X",parameterOverride="参数 - 1",categories={
                    new PoseCategory{name="分类 ☆",poses={new PoseEntry{name="",animationClip=clip},new PoseEntry{name="姿势 #2",animationClip=clip}}}}};
                string before=EditorJsonUtility.ToJson(lib);
                AplLog.Verbose=true;
                var report=AplLog.Report(lib);
                StringAssert.DoesNotMatch(@"(?m)^[ \t]*\r?\n",report);
                foreach(var name in new[]{go.name,clip.name,"库 X","参数 - 1","分类 ☆","姿势 #2"})
                    StringAssert.Contains(name,report);
                Assert.AreEqual(before,EditorJsonUtility.ToJson(lib));
                var profile=@"C:\Users\测试 A";
                var project=profile+@"\工程 1";
                string tail=@"\Assets\动作 #2.cs:12";
                Assert.AreEqual(@"at <Project>"+tail+"\n%USERPROFILE%/Some File\nPackages/库/a.cs\nD:/Other/file",
                    AplLog.Shorten("at "+project+tail+"\n"+profile+"/Some File\nPackages/库/a.cs\nD:/Other/file",project,profile));
            }
            finally
            {
                if(had)AplLog.Verbose=old;else EditorPrefs.DeleteKey(AplLog.Preference);
                Object.DestroyImmediate(clip);
                Object.DestroyImmediate(go);
            }
        }
    }
}
