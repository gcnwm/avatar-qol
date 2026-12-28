using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using com.hhotatea.avatar_pose_library.editor;
using UnityEngine;
using UnityEditor;
using AnimationClip = UnityEngine.AnimationClip;
using Object = UnityEngine.Object;

namespace com.hhotatea.avatar_pose_library.logic
{
    public static class MotionBuilder
    {
        readonly struct CurveKey : IEquatable<CurveKey>
        {
            public readonly string Path;
            public readonly Type Type;
            public readonly string PropertyName;

            public CurveKey(string path, Type type, string propertyName)
            {
                Path = path ?? string.Empty;
                Type = type;
                PropertyName = propertyName ?? string.Empty;
            }

            public bool Equals(CurveKey other)
            {
                return Path == other.Path && Type == other.Type && PropertyName == other.PropertyName;
            }

            public override bool Equals(object obj)
            {
                return obj is CurveKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = 17;
                    hash = hash * 31 + (Path != null ? Path.GetHashCode() : 0);
                    hash = hash * 31 + (Type != null ? Type.GetHashCode() : 0);
                    hash = hash * 31 + (PropertyName != null ? PropertyName.GetHashCode() : 0);
                    return hash;
                }
            }
        }

        private static readonly HashSet<string> MuscleNameSet = new HashSet<string>(HumanTrait.MuscleName, StringComparer.Ordinal);
        private static readonly HashSet<string> PureHumanoidAnimatorPropSet = CreatePureHumanoidAnimatorPropSet();
        private static readonly EditorCurveBinding FakeDurationBinding =
            EditorCurveBinding.FloatCurve("FakeAnimationKey", typeof(Transform), "m_LocalPosition.x");

        private static HashSet<string> CreatePureHumanoidAnimatorPropSet()
        {
            var set = new HashSet<string>(HumanTrait.MuscleName, StringComparer.Ordinal);
            foreach (var prefix in new[] { "RootT", "MotionT", "LeftFootT", "RightFootT", "LeftHandT", "RightHandT" })
            {
                set.Add(prefix + ".x");
                set.Add(prefix + ".y");
                set.Add(prefix + ".z");
            }
            foreach (var prefix in new[] { "RootQ", "MotionQ", "LeftFootQ", "RightFootQ", "LeftHandQ", "RightHandQ" })
            {
                set.Add(prefix + ".x");
                set.Add(prefix + ".y");
                set.Add(prefix + ".z");
                set.Add(prefix + ".w");
            }
            return set;
        }

        internal sealed class ClipAnalysis
        {
            public readonly AnimationClip Clip;
            public readonly string Name;
            public readonly AnimationClipSettings Settings;
            public readonly EditorCurveBinding[] AllBindings;
            public readonly AnimationCurve[] AllCurves;
            public readonly EditorCurveBinding[] LocomotionBindings;
            public readonly AnimationCurve[] LocomotionCurves;
            public readonly float[] LocomotionFirstValues;
            public readonly bool[] LocomotionHasKeys;
            public readonly bool[] LocomotionIsMuscle;
            public readonly int LocomotionValidCount;
            public readonly bool IsPureHumanoidLocomotion;
            public readonly EditorCurveBinding[] FxBindings;
            public readonly AnimationCurve[] FxCurves;
            public readonly float[] FxStartTimes;
            public readonly float[] FxEndTimes;
            public readonly bool[] FxHasKeys;
            public readonly bool IsMove;
            public readonly bool HasMotionTY;
            public readonly bool HasObjectCurves;
            public readonly float AnimTime;

            public ClipAnalysis(AnimationClip clip)
            {
                Clip = clip;
                Name = clip.name;
                Settings = AnimationUtility.GetAnimationClipSettings(clip);
                AllBindings = AnimationUtility.GetCurveBindings(clip);
                HasObjectCurves = AnimationUtility.GetObjectReferenceCurveBindings(clip).Length > 0;
                int count = AllBindings.Length;
                AllCurves = new AnimationCurve[count];

                var locoBindings = new List<EditorCurveBinding>(count);
                var locoCurves = new List<AnimationCurve>(count);
                var locoFirstVals = new List<float>(count);
                var locoHasKeys = new List<bool>(count);
                var locoIsMuscle = new List<bool>(count);
                var fxBindings = new List<EditorCurveBinding>(count);
                var fxCurves = new List<AnimationCurve>(count);
                var fxT0 = new List<float>(count);
                var fxT1 = new List<float>(count);
                var fxHasKeys = new List<bool>(count);

                bool isMove = false;
                bool hasMotionTY = false;
                bool isPureHumanoidLocomotion = true;
                float animTime = 0f;
                int locoValidCount = 0;

                for (int i = 0; i < count; i++)
                {
                    var binding = AllBindings[i];
                    var curve = AnimationUtility.GetEditorCurve(clip, binding);
                    AllCurves[i] = curve;

                    float firstVal = 0f;
                    float t0 = 0f;
                    float t1 = 0f;
                    bool hasKeys = false;
                    if (curve != null)
                    {
                        var keys = curve.keys;
                        int keyCount = keys.Length;
                        if (keyCount > 0)
                        {
                            hasKeys = true;
                            firstVal = keys[0].value;
                            t0 = keys[0].time;
                            t1 = keys[keyCount - 1].time;
                            for (int k = 0; k < keyCount; k++)
                            {
                                var key = keys[k];
                                if (key.time > animTime) animTime = key.time;
                                if (!isMove && Math.Abs(key.value - firstVal) > 0.01f)
                                {
                                    isMove = true;
                                }
                            }
                        }
                    }

                    if (binding.type == typeof(Animator))
                    {
                        locoBindings.Add(binding);
                        locoCurves.Add(curve);
                        locoFirstVals.Add(firstVal);
                        locoHasKeys.Add(hasKeys);
                        if (hasKeys) locoValidCount++;
                        locoIsMuscle.Add(MuscleNameSet.Contains(binding.propertyName));
                        if (!string.IsNullOrEmpty(binding.path) || !PureHumanoidAnimatorPropSet.Contains(binding.propertyName))
                        {
                            isPureHumanoidLocomotion = false;
                        }
                        if (binding.propertyName == "MotionT.y")
                        {
                            hasMotionTY = true;
                        }
                    }
                    else
                    {
                        fxBindings.Add(binding);
                        fxCurves.Add(curve);
                        fxT0.Add(t0);
                        fxT1.Add(t1);
                        fxHasKeys.Add(hasKeys);
                    }
                }

                LocomotionBindings = locoBindings.ToArray();
                LocomotionCurves = locoCurves.ToArray();
                LocomotionFirstValues = locoFirstVals.ToArray();
                LocomotionHasKeys = locoHasKeys.ToArray();
                LocomotionIsMuscle = locoIsMuscle.ToArray();
                LocomotionValidCount = locoValidCount;
                IsPureHumanoidLocomotion = isPureHumanoidLocomotion;
                FxBindings = fxBindings.ToArray();
                FxCurves = fxCurves.ToArray();
                FxStartTimes = fxT0.ToArray();
                FxEndTimes = fxT1.ToArray();
                FxHasKeys = fxHasKeys.ToArray();
                IsMove = isMove;
                HasMotionTY = hasMotionTY;
                AnimTime = animTime;
            }
        }

        internal sealed class ClipAnalysisCache
        {
            private readonly Dictionary<AnimationClip, ClipAnalysis> _analyses = new Dictionary<AnimationClip, ClipAnalysis>();
            private readonly Dictionary<(AnimationClip, AnimationClip, AnimationClip), AnimationClip> _safeClips =
                new Dictionary<(AnimationClip, AnimationClip, AnimationClip), AnimationClip>();

            public ClipAnalysis Get(AnimationClip clip)
            {
                if (clip == null) return null;
                if (!_analyses.TryGetValue(clip, out var analysis))
                {
                    analysis = new ClipAnalysis(clip);
                    _analyses[clip] = analysis;
                }
                return analysis;
            }

            public bool IsMove(AnimationClip clip)
            {
                return clip != null && Get(clip).IsMove;
            }

            public AnimationClip GetSafeAnimation(AnimationClip anim, AnimationClip before, AnimationClip after)
            {
                if (anim != null) return anim;
                var key = (anim, before, after);
                if (!_safeClips.TryGetValue(key, out var result))
                {
                    result = SafeAnimation(anim, before, after);
                    _safeClips[key] = result;
                }
                return result;
            }
        }

        private static float[][] _cachedNoiseTable;
        private static float[][] _cachedScaledNoiseTable;
        private static float _cachedNoiseLong = -1f;
        private static float _cachedNoiseDuration = -1f;
        private static float _cachedNoiseScale = float.NaN;
        private static float[] _cachedNoiseTimes;
        private static Keyframe[] _scratchNoiseKeys;
        private static readonly Keyframe[] _scratchConstKeys = new Keyframe[2];
        private static readonly List<AnimationCurve> _scratchCurvePool = new List<AnimationCurve>(128);
        private static readonly Dictionary<(float t0, float t1), AnimationCurve> _cachedZeroCurves =
            new Dictionary<(float, float), AnimationCurve>(32);

        private static AnimationCurve GetCachedZeroCurve(float t0, float t1)
        {
            var key = (t0, t1);
            if (!_cachedZeroCurves.TryGetValue(key, out var curve))
            {
                if (_cachedZeroCurves.Count >= 512) _cachedZeroCurves.Clear();
                curve = t0 == t1
                    ? new AnimationCurve(new Keyframe(t0, 0f))
                    : new AnimationCurve(new Keyframe(t0, 0f), new Keyframe(t1, 0f));
                _cachedZeroCurves[key] = curve;
            }
            return curve;
        }

        private static AnimationCurve RentPooledCurve(int index, Keyframe[] keys)
        {
            while (_scratchCurvePool.Count <= index)
            {
                _scratchCurvePool.Add(new AnimationCurve());
            }
            var curve = _scratchCurvePool[index];
            curve.keys = keys;
            return curve;
        }

        private static float[][] EnsureScaledNoiseTable(int maxSeed, float motionLong, float motionDuration, float noiseScale)
        {
            EnsureNoiseTable(maxSeed, motionLong, motionDuration);
            if (_cachedScaledNoiseTable != null
                && _cachedNoiseScale == noiseScale
                && _cachedScaledNoiseTable.Length >= _cachedNoiseTable.Length)
            {
                return _cachedScaledNoiseTable;
            }

            int len = _cachedNoiseTable.Length;
            int stepCount = _cachedNoiseTimes.Length;
            var scaled = new float[len][];
            for (int s = 1; s < len; s++)
            {
                var src = _cachedNoiseTable[s];
                var dst = new float[stepCount];
                for (int j = 0; j < stepCount; j++)
                {
                    dst[j] = src[j] * noiseScale;
                }
                scaled[s] = dst;
            }
            _cachedScaledNoiseTable = scaled;
            _cachedNoiseScale = noiseScale;
            return scaled;
        }

        private static void EnsureNoiseTable(int maxSeed, float motionLong, float motionDuration)
        {
            if (_cachedNoiseTable != null
                && _cachedNoiseLong == motionLong
                && _cachedNoiseDuration == motionDuration
                && _cachedNoiseTable.Length > maxSeed)
            {
                return;
            }

            if (_cachedNoiseTimes == null || _cachedNoiseLong != motionLong || _cachedNoiseDuration != motionDuration)
            {
                var times = new List<float>();
                float t = motionDuration;
                while (t < motionLong)
                {
                    times.Add(t);
                    t += motionDuration;
                }
                _cachedNoiseTimes = times.ToArray();
                _cachedNoiseLong = motionLong;
                _cachedNoiseDuration = motionDuration;
                _cachedNoiseTable = null;
                _cachedScaledNoiseTable = null;
            }

            int oldLen = _cachedNoiseTable?.Length ?? 0;
            int newLen = Math.Max(maxSeed + 1, Math.Max(oldLen * 2, 128));
            var table = new float[newLen][];
            if (_cachedNoiseTable != null)
            {
                Array.Copy(_cachedNoiseTable, table, oldLen);
            }

            int stepCount = _cachedNoiseTimes.Length;
            for (int s = Math.Max(1, oldLen); s < newLen; s++)
            {
                var row = new float[stepCount];
                float seedY = s * 10f;
                for (int j = 0; j < stepCount; j++)
                {
                    row[j] = Mathf.PerlinNoise(_cachedNoiseTimes[j] * 0.1f, seedY) - 0.5f;
                }
                table[s] = row;
            }

            _cachedNoiseTable = table;
            _cachedScaledNoiseTable = null;
        }

        private static readonly string[] LocalPositionProps = { "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z" };
        private static readonly string[] LocalScaleProps = { "m_LocalScale.x", "m_LocalScale.y", "m_LocalScale.z" };
        private static readonly string[] LocalEulerProps = { "localEulerAnglesRaw.x", "localEulerAnglesRaw.y", "localEulerAnglesRaw.z" };

        internal static AnimationClipSettings CloneSettings(AnimationClipSettings src)
        {
            return new AnimationClipSettings
            {
                additiveReferencePoseClip = src.additiveReferencePoseClip,
                additiveReferencePoseTime = src.additiveReferencePoseTime,
                startTime = src.startTime,
                stopTime = src.stopTime,
                orientationOffsetY = src.orientationOffsetY,
                level = src.level,
                cycleOffset = src.cycleOffset,
                hasAdditiveReferencePose = src.hasAdditiveReferencePose,
                loopTime = src.loopTime,
                loopBlend = src.loopBlend,
                loopBlendOrientation = src.loopBlendOrientation,
                loopBlendPositionY = src.loopBlendPositionY,
                loopBlendPositionXZ = src.loopBlendPositionXZ,
                keepOriginalOrientation = src.keepOriginalOrientation,
                keepOriginalPositionY = src.keepOriginalPositionY,
                keepOriginalPositionXZ = src.keepOriginalPositionXZ,
                heightFromFeet = src.heightFromFeet,
                mirror = src.mirror,
            };
        }

        private static AnimationClipSettings GetClipSettingsCopy(ClipAnalysis analysis)
        {
            return CloneSettings(analysis.Settings);
        }

        private static void AppendCompletedCurves(
            ClipAnalysis analysis,
            List<EditorCurveBinding> outBindings,
            List<AnimationCurve> outCurves,
            List<(EditorCurveBinding binding, AnimationCurve curve)> partialRotations)
        {
            var srcBindings = analysis.FxBindings;
            var srcCurves = analysis.FxCurves;
            var srcT0 = analysis.FxStartTimes;
            var srcT1 = analysis.FxEndTimes;
            var srcHasKeys = analysis.FxHasKeys;
            int count = srcBindings.Length;
            Dictionary<(string path, int group), (int mask, float t0, float t1)> transformGroups = null;

            for (int i = 0; i < count; i++)
            {
                var binding = srcBindings[i];
                var curve = srcCurves[i];
                if (binding.type == typeof(Transform))
                {
                    int group = -1;
                    int bit = 0;
                    string prop = binding.propertyName;
                    if (prop == "m_LocalPosition.x") { group = 0; bit = 1; }
                    else if (prop == "m_LocalPosition.y") { group = 0; bit = 2; }
                    else if (prop == "m_LocalPosition.z") { group = 0; bit = 4; }
                    else if (prop == "m_LocalScale.x") { group = 1; bit = 1; }
                    else if (prop == "m_LocalScale.y") { group = 1; bit = 2; }
                    else if (prop == "m_LocalScale.z") { group = 1; bit = 4; }
                    else if (prop == "localEulerAnglesRaw.x") { group = 2; bit = 1; }
                    else if (prop == "localEulerAnglesRaw.y") { group = 2; bit = 2; }
                    else if (prop == "localEulerAnglesRaw.z") { group = 2; bit = 4; }
                    else if (prop.StartsWith("m_LocalRotation.", StringComparison.Ordinal))
                    {
                        partialRotations.Add((binding, curve));
                        continue;
                    }

                    if (group >= 0 && srcHasKeys[i])
                    {
                        float kt0 = srcT0[i];
                        float kt1 = srcT1[i];
                        transformGroups ??= new Dictionary<(string, int), (int, float, float)>();
                        var key = (binding.path, group);
                        if (transformGroups.TryGetValue(key, out var prev))
                        {
                            transformGroups[key] = (prev.mask | bit, Math.Min(prev.t0, kt0), Math.Max(prev.t1, kt1));
                        }
                        else
                        {
                            transformGroups[key] = (bit, kt0, kt1);
                        }
                    }
                }

                outBindings.Add(binding);
                outCurves.Add(curve);
            }

            if (transformGroups != null)
            {
                foreach (var kv in transformGroups)
                {
                    int mask = kv.Value.mask;
                    if (mask == 7) continue;
                    string[] props = kv.Key.group == 0 ? LocalPositionProps
                        : kv.Key.group == 1 ? LocalScaleProps
                        : LocalEulerProps;
                    var zeroCurve = GetCachedZeroCurve(kv.Value.t0, kv.Value.t1);
                    for (int axis = 0; axis < 3; axis++)
                    {
                        if ((mask & (1 << axis)) != 0) continue;
                        outBindings.Add(EditorCurveBinding.FloatCurve(kv.Key.path, typeof(Transform), props[axis]));
                        outCurves.Add(zeroCurve);
                    }
                }
            }
        }

        internal static AnimationClip CreatePartClipFromAnalysis(
            ClipAnalysis analysis,
            AnimationPart part,
            bool? overrideLoop = null,
            string explicitName = null)
        {
            if (analysis == null) return NoneAnimation;

            var result = new AnimationClip();
            PopulatePartClipFromAnalysis(result, analysis, part, overrideLoop, explicitName);
            return result;
        }

        internal static void PopulatePartClipFromAnalysis(
            AnimationClip result,
            ClipAnalysis analysis,
            AnimationPart part,
            bool? overrideLoop = null,
            string explicitName = null)
        {
            result.name = explicitName ?? $"{analysis.Name}_{part}";

            var settings = GetClipSettingsCopy(analysis);
            if (overrideLoop.HasValue)
            {
                settings.loopTime = overrideLoop.Value;
                result.wrapMode = overrideLoop.Value ? WrapMode.Loop : WrapMode.Default;
            }
            AnimationUtility.SetAnimationClipSettings(result, settings);

            EditorCurveBinding[] srcBindings;
            AnimationCurve[] srcCurves;
            if (part == AnimationPart.Locomotion)
            {
                srcBindings = analysis.LocomotionBindings;
                srcCurves = analysis.LocomotionCurves;
            }
            else if (part == AnimationPart.Fx)
            {
                srcBindings = analysis.FxBindings;
                srcCurves = analysis.FxCurves;
            }
            else
            {
                srcBindings = Array.Empty<EditorCurveBinding>();
                srcCurves = Array.Empty<AnimationCurve>();
            }

            int count = srcBindings.Length;
            if (count == 0)
            {
                _scratchConstKeys[0] = new Keyframe(0f, 0f);
                _scratchConstKeys[1] = new Keyframe(analysis.AnimTime, 0f);
                AnimationUtility.SetEditorCurve(result, FakeDurationBinding, RentPooledCurve(0, _scratchConstKeys));
                return;
            }

            if (part == AnimationPart.Locomotion)
            {
                var outBindings = new EditorCurveBinding[count + 1];
                var outCurves = new AnimationCurve[count + 1];
                Array.Copy(srcBindings, outBindings, count);
                Array.Copy(srcCurves, outCurves, count);
                outBindings[count] = FakeDurationBinding;
                _scratchConstKeys[0] = new Keyframe(0f, 0f);
                _scratchConstKeys[1] = new Keyframe(analysis.AnimTime, 0f);
                outCurves[count] = RentPooledCurve(0, _scratchConstKeys);
                AnimationUtility.SetEditorCurves(result, outBindings, outCurves);
                return;
            }

            var fxBindings = new List<EditorCurveBinding>(count + 8);
            var fxCurves = new List<AnimationCurve>(count + 8);
            var partialRotations = new List<(EditorCurveBinding binding, AnimationCurve curve)>();
            AppendCompletedCurves(analysis, fxBindings, fxCurves, partialRotations);
            fxBindings.Add(FakeDurationBinding);
            _scratchConstKeys[0] = new Keyframe(0f, 0f);
            _scratchConstKeys[1] = new Keyframe(analysis.AnimTime, 0f);
            fxCurves.Add(RentPooledCurve(0, _scratchConstKeys));

            AnimationUtility.SetEditorCurves(result, fxBindings.ToArray(), fxCurves.ToArray());
            for (int i = 0; i < partialRotations.Count; i++)
            {
                var pr = partialRotations[i];
                result.SetCurve(pr.binding.path, pr.binding.type, pr.binding.propertyName, pr.curve);
            }
        }

        internal static AnimationClip CreateMotionLevelClipFromAnalysis(
            ClipAnalysis analysis,
            bool loop,
            float level,
            string name)
        {
            var result = new AnimationClip();
            PopulateMotionLevelClipFromAnalysis(result, analysis, loop, level, name);
            return result;
        }

        internal static void PopulateMotionLevelClipFromAnalysis(
            AnimationClip result,
            ClipAnalysis analysis,
            bool loop,
            float level,
            string name)
        {
            result.name = name;
            result.wrapMode = loop ? WrapMode.Loop : WrapMode.Default;

            var settings = GetClipSettingsCopy(analysis);
            settings.loopTime = loop;
            if (!analysis.HasMotionTY)
            {
                settings.level += level;
            }
            AnimationUtility.SetAnimationClipSettings(result, settings);

            var srcBindings = analysis.LocomotionBindings;
            var srcCurves = analysis.LocomotionCurves;
            int count = srcBindings.Length;
            var outBindings = new List<EditorCurveBinding>(count + 1);
            var outCurves = new List<AnimationCurve>(count + 1);

            for (int i = 0; i < count; i++)
            {
                var binding = srcBindings[i];
                var curve = srcCurves[i];
                if (analysis.HasMotionTY && binding.propertyName == "MotionT.y")
                {
                    var keys = curve != null ? curve.keys : Array.Empty<Keyframe>();
                    if (keys.Length == 0) continue;
                    var offsetCurve = new AnimationCurve();
                    for (int k = 0; k < keys.Length; k++)
                    {
                        offsetCurve.AddKey(keys[k].time, keys[k].value + level);
                    }
                    outBindings.Add(binding);
                    outCurves.Add(offsetCurve);
                }
                else
                {
                    outBindings.Add(binding);
                    outCurves.Add(curve);
                }
            }

            outBindings.Add(FakeDurationBinding);
            _scratchConstKeys[0] = new Keyframe(0f, 0f);
            _scratchConstKeys[1] = new Keyframe(analysis.AnimTime, 0f);
            outCurves.Add(RentPooledCurve(0, _scratchConstKeys));
            AnimationUtility.SetEditorCurves(result, outBindings.ToArray(), outCurves.ToArray());
        }

        internal static AnimationClip CreateIdleClipFromAnalysis(
            ClipAnalysis analysis,
            float noiseScale,
            string name,
            float levelOffset = 0f,
            bool applyLevelToMotionTY = false)
        {
            var result = new AnimationClip();
            PopulateIdleClipFromAnalysis(result, analysis, noiseScale, name, levelOffset, applyLevelToMotionTY);
            return result;
        }

        internal static void PopulateIdleClipFromAnalysis(
            AnimationClip result,
            ClipAnalysis analysis,
            float noiseScale,
            string name,
            float levelOffset = 0f,
            bool applyLevelToMotionTY = false)
        {
            result.name = name;
            result.wrapMode = WrapMode.Loop;

            var settings = GetClipSettingsCopy(analysis);
            settings.loopTime = true;
            if (!applyLevelToMotionTY && levelOffset != 0f)
            {
                settings.level += levelOffset;
            }
            AnimationUtility.SetAnimationClipSettings(result, settings);

            var appSettings = DynamicVariables.Settings;
            float motionLong = appSettings.motionLong;
            float motionDuration = appSettings.motionDuration;

            var srcBindings = analysis.LocomotionBindings;
            var srcFirstVals = analysis.LocomotionFirstValues;
            var srcHasKeys = analysis.LocomotionHasKeys;
            var srcIsMuscle = analysis.LocomotionIsMuscle;
            int count = srcBindings.Length;
            bool addNoise = noiseScale != 0f && motionDuration > 0f && motionDuration < motionLong;
            float[][] scaledNoiseTable = addNoise
                ? EnsureScaledNoiseTable(count + 1, motionLong, motionDuration, noiseScale)
                : null;

            int outLen = analysis.LocomotionValidCount + 1;
            var outBindings = new EditorCurveBinding[outLen];
            var outCurves = new AnimationCurve[outLen];
            int stepCount = addNoise ? _cachedNoiseTimes.Length : 0;
            if (addNoise && (_scratchNoiseKeys == null || _scratchNoiseKeys.Length != stepCount + 2))
            {
                _scratchNoiseKeys = new Keyframe[stepCount + 2];
            }
            var constCurveCache = new Dictionary<float, AnimationCurve>(16);
            int poolCursor = 0;

            AnimationCurve GetConstCurve(float val)
            {
                if (!constCurveCache.TryGetValue(val, out var c))
                {
                    _scratchConstKeys[0] = new Keyframe(0f, val);
                    _scratchConstKeys[1] = new Keyframe(motionLong, val);
                    c = RentPooledCurve(poolCursor++, _scratchConstKeys);
                    constCurveCache[val] = c;
                }
                return c;
            }

            int writeIdx = 0;
            int seed = 0;
            for (int i = 0; i < count; i++)
            {
                seed++;
                if (!srcHasKeys[i]) continue;

                var binding = srcBindings[i];
                float baseVal = srcFirstVals[i];
                if (applyLevelToMotionTY && binding.propertyName == "MotionT.y")
                {
                    baseVal += levelOffset;
                }

                AnimationCurve newCurve;
                if (addNoise && srcIsMuscle[i])
                {
                    _scratchNoiseKeys[0] = new Keyframe(0f, baseVal);
                    var noiseRow = scaledNoiseTable[seed];
                    for (int j = 0; j < stepCount; j++)
                    {
                        _scratchNoiseKeys[j + 1] = new Keyframe(_cachedNoiseTimes[j], baseVal + noiseRow[j]);
                    }
                    _scratchNoiseKeys[stepCount + 1] = new Keyframe(motionLong, baseVal);
                    newCurve = RentPooledCurve(poolCursor++, _scratchNoiseKeys);
                }
                else
                {
                    newCurve = GetConstCurve(baseVal);
                }

                outBindings[writeIdx] = binding;
                outCurves[writeIdx] = newCurve;
                writeIdx++;
            }

            outBindings[writeIdx] = FakeDurationBinding;
            outCurves[writeIdx] = GetConstCurve(0f);

            AnimationUtility.SetEditorCurves(result, outBindings, outCurves);
        }

        internal static AnimationClip CloneWithRootLevel(AnimationClip source, AnimationClipSettings baseSettings, float newLevel, string name)
        {
            var result = Object.Instantiate(source);
            result.name = name;
            result.wrapMode = source.wrapMode;
            var settings = CloneSettings(baseSettings);
            settings.loopTime = source.wrapMode == WrapMode.Loop || baseSettings.loopTime;
            settings.level = newLevel;
            AnimationUtility.SetAnimationClipSettings(result, settings);
            return result;
        }

        internal static AnimationClip CloneWithRootLevel(AnimationClip source, float newLevel, string name)
        {
            var result = Object.Instantiate(source);
            result.name = name;
            result.wrapMode = source.wrapMode;
            var settings = AnimationUtility.GetAnimationClipSettings(source);
            settings.level = newLevel;
            AnimationUtility.SetAnimationClipSettings(result, settings);
            return result;
        }

        /// <summary>
        /// アニメーションの脚の高さを変える
        /// </summary>
        /// <param name="anim"></param>
        /// <param name="level"></param>
        /// <returns></returns>
        public static AnimationClip BuildMotionLevel(AnimationClip anim, float level)
        {
            if (anim == null) return null;

            var curves = AnimationUtility.GetCurveBindings(anim);
            for (int i = 0; i < curves.Length; i++)
            {
                if (curves[i].propertyName == "MotionT.y")
                {
                    return BuildMotionLevel_Motion(anim, level, curves);
                }
            }
            return BuildMotionLevel_Root(anim, level);
        }

        /// <summary>
        /// MotionTを制御されている場合はLevelの修正が効かないので、こちらで上書き
        /// </summary>
        /// <param name="anim"></param>
        /// <param name="level"></param>
        /// <returns></returns>
        static AnimationClip BuildMotionLevel_Motion(AnimationClip anim, float level, EditorCurveBinding[] curves)
        {
            var result = new AnimationClip();
            result.name = $"{anim.name}_levelM{level}";
            result.wrapMode = anim.wrapMode;

            var outBindings = new List<EditorCurveBinding>(curves.Length);
            var outCurves = new List<AnimationCurve>(curves.Length);

            for (int i = 0; i < curves.Length; i++)
            {
                var binding = curves[i];
                var curve = AnimationUtility.GetEditorCurve(anim, binding);
                if (binding.propertyName == "MotionT.y")
                {
                    var keys = curve != null ? curve.keys : Array.Empty<Keyframe>();
                    if (keys.Length == 0) continue;
                    var c = new AnimationCurve();
                    for (int k = 0; k < keys.Length; k++)
                    {
                        c.AddKey(keys[k].time, keys[k].value + level);
                    }
                    outBindings.Add(binding);
                    outCurves.Add(c);
                    continue;
                }
                outBindings.Add(binding);
                outCurves.Add(curve);
            }

            if (outBindings.Count > 0)
            {
                AnimationUtility.SetEditorCurves(result, outBindings.ToArray(), outCurves.ToArray());
            }

            var settings = AnimationUtility.GetAnimationClipSettings(anim);
            AnimationUtility.SetAnimationClipSettings(result, settings);

            return result;
        }

        /// <summary>
        /// AnimationのLevel設定を変更
        /// </summary>
        /// <param name="anim"></param>
        /// <param name="level"></param>
        /// <returns></returns>
        static AnimationClip BuildMotionLevel_Root(AnimationClip anim, float level)
        {
            var result = Object.Instantiate(anim);
            result.name = $"{anim.name}_levelR{level}";
            result.wrapMode = anim.wrapMode;

            var settings = AnimationUtility.GetAnimationClipSettings(anim);
            settings.level += level;
            AnimationUtility.SetAnimationClipSettings(result, settings);

            return result;
        }

        /// <summary>
        /// 動きのあるアニメーションか返す
        /// </summary>
        /// <param name="anim"></param>
        /// <returns></returns>
        public static bool IsMoveAnimation(AnimationClip anim)
        {
            if (anim == null) return false;

            // 既存のアニメーションの検証
            var curves = AnimationUtility.GetCurveBindings(anim);
            for (int i = 0; i < curves.Length; i++)
            {
                var c = AnimationUtility.GetEditorCurve(anim, curves[i]);
                if (c == null) continue;
                var keys = c.keys;
                int keyCount = keys.Length;
                if (keyCount <= 1) continue;
                float firstVal = keys[0].value;
                for (int k = 1; k < keyCount; k++)
                {
                    if (Math.Abs(keys[k].value - firstVal) > 0.01f)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public static bool IsLoopAnimation(AnimationClip anim)
        {
            if (anim == null) return false;

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(anim);
            return settings.loopTime;
        }

        public static AnimationClip SetAnimationLoop(AnimationClip anim, bool loop)
        {
            if (anim == null) return null;

            var result = Object.Instantiate(anim);
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(result);
            settings.loopTime = loop;
            result.wrapMode = loop ? WrapMode.Loop : WrapMode.Default;
            AnimationUtility.SetAnimationClipSettings(result, settings);
            return result;
        }

        public static AnimationClip IdleAnimation(AnimationClip anim, float noiseScale)
        {
            if (anim == null) return null;

            // 既存のアニメーションの検証
            var curves = AnimationUtility.GetCurveBindings(anim);

            var result = new AnimationClip();
            result.name = $"{anim.name}_move";

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(anim);
            settings.loopTime = true;
            result.wrapMode = WrapMode.Loop;
            AnimationUtility.SetAnimationClipSettings(result, settings);

            var appSettings = DynamicVariables.Settings;
            float motionLong = appSettings.motionLong;
            float motionDuration = appSettings.motionDuration;
            bool addNoise = noiseScale != 0f && motionDuration > 0f && motionDuration < motionLong;
            if (addNoise)
            {
                EnsureNoiseTable(curves.Length, motionLong, motionDuration);
            }

            var outBindings = new List<EditorCurveBinding>(curves.Length);
            var outCurves = new List<AnimationCurve>(curves.Length);
            int stepCount = addNoise ? _cachedNoiseTimes.Length : 0;

            int seed = 0;
            for (int i = 0; i < curves.Length; i++)
            {
                seed++;
                var binding = curves[i];
                var oldCurve = AnimationUtility.GetEditorCurve(anim, binding);
                if (oldCurve == null) continue;
                var oldKeys = oldCurve.keys;
                if (oldKeys.Length == 0) continue;

                float baseVal = oldKeys[0].value;
                AnimationCurve newCurve;
                if (addNoise && MuscleNameSet.Contains(binding.propertyName))
                {
                    var outKeys = new Keyframe[stepCount + 2];
                    outKeys[0] = new Keyframe(0f, baseVal);
                    var noiseRow = _cachedNoiseTable[seed];
                    for (int j = 0; j < stepCount; j++)
                    {
                        outKeys[j + 1] = new Keyframe(_cachedNoiseTimes[j], baseVal + noiseRow[j] * noiseScale);
                    }
                    outKeys[stepCount + 1] = new Keyframe(motionLong, baseVal);
                    newCurve = new AnimationCurve(outKeys);
                }
                else
                {
                    newCurve = new AnimationCurve(
                        new Keyframe(0f, baseVal),
                        new Keyframe(motionLong, baseVal));
                }

                outBindings.Add(binding);
                outCurves.Add(newCurve);
            }

            if (outBindings.Count > 0)
            {
                AnimationUtility.SetEditorCurves(result, outBindings.ToArray(), outCurves.ToArray());
            }

            return result;
        }

        public static AnimationClip SafeAnimation(AnimationClip anim, AnimationClip before, AnimationClip after)
        {
            if (anim != null)
            {
                return anim;
            }

            if (before != null)
            {
                return SplitAnimation(before, 1f);
            }

            if (after != null)
            {
                return SplitAnimation(after, 0f);
            }

            return NoneAnimation;
        }

        static AnimationClip SplitAnimation(AnimationClip anim, float time)
        {
            if (anim == null)
            {
                return NoneAnimation;
            }

            // 既存のアニメーションの検証
            var curves = AnimationUtility.GetCurveBindings(anim);

            var result = new AnimationClip();
            result.name = $"{anim.name}_{time.ToString()}";
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(anim);
            AnimationUtility.SetAnimationClipSettings(result, settings);

            var outBindings = new List<EditorCurveBinding>(curves.Length);
            var outCurves = new List<AnimationCurve>(curves.Length);

            for (int i = 0; i < curves.Length; i++)
            {
                var binding = curves[i];
                var curve = AnimationUtility.GetEditorCurve(anim, binding);
                if (curve == null) continue;
                var keys = curve.keys;
                if (keys.Length == 0) continue;

                float minTime = keys[0].time, minValue = keys[0].value;
                float maxTime = keys[0].time, maxValue = keys[0].value;
                for (int k = 1; k < keys.Length; k++)
                {
                    if (keys[k].time < minTime) { minTime = keys[k].time; minValue = keys[k].value; }
                    if (keys[k].time > maxTime) { maxTime = keys[k].time; maxValue = keys[k].value; }
                }

                var c = new AnimationCurve(new Keyframe(0f, Mathf.Lerp(minValue, maxValue, time)));
                outBindings.Add(binding);
                outCurves.Add(c);
            }

            if (outBindings.Count > 0)
            {
                AnimationUtility.SetEditorCurves(result, outBindings.ToArray(), outCurves.ToArray());
            }

            return result;
        }

        public enum AnimationPart
        {
            Locomotion,
            Fx,
            None
        }
        public static AnimationClip PartAnimation(AnimationClip anim, AnimationPart part)
        {
            if (anim == null)
            {
                return NoneAnimation;
            }

            // 既存のアニメーションの検証
            var curves = AnimationUtility.GetCurveBindings(anim);

            var result = new AnimationClip();
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(anim);
            result.name = $"{anim.name}_{part.ToString()}";
            AnimationUtility.SetAnimationClipSettings(result, settings);

            float animTime = 0f;
            var outBindings = new List<EditorCurveBinding>(curves.Length + 1);
            var outCurves = new List<AnimationCurve>(curves.Length + 1);

            for (int i = 0; i < curves.Length; i++)
            {
                var binding = curves[i];
                var curve = AnimationUtility.GetEditorCurve(anim, binding);
                bool isLocomotionAnimation = binding.type == typeof(Animator);
                if ((isLocomotionAnimation && part == AnimationPart.Locomotion) ||
                    (!isLocomotionAnimation && part == AnimationPart.Fx))
                {
                    outBindings.Add(binding);
                    outCurves.Add(curve);
                }

                if (curve != null)
                {
                    var keys = curve.keys;
                    for (int k = 0; k < keys.Length; k++)
                    {
                        if (keys[k].time > animTime) animTime = keys[k].time;
                    }
                }
            }

            outBindings.Add(FakeDurationBinding);
            outCurves.Add(CreateDurationMarkerCurve(animTime));
            AnimationUtility.SetEditorCurves(result, outBindings.ToArray(), outCurves.ToArray());

            return result;
        }

        static AnimationClip _frameAnimation;

        public static AnimationClip FrameAnimation
        {
            get
            {
                if (_frameAnimation == null)
                {
                    _frameAnimation = CreateFrameAnimation(1f / 60f);
                }

                return _frameAnimation;
            }
        }

        static AnimationClip _noneAnimation;

        public static AnimationClip NoneAnimation
        {
            get
            {
                if (_noneAnimation == null)
                {
                    _noneAnimation = new AnimationClip();
                }

                return _noneAnimation;
            }
        }

        public static AnimationClip CreateFrameAnimation(float interval)
        {
            var result = new AnimationClip();
            result.name = ($"None_{interval:C}Sec");

            AddDurationMarkerCurveWorkaround(result, interval);

            return result;
        }

        private static AnimationCurve CreateDurationMarkerCurve(float duration)
        {
            return new AnimationCurve(
                new Keyframe(0f, 0f),
                new Keyframe(duration, 0f));
        }

        private static void AddDurationMarkerCurveWorkaround(AnimationClip clip, float duration)
        {
            // TODO: Remove this synthetic binding if supported Unity versions gain a way to
            // preserve AnimationClip duration without a real curve. The impossible transform
            // path keeps the timing information without changing an avatar property.
            AnimationUtility.SetEditorCurve(clip, FakeDurationBinding, CreateDurationMarkerCurve(duration));
        }

        static void LogSkippedBinding(string clipName, EditorCurveBinding binding, string reason)
        {
            AplLog.Warn(AplText.Get("MotionBuilder1",
                $"'{clipName}:{binding.path}:{binding.type?.FullName ?? "<missing>"}:{binding.propertyName}'",reason));
        }

        static bool TryGetDefaultValue(
            GameObject root,
            EditorCurveBinding binding,
            out float value)
        {
            value = 0f;
            if (root == null || binding.type == null || string.IsNullOrEmpty(binding.propertyName)) return false;

            try
            {
                if (UnityEditor.AnimationUtility.GetEditorCurveValueType(root, binding) != null)
                {
                    if (binding.isDiscreteCurve &&
                        UnityEditor.AnimationUtility.GetDiscreteIntValue(root, binding, out var discreteValue))
                    {
                        value = discreteValue;
                        return true;
                    }

                    if (!binding.isDiscreteCurve &&
                        UnityEditor.AnimationUtility.GetFloatValue(root, binding, out value))
                    {
                        return true;
                    }
                }
            }
            catch (UnityException)
            {
                // Try the serialized value fallbacks below.
            }

            var targetTransform = string.IsNullOrEmpty(binding.path)
                ? root.transform
                : root.transform.Find(binding.path);
            if (targetTransform == null) return false;

            if (binding.type == typeof(Transform))
            {
                switch (binding.propertyName)
                {
                    case "m_LocalPosition.x": value = targetTransform.localPosition.x; return true;
                    case "m_LocalPosition.y": value = targetTransform.localPosition.y; return true;
                    case "m_LocalPosition.z": value = targetTransform.localPosition.z; return true;
                    case "m_LocalRotation.x": value = targetTransform.localRotation.x; return true;
                    case "m_LocalRotation.y": value = targetTransform.localRotation.y; return true;
                    case "m_LocalRotation.z": value = targetTransform.localRotation.z; return true;
                    case "m_LocalRotation.w": value = targetTransform.localRotation.w; return true;
                    case "m_LocalScale.x": value = targetTransform.localScale.x; return true;
                    case "m_LocalScale.y": value = targetTransform.localScale.y; return true;
                    case "m_LocalScale.z": value = targetTransform.localScale.z; return true;
                }
            }

            if (binding.type == typeof(SkinnedMeshRenderer) &&
                binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal))
            {
                var renderer = targetTransform.GetComponent<SkinnedMeshRenderer>();
                var mesh = renderer != null ? renderer.sharedMesh : null;
                if (renderer != null && mesh != null)
                {
                    var index = mesh.GetBlendShapeIndex(binding.propertyName.Substring("blendShape.".Length));
                    if (index >= 0)
                    {
                        value = renderer.GetBlendShapeWeight(index);
                        return true;
                    }
                }
            }

            return false;
        }

        public static AnimationClip ResetAnimation(GameObject root, AnimationClip[] anims)
        {
            return ResetAnimation(root, anims, null);
        }

        internal static AnimationClip ResetAnimation(GameObject root, AnimationClip[] anims, ClipAnalysisCache clipCache)
        {
            var result = CreateFrameAnimation(1f / 60f);
            result.name = "ResetAnimation";
            if (root == null || anims == null) return result;

            var bindingIndices = new Dictionary<CurveKey, int>();
            var resetBindings = new List<EditorCurveBinding>();
            var resetCurves = new List<AnimationCurve>();

            for (int a = 0; a < anims.Length; a++)
            {
                var anim = anims[a];
                if (anim == null) continue;
                var curves = clipCache != null
                    ? clipCache.Get(anim).FxBindings
                    : UnityEditor.AnimationUtility.GetCurveBindings(anim);
                for (int i = 0; i < curves.Length; i++)
                {
                    var binding = curves[i];
                    if (binding.type == typeof(Animator))
                    {
                        continue;
                    }

                    // rootにおける現在のValueを取得
                    var key = new CurveKey(binding.path, binding.type, binding.propertyName);
                    if (bindingIndices.TryGetValue(key, out var existingIndex))
                    {
                        // Preserve the last binding exactly as SetEditorCurve did when the same
                        // property appeared in more than one source clip.
                        resetBindings[existingIndex] = binding;
                        continue;
                    }

                    if (!TryGetDefaultValue(root, binding, out var value))
                    {
                        LogSkippedBinding(anim.name, binding, AplText.Get("MotionBuilder2"));
                        continue;
                    }

                    var curve = new AnimationCurve(
                        new Keyframe(0f, value),
                        new Keyframe(1f / 60f, value));

                    bindingIndices.Add(key, resetBindings.Count);
                    resetBindings.Add(binding);
                    resetCurves.Add(curve);
                }
            }

            if (resetBindings.Count > 0)
            {
                UnityEditor.AnimationUtility.SetEditorCurves(
                    result,
                    resetBindings.ToArray(),
                    resetCurves.ToArray());
            }
            return result;
        }
    }
}
