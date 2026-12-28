using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using Zois.AvatarPoseLibrary;
using static com.hhotatea.avatar_pose_library.editor.AplText;

namespace com.hhotatea.avatar_pose_library.editor
{
    public sealed partial class AvatarPoseLibraryEditor
    {
        internal List<BuildChecks.Issue> issues;
        bool expanded,presets;

        static string PickLanguage(string current,bool menu)
        {
            var codes=Codes;
            var names=new[]{Get(menu?"Default":"Follow")}.Concat(codes.Select(c=>In(c,"Native"))).ToArray();
            int index=Array.IndexOf(codes,current)+1;
            int next=EditorGUILayout.Popup(Get(menu?"MenuLanguage":"Language"),index,names);
            return next==index?current:next==0?"":codes[next-1];
        }

        void Diagnostics()
        {
            if(issues==null)return;
            if(issues.Count==0)EditorGUILayout.HelpBox(Get("Fine"),MessageType.Info);
            foreach(var issue in issues)
            {
                if(issue.children.Count>0)
                {
                    expanded=GUILayout.Toggle(expanded,(expanded?"− ":"+ ")+issue.text,new GUIStyle(EditorStyles.miniButton){wordWrap=true});
                    if(expanded)foreach(var child in issue.children) Locate(child);
                }
                else Locate(issue);
            }
            if(GUILayout.Button(Strings.Done,EditorStyles.miniButton)) Later(()=>issues=null);
        }

        void Locate(BuildChecks.Issue issue)
        {
            if(!GUILayout.Button((issue.key==null?"":Get(issue.fatal?"Fatal":"Note")+" · ")+issue.text,
                new GUIStyle(EditorStyles.helpBox){wordWrap=true}))return;
            EditorGUIUtility.PingObject(issue.owner);
            Later(()=>{
                if(issue.group==null){advanced=true;return;}
                query="";
                collapsed.Remove(issue.group);
                Reindex();
                SelectGroup(issue.group);
                focus=current;
                int index=rows.FindIndex(r=>r.pose==issue.pose && r.group==current);
                if(issue.pose!=null && index>=0){Select(index,false,false);reveal=index;}
            });
        }

        void MenuOptions(SerializedProperty lib)
        {
            var prop=lib.FindPropertyRelative("menuLanguage");
            var choice=PickLanguage(prop.stringValue,true);
            if(choice!=prop.stringValue)prop.stringValue=choice;
        }

        void DiagnosticOptions()
        {
            Fields(serializedObject.FindProperty("data"),"debugForceBuildError");
            bool verbose=AplLog.Verbose;
            if(EditorGUILayout.Toggle(Get("Verbose"),verbose)!=verbose) AplLog.Verbose=!verbose;
            if(GUILayout.Button(Get("CopyDiagnostics"))) Later(()=>{
                EditorGUIUtility.systemCopyBuffer=AplLog.Report(Library);
                notice=Get("Copied");
            });
            EditorGUILayout.HelpBox(Get("CopyNotice"),MessageType.None);
            if(GUILayout.Button(Get("CacheAction")))CacheMenu.ClearAllCaches();
        }

        void PresetOptions()
        {
            presets=EditorGUILayout.Foldout(presets,Strings.Presets,true);
            if(!presets)return;
            foreach(var preset in DynamicVariables.Settings.SettingsPresets)
            {
                var values=new AvatarPoseData();
                preset.Apply(values);
                string List(bool enabled)=>string.Join(", ",Toggles.Where(key=>key!="enableUseCache" &&
                    (bool)typeof(AvatarPoseData).GetField(key).GetValue(values)==enabled).Select(key=>Labels[key]));
                if(GUILayout.Button(Get(preset.defaultName)))Later(()=>{Edit(()=>preset.Apply(Data));Sync(false);});
                EditorGUILayout.HelpBox(Get("Enabled")+" · "+List(true)+"\n"+Get("Disabled")+" · "+List(false),MessageType.None);
            }
        }

        internal static void SaveIcon(AvatarPoseLibrary lib,PoseEntry pose,Texture2D texture,string path)
        {
            if(!texture || !path.StartsWith("Assets/",StringComparison.Ordinal) || path.Contains("..") ||
                path.Contains("\\") || !path.EndsWith(".png",StringComparison.OrdinalIgnoreCase) || File.Exists(path+".meta"))
                throw new IOException(Get("SavePath"));
            var previous=RenderTexture.active;
            var rt=RenderTexture.GetTemporary(texture.width,texture.height,0,RenderTextureFormat.ARGB32);
            var copy=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false);
            try
            {
                Graphics.Blit(texture,rt);
                RenderTexture.active=rt;
                copy.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                copy.Apply();
                byte[] bytes=copy.EncodeToPNG();
                using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write))stream.Write(bytes,0,bytes.Length);
            }
            finally { RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);DestroyImmediate(copy); }
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var icon=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(!icon)throw new IOException(Get("SavePath"));
            FolderImport.Edit(lib,()=>{pose.thumbnail=icon;pose.autoThumbnail=false;});
        }
    }
}
