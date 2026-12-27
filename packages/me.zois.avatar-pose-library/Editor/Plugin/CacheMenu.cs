using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace com.hhotatea.avatar_pose_library.editor
{
    public static class CacheMenu
    {

        public static void ClearAllCaches()
        {
            var cachePath = NormalizeCachePath(DynamicVariables.Settings.cachePath);
            if (!IsSafeCachePath(cachePath))
            {
                EditorUtility.DisplayDialog(
                    AplText.Get("CacheMenu1"),
                    string.Format(AplText.Get("CacheMenu2"), cachePath),
                    AplText.Get("CacheMenu3"));
                Debug.LogError(
                    AplText.Get("CacheMenu4", cachePath));
                return;
            }

            if (!AssetDatabase.IsValidFolder(cachePath))
            {
                EditorUtility.DisplayDialog(
                    AplText.Get("CacheMenu1"),
                    string.Format(AplText.Get("CacheMenu5"), cachePath),
                    AplText.Get("CacheMenu3"));
                return;
            }

            var assetCount = AssetDatabase.FindAssets(string.Empty, new[] { cachePath }).Length;
            var cacheSize = GetDirectorySize(cachePath);
            var formattedCacheSize = FormatBytes(cacheSize, AplText.Get("CacheMenu6"));
            if (!EditorUtility.DisplayDialog(
                    AplText.Get("CacheMenu1"),
                    string.Format(
                        AplText.Get("CacheMenu7"),
                        cachePath,
                        assetCount,
                        formattedCacheSize),
                    AplText.Get("CacheMenu8"),
                    AplText.Get("CacheMenu9")))
            {
                return;
            }

            if (!AssetDatabase.DeleteAsset(cachePath))
            {
                Debug.LogError(
                    AplText.Get("CacheMenu10", cachePath));
                EditorUtility.DisplayDialog(
                    AplText.Get("CacheMenu1"),
                    string.Format(AplText.Get("CacheMenu11"), cachePath),
                    AplText.Get("CacheMenu3"));
                return;
            }

            AssetDatabase.Refresh();
            Debug.Log(
                AplText.Get("CacheMenu12", assetCount, cachePath));
            EditorUtility.DisplayDialog(
                AplText.Get("CacheMenu1"),
                string.Format(
                    AplText.Get("CacheMenu13"),
                    assetCount,
                    formattedCacheSize),
                AplText.Get("CacheMenu3"));
        }

        public static string NormalizeCachePath(string path)
        {
            return (path ?? string.Empty).Replace('\\', '/').TrimEnd('/');
        }

        public static bool IsSafeCachePath(string path)
        {
            if (string.IsNullOrEmpty(path) ||
                string.Equals(path, "Assets", StringComparison.Ordinal) ||
                !path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                return false;
            }

            var segments = path.Split('/');
            foreach (var segment in segments)
            {
                if (segment == "." || segment == "..")
                {
                    return false;
                }
            }

            return true;
        }

        public static long GetDirectorySize(string path)
        {
            try
            {
                long size = 0;
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    size += new FileInfo(file).Length;
                }

                return size;
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    AplText.Get("CacheMenu14", exception.Message));
                return -1;
            }
        }

        public static string FormatBytes(long bytes, string unknownSize)
        {
            if (bytes < 0) return unknownSize;

            var units = new[] { "B", "KB", "MB", "GB", "TB" };
            double size = bytes;
            var unitIndex = 0;
            while (size >= 1024 && unitIndex < units.Length - 1)
            {
                size /= 1024;
                unitIndex++;
            }

            return $"{size:0.##} {units[unitIndex]}";
        }
    }
}
