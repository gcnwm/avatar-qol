using System;
using System.Linq;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Animations;
using nadena.dev.ndmf;
using VRC.SDK3.Avatars.Components;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using Object=UnityEngine.Object;

[assembly: ExportsPlugin(typeof(Partner))]
public class Partner : Plugin<Partner>
{
    public static bool observed;
    protected override void Configure()
    {
        InPhase(BuildPhase.Generating).AfterPlugin("com.hhotatea.avatar_pose_library.editor.DataConvertPlugin")
            .Run("Inspect generated parameters",ctx=>{
                observed=ctx.AvatarRootObject.GetComponentsInChildren<nadena.dev.modular_avatar.core.ModularAvatarParameters>(true)
                    .SelectMany(x=>x.parameters).Any(x=>x.nameOrPrefix.StartsWith("AnimPosePlay_"));
            });
    }
}

public static partial class Comparison
{
    static void Seed()
    {
        Create();
        var scene=EditorSceneManager.OpenScene(Scene);
        var root=scene.GetRootGameObjects().Single();
        foreach(var old in root.GetComponentsInChildren<AvatarPoseLibrary>(true)) Object.DestroyImmediate(old.gameObject);
        var folder="Assets/Input/Poses";
        AssetDatabase.CreateFolder("Assets/Input","Poses");
        for(int i=0;i<3;i++) AssetDatabase.CopyAsset($"Assets/Input/Pose{i}.anim",$"{folder}/Clip{i}.anim");

        for(int i=0;i<4;i++)
        {
            var child=new GameObject("Library"+i);
            child.transform.SetParent(root.transform);
            var lib=child.AddComponent<AvatarPoseLibrary>();
            var editor=Editor.CreateEditor(lib);
            Object.DestroyImmediate(editor);
            Require(lib.isInitialized && lib.data.thumbnail,"official initialization");
            var menu=DynamicVariables.Settings.Menu;
            var group=new PoseCategory{name="Poses",thumbnail=menu.category.thumbnail};
            for(int j=0;j<3;j++)
                group.poses.Add(new PoseEntry{name="",animationClip=AssetDatabase.LoadAssetAtPath<AnimationClip>($"{folder}/Clip{j}.anim"),
                    autoThumbnail=true,thumbnail=menu.pose.thumbnail});
            lib.data.categories.Add(group);
            Require(group.thumbnail && group.poses.Count==3 && group.poses.All(p=>p.thumbnail),"official import");
            group.name+=i;
            group.poses[0].autoThumbnail=false;
            group.poses[1].autoThumbnail=false;
            group.poses[1].thumbnail=null;
            if(i==1) group.poses[1].thumbnail=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Input/Custom.asset");
            if(i==2){lib.data.name="Second";lib.data.parameterOverride="fixed";}
            if(i==3) child.SetActive(false);
            if(i==0)
            {
                var model=PrefabUtility.SaveAsPrefabAsset(child,"Assets/Base.prefab");
                var instance=(GameObject)PrefabUtility.InstantiatePrefab(model);
                instance.GetComponent<AvatarPoseLibrary>().data.name="Variant";
                PrefabUtility.RecordPrefabInstancePropertyModifications(instance.GetComponent<AvatarPoseLibrary>());
                PrefabUtility.SaveAsPrefabAsset(instance,"Assets/Variant.prefab");
                var outer=new GameObject("Outer");
                instance.transform.SetParent(outer.transform);
                PrefabUtility.SaveAsPrefabAsset(outer,"Assets/Nested.prefab");
                Object.DestroyImmediate(outer);
            }
        }
        EditorSceneManager.SaveScene(scene,Scene);
    }

    public static void Upgrade(string stage)
    {
        if(stage=="seed") Seed();
        var scene=EditorSceneManager.OpenScene(Scene);
        var root=scene.GetRootGameObjects().Single();
        if(stage=="old" || stage=="open") MigrationShot.Take(root.transform.Find("Library0").gameObject,stage);
        var objects=new[]{root}.Concat(new[]{"Base","Variant","Nested","Later"}.Select(n=>AssetDatabase.LoadAssetAtPath<GameObject>("Assets/"+n+".prefab")).Where(x=>x));
        foreach(var obj in objects)
        {
            var libs=obj.GetComponentsInChildren<AvatarPoseLibrary>(true);
            Require(libs.Length==(obj==root?4:1),"missing component");
            foreach(var lib in libs)
            {
                var path=stage+"-"+obj.name+"-"+lib.name;
                File.WriteAllText(path+".json",EditorJsonUtility.ToJson(lib.data));
                Debug.Log("MIG "+path+" "+lib.data.ToHash()+" icon="+(bool)lib.data.thumbnail);
            }
            var copy=obj==root?Object.Instantiate(root):new GameObject("Probe",typeof(Animator),typeof(VRCAvatarDescriptor));
            if(obj!=root) Object.Instantiate(obj,copy.transform);
            Lines.Clear();
            Partner.observed=false;
            using(new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);
            Require(Partner.observed,"partner order");
            var desc=copy.GetComponent<VRCAvatarDescriptor>();
            foreach(var x in desc.expressionParameters.parameters) Lines.Add("param "+x.name);
            Menu(desc.expressionsMenu,"");
            foreach(var layer in desc.baseAnimationLayers.Concat(desc.specialAnimationLayers))
            {
                if(!(layer.animatorController is AnimatorController controller))continue;
                Lines.Add($"controller {layer.type}");
                foreach(var x in controller.parameters) Lines.Add($"animParam {x.name} {x.type}");
                foreach(var l in controller.layers){Lines.Add($"layer {l.name} {l.defaultWeight:R} {l.blendingMode}");Machine(l.stateMachine);}
            }
            File.WriteAllLines(stage+"-"+obj.name+".txt",Lines);
            Object.DestroyImmediate(copy);
        }
        if(stage=="edit" || stage=="back")
        {
            var lib=root.GetComponentInChildren<AvatarPoseLibrary>();
            if(stage=="edit")
            {
                var type=Type.GetType("Zois.AvatarPoseLibrary.PoseCollection, com.hhotatea.avatar-pose-library.Editor");
                type.GetMethod("Ensure",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{lib.data});
            }
            lib.data.categories[0].poses[0].name=stage=="edit"?"Edited":"";
            root.transform.position+=Vector3.right;
            EditorUtility.SetDirty(lib);
            EditorSceneManager.SaveScene(scene,Scene);
        }
    }
}
