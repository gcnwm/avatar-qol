using System.Collections.Generic;

namespace Gcnwm.AplFolderImport
{
    internal static class Strings
    {
        internal static readonly Dictionary<string,string> Labels = new()
        {
            ["name"]="名称",["thumbnail"]="图标",["target"]="目标菜单",["settings"]="设置菜单",
            ["enableHeightParam"]="高度",["enableSpeedParam"]="速度",["enableMirrorParam"]="镜像",
            ["enableTrackingParam"]="追踪",["enableDeepSync"]="深度同步",["enablePoseSpace"]="姿势空间",
            ["enableUseCache"]="使用构建缓存",["enableLocomotionAnimator"]="生成移动动画层",
            ["enableFxAnimator"]="生成特效动画层",["enableAutoResetAnim"]="自动重置动画",
            ["suppressAdditiveAnimator"]="抑制叠加动画层",["parameterOverride"]="参数标识覆盖",
            ["debugForceBuildError"]="诊断：强制构建失败",["writeDefaultType"]="写入默认值",
            ["animationClip"]="姿势动画",["beforeAnimationClip"]="前置动画",["afterAnimationClip"]="后置动画",
            ["audioClip"]="音频",["autoThumbnail"]="自动图标",["head"]="头部",["arm"]="手臂",
            ["foot"]="脚部",["finger"]="手指",["locomotion"]="移动",["fx"]="特效",
            ["motionSpeed"]="播放速度",["loop"]="循环"
        };
        internal const string Deferred = "图片超过缓存容量，先生成可见和已选项，其余滚动到时生成。";
        internal const string Pose = "姿势";
        internal const string NoClip = "缺少动画";
        internal const string ChooseFolder = "选择项目内的文件夹";
        internal const string InvalidFolder = "请选择项目内的文件夹";
        internal const string SceneOnly = "请从场景中的角色生成预览";
        internal const string Generate = "生成预览";
        internal const string Preparing = "准备角色，期间编辑器会暂时停顿";
        internal const string EmptyClips = "没有可预览的动画";
        internal const string Cancelled = "已取消，再次生成可继续";
        internal const string Group = "组设置";
        internal const string Sync = "同步";
        internal const string Missing = "来源缺失";
        internal const string Waiting = "未生成";
        internal const string Failed = "失败";
        internal const string Warning = "有警告";
        internal const string Stale = "可能过期";
        internal const string Ready = "已生成";
        internal const string Locate = "定位";
        internal const string Move = "移动姿势";
        internal const string Match = "跟随角色";
        internal const string On = "始终开启";
        internal const string Off = "始终关闭";
        internal const string Presets = "应用预设…";
        internal const string GenerateGroup = "生成本组预览";
        internal const string Up = "上移";
        internal const string Down = "下移";
        internal const string DeleteGroup = "删除组";
        internal const string Delete = "删除";
        internal const string Cancel = "取消";
        internal const string Done = "完成";
        internal const string Details = "姿势详情";
        internal const string Tracking = "追踪";
        internal const string LocateClip = "定位动画";
        internal const string Batch = "批量设置";
        internal const string Deselect = "取消选择";
        internal const string Rename = "按顺序改名";
        internal const string SetSpeed = "设置速度";
        internal const string EnableAll = "全开";
        internal const string DisableAll = "全关";
        internal const string Welcome = "初始化后，把动画或文件夹拖到这里。";
        internal const string Initialize = "初始化姿势库";
        internal const string Advanced = "高级设置";
        internal const string Drop = "＋  拖入动画或文件夹创建组";
        internal const string Split = "子目录拆组";
        internal const string Pick = "选文件夹";
        internal const string CreateGroup = "新建组";
        internal const string NewGroup = "新组";
        internal const string SyncTitle = "同步 · ";
        internal const string Append = "确认追加";
        internal const string Refresh = "重新生成";
        internal const string Clear = "清除预览图";
        internal const string Auto = "自动预览可见项（首次会暂停编辑器）";
        internal const string Playing = "请先退出动画预览和播放模式。";
        internal const string List = "列表";
        internal const string Grid = "网格";
        internal const string SelectAll = "全选";
        internal const string Expand = "全展开";
        internal const string Collapse = "全折叠";
        internal const string NoResults = "没有匹配的姿势";
        internal const string Hint = "拖动姿势可排序或移入其他组。按 Ctrl 多选，按 Shift 连选。VRCFury 等裁剪插件尚未验证。";
        internal const string Edit = "编辑姿势库";
        internal const string Loose = "散装动画";
        internal const string Keep = "保留  ";
        internal const string Kept = "。保留 ";
        internal const string Items = " 项";
        internal static string Selected(int n) => $"已选 {n}";
        internal static string Title(int n) => $"姿势库   ·   {n} 组";
        internal static string Progress(int n,int total) => $"正在生成 {n} / {total}";
        internal static string Processed(int n) => $"已处理 {n} 个动画";
        internal static string Changes(int n,int missing) => $"新增 {n} 项，来源中缺少 {missing} 项。保留原顺序、名称和设置。";
        internal static string Summary(int groups,int added,int duplicates,int empty,int nested,int unsupported) =>
            $"新建 {groups} 组，新增 {added} 项。跳过 {duplicates+empty+nested+unsupported}（重复 {duplicates}，空目录 {empty}，重叠目录 {nested}，无动画 {unsupported}）";
    }
}
