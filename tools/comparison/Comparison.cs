using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.editor;
using com.hhotatea.avatar_pose_library.model;
using nadena.dev.ndmf;
using Object = UnityEngine.Object;

public static partial class Comparison
{
    const string Scene = "Assets/Input/Avatar.unity";
    static readonly List<string> Lines = new List<string>();
    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Create()
    {
        Require(!Directory.Exists("Assets/Input"), "Use a new project");
        AssetDatabase.CreateFolder("Assets", "Input");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var root = new GameObject("Fixture", typeof(Animator), typeof(VRCAvatarDescriptor));
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "Body";
        cube.transform.SetParent(root.transform);
        cube.transform.localPosition = Vector3.up;
        var icon = new Texture2D(32, 32);
        AssetDatabase.CreateAsset(icon, "Assets/Input/Custom.asset");
        var audio = AudioClip.Create("Chime", 4410, 1, 44100, false);
        var clips = Enumerable.Range(0, 6).Select(i =>
        {
            var clip = new AnimationClip { name = "Pose" + i };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(Transform),
                "m_LocalPosition.x"), AnimationCurve.Linear(0, 0, 1, .1f * (i + 1)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator),
                "MotionT.y"), AnimationCurve.Linear(0, 0, 1, .1f));
            AssetDatabase.CreateAsset(clip, $"Assets/Input/Pose{i}.anim");
            return clip;
        }).ToArray();
        using (var w = new BinaryWriter(File.Create("Assets/Input/Chime.wav")))
        {
            w.Write("RIFF".ToCharArray()); w.Write(36 + audio.samples * 2);
            w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(audio.samples * 2);
            for (int i = 0; i < audio.samples; i++) w.Write((short)(1000 * Math.Sin(i * .05)));
        }
        Object.DestroyImmediate(audio);
        AssetDatabase.ImportAsset("Assets/Input/Chime.wav");
        var sound = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Input/Chime.wav");
        Require(sound, "audio import");
        for (int i = 0; i < 3; i++)
        {
            var child = new GameObject("Library" + i);
            child.transform.SetParent(root.transform);
            var library = child.AddComponent<AvatarPoseLibrary>();
            library.isInitialized = true;
            library.data = new AvatarPoseData { name = i == 2 ? "Inactive" : "Collection" };
            var group = new PoseCategory { name = "Group" + i };
            group.poses.Add(new PoseEntry { name = "Auto" + i, animationClip = clips[i],
                autoThumbnail = true, beforeAnimationClip = clips[4], afterAnimationClip = clips[5],
                audioClip = sound, tracking = new TrackingSetting { loop = false } });
            group.poses.Add(new PoseEntry { name = "Manual" + i, animationClip = clips[i + 1],
                thumbnail = icon, autoThumbnail = false });
            library.data.categories.Add(group);
            if (i == 2) child.SetActive(false);
        }
        Require(EditorSceneManager.SaveScene(scene, Scene), "save");
    }

    public static void Legacy()
    {
        var scene = EditorSceneManager.OpenScene("Assets/M0.unity");
        var roots = scene.GetRootGameObjects();
        var libraries = roots.SelectMany(r => r.GetComponentsInChildren<AvatarPoseLibrary>(true)).ToArray();
        Require(libraries.Length == 2, "legacy components");
        foreach (var root in roots.Concat(new[] { "Base", "Variant", "Later" }
                     .Select(name => AssetDatabase.LoadAssetAtPath<GameObject>("Assets/" + name + ".prefab"))))
        {
            Require(root && root.GetComponent<AvatarPoseLibrary>(), "legacy prefab");
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
                Require(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject) == 0, "missing script");
            var data = root.GetComponent<AvatarPoseLibrary>().data;
            Require(data.thumbnail && data.categories.Single().poses.Single().animationClip, "lost reference");
            Debug.Log("Legacy " + root.name + " " + data.name + " " + data.ToHash());
        }
        var go = com.hhotatea.avatar_pose_library.logic.ParameterBuilder.BuildPoseParameter(
            libraries.Single(l => l.data.name == "Test").data.UpdateParameter());
        var names = string.Join(",", go.GetComponent<nadena.dev.modular_avatar.core.ModularAvatarParameters>()
            .parameters.Select(x => x.nameOrPrefix));
        Object.DestroyImmediate(go);
        File.WriteAllText("legacy-names.txt", names);
        Require(names == File.ReadAllText("names.txt").Trim(), "legacy names");
    }

    internal static void ReferenceSettings()
    {
        // The reference project contains only upstream code and our own menu labels.
        if (!Directory.Exists("Packages/com.hhotatea.avatar-pose-library")) return;
        var s = ScriptableObject.CreateInstance<AvatarPoseSettings>();
        s.texSize = 64;
        s.minMaxHeight = 3;
        s.paramRate = .3f;
        s.audioVolume = .05f;
        s.cameraBoth = new CameraSettings { lookAtFace = .8f, cameraDistance = .8f,
            cameraOffset = Vector3.up * .1f, cameraTarget = Vector3.up * .1f };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var locals = typeof(AvatarPoseSettings).GetField("localContexts", flags);
        locals.SetValue(s, Array.CreateInstance(locals.FieldType.GetElementType(), 0));
        typeof(AvatarPoseSettings).GetField("menuContext", flags).SetValue(s,
            AssetDatabase.LoadAssetAtPath<MenuContext>("Assets/Labels.asset"));
        typeof(DynamicVariables).GetField("cachedSettings", BindingFlags.Static | BindingFlags.NonPublic)
            .SetValue(null, s);
    }

    static void Menu(VRCExpressionsMenu menu, string path, List<string> output = null)
    {
        foreach (var c in menu.controls)
        {
            var key = path + "/" + c.name;
            var size = c.icon ? $"{c.icon.width}x{c.icon.height}" : "-";
            (output ?? Lines).Add($"menu {key} {c.type} {c.parameter?.name} {c.value:R} {size} " +
                string.Join(",", c.subParameters?.Select(x => x.name) ?? Array.Empty<string>()));
            if (c.name.StartsWith("Auto")) Require(size == "64x64", key);
            if (c.name.StartsWith("Manual")) Require(size == "32x32", key);
            if (c.subMenu) Menu(c.subMenu, key, output);
        }
    }

    internal static string Settings(AnimationClip clip)
    {
        var s = AnimationUtility.GetAnimationClipSettings(clip);
        return $"{clip.wrapMode} {clip.frameRate:R} {s.additiveReferencePoseClip?.name} " +
            $"{s.additiveReferencePoseTime:R} {s.startTime:R} {s.stopTime:R} {s.orientationOffsetY:R} {s.level:R} {s.cycleOffset:R} " +
            $"{s.hasAdditiveReferencePose} {s.loopTime} {s.loopBlend} {s.loopBlendOrientation} {s.loopBlendPositionY} " +
            $"{s.loopBlendPositionXZ} {s.keepOriginalOrientation} {s.keepOriginalPositionY} {s.keepOriginalPositionXZ} {s.heightFromFeet} {s.mirror}";
    }

    internal static string Keys(AnimationCurve curve)
    {
        return $"{curve.preWrapMode}/{curve.postWrapMode} " + string.Join(";",curve.keys.Select((k,i) =>
            $"{k.time:R}={k.value:R}/{k.inTangent:R}/{k.outTangent:R}/{k.inWeight:R}/{k.outWeight:R}/{k.weightedMode}/" +
            $"{AnimationUtility.GetKeyLeftTangentMode(curve,i)}/{AnimationUtility.GetKeyRightTangentMode(curve,i)}/{AnimationUtility.GetKeyBroken(curve,i)}"));
    }

    static void MotionData(Motion motion)
    {
        if (motion is BlendTree tree)
        {
            Lines.Add($"tree {tree.blendType} {tree.blendParameter} {tree.blendParameterY}");
            foreach (var child in tree.children)
            {
                Lines.Add($"child {child.threshold:R} {child.timeScale:R} {child.mirror}");
                MotionData(child.motion);
            }
        }
        if (!(motion is AnimationClip clip)) return;
        Lines.Add($"clip {clip.name} {clip.length:R} {clip.isLooping} {Settings(clip)}");
        foreach (var b in AnimationUtility.GetCurveBindings(clip).OrderBy(x => x.path).ThenBy(x => x.propertyName))
        {
            var keys = AnimationUtility.GetEditorCurve(clip, b).keys;
            Lines.Add($"range {b.path} {b.propertyName} {keys.First().time:R} {keys.Last().time:R} " +
                $"{keys.Min(k => k.value):R} {keys.Max(k => k.value):R} {Keys(AnimationUtility.GetEditorCurve(clip,b))}");
        }
    }

    static void Edge(string source, AnimatorTransitionBase t)
    {
        var target = t.isExit ? "exit" : t.destinationState ? t.destinationState.name : t.destinationStateMachine?.name;
        string timing = t is AnimatorStateTransition a
            ? $"{a.hasExitTime} {a.exitTime:R} {a.duration:R} {a.hasFixedDuration} {a.offset:R}" : "";
        Lines.Add($"edge {source} -> {target} {timing} " +
            string.Join(",", t.conditions.Select(c => $"{c.parameter}/{c.mode}/{c.threshold:R}")));
    }

    static void Machine(AnimatorStateMachine m)
    {
        Lines.Add($"machine {m.name} {m.defaultState?.name}");
        foreach (var t in m.anyStateTransitions) Edge("any", t);
        foreach (var t in m.entryTransitions) Edge("entry", t);
        foreach (var node in m.states)
        {
            var s = node.state;
            Lines.Add($"state {s.name} {s.writeDefaultValues} {s.speed:R} {s.mirror}");
            foreach (var t in s.transitions) Edge(s.name, t);
            MotionData(s.motion);
        }
        foreach (var child in m.stateMachines)
        {
            foreach (var t in m.GetStateMachineTransitions(child.stateMachine)) Edge(child.stateMachine.name, t);
            Machine(child.stateMachine);
        }
    }

    internal static void DumpParametersAndMenu(VRCAvatarDescriptor desc, List<string> output)
    {
        foreach (var x in desc.expressionParameters.parameters)
            output.Add($"param {x.name} {x.valueType} {x.defaultValue:R} {x.saved} {x.networkSynced}");
        Menu(desc.expressionsMenu, "", output);
    }

    public static void Build()
    {
        var root = EditorSceneManager.OpenScene(Scene).GetRootGameObjects().Single();
        ReferenceSettings();
        var settings = DynamicVariables.Settings;
        Require(root.GetComponentsInChildren<AvatarPoseLibrary>().Length == 2, "reopen");
        var optimizer = Type.GetType("Anatawa12.AvatarOptimizer.TraceAndOptimize, com.anatawa12.avatar-optimizer.runtime");
        foreach (WriteDefaultType wd in Enum.GetValues(typeof(WriteDefaultType)))
        {
            Lines.Clear();
            var copy = Object.Instantiate(root);
            if (optimizer != null) copy.AddComponent(optimizer);
            var libs = copy.GetComponentsInChildren<AvatarPoseLibrary>();
            foreach (var lib in libs) lib.data.writeDefaultType = wd;
            var expected = AvatarPoseData.Combine(libs.Select(x => x.data).ToArray()).Single();
            Lines.Add($"settings {settings.minMaxHeight:R} {settings.paramRate:R} {settings.audioVolume:R} {settings.texSize}");
            using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);
            var desc = copy.GetComponent<VRCAvatarDescriptor>();
            DumpParametersAndMenu(desc, Lines);
            foreach (var audio in copy.GetComponentsInChildren<AudioSource>(true))
                Lines.Add($"audio {audio.volume:R} {audio.pitch:R} {audio.minDistance:R} {audio.maxDistance:R} {audio.rolloffMode}");
            foreach (var layer in desc.baseAnimationLayers.Concat(desc.specialAnimationLayers))
            {
                if (!(layer.animatorController is AnimatorController controller)) continue;
                Lines.Add($"controller {layer.type}");
                foreach (var x in controller.parameters) Lines.Add($"animParam {x.name} {x.type}");
                foreach (var l in controller.layers)
                {
                    Lines.Add($"layer {l.name} {l.defaultWeight:R} {l.blendingMode}");
                    Machine(l.stateMachine);
                }
            }
            File.WriteAllLines($"{wd}-{(optimizer == null ? "plain" : "aao")}.txt", Lines);
            Require(Lines.Any(x => x.StartsWith("param AnimPosePlay_" + expected.Guid)), "play parameter");
            Require(Lines.Count(x => x.StartsWith("menu ") && x.Contains("/Auto")) == 2, "auto controls");
            Require(Lines.Count(x => x.StartsWith("menu ") && x.Contains("/Manual")) == 2, "manual controls");
            Require(!Lines.Any(x => x.Contains("/Inactive")), "inactive");
            Require(Lines.Any(x => x.StartsWith("audio 0.05 ")), "audio");
            Require(Lines.Any(x => x.StartsWith("edge ")) && Lines.Any(x => x.StartsWith("range ")), "controller");
            Object.DestroyImmediate(copy);
        }
    }
}
