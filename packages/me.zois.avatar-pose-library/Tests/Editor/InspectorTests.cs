using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using NUnit.Framework;
using VRC.SDK3.Avatars.Components;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using Zois.AvatarPoseLibrary;
using Object=UnityEngine.Object;

namespace Zois.AvatarPoseLibrary.Tests
{
    using AvatarPoseLibrary = com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary;
    public class InspectorTests
    {
        GameObject root;
        AvatarPoseLibrary library;
        AvatarPoseLibraryEditor ui;
        string path;
        Object Folder(string name)=>AssetDatabase.LoadMainAssetAtPath(path+"/"+name);
        AnimationClip Clip(string name)
        {
            var clip=new AnimationClip();
            AssetDatabase.CreateAsset(clip,path+"/"+name+".anim");
            return clip;
        }

        [SetUp]
        public void Setup()
        {
            path=AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets","Inspector"+Guid.NewGuid().ToString("N")));
            AssetDatabase.CreateFolder(path,"站姿");
            AssetDatabase.CreateFolder(path+"/站姿","座り");
            AssetDatabase.CreateFolder(path,"空");
            root=new GameObject("Robot",typeof(Animator),typeof(VRCAvatarDescriptor));
            library=root.AddComponent<AvatarPoseLibrary>();
            library.isInitialized=true;
            library.data=new AvatarPoseData {name="Test"};
            ui=(AvatarPoseLibraryEditor)Editor.CreateEditor(library);
        }

        [TearDown]
        public void Cleanup()
        {
            PreviewService.Clear();
            Object.DestroyImmediate(ui);
            Object.DestroyImmediate(root);
            AssetDatabase.DeleteAsset(path);
        }

        [Test]
        public void RejectBrokenOrReadOnlyCollection()
        {
            ui.Receive(new Object[]{Clip("Keep")},null,false);
            var file=path+"/Library.asset";
            var asset=PoseCollection.Save(library,file,library.data.categories,Array.Empty<string>());
            var info=new System.IO.FileInfo(file);
            var bytes=System.IO.File.ReadAllBytes(file);
            var before=EditorJsonUtility.ToJson(library);
            try
            {
                info.IsReadOnly=true;
                var denied=Assert.Throws<System.IO.IOException>(()=>PoseCollection.Save(library,file,library.data.categories,Array.Empty<string>()));
                Assert.AreEqual(AplText.Get("CollectionWrite"),denied.Message);
            }
            finally { info.IsReadOnly=false; }
            asset.required.Add("broken");
            var bad=Assert.Throws<System.IO.InvalidDataException>(()=>new CollectionPlan(library,asset,CollectionPlan.Method.Merge));
            Assert.AreEqual(AplText.Get("CollectionDamaged"),bad.Message);
            Assert.AreEqual(before,EditorJsonUtility.ToJson(library));
            CollectionAssert.AreEqual(bytes,System.IO.File.ReadAllBytes(file));
        }

        [Test]
        public void ImportAndSync()
        {
            var ten=Clip("站姿/Pose10");
            var two=Clip("站姿/Pose2");
            var other=Clip("站姿/座り/Pose2");
            var folders=new[]{Folder("站姿/座り"),Folder("站姿"),Folder("空")};
            var split=FolderImport.Scan(folders,null,true);
            Assert.AreEqual(2,split.groups.Count);
            Assert.AreEqual(1,split.nested);
            Assert.AreEqual(1,split.empty);
            ui.Receive(folders,null,false);
            var group=library.data.categories.Single();
            Assert.AreEqual("站姿",group.name);
            Assert.AreEqual(3,group.poses.Count);
            Assert.AreSame(ten,group.poses.Last().animationClip);
            ui.Receive(new Object[]{two,ten},group,false);
            Assert.AreEqual(3,group.poses.Count);
            ui.Receive(new Object[]{other,two},null,false);
            Assert.AreEqual(2,library.data.categories.Last().poses.Count);
            group.poses.Reverse();
            var first=group.poses.First();
            first.name="保留";
            first.tracking.motionSpeed=3;
            AssetDatabase.MoveAsset(path+"/站姿/Pose10.anim",path+"/Pose10.anim");
            var added=Clip("站姿/New");
            ui.Receive(new[]{Folder("站姿")},group,true);
            Assert.AreEqual(1,ui.pending.Added);
            Assert.AreSame(first,ui.pending.missing.Single());
            Assert.AreEqual(3,group.poses.Count);
            ui.Confirm();
            Assert.AreSame(first,group.poses.First());
            Assert.AreEqual("保留",first.name);
            Assert.AreEqual(3,first.tracking.motionSpeed);
            Assert.AreSame(added,group.poses.Last().animationClip);
        }

        [Test]
        public void SubAssetsAndMultipleFolders()
        {
            AssetDatabase.CreateFolder(path,"二");
            var a=Clip("二/One");
            var b=new AnimationClip{name="Two"};
            AssetDatabase.AddObjectToAsset(b,a);
            AssetDatabase.SaveAssets();
            Clip("站姿/One");
            var plan=FolderImport.Scan(new[]{Folder("二"),Folder("站姿")},null,false);
            Assert.AreEqual(2,plan.groups.Count);
            Assert.AreEqual(3,plan.Added);
            var loose=FolderImport.Scan(new Object[]{a,b,b},null,false);
            Assert.AreEqual(2,loose.Added);
            Assert.AreEqual(1,loose.duplicates);
        }

        [Test]
        public void SelectionAndUndo()
        {
            ui.Receive(new Object[]{Clip("A"),Clip("B"),Clip("C")},null,false);
            ui.Receive(new Object[]{Clip("D")},null,false);
            ui.Select(1,false,false);
            ui.Select(2,true,false);
            Assert.AreEqual(2,ui.selected.Count);
            ui.ChangeSelection((p,i)=>{p.name="New"+i;p.autoThumbnail=false;p.tracking.loop=false;});
            Assert.AreEqual(2,ui.selected.Count);
            var one=library.data.categories[0];
            var two=library.data.categories[1];
            Assert.AreEqual("New2",one.poses[1].name);
            Assert.IsFalse(one.poses[0].tracking.loop);
            ui.Select(3,false,false);
            ui.Move(one,one.poses[0]);
            Assert.AreEqual("C",one.poses[0].animationClip.name);
            ui.Select(1,false,false);
            ui.Select(3,false,true);
            ui.Move(two,null);
            Assert.AreEqual(3,two.poses.Count);
            Undo.IncrementCurrentGroup();
            ui.Select(1,false,false);
            ui.DeleteSelection();
            Assert.Zero(library.data.categories[0].poses.Count);
            Undo.PerformUndo();
            Assert.AreEqual(1,library.data.categories[0].poses.Count);
            Undo.PerformRedo();
            Assert.Zero(library.data.categories[0].poses.Count);
        }

        [Test]
        public void TogglesAndFields()
        {
            var sibling=root.AddComponent<AvatarPoseLibrary>();
            sibling.data=new AvatarPoseData{name="Test",parameterOverride="keep"};
            library.data.enableHeightParam=false;
            ui.Sync(false);
            Assert.IsFalse(sibling.data.enableHeightParam);
            Assert.AreEqual("keep",sibling.data.parameterOverride);
            sibling.data.enableSpeedParam=false;
            ui.Sync(true);
            Assert.IsFalse(library.data.enableSpeedParam);
            var labels=Strings.Labels;
            foreach(var type in new[]{typeof(AvatarPoseData),typeof(PoseCategory),typeof(PoseEntry),typeof(TrackingSetting)})
                foreach(var field in type.GetFields(BindingFlags.Instance|BindingFlags.Public))
                    if(!new[]{"categories","poses","tracking","localId","sourceKey"}.Contains(field.Name)) Assert.IsTrue(labels.ContainsKey(field.Name),field.Name);
        }

        [Test]
        public void ReadOnlyAndOverrides()
        {
            var clip=Clip("Wave");
            ui.Receive(new Object[]{clip},null,false);
            var asset=PrefabUtility.SaveAsPrefabAsset(root,path+"/Robot.prefab");
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(asset);
            var lib=instance.GetComponent<AvatarPoseLibrary>();
            string original=EditorJsonUtility.ToJson(lib);
            var before=lib.data.UpdateParameter().Parameters.ToArray();
            var editor=(AvatarPoseLibraryEditor)Editor.CreateEditor(lib);
            try
            {
                editor.grid=true;
                editor.query="Wave";
                editor.Reindex();
                editor.Select(1,false,false);
                editor.Generate(lib.data.categories[0].poses,false,false);
                var image=editor.images[clip.GetInstanceID()].Image;
                Assert.IsTrue(image);
                Assert.IsTrue(PreviewService.TryBorrow(instance,JsonUtility.ToJson(DynamicVariables.GetCameraSettings(lib.data)),clip,out var borrowed));
                Assert.AreSame(image,borrowed.Image);
                int shots=PreviewService.Shots;
                editor.grid=false;
                editor.Select(1,false,false);
                Assert.AreSame(image,editor.images[clip.GetInstanceID()].Image);
                Assert.AreEqual(shots,PreviewService.Shots);
                Assert.AreEqual(original,EditorJsonUtility.ToJson(lib));
                CollectionAssert.AreEqual(before,lib.data.UpdateParameter().Parameters);
                Assert.IsFalse(PrefabUtility.HasPrefabInstanceAnyOverrides(instance,false));
                Undo.IncrementCurrentGroup();
                editor.ChangeSelection((p,i)=>p.name="Changed");
                Assert.IsTrue(PrefabUtility.HasPrefabInstanceAnyOverrides(instance,false));
                Undo.PerformUndo();
                Assert.AreNotEqual("Changed",lib.data.categories[0].poses[0].name);
                Undo.PerformRedo();
                Assert.AreEqual("Changed",lib.data.categories[0].poses[0].name);
            }
            finally { Object.DestroyImmediate(editor); Object.DestroyImmediate(instance); }
        }

        [Test]
        public void FbxSubclips()
        {
            string target=path+"/站姿/Pair.fbx";
            System.IO.File.Copy(AssetDatabase.GUIDToAssetPath("47b4e61d50774530b10641a9e5d32d71"),target);
            AssetDatabase.ImportAsset(target,ImportAssetOptions.ForceSynchronousImport);
            var model=AssetDatabase.LoadMainAssetAtPath(target);
            var plan=FolderImport.Scan(new[]{model},null,false);
            Debug.Log("INSPECTOR FBX "+string.Join(",",plan.Entries.Select(p=>p.animationClip.name)));
            Assert.AreEqual(2,plan.Added);
            var clip=plan.Entries.First().animationClip;
            Assert.AreEqual(1,FolderImport.Scan(new Object[]{clip},null,false).Added);
            var combined=FolderImport.Scan(new[]{Folder("站姿"),model,clip},null,false);
            Assert.AreEqual(2,combined.Added);
            Assert.AreEqual(3,combined.duplicates);
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator PointerEvents()
        {
            library.data.categories.Add(new PoseCategory{name="A",poses={new PoseEntry(),new PoseEntry(),new PoseEntry()}});
            library.data.categories.Add(new PoseCategory{name="B"});
            return InspectorProbe.Events(library);
        }

        [Test]
        public void MergeReplaceRollback()
        {
            ui.Receive(new Object[]{Clip("A"),Clip("B")},null,false);
            var g=library.data.categories[0];
            var hash=library.data.ToHash();
            g.poses[0].localId=g.poses[1].localId;
            var dest=root.AddComponent<AvatarPoseLibrary>();
            dest.data=new AvatarPoseData{name="B",parameterOverride="keep",categories={new PoseCategory{name="Local"}}};
            var file=path+"/Library.asset";
            var asset=PoseCollection.Save(library,file,new[]{g},new[]{"enableSpeedParam"});
            Assert.AreNotEqual(g.poses[0].localId,g.poses[1].localId);
            Assert.AreEqual(hash,library.data.ToHash());
            var plan=new CollectionPlan(dest,asset,CollectionPlan.Method.Merge);
            Assert.IsTrue(plan.nonHuman);
            var before=EditorJsonUtility.ToJson(dest);
            Assert.Throws<InvalidOperationException>(()=>plan.Apply(()=>throw new InvalidOperationException()));
            Assert.AreEqual(before,EditorJsonUtility.ToJson(dest));
            plan.Apply();
            Assert.AreEqual(2,dest.data.categories.Count);
            Undo.PerformUndo();
            Assert.AreEqual(1,dest.data.categories.Count);
            Undo.PerformRedo();
            var local=dest.data.categories.Last();
            local.name="custom";local.poses.Reverse();local.poses[0].name="local";
            new CollectionPlan(dest,asset,CollectionPlan.Method.Merge).Apply();
            Assert.AreEqual(2,dest.data.categories.Count);
            Assert.AreEqual("local",dest.data.categories.Last().poses[0].name);
            Assert.AreEqual("keep",dest.data.parameterOverride);
            new CollectionPlan(dest,asset,CollectionPlan.Method.Replace).Apply();
            Assert.AreEqual(g.name,dest.data.categories.Last().name);
            var append=new CollectionPlan(dest,asset,CollectionPlan.Method.Append);
            append.groups[0].include=true;
            append.Apply();
            Assert.AreEqual(3,dest.data.categories.Count);
            Assert.AreNotEqual(dest.data.categories[1].localId,dest.data.categories[2].localId);
            var copy=Object.Instantiate(root);
            Assert.AreEqual(hash,copy.GetComponent<AvatarPoseLibrary>().data.ToHash());
            Object.DestroyImmediate(copy);
            AssetDatabase.DeleteAsset(path+"/A.anim");
            Assert.IsFalse(new CollectionPlan(dest,asset,CollectionPlan.Method.Merge).groups[0].items[0].take);
            asset.format++;
            Assert.Throws<InvalidOperationException>(()=>PoseCollection.Save(library,file,new[]{g},Array.Empty<string>()));
            Assert.Throws<InvalidOperationException>(()=>new CollectionPlan(dest,asset,CollectionPlan.Method.Merge));
        }

        [Test]
        public void ApplyVariant()
        {
            ui.Receive(new Object[]{Clip("A")},null,false);
            var asset=PoseCollection.Save(library,path+"/Source.asset",library.data.categories,Array.Empty<string>());
            library.data=new AvatarPoseData();
            var prefab=PrefabUtility.SaveAsPrefabAsset(root,path+"/Base.prefab");
            var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                var lib=instance.GetComponent<AvatarPoseLibrary>();
                new CollectionPlan(lib,asset,CollectionPlan.Method.Merge).Apply();
                var variant=PrefabUtility.SaveAsPrefabAsset(instance,path+"/Variant.prefab");
                Assert.AreEqual(PrefabAssetType.Variant,PrefabUtility.GetPrefabAssetType(variant));
                Assert.AreEqual(1,variant.GetComponent<AvatarPoseLibrary>().data.categories.Count);
                Assert.Zero(prefab.GetComponent<AvatarPoseLibrary>().data.categories.Count);
            }
            finally {Object.DestroyImmediate(instance);}
        }

        [Test]
        public void VisibleThousand()
        {
            for(int g=0;g<20;g++) library.data.categories.Add(new PoseCategory{name="组 "+g,
                poses=Enumerable.Range(0,50).Select(i=>new PoseEntry{name="姿势 "+i}).ToList()});
            string before=EditorJsonUtility.ToJson(library);
            InspectorProbe.Measure(library);
            InspectorProbe.Sticky(library);
            Assert.AreEqual(before,EditorJsonUtility.ToJson(library));
            var clip=Clip("Pose");
            foreach(var p in library.data.categories.SelectMany(g=>g.poses)) p.animationClip=clip;
            var dest=root.AddComponent<AvatarPoseLibrary>();
            dest.data=new AvatarPoseData();
            var sw=System.Diagnostics.Stopwatch.StartNew();
            var asset=PoseCollection.Save(library,path+"/Large.asset",library.data.categories,Array.Empty<string>());
            var save=sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var plan=new CollectionPlan(dest,asset,CollectionPlan.Method.Merge);
            var diff=sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            plan.Apply();
            Debug.Log($"COLLECTION save={save:F2} diff={diff:F2} apply={sw.Elapsed.TotalMilliseconds:F2}");
            Assert.AreEqual(1000,dest.data.categories.Sum(g=>g.poses.Count));
        }
    }
}
