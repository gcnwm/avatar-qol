using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using nadena.dev.ndmf;
using nadena.dev.ndmf.localization;
using nadena.dev.modular_avatar.core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using com.hhotatea.avatar_pose_library.component;
using com.hhotatea.avatar_pose_library.model;
using com.hhotatea.avatar_pose_library.logic;

namespace com.hhotatea.avatar_pose_library.editor
{
    public static class BuildChecks
    {
        public sealed class Issue
        {
            public string key,text;
            public bool fatal;
            public PoseCategory group;
            public PoseEntry pose;
            public AvatarPoseLibrary owner;
            public List<Issue> children=new();
        }

        static bool Reachable(VRCExpressionsMenu menu,VRCExpressionsMenu target,HashSet<VRCExpressionsMenu> visited)
        {
            if(!menu || !visited.Add(menu))return false;
            return menu==target || menu.controls.Any(c=>c!=null && Reachable(c.subMenu,target,visited));
        }

        public static List<Issue> Scan(AvatarPoseLibrary lib,bool? duplicate=null)
        {
            var result=new List<Issue>();
            var descriptor=lib.GetComponentInParent<VRCAvatarDescriptor>(true);
            var root=descriptor?descriptor.transform:lib.transform.root;
            var paths=new Issue{key="Paths",owner=lib};
            PoseCategory group=null;
            PoseEntry pose=null;
            void Add(string key,bool fatal=false,params object[] args)
            {
                var label=lib.name+(group==null?"":" / "+group.name)+(pose==null?"":" / "+pose.GetDisplayName("#"+(group.poses.IndexOf(pose)+1)));
                result.Add(new Issue{key=key,text=label+" · "+AplText.Get(key,args),owner=lib,group=group,pose=pose,fatal=fatal});
            }
            void Menu(VRCExpressionsMenu menu)
            {
                if(!ReferenceEquals(menu,null) && menu.GetInstanceID()!=0 && (!menu || descriptor && !Reachable(descriptor.expressionsMenu,menu,new())))Add("BadMenu");
            }
            void Lost(UnityEngine.Object obj)
            {
                if(!ReferenceEquals(obj,null) && !obj && obj.GetInstanceID()!=0) Add("Lost");
            }
            if(!descriptor)Add("NoDescriptor",true);
            if(!root.GetComponent<Animator>())Add("NoAnimator");
            if(duplicate??AssetDatabase.FindAssets("AvatarPoseLibrary t:MonoScript").Count(g=>
                AssetDatabase.GUIDToAssetPath(g).EndsWith("/AvatarPoseLibrary.cs"))>1)Add("Duplicate",true);
            var data=lib.data;
            if(data==null)return result;
            Menu(data.target); Menu(data.settings); Lost(LegacyIcon.Display(data.thumbnail)??data.thumbnail);
            foreach(var g in data.categories)
            {
                group=g;pose=null;
                if(g.poses.Count==0)Add("Empty");
                Menu(g.target);Lost(LegacyIcon.Display(g.thumbnail)??g.thumbnail);
                foreach(var p in g.poses)
                {
                    pose=p;
                    if(!p.animationClip)Add("MissingClip");
                    Lost(p.audioClip);Lost(LegacyIcon.Display(p.thumbnail)??p.thumbnail);Menu(p.target);
                    foreach(var clip in new[]{p.animationClip,p.beforeAnimationClip,p.afterAnimationClip})
                    {
                        Lost(clip);
                        if(!clip)continue;
                        var missing=new HashSet<string>();
                        foreach(var binding in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                        {
                            var node=binding.path==""?root:root.Find(binding.path);
                            if(node)
                            {
                                if(!binding.propertyName.StartsWith("blendShape.",StringComparison.Ordinal))continue;
                                var renderer=node.GetComponent<SkinnedMeshRenderer>();var mesh=renderer?renderer.sharedMesh:null;
                                if(mesh && mesh.GetBlendShapeIndex(binding.propertyName.Substring(11))>=0) continue;
                            }
                            if(!missing.Add(binding.path+(node?"/"+binding.propertyName:"")))continue;
                            paths.children.Add(new Issue{owner=lib,group=g,pose=p,text=g.name+" / "+p.GetDisplayName(clip.name)+" · "+binding.path+" / "+binding.propertyName});
                        }
                    }
                }
            }
            if(paths.children.Count>0){paths.text=AplText.Get("Paths",paths.children.Count);result.Add(paths);}
            group=null;pose=null;
            var all=root.GetComponentsInChildren<AvatarPoseLibrary>().Where(x=>x.data!=null).ToArray();
            if(!descriptor || all.FirstOrDefault()!=lib)return result;
            var parameters=descriptor.expressionParameters;
            int bits=parameters?parameters.CalcTotalCost():0;
            var seen=new HashSet<string>();
            void Count(string name,int cost)
            {
                if(!seen.Add(name)){Add("Conflict",false,name);return;}
                bits+=cost;
            }
            if(parameters)foreach(var p in parameters.parameters)if(!string.IsNullOrEmpty(p.name))Count(p.name,0);
            void Include(ParameterConfig cfg)
            {
                if(string.IsNullOrEmpty(cfg.nameOrPrefix)||cfg.syncType==ParameterSyncType.NotSynced)return;
                Count(cfg.nameOrPrefix,cfg.localOnly?0:cfg.syncType==ParameterSyncType.Bool?1:8);
            }
            foreach(var ma in root.GetComponentsInChildren<ModularAvatarParameters>())foreach(var cfg in ma.parameters)Include(cfg);
            // UpdateParameter mutates the entries, so calculate on copies only.
            var copies=all.Select(x=>{
                var copy=new AvatarPoseData();
                EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(x.data),copy);
                return copy;
            }).ToArray();
            foreach(var combined in AvatarPoseData.Combine(copies))
                foreach(var cfg in ParameterBuilder.Describe(combined))Include(cfg);
            if(bits>VRCExpressionParameters.MAX_PARAMETER_COST)Add("Budget",true,bits,VRCExpressionParameters.MAX_PARAMETER_COST);
            return result;
        }

        static readonly Localizer Messages=new("en",()=>new List<(string,Func<string,string>)>{
            ("en",key=>key=="APL"?"{0}":null)});
        internal static void Report(AvatarPoseLibrary[] libraries)
        {
            foreach(var lib in libraries)
            {
                try
                {
                    using(ErrorReport.WithContextObject(lib))
                        foreach(var issue in Scan(lib))
                            ErrorReport.ReportError(Messages,issue.fatal?ErrorSeverity.NonFatal:ErrorSeverity.Information,"APL",issue.text);
                }
                catch(Exception error){Debug.LogWarning(error.Message,lib);}
            }
        }
    }
}
