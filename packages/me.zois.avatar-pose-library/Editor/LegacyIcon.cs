using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System;
using UnityEditor;
using UnityEngine;

namespace com.hhotatea.avatar_pose_library.editor
{
    public static class LegacyIcon
    {
        [Serializable] sealed class Slot { public Texture2D thumbnail; }
        [Serializable] sealed class Reference { public long fileID=0; public string guid=""; }
        [Serializable] sealed class Record { public Reference thumbnail=null; }

        // A missing Unity object still carries its persistent reference. Never
        // write the presentation texture back into the data used for parameters.
        public static Texture2D Display(Texture2D texture)
        {
            if(texture || ReferenceEquals(texture,null)) return texture;
            var json=EditorJsonUtility.ToJson(new Slot{thumbnail=texture});
            var icon=JsonUtility.FromJson<Record>(json).thumbnail;
            if(icon?.fileID!=2800000) return null;
            return icon.guid switch
            {
                "53b2d5f6c8499b548ba31de9419a4a70"=>DynamicVariables.Settings.Menu.main.thumbnail,
                "8967b7286c37ddc468abe07cbd5d1681"=>DynamicVariables.Settings.Menu.category.thumbnail,
                "aae77dadba1d9814cbdf7ab852731f6d"=>DynamicVariables.Settings.Menu.pose.thumbnail,
                _=>null
            };
        }

        [InitializeOnLoadMethod]
        static void CheckInstallation()
        {
            EditorApplication.delayCall+=()=>{
                foreach(var path in AssetDatabase.FindAssets("AvatarPoseLibrary t:MonoScript"))
                {
                    var file=AssetDatabase.GUIDToAssetPath(path);
                    if(file.EndsWith("/AvatarPoseLibrary.cs") && !file.StartsWith("Packages/me.zois.avatar-pose-library/"))
                        Debug.LogWarning(AplText.Get("LegacyIcon2", file));
                }
            };
        }
    }
}
