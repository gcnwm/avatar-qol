using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("com.hhotatea.avatar-pose-library.Tests.Editor")]

namespace com.hhotatea.avatar_pose_library.editor
{
    internal static class AplLog
    {
        internal const string Preference = "me.zois.apl.verbose";
        const string Prefix = "[APL] ";
        const string History = "me.zois.apl.recent.";
        const int Limit = 50;

        static void Remember(LogType level, string text)
        {
            int next = SessionState.GetInt(History, 0);
            SessionState.SetString(History + next, Prefix + "[" + level + "] " + text + "\n" +
                StackTraceUtility.ExtractStackTrace());
            SessionState.SetInt(History, (next + 1) % Limit);
        }

        internal static IEnumerable<string> Recent()
        {
            int next = SessionState.GetInt(History, 0);
            for (int i = 0; i < Limit; i++)
            {
                string entry = SessionState.GetString(History + ((next + i) % Limit), "");
                if (entry.Length > 0) yield return entry;
            }
        }

        internal static void WarnException(string text, Exception error, Object context = null)
        {
            if (error is OperationCanceledException) return;
            string detail = text + "\n" + error;
            Remember(LogType.Warning, detail);
            Warn(detail, context);
        }
        static readonly Dictionary<int,string> last = new();
        static Object current;
        internal static bool Verbose
        {
            get => EditorPrefs.GetBool(Preference, false);
            set => EditorPrefs.SetBool(Preference, value);
        }

        internal readonly struct Scope : IDisposable
        {
            readonly Object previous;
            internal Scope(Object context)
            {
                previous = current;
                current = context;
                Begin(context);
            }
            public void Dispose() => current = previous;
        }

        internal static void Begin(Object context) => last.Remove(context ? context.GetInstanceID() : 0);

        internal static void Detail(string text, Object context = null)
        {
            if (Verbose) Debug.Log(Prefix + text, context ? context : current);
        }

        internal static void Warn(string text, Object context = null) =>
            Debug.LogWarning(Prefix + text, context ? context : current);

        internal static void Error(string text, Object context = null)
        {
            if (!context) context = current;
            int id = context ? context.GetInstanceID() : 0;
            if (last.TryGetValue(id, out var prior) && prior == text) return;
            if (last.Count >= 128) last.Clear();
            last[id] = text;
            Remember(LogType.Error, text);
            Debug.LogError(Prefix + text, context);
        }

        internal static void Failure(Exception error, Object context = null)
        {
            if (!(error is OperationCanceledException)) Error(error.ToString(), context);
        }

        internal static string Shorten(string text, string project, string profile)
        {
            string Replace(string value, string root, string label)
            {
                if (string.IsNullOrEmpty(root)) return value;
                var pattern = string.Join(@"[\\/]", root.TrimEnd('/', '\\').Split('/', '\\').Select(Regex.Escape));
                return Regex.Replace(value, pattern + @"(?=[\\/]|$)", _ => label,
                    Application.platform == RuntimePlatform.WindowsEditor ? RegexOptions.IgnoreCase : RegexOptions.None);
            }
            return Replace(Replace(text, project, "<Project>"), profile, "%USERPROFILE%");
        }

        internal static string Report(AvatarPoseLibrary lib)
        {
            var data = lib.data;
            var b = new StringBuilder();
            b.AppendLine(Prefix + "Unity " + Application.unityVersion + " " + EditorUserBuildSettings.activeBuildTarget);
            foreach (var pkg in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages()
                         .Where(p => !p.name.StartsWith("com.unity.", StringComparison.Ordinal)).OrderBy(p => p.name))
                b.AppendLine(pkg.name + " " + pkg.version);
            var avatar = lib.GetComponentInParent<VRCAvatarDescriptor>(true);
            b.AppendLine(avatar ? avatar.name : lib.transform.root.name);
            b.AppendLine(AnimationUtility.CalculateTransformPath(lib.transform, null) + " " + lib.GetType().Name);
            b.AppendLine(data.name + " " + data.categories.Count + " / " + data.PoseCount);
            foreach (var f in typeof(AvatarPoseData).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
                if (f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType == typeof(string))
                    b.AppendLine(f.Name + "=" + f.GetValue(data));
            foreach (var g in data.categories)
            {
                if (g == null) continue;
                if (!string.IsNullOrWhiteSpace(g.name)) b.AppendLine(g.name);
                if (g.poses == null) continue;
                foreach (var p in g.poses)
                {
                    if (p == null) continue;
                    if (!string.IsNullOrWhiteSpace(p.name)) b.AppendLine("  " + p.name);
                    foreach (Object asset in new Object[]{p.animationClip,p.beforeAnimationClip,p.afterAnimationClip,p.audioClip,p.thumbnail,p.target})
                        if (asset) b.AppendLine("    " + asset.name + " " + AssetDatabase.GetAssetPath(asset));
                }
            }
            if (avatar && avatar.expressionParameters)
                foreach (var p in avatar.expressionParameters.parameters ?? Array.Empty<VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter>())
                    if (!string.IsNullOrWhiteSpace(p?.name)) b.AppendLine(p.name);
            try
            {
                var copy = JsonUtility.FromJson<AvatarPoseData>(JsonUtility.ToJson(data));
                foreach (var param in logic.ParameterBuilder.Describe(copy.UpdateParameter())) b.AppendLine(param.nameOrPrefix);
                var issues = BuildChecks.Scan(lib);
                if (issues.Count == 0) b.AppendLine(AplText.Get("Fine"));
                foreach (var issue in issues)
                {
                    b.AppendLine(AplText.Get(issue.fatal ? "Fatal" : "Note") + " " + issue.text);
                    foreach (var child in issue.children) b.AppendLine(child.text);
                }
            }
            catch (Exception ex) { Failure(ex,lib); }
            foreach (var entry in Recent()) b.AppendLine(entry.TrimEnd('\r', '\n'));
            return Shorten(b.ToString(), Directory.GetParent(Application.dataPath).FullName,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }
    }
}
