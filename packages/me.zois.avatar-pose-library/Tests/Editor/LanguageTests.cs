using System;
using System.IO;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using nadena.dev.modular_avatar.core;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using com.hhotatea.avatar_pose_library.logic;
using Object=UnityEngine.Object;

namespace Zois.AvatarPoseLibrary.Tests
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;
    public class LanguageTests
    {
        static string Root=>UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(AplText).Assembly).resolvedPath;
        [Test] public void Catalogs()
        {
            string[] Keys(string c)=>File.ReadLines(Path.Combine(Root,"Editor/Defaults/"+c+".apl.txt")).Select(l=>l.Split('=')[0]).ToArray();
            string[] Tokens(string s)=>Regex.Matches(s,@"\{\d+\}|\n|Ctrl|Shift|VRCFury|Unity|VRChat|AvatarPoseLibrary|APL Next|NDMF|BlendShape").Cast<Match>().Select(m=>m.Value).ToArray();
            foreach(string c in new[]{"en","ja","zh"})
            {
                CollectionAssert.AreEquivalent(Keys("zh"),Keys(c));
                foreach(string k in Keys(c))
                {
                    Assert.IsNotEmpty(AplText.Raw(c,k),k);
                    CollectionAssert.AreEquivalent(Tokens(AplText.Raw("zh",k)),Tokens(AplText.Raw(c,k)),k);
                }
            }
            Assert.AreEqual(AplText.Raw("en","Check"),AplText.In("xx","Check"));
            Assert.AreEqual("test",AplText.In("xx","test"));
        }

        [Test] public void NoInlineLabels()
        {
            foreach(var path in Directory.GetFiles(Path.Combine(Root,"Editor"),"*.cs",SearchOption.AllDirectories))
            foreach(var line in File.ReadLines(path))
                if(!line.TrimStart().StartsWith("//"))
                    Assert.False(Regex.IsMatch(line,"\"[^\"\\n]*[一-龥ぁ-ん]|(?:Button|ToggleLeft|HelpBox|LabelField|LogError|LogWarning|DisplayDialog|Exception)\\(\\$?\"[A-Za-z]"),path+" "+line);
        }

        GameObject root;
        AvatarPoseLibrary lib;
        AnimationClip clip;
        PoseEntry pose;
        string original;
        [SetUp] public void Setup()
        {
            original=AplText.Choice;
            root=new GameObject("Fixture");
            lib=root.AddComponent<AvatarPoseLibrary>();
            lib.data=new AvatarPoseData{name="Custom"};
            clip=new AnimationClip();
            pose=new PoseEntry{animationClip=clip,autoThumbnail=true};
            lib.data.categories.Add(new PoseCategory{name="Group",poses={pose}});
        }
        [TearDown] public void Clean()
        {
            AplText.Choice=original;
            Object.DestroyImmediate(clip);
            Object.DestroyImmediate(root);
        }

        [Test] public void Scan()
        {
            bool Has(string key)=>BuildChecks.Scan(lib,false).Any(x=>x.key==key);
            Assert.True(Has("NoDescriptor"));Assert.True(Has("NoAnimator"));
            var avatar=root.AddComponent<VRCAvatarDescriptor>();
            if(!root.GetComponent<Animator>())root.AddComponent<Animator>();
            Assert.IsEmpty(BuildChecks.Scan(lib,false).Select(x=>x.text));
            Assert.True(BuildChecks.Scan(lib,true).Any(x=>x.key=="Duplicate"));
            lib.data.categories.Add(new PoseCategory());
            Assert.True(Has("Empty"));
            lib.data.categories.RemoveAt(1);
            pose.animationClip=null;
            Assert.True(Has("MissingClip"));
            pose.animationClip=clip;
            clip.SetCurve("Other",typeof(Transform),"localPosition.x",AnimationCurve.Linear(0,0,1,1));
            clip.SetCurve("",typeof(SkinnedMeshRenderer),"blendShape.Smile",AnimationCurve.Linear(0,0,1,1));
            Assert.AreEqual(2,BuildChecks.Scan(lib,false).Single(x=>x.key=="Paths").children.Count);
            var target=ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            var parameters=ScriptableObject.CreateInstance<VRCExpressionParameters>();
            try
            {
                pose.target=target;
                Assert.True(Has("BadMenu"));
                avatar.expressionsMenu=target;
                Assert.False(Has("BadMenu"));
                avatar.expressionParameters=parameters;
                parameters.parameters=Enumerable.Range(0,34).Select(i=>new VRCExpressionParameters.Parameter{
                    name="p"+i,valueType=VRCExpressionParameters.ValueType.Int,networkSynced=true}).ToArray();
                Assert.True(Has("Budget"));
                parameters.parameters[1].name="p0";
                Assert.False(Has("Conflict"));
                lib.data.parameterOverride="fixture";
                parameters.parameters[1].name="AnimPosePlay_fixture";
                Assert.True(Has("Conflict"));
                var lost=new Texture2D(1,1);
                pose.thumbnail=lost;
                Object.DestroyImmediate(lost);
                Assert.True(Has("Lost"));
            }
            finally{Object.DestroyImmediate(target);Object.DestroyImmediate(parameters);}
        }

        [Test] public void EditorLanguageDoesNotChangeMenu()
        {
            var json=EditorJsonUtility.ToJson(lib);
            var dirty=root.scene.isDirty;
            string hash=lib.data.ToHash();
            foreach(var c in AplText.Codes)
            {
                AplText.Choice=c;
                Assert.AreEqual(json,EditorJsonUtility.ToJson(lib));
                Assert.AreEqual(dirty,root.scene.isDirty);
                Assert.AreEqual("x",AplText.Menu(lib.data.menuLanguage,"Menureset","x"));
            }
            lib.data.menuLanguage="ja";
            Assert.AreEqual(hash,lib.data.ToHash());
            AplText.Choice="en";
            var go=MenuBuilder.BuildPoseMenu(lib.data.UpdateParameter());
            try{Assert.AreEqual("Custom",go.name);Assert.True(go.transform.Find(AplText.Raw("ja","Menusetting")));}
            finally{Object.DestroyImmediate(go);}
        }

        [Test] public void MissingEnglishAndPrefab()
        {
            Assert.AreEqual(AplText.Raw("zh","Check"),AplText.Resolve("xx","Check",(c,k)=>c=="zh"?AplText.Raw(c,k):null));
            var path="Assets/"+Guid.NewGuid().ToString("N")+".prefab";
            pose.animationClip=null;
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(PrefabUtility.SaveAsPrefabAsset(root,path));
            try
            {
                var component=instance.GetComponent<AvatarPoseLibrary>();
                foreach(var c in AplText.Codes)
                {
                    AplText.Choice=c;
                    Object.DestroyImmediate(Editor.CreateEditor(component));
                    Assert.False(PrefabUtility.HasPrefabInstanceAnyOverrides(instance,false));
                }
            }
            finally {Object.DestroyImmediate(instance);AssetDatabase.DeleteAsset(path);}
        }

        [TestCase("shared"),TestCase("rename"),TestCase("internal"),TestCase("prefix"),
         TestCase("EditorOnly"),TestCase("descriptor"),TestCase("inactive")]
        public void BudgetMatchesBuild(string scenario)
        {
            root.AddComponent<Animator>();
            var avatar=root.AddComponent<VRCAvatarDescriptor>();
            var parameters=ScriptableObject.CreateInstance<VRCExpressionParameters>();
            parameters.parameters=new[]{new VRCExpressionParameters.Parameter{name="existing",
                valueType=VRCExpressionParameters.ValueType.Bool,networkSynced=true}};
            avatar.expressionParameters=parameters;
            lib.data.parameterOverride="sample";
            lib.isInitialized=true;
            pose.autoThumbnail=false;
            clip.SetCurve("Absent",typeof(Transform),"localPosition.x",AnimationCurve.Linear(0,0,1,1));
            void Add(string name,bool special)
            {
                var go=new GameObject(name);
                go.transform.SetParent(root.transform);
                var ma=go.AddComponent<ModularAvatarParameters>();
                ma.parameters.Add(new ParameterConfig{nameOrPrefix=name,syncType=ParameterSyncType.Bool,
                    remapTo=special && scenario=="rename"?"shared":"",
                    internalParameter=special && scenario=="internal",isPrefix=special && scenario=="prefix"});
                if(special && scenario=="EditorOnly")go.tag="EditorOnly";
                if(special && scenario=="inactive")go.SetActive(false);
            }
            Add("shared",false);
            Add(scenario=="descriptor"?"existing":scenario=="shared"||scenario=="internal"?"shared":"second",true);
            try
            {
                var issues=BuildChecks.Scan(lib);
                Assert.True(issues.Any(i=>i.key=="Paths"));
                Assert.False(issues.Any(i=>i.key=="Conflict"));
                int predicted=BuildChecks.Bits(root);
                using(new OverrideTemporaryDirectoryScope(null))
                {
                    var ctx=AvatarProcessor.ProcessAvatar(root,AmbientPlatform.DefaultPlatform);
                    Assert.False(ctx.ErrorReport.Errors.Any(e=>e.Plugin is DataConvertPlugin));
                    int actual=avatar.expressionParameters.CalcTotalCost();
                    Debug.Log($"APL budget {scenario} predicted={predicted} actual={actual} reports={ctx.ErrorReport.Errors.Count}");
                    Assert.AreEqual(actual,predicted);
                }
            }
            finally{Object.DestroyImmediate(parameters);}
        }

        [Test] public void IconUndo()
        {
            string path="Assets/"+Guid.NewGuid().ToString("N")+".png";
            var tex=new Texture2D(256,256);
            tex.Apply(false,true);
            try
            {
                Undo.IncrementCurrentGroup();
                AvatarPoseLibraryEditor.SaveIcon(lib,pose,tex,path);
                Assert.False(pose.autoThumbnail);
                Assert.AreEqual(path,AssetDatabase.GetAssetPath(pose.thumbnail));
                Assert.Throws<IOException>(()=>AvatarPoseLibraryEditor.SaveIcon(lib,pose,tex,path));
                Undo.PerformUndo();
                Assert.True(lib.data.categories[0].poses[0].autoThumbnail);
            }
            finally{AssetDatabase.DeleteAsset(path);Object.DestroyImmediate(tex);}
        }
    }
}
