---
name: compatibility
description: APL Next 与官方 AvatarPoseLibrary 1.2.44 的兼容约束，以及许可、非破坏性和编辑器代码要求。修改组件字段、序列化、默认资源、脚本 .meta、命名空间、程序集、预览、构建或日志前使用。
---

# 兼容约束

APL Next 用 `legacyPackages` 替换官方包 `com.hhotatea.avatar-pose-library`。用户的旧场景、Prefab 和参数必须继续可用。

## 参数名

`parameterOverride` 为空时，参数名来自 `AvatarPoseData` 序列化结果的 SHA-256。1.2.44 的字段、顺序、类型和默认资源引用都会影响它。参数名变了，用户保存的值和 OSC 配置就会失效。

- 旧字段不改名、不改类型、不换顺序。
- 新字段不参与计算。计算入口是 `ParameterModel` 里固定的旧版结构。
- 默认图标只在显示和构建时映射成自有图标，序列化里保留原 GUID 和 fileID。
- 改完后对照测试的参数名必须逐个相同，构建快照必须逐字节相同。

## 脚本身份

- 不改已发布脚本的 `.meta` GUID。组件脚本是 `50a4ff4bbe9d7e94d87e1d2b7eb12833`。
- 沿用官方的类型保留 `com.hhotatea` 命名空间、程序集名和插件 QualifiedName，第三方插件靠它们引用和排序。
- 自有代码用 `Zois.AvatarPoseLibrary`，测试用 `Zois.AvatarPoseLibrary.Tests`。
- `packages/` 里每个新增文件和目录都带 `.meta`。

## 许可

- 官方 `Resources/` 中的文件只能随官方包分发。图标、预设和文案都要自制。
- 其余官方代码为 MIT，包内 `LICENSE` 保留 `Copyright (c) 2025 HhotateA`。
- 打包脚本按哈希和 GUID 清单（`tools/checks/`）拦截受限文件，不要绕过。

## 非破坏性

- 预览和构建只处理副本，只销毁自己创建的对象。
- 修改组件时支持 Undo，并记录 Prefab Override。

## 代码

- Editor 代码放在仅限 Editor 平台的程序集。
- 自有代码不加遥测、远程版本检查或其他隐式联网。
- 诊断信息保留原始名称，分享提醒见 README。
