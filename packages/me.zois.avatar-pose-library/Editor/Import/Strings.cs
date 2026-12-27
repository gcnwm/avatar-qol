using AplText = com.hhotatea.avatar_pose_library.editor.AplText;
using System.Collections.Generic;

namespace Gcnwm.AplFolderImport
{
    internal static class Strings
    {
        static string cachedLanguage;
        static Dictionary<string,string> labels;
        internal static Dictionary<string,string> Labels
        {
            get {
                if(cachedLanguage!=AplText.Language){cachedLanguage=AplText.Language; labels=MakeLabels();}
                return labels;
            }
        }
        static Dictionary<string,string> MakeLabels()=>new()
        {
            ["menuLanguage"]=AplText.Get("MenuLanguage"),["name"]=AplText.Get("name"),["thumbnail"]=AplText.Get("thumbnail"),["target"]=AplText.Get("target"),["settings"]=AplText.Get("settings"),
            ["enableHeightParam"]=AplText.Get("enableHeightParam"),["enableSpeedParam"]=AplText.Get("enableSpeedParam"),["enableMirrorParam"]=AplText.Get("enableMirrorParam"),
            ["enableTrackingParam"]=AplText.Get("enableTrackingParam"),["enableDeepSync"]=AplText.Get("enableDeepSync"),["enablePoseSpace"]=AplText.Get("enablePoseSpace"),
            ["enableUseCache"]=AplText.Get("enableUseCache"),["enableLocomotionAnimator"]=AplText.Get("enableLocomotionAnimator"),
            ["enableFxAnimator"]=AplText.Get("enableFxAnimator"),["enableAutoResetAnim"]=AplText.Get("enableAutoResetAnim"),
            ["suppressAdditiveAnimator"]=AplText.Get("suppressAdditiveAnimator"),["parameterOverride"]=AplText.Get("parameterOverride"),
            ["debugForceBuildError"]=AplText.Get("debugForceBuildError"),["writeDefaultType"]=AplText.Get("writeDefaultType"),
            ["animationClip"]=AplText.Get("animationClip"),["beforeAnimationClip"]=AplText.Get("beforeAnimationClip"),["afterAnimationClip"]=AplText.Get("afterAnimationClip"),
            ["audioClip"]=AplText.Get("audioClip"),["autoThumbnail"]=AplText.Get("autoThumbnail"),["head"]=AplText.Get("head"),["arm"]=AplText.Get("arm"),
            ["foot"]=AplText.Get("foot"),["finger"]=AplText.Get("finger"),["locomotion"]=AplText.Get("locomotion"),["fx"]=AplText.Get("fx"),
            ["motionSpeed"]=AplText.Get("motionSpeed"),["loop"]=AplText.Get("loop")
        };
        internal static string Deferred => AplText.Get("Deferred");
        internal static string Pose => AplText.Get("Pose");
        internal static string NoClip => AplText.Get("NoClip");
        internal static string ChooseFolder => AplText.Get("ChooseFolder");
        internal static string InvalidFolder => AplText.Get("InvalidFolder");
        internal static string SceneOnly => AplText.Get("SceneOnly");
        internal static string Generate => AplText.Get("Generate");
        internal static string Preparing => AplText.Get("Preparing");
        internal static string EmptyClips => AplText.Get("EmptyClips");
        internal static string Cancelled => AplText.Get("Cancelled");
        internal static string Group => AplText.Get("Group");
        internal static string Sync => AplText.Get("Sync");
        internal static string Missing => AplText.Get("Missing");
        internal static string Waiting => AplText.Get("Waiting");
        internal static string Failed => AplText.Get("Failed");
        internal static string Warning => AplText.Get("Warning");
        internal static string Stale => AplText.Get("Stale");
        internal static string Ready => AplText.Get("Ready");
        internal static string Locate => AplText.Get("Locate");
        internal static string Move => AplText.Get("Move");
        internal static string Match => AplText.Get("Match");
        internal static string On => AplText.Get("On");
        internal static string Off => AplText.Get("Off");
        internal static string Presets => AplText.Get("Presets");
        internal static string GenerateGroup => AplText.Get("GenerateGroup");
        internal static string Up => AplText.Get("Up");
        internal static string Down => AplText.Get("Down");
        internal static string DeleteGroup => AplText.Get("DeleteGroup");
        internal static string Delete => AplText.Get("Delete");
        internal static string Cancel => AplText.Get("Cancel");
        internal static string Done => AplText.Get("Done");
        internal static string Details => AplText.Get("Details");
        internal static string Tracking => AplText.Get("enableTrackingParam");
        internal static string LocateClip => AplText.Get("LocateClip");
        internal static string Batch => AplText.Get("Batch");
        internal static string Deselect => AplText.Get("Deselect");
        internal static string Rename => AplText.Get("Rename");
        internal static string SetSpeed => AplText.Get("SetSpeed");
        internal static string EnableAll => AplText.Get("EnableAll");
        internal static string DisableAll => AplText.Get("DisableAll");
        internal static string Welcome => AplText.Get("Welcome");
        internal static string Initialize => AplText.Get("Initialize");
        internal static string Advanced => AplText.Get("Advanced");
        internal static string Drop => AplText.Get("Drop");
        internal static string Split => AplText.Get("Split");
        internal static string Pick => AplText.Get("Pick");
        internal static string CreateGroup => AplText.Get("CreateGroup");
        internal static string NewGroup => AplText.Get("NewGroup");
        internal static string SyncTitle => AplText.Get("SyncTitle");
        internal static string Append => AplText.Get("Append");
        internal static string Refresh => AplText.Get("Refresh");
        internal static string Clear => AplText.Get("Clear");
        internal static string Auto => AplText.Get("Auto");
        internal static string Playing => AplText.Get("Playing");
        internal static string List => AplText.Get("List");
        internal static string Grid => AplText.Get("Grid");
        internal static string SelectAll => AplText.Get("SelectAll");
        internal static string Expand => AplText.Get("Expand");
        internal static string Collapse => AplText.Get("Collapse");
        internal static string NoResults => AplText.Get("NoResults");
        internal static string Hint => AplText.Get("Hint");
        internal static string Edit => AplText.Get("Edit");
        internal static string Loose => AplText.Get("Loose");
        internal static string Keep => AplText.Get("Keep");
        internal static string Kept => AplText.Get("Kept");
        internal static string Items => AplText.Get("Items");
        internal static string Selected(int n) => AplText.Get("Selected", n);
        internal static string Title(int n) => AplText.Get("Title", n);
        internal static string Progress(int n,int total) => AplText.Get("Progress", n, total);
        internal static string Processed(int n) => AplText.Get("Processed", n);
        internal static string Changes(int n,int missing) => AplText.Get("Changes", n, missing);
        internal static string Summary(int groups,int added,int duplicates,int empty,int nested,int unsupported) =>
            AplText.Get("Summary", groups, added, duplicates+empty+nested+unsupported, duplicates, empty, nested, unsupported);
    }
}
