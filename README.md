# APL Next

APL Next 可以在 Unity 中为 VRChat Avatar 创建姿势菜单。当前版本是 2.0.0-alpha.1，尚未发布。

## 本地使用

使用 Unity 2022.3.22f1。先在项目副本中安装 VRChat Avatars SDK 3.10.7、NDMF 1.15.4 和 Modular Avatar 1.20.1。然后在 Unity Package Manager 中选择从磁盘安装，打开 `packages/me.zois.avatar-pose-library/package.json`。

如果项目已有官方 AvatarPoseLibrary 或旧版 Folder Import，请先备份完整项目并检查其他包是否依赖它们。不要让两套组件脚本同时存在。依赖冲突未解决前请继续使用旧版。需要回退时关闭 Unity，恢复完整备份。

## 添加姿势

1. 在 Avatar 下的对象上添加 `AvatarPoseLibrary` 组件，点击 **Initialize pose library**。
2. 把 Project 中的动画文件夹拖到 Inspector 的导入区域。每个文件夹生成一组，包含子目录中的动画。也可以从组件菜单选择 **Import Pose Folder**。
3. 在组件数据中调整分类、动画、循环、速度和图标。点击 **MA 整组预览** 查看一组姿势。
4. 构建时会生成菜单、参数和动画控制器。预览和构建自动缩略图都使用 Modular Avatar 处理后、AAO 优化前的状态。在 AAO 1.9.26 开启和关闭时，合成测试中的服装、骨骼挂件、同步形变和姿势表情均与同尺寸构建图一致。预览为 256 像素，默认构建图为 64 像素，边缘细节会不同。VRCFury 和其他裁剪插件尚未验证。

## 更新预览

每页最多 128 张。首次烘焙会同步占用编辑器，拍摄间可以取消。改动姿势后点击更新，未变的图会复用。遇到“可能过期”且无法确定变化来源时，选择强制重新烘焙。关闭窗口会保留已拍好的图。取消或单张失败后重新请求，只补拍缺失的图。缓存最多 128 MiB，久未使用的图会先被移除。手动清理、删除 Avatar、切换场景、进入播放模式或脚本重载都会清空缓存。切换到另一个 Avatar 预览时会替换当前缓存。

动画中仅供其他 Avatar 使用的路径会被忽略。原本存在的目标在处理后消失时，该图会显示警告，悬停可看详情。请先退出播放和动画预览模式再拍摄。如果构建时已开启 AnimationMode，自动缩略图会保留原图标并提示。
