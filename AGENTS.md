# AGENTS.md

VRChat Avatar 的 Unity 编辑器工具集，通过 VPM 分发。每个包在 `packages/<包名>/`，各自维护版本。当前只有 APL Next（`me.zois.avatar-pose-library`）。用法见 [README](README.md)。

本文件只写方向和注意点。细节写进对应的 skill 或文档，进度看 git log，不要往这里追加。

## 方向

- **能复用的都复用。** 能抽成公共模块的都抽成公共模块，UI 组件、编辑器工具、测试脚本都一样。动手前先找现成的。
- **先查再写。** Unity、VRChat SDK、NDMF 和 MA 的 API 以工程里实际安装的源码为准，不为通过编译而猜。

## 不能破坏的约束

原因和做法见 [compatibility](.agents/skills/compatibility/SKILL.md)。

- 参数名与官方 1.2.44 一致。
- 已发布脚本的 GUID、命名空间和程序集名不变。
- 官方 `Resources/` 里的文件不进本仓库，HhotateA 的 MIT 版权声明保留。
- 预览和构建只处理副本，不改用户的场景、Prefab 和素材。
- 自有代码不联网，不加遥测。
- 已发布版本的 URL 和 SHA-256 不改写。
- 不使用真实 Avatar 工程做测试，不提交购买的素材。

## 按任务查

| 任务 | 看这里 |
|---|---|
| 改组件、序列化、资源、预览或构建 | [compatibility](.agents/skills/compatibility/SKILL.md) |
| 跑测试、验证改动 | [testing](.agents/skills/testing/SKILL.md) |
| 打包、发布 | [release](.agents/skills/release/SKILL.md) |
| 写 NDMF 插件和 Pass | [ndmf-plugin-builder](.agents/skills/ndmf-plugin-builder/SKILL.md) |
| 管理 VPM 依赖 | [vrc-get](.agents/skills/vrc-get/SKILL.md) |

## Git

- 提交信息用英文祈使句，一次提交只做一件事。
- 提交和标签必须签名。签不了就停下来告诉所有者，不关闭签名，也不换签名方式。
- 推送、合并、打标签和发布前先征得所有者同意。不强推，不改写已推送的历史。
- 不向上游 HhotateA/AvatarPoseLibrary 提交 issue、PR 或评论。

完成时说明改了什么、验证了什么、没验证什么。没在 Unity 里跑过就写明。
