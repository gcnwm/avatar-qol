using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace Zois.AvatarPoseLibrary.Tests
{
    /// <summary>
    /// Plays a built FX controller. Approximates VRChat: after each frame it applies the parameter
    /// drivers and FX layer weights of the states that were entered.
    /// </summary>
    sealed class FxPlayer
    {
        readonly Animator animator;
        readonly AnimatorControllerLayer[] layers;
        readonly Dictionary<string, AnimatorControllerParameterType> types;
        readonly int[] entered;
        readonly int poseLayer;

        internal string PoseState { get; private set; }
        internal float PoseLayerWeight => animator.GetLayerWeight(poseLayer);

        internal FxPlayer(GameObject avatar)
        {
            var fx = BuildFixture.Fx(avatar);
            layers = fx.layers;
            types = fx.parameters.ToDictionary(p => p.name, p => p.type);
            entered = new int[layers.Length];
            poseLayer = Array.FindIndex(layers, BuildFixture.IsPoseLayer);
            animator = avatar.GetComponent<Animator>();
            animator.runtimeAnimatorController = fx;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.Rebind();
        }

        internal void Set(string name, float value)
        {
            if (!types.TryGetValue(name, out var type)) return;
            if (type == AnimatorControllerParameterType.Float) animator.SetFloat(name, value);
            else if (type == AnimatorControllerParameterType.Int) animator.SetInteger(name, (int)value);
            else animator.SetBool(name, value != 0f);
        }

        internal void Run(int frames, Action afterFrame = null)
        {
            for (int n = 0; n < frames; n++)
            {
                animator.Update(1f / 60f);
                for (int i = 0; i < layers.Length; i++) Enter(i);
                afterFrame?.Invoke();
            }
        }

        void Enter(int layer)
        {
            var info = animator.IsInTransition(layer)
                ? animator.GetNextAnimatorStateInfo(layer)
                : animator.GetCurrentAnimatorStateInfo(layer);
            if (info.shortNameHash == entered[layer]) return;
            entered[layer] = info.shortNameHash;
            var state = layers[layer].stateMachine.states.Select(s => s.state)
                .FirstOrDefault(s => Animator.StringToHash(s.name) == info.shortNameHash);
            if (!state) return;
            if (layer == poseLayer) PoseState = state.name;
            foreach (var behaviour in state.behaviours)
            {
                if (behaviour is VRCAvatarParameterDriver driver)
                {
                    foreach (var p in driver.parameters)
                        if (p.type == VRC_AvatarParameterDriver.ChangeType.Set) Set(p.name, p.value);
                }
                else if (behaviour is VRCAnimatorLayerControl control &&
                    control.playable == VRC_AnimatorLayerControl.BlendableLayer.FX)
                {
                    animator.SetLayerWeight(control.layer, control.goalWeight);
                }
            }
        }
    }
}
