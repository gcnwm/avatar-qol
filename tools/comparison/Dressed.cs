using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

// Builds one dressed avatar in several configurations and writes every controller as text.
public static class Dressed
{
    const string Dir = "Assets/DressedInput";
    static readonly List<string> Lines = new List<string>();
    static GameObject root;

    static Transform Child(string name, Transform parent)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        return t;
    }

    static SkinnedMeshRenderer Skin(string name, Transform parent, Transform bone, Material material)
    {
        var skin = Child(name, parent).gameObject.AddComponent<SkinnedMeshRenderer>();
        var m = new Mesh { name = name };
        m.vertices = new[] { new Vector3(-.3f,.8f,0), new Vector3(.3f,.8f,0), new Vector3(0,1.6f,0) };
        m.triangles = new[] { 0, 1, 2, 2, 1, 0 };
        if (name == "Sleeve") m.vertices = new[]{new Vector3(-.52f,1.4f,.2f),new Vector3(-.25f,1.4f,.2f),new Vector3(-.35f,1.55f,.2f)};
        m.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 3).ToArray();
        m.bindposes = new[] { bone.worldToLocalMatrix * skin.transform.localToWorldMatrix };
        foreach (var shape in new[] { "Smile", "Angry" })
            m.AddBlendShapeFrame(shape, 100, new[] { Vector3.up, Vector3.up, Vector3.up }, null, null);
        AssetDatabase.CreateAsset(m, $"{Dir}/{name}.mesh");
        skin.bones = new[] { bone };
        skin.rootBone = bone;
        skin.sharedMesh = m;
        skin.sharedMaterial = material;
        return skin;
    }

    static AnimatorController Controller(string name, string path, float value, bool wd)
    {
        var clip = new AnimationClip { name = name + "Clip" };
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"),
            AnimationCurve.Constant(0, 1, value));
        AssetDatabase.CreateAsset(clip, $"{Dir}/{name}.anim");
        var controller = AnimatorController.CreateAnimatorControllerAtPath($"{Dir}/{name}.controller");
        controller.AddParameter(name + "Param", AnimatorControllerParameterType.Bool);
        var layers = controller.layers;
        layers[0].name = name + "Layer";
        controller.layers = layers;
        var state = controller.layers[0].stateMachine.AddState(name + "State");
        state.motion = clip;
        state.writeDefaultValues = wd;
        AssetDatabase.SaveAssets();
        return controller;
    }

    static void Merge(string name, int priority)
    {
        var merge = Child("Merge" + name, root.transform).gameObject.AddComponent<ModularAvatarMergeAnimator>();
        merge.animator = Controller(name, "Outfit/Hat", priority % 2, true);
        merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
        merge.pathMode = MergeAnimatorPathMode.Absolute;
        merge.layerPriority = priority;
        merge.matchAvatarWriteDefaults = true;
    }

    static AnimationClip Pose(int i, Material other)
    {
        var clip = new AnimationClip { name = "Pose" + i };
        void Curve(string path, Type type, string key, float a, float b) => AnimationUtility.SetEditorCurve(clip,
            EditorCurveBinding.FloatCurve(path, type, key), AnimationCurve.Linear(0, a, 1, b));
        Curve("", typeof(Animator), "Left Arm Down-Up", .1f * i, .1f * i + .05f);
        Curve("", typeof(Animator), "RootT.y", 1, 1.1f);
        Curve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile", 10 * i, 50);
        Curve("Face", typeof(SkinnedMeshRenderer), "blendShape.Angry", 0, 10 * i);
        Curve("Face", typeof(SkinnedMeshRenderer), "material._Color.r", 0, 1);
        Curve("Outfit/Hat", typeof(GameObject), "m_IsActive", i % 2, i % 2);
        Curve("Outfit/Cloth", typeof(GameObject), "m_IsActive", 1, i % 2);
        Curve("Outfit/Armature/Hips", typeof(Transform), "m_LocalPosition.y", 0, i);
        Curve("Outfit/Armature/Hips/Skirt", typeof(Transform), "m_LocalPosition.y", 0, i);
        Curve("Outfit/Proxy", typeof(Transform), "m_LocalPosition.y", 0, i);
        Curve("Outfit/Proxy", typeof(GameObject), "m_IsActive", 1, 0);
        Curve("Follow", typeof(ParentConstraint), "m_Weight", 0, 1);
        Curve("Missing/Thing", typeof(Transform), "m_LocalPosition.x", 0, 1);
        AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Outfit/Proxy",
            typeof(MeshRenderer), "m_Materials.Array.data[0]"),
            new[] { new ObjectReferenceKeyframe { time = 0, value = other } });
        AssetDatabase.CreateAsset(clip, $"{Dir}/Pose{i}.anim");
        return clip;
    }

    public static void Create()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.CreateFolder("Assets", Path.GetFileName(Dir));
        var paint = new Material(Shader.Find("Unlit/Color"));
        AssetDatabase.CreateAsset(paint, Dir + "/Paint.mat");
        var other = new Material(paint);
        AssetDatabase.CreateAsset(other, Dir + "/Other.mat");
        root = new GameObject("Dressed", typeof(Animator), typeof(VRCAvatarDescriptor));
        root.GetComponent<VRCAvatarDescriptor>().ViewPosition = Vector3.up * 1.5f;
        var arm = Child("Armature", root.transform);
        var hips = Child("Hips", arm);
        hips.localPosition = Vector3.up * .95f;
        Transform Bone(string name, Transform parent, float x, float y, float z=0)
        {
            var t = Child(name,parent);
            t.localPosition = new Vector3(x,y,z);
            return t;
        }
        var chest = Bone("Chest",Bone("Spine",hips,0,.16f),0,.22f);
        Bone("Head",Bone("Neck",chest,0,.18f),0,.12f);
        foreach (var side in new[]{"Left","Right"})
        {
            int s = side=="Left" ? -1 : 1;
            var thigh = Bone(side+"UpperLeg",hips,s*.1f,-.05f);
            var calf = Bone(side+"LowerLeg",thigh,0,-.42f,.02f);
            Bone(side+"Foot",calf,0,-.41f,-.02f);
            var upper = Bone(side+"UpperArm",chest,s*.2f,.11f);
            var lower = Bone(side+"LowerArm",upper,s*.29f,0,-.01f);
            Bone(side+"Hand",lower,s*.26f,0,.01f);
        }
        var bones = root.GetComponentsInChildren<Transform>();
        var rig = AvatarBuilder.BuildHumanAvatar(root,new HumanDescription {
            skeleton=bones.Select(t=>new SkeletonBone {name=t.name,position=t.localPosition,
                rotation=t.localRotation,scale=t.localScale}).ToArray(),
            human=bones.Skip(2).Select(t=>new HumanBone {boneName=t.name,humanName=t.name,
                limit=new HumanLimit {useDefaultValues=true}}).ToArray(),
            upperArmTwist=.5f,lowerArmTwist=.5f,upperLegTwist=.5f,lowerLegTwist=.5f,armStretch=.05f,legStretch=.05f
        });
        if (!rig.isHuman || !rig.isValid) throw new InvalidOperationException("Invalid dressed rig");
        AssetDatabase.CreateAsset(rig,Dir + "/Rig.asset");
        root.GetComponent<Animator>().avatar = rig;
        Skin("Sleeve",root.transform,root.GetComponentsInChildren<Transform>().Single(t=>t.name=="LeftUpperArm"),paint);
        var face = Skin("Face", root.transform, chest, paint);

        var outfit = Child("Outfit", root.transform);
        var wornArm = Child("Armature", outfit);
        var wornHips = Child("Hips", wornArm);
        Child("Chest", wornHips);
        var skirt = Child("Skirt", wornHips);
        var cloth = Skin("Cloth", outfit, skirt, paint);
        wornArm.gameObject.AddComponent<ModularAvatarMergeArmature>().mergeTarget.Set(arm.gameObject);
        var hat = Skin("Hat", outfit, wornHips, paint);
        var sync = cloth.gameObject.AddComponent<ModularAvatarBlendshapeSync>();
        foreach (var shape in new[] { "Smile", "Angry" })
        {
            var reference = new AvatarObjectReference();
            reference.Set(face.gameObject);
            sync.Bindings.Add(new BlendshapeBinding { ReferenceMesh = reference, Blendshape = shape,
                LocalBlendshape = shape == "Smile" ? "Angry" : "Smile",
                RemapCurve = shape == "Smile" ? null : new AnimationCurve(new Keyframe(0, 0), new Keyframe(20, 80), new Keyframe(100, 100)) });
        }
        // Reacts to the hat being shown or hidden, by the menu or by a pose
        var body = new AvatarObjectReference();
        body.Set(face.gameObject);
        hat.gameObject.AddComponent<ModularAvatarShapeChanger>().Shapes = new List<ChangedShape>
            { new ChangedShape { Object = body, ShapeName = "Angry", ChangeType = ShapeChangeType.Set, Value = 70 } };
        var proxy = GameObject.CreatePrimitive(PrimitiveType.Cube);
        proxy.name = "Proxy";
        proxy.transform.localScale = Vector3.one * .05f;
        proxy.transform.SetParent(outfit, false);
        proxy.GetComponent<Renderer>().sharedMaterial = paint;
        var boneProxy = proxy.AddComponent<ModularAvatarBoneProxy>();
        boneProxy.target = chest;
        boneProxy.attachmentMode = BoneProxyAttachmentMode.AsChildAtRoot;
        var follow = Child("Follow", root.transform).gameObject.AddComponent<ParentConstraint>();
        follow.AddSource(new ConstraintSource { sourceTransform = chest, weight = 1 });
        follow.constraintActive = true;
        root.AddComponent<ModularAvatarConvertConstraints>();

        // A menu toggle on the same object which a pose also animates
        var toggle = Child("HatToggle", root.transform).gameObject;
        toggle.AddComponent<ModularAvatarMenuInstaller>();
        var item = toggle.AddComponent<ModularAvatarMenuItem>();
        item.Control = new VRCExpressionsMenu.Control { name = "Hat", type = VRCExpressionsMenu.Control.ControlType.Toggle,
            value = 1, parameter = new VRCExpressionsMenu.Control.Parameter { name = "HatParam" } };
        var target = new AvatarObjectReference();
        target.Set(hat.gameObject);
        toggle.AddComponent<ModularAvatarObjectToggle>().Objects = new List<ToggledObject>
            { new ToggledObject { Object = target, Active = false } };

        var desc = root.GetComponent<VRCAvatarDescriptor>();
        desc.customizeAnimationLayers = true;
        desc.baseAnimationLayers = new[] { VRCAvatarDescriptor.AnimLayerType.Base, VRCAvatarDescriptor.AnimLayerType.Additive,
            VRCAvatarDescriptor.AnimLayerType.Gesture, VRCAvatarDescriptor.AnimLayerType.Action, VRCAvatarDescriptor.AnimLayerType.FX }
            .Select(type => new VRCAvatarDescriptor.CustomAnimLayer { type = type, isDefault = type != VRCAvatarDescriptor.AnimLayerType.FX }).ToArray();
        desc.baseAnimationLayers[4].animatorController = Controller("Avatar", "Face", 1, true);

        Merge("Early", 0);
        Merge("Before", 1);
        var library = Child("Library", root.transform).gameObject.AddComponent<AvatarPoseLibrary>();
        library.isInitialized = true;
        library.data = new AvatarPoseData { name = "Dressed" };
        var group = new PoseCategory { name = "Group" };
        for (int i = 0; i < 4; i++)
            group.poses.Add(new PoseEntry { name = "P" + i, animationClip = Pose(i, other), autoThumbnail = false });
        library.data.categories.Add(group);
        Merge("Same", 1);
        Merge("Late", 2);
        for (int i=0; i<4; ++i)
        {
            var clip = new AnimationClip {name="Arm"+i};
            AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("",typeof(Animator),"Left Arm Down-Up"),AnimationCurve.Constant(0,1,-.6f+i*.4f));
            AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("",typeof(Animator),"LeftHand.Index.1 Stretched"),AnimationCurve.Constant(0,1,.4f));
            AssetDatabase.CreateAsset(clip,$"{Dir}/Arm{i}.anim");
        }
        if (!EditorSceneManager.SaveScene(scene, Dir + "/Dressed.unity")) throw new IOException(Dir);
        AssetDatabase.SaveAssets();
    }

    static string Clean(string s) => Regex.Replace(s, "\"instanceID\":-?\\d+", "\"instanceID\":0");

    static readonly List<AnimationClip> IdleClips = new List<AnimationClip>();

    static void SampleIdle(Animator animator)
    {
        if (IdleClips.Count == 0 || !animator.isHuman) throw new InvalidOperationException("Missing idle rig or clips");
        using var handler = new HumanPoseHandler(animator.avatar, animator.transform);
        var pose = new HumanPose();
        foreach (var clip in IdleClips)
        {
            var graph = PlayableGraph.Create();
            try
            {
                var output = AnimationPlayableOutput.Create(graph, "Idle", animator);
                var playable = AnimationClipPlayable.Create(graph, clip);
                output.SetSourcePlayable(playable);
                foreach (double t in new[] { .125, .375, .75, 3.25, 14.875, 15.125, 17.75, 30.375 })
                {
                    playable.SetTime(t);
                    graph.Evaluate(0);
                    handler.GetHumanPose(ref pose);
                    Lines.Add($"muscles {clip.name} {t:R} " + string.Join(" ", pose.muscles.Select(x => x.ToString("R"))));
                }
            }
            finally { graph.Destroy(); }
        }
    }

    static void MotionData(Motion motion, string indent)
    {
        if (motion is BlendTree tree)
        {
            Lines.Add($"{indent}tree {tree.blendType} {tree.blendParameter} {tree.blendParameterY}");
            foreach (var c in tree.children)
            {
                Lines.Add($"{indent}child {c.threshold:R} {c.timeScale:R} {c.mirror} {c.cycleOffset:R} {c.directBlendParameter} {c.position}");
                MotionData(c.motion, indent + " ");
            }
        }
        if (!(motion is AnimationClip clip)) return;
        if (clip.name.Contains("_Locomotion_move")) IdleClips.Add(clip);
        var set = AnimationUtility.GetAnimationClipSettings(clip);
        Lines.Add($"{indent}clip {clip.name} {clip.length:R} loop={set.loopTime} level={set.level:R} y={set.keepOriginalPositionY} mirror={set.mirror} {Comparison.Settings(clip)}");
        foreach (var b in AnimationUtility.GetCurveBindings(clip).OrderBy(x => x.path, StringComparer.Ordinal)
                     .ThenBy(x => x.type.FullName, StringComparer.Ordinal).ThenBy(x => x.propertyName, StringComparer.Ordinal))
            Lines.Add($"{indent}curve {b.path} | {b.type.Name} {b.propertyName} " + Comparison.Keys(AnimationUtility.GetEditorCurve(clip,b)));
        foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip).OrderBy(x => x.path, StringComparer.Ordinal))
            Lines.Add($"{indent}object {b.path} | {b.type.Name} {b.propertyName} " + string.Join(";",
                AnimationUtility.GetObjectReferenceCurve(clip, b).Select(k => $"{k.time:R}={(k.value ? k.value.name : "null")}")));
    }

    static void Edge(string source, AnimatorTransitionBase t)
    {
        var to = t.isExit ? "exit" : t.destinationState ? t.destinationState.name : t.destinationStateMachine?.name;
        var timing = t is AnimatorStateTransition a ? $"{a.hasExitTime} {a.exitTime:R} {a.duration:R} {a.hasFixedDuration} {a.offset:R} {a.canTransitionToSelf} {a.interruptionSource}" : "";
        Lines.Add($" edge {source} -> {to} {timing} " + string.Join(",", t.conditions.Select(c => $"{c.parameter}/{c.mode}/{c.threshold:R}")));
    }

    static void Behaviours(string owner, StateMachineBehaviour[] all)
    {
        foreach (var b in all) Lines.Add($" behaviour {owner} {b.GetType().Name} {Clean(EditorJsonUtility.ToJson(b))}");
    }

    static void Machine(AnimatorStateMachine m)
    {
        Lines.Add($" machine {m.defaultState?.name}");
        Behaviours("machine", m.behaviours);
        foreach (var t in m.anyStateTransitions) Edge("any", t);
        foreach (var t in m.entryTransitions) Edge("entry", t);
        foreach (var node in m.states)
        {
            var s = node.state;
            Lines.Add($" state {s.name} wd={s.writeDefaultValues} {s.speed:R} {(s.speedParameterActive ? s.speedParameter : "-")} {(s.timeParameterActive ? s.timeParameter : "-")} " +
                $"{(s.mirrorParameterActive ? s.mirrorParameter : "-")} {(s.cycleOffsetParameterActive ? s.cycleOffsetParameter : "-")} {s.mirror} {s.iKOnFeet}");
            Behaviours(s.name, s.behaviours);
            foreach (var t in s.transitions) Edge(s.name, t);
            MotionData(s.motion, "  ");
        }
        foreach (var child in m.stateMachines)
        {
            foreach (var t in m.GetStateMachineTransitions(child.stateMachine)) Edge(child.stateMachine.name, t);
            Machine(child.stateMachine);
        }
    }

    static void Tree(Transform t, string path)
    {
        Lines.Add($"object {path} active={t.gameObject.activeSelf} " + string.Join(",", t.GetComponents<Component>().Where(c => c).Select(c => c.GetType().Name)));
        foreach (Transform c in t) Tree(c, path + "/" + c.name);
    }

    static void Case(string name, WriteDefaultType wd, bool cache, bool rename, bool optimize)
    {
        Lines.Clear();
        IdleClips.Clear();
        var copy = Object.Instantiate(root);

        copy.SetActive(true);
        copy.name = "Dressed";
        var lib = copy.GetComponentInChildren<AvatarPoseLibrary>();
        if (name=="icons" || name=="yaw")
            for (int i=0;i<4;i++)
            {
                var pose=lib.data.categories[0].poses[i];
                pose.autoThumbnail=true;
                pose.animationClip=AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Dir}/Arm{i}.anim");
            }
        if (name=="yaw")
        {
            copy.GetComponent<Animator>().applyRootMotion=true;
            var pose=lib.data.categories[0].poses[3];
            var clip=Object.Instantiate(pose.animationClip);
            var q=Quaternion.Euler(0,43,0);
            foreach(var prefix in new[]{"MotionQ","RootQ"})
                for(int i=0;i<4;i++)
                    AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("",typeof(Animator),prefix+"."+"xyzw"[i]),
                        AnimationCurve.Constant(0,1,q[i]));
            var settings=AnimationUtility.GetAnimationClipSettings(clip);
            settings.keepOriginalOrientation=false;
            settings.loopBlendOrientation=true;
            AnimationUtility.SetAnimationClipSettings(clip,settings);
            pose.animationClip=clip;
        }
        lib.data.writeDefaultType = wd;
        lib.data.enableUseCache = cache;
        if (rename)
        {
            var guid = AvatarPoseData.Combine(new[] { lib.data }).Single().Guid;
            var holder = Child("Renamed", copy.transform);
            lib.transform.SetParent(holder, false);
            holder.gameObject.AddComponent<ModularAvatarParameters>().parameters.Add(new ParameterConfig
                { nameOrPrefix = "AnimPosePlay_" + guid, remapTo = "RenamedPlay", syncType = ParameterSyncType.Bool });
        }
        if (optimize)
            copy.AddComponent(Type.GetType("Anatawa12.AvatarOptimizer.TraceAndOptimize, com.anatawa12.avatar-optimizer.runtime", true));
        try
        {
            using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);
            var desc = copy.GetComponent<VRCAvatarDescriptor>();
            Tree(copy.transform, "");
            Comparison.DumpParametersAndMenu(desc, Lines);
            int icons = 0;
            void SaveIcons(VRCExpressionsMenu menu)
            {
                foreach (var c in menu.controls)
                {
                    if (c.subMenu) SaveIcons(c.subMenu);
                    if (!Regex.IsMatch(c.name, "^P[0-3]$")) continue;
                    if (!c.icon || c.icon.width != 64 || c.icon.height != 64)
                        throw new InvalidOperationException("Invalid icon " + c.name);
                    var pixels = c.icon.GetPixels32();
                    if (!pixels.Any(p => p.a > 0)) throw new InvalidOperationException("Blank icon " + c.name);
                    File.WriteAllBytes($"icon-{name}-{c.name}.png", c.icon.EncodeToPNG());
                    icons++;
                }
            }
            if (name=="icons" || name=="yaw") SaveIcons(desc.expressionsMenu);
            if ((name=="icons" || name=="yaw") && icons != 4) throw new InvalidOperationException("Expected four dressed icons");
            foreach (var layer in desc.baseAnimationLayers.Concat(desc.specialAnimationLayers))
            {
                if (!(layer.animatorController is AnimatorController controller)) continue;
                Lines.Add($"controller {layer.type}");
                foreach (var x in controller.parameters.OrderBy(x => x.name, StringComparer.Ordinal))
                    Lines.Add($"animParam {x.name} {x.type} {x.defaultFloat:R} {x.defaultInt} {x.defaultBool}");
                foreach (var l in controller.layers)
                {
                    Lines.Add($"layer {l.name} {l.defaultWeight:R} {l.blendingMode}");
                    if (l.stateMachine) Machine(l.stateMachine);
                }
            }
            if (name=="icons" || name=="yaw") SampleIdle(copy.GetComponent<Animator>());
        }
        finally
        {
            Object.DestroyImmediate(copy);
        }
        if (!Lines.Any(x => x.StartsWith("layer ")) || !Lines.Any(x => x.Contains("AnimPosePlay_") || x.Contains("RenamedPlay")))
            throw new InvalidOperationException("Missing dressed output " + name);
        File.WriteAllLines($"dressed-{name}.txt", Lines);
        Debug.Log($"DRESSED {name} lines={Lines.Count}");
    }

    public static void Run()
    {
        QualitySettings.antiAliasing = 4;
        if (QualitySettings.antiAliasing != 4) throw new InvalidOperationException("Expected VRC High 4x MSAA");
        Debug.Log("DRESSED MSAA=4");
        Comparison.ReferenceSettings();
        root = EditorSceneManager.OpenScene(Dir + "/Dressed.unity").GetRootGameObjects().Single();
        DynamicGI.UpdateEnvironment();
        root.SetActive(false);
        Case("match", WriteDefaultType.MatchAvatar, false, false, false);
        Case("on", WriteDefaultType.OverrideTrue, false, false, false);
        Case("off", WriteDefaultType.OverrideFalse, false, false, false);
        Case("cache-first", WriteDefaultType.MatchAvatar, true, false, false);
        Case("cache-second", WriteDefaultType.MatchAvatar, true, false, false);
        Case("rename", WriteDefaultType.MatchAvatar, false, true, false);
        Case("yaw", WriteDefaultType.MatchAvatar, false, false, false);
        Case("icons", WriteDefaultType.MatchAvatar, false, false, false);
        Case("aao", WriteDefaultType.MatchAvatar, false, false, true);
    }
}
