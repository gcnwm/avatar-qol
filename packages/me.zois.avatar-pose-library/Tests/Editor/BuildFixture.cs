using System;
using System.Linq;
using com.hhotatea.avatar_pose_library.editor;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace Zois.AvatarPoseLibrary.Tests
{
    static class BuildFixture
    {
        /// <summary>Builds a copy. The caller destroys it.</summary>
        internal static GameObject Build(GameObject root)
        {
            var copy = Object.Instantiate(root);
            using (new OverrideTemporaryDirectoryScope(null)) AvatarProcessor.ProcessAvatar(copy);
            return copy;
        }

        internal static AnimatorController Fx(GameObject avatar) =>
            (AnimatorController)avatar.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers
                .Single(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;

        internal static bool IsPoseLayer(AnimatorControllerLayer layer) =>
            layer.name.StartsWith(ConstVariables.FxAnimatorPrefix + "_", StringComparison.Ordinal);

        internal static AnimationClip Motion(GameObject avatar, string state) =>
            (AnimationClip)Fx(avatar).layers.Single(IsPoseLayer)
                .stateMachine.states.Single(s => s.state.name == state).state.motion;

        internal static EditorCurveBinding Shape(string name) =>
            EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer), "blendShape." + name);

        internal static void SetShape(AnimationClip clip, string name, float value) =>
            AnimationUtility.SetEditorCurve(clip, Shape(name), AnimationCurve.Constant(0f, 1f, value));
    }
}
