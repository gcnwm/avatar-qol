# avatar-qol

[English](README.md)

用于 VRChat 角色的 Unity 编辑器工具，通过 VPM 分发。

| 软件包 | 功能 |
| --- | --- |
| [APL Next](https://vpm.zois.me/docs/avatar-pose-library/) | 根据动画生成姿势菜单，并在你自己的角色上显示每个姿势 |

## 安装

把下面的仓库添加到 ALCOM 或 VCC，然后安装软件包：

~~~text
https://vpm.zois.me/index.json
~~~

如果工程里有官方 AvatarPoseLibrary，请先看[从 1.2.44 升级](https://vpm.zois.me/docs/avatar-pose-library/upgrading/)。

[文档](https://vpm.zois.me/docs/)有中文、英文和日文。

## 开发

| 文件夹 | 内容 |
| --- | --- |
| `packages/` | 每个软件包一个文件夹，版本各自独立 |
| `tools/` | `check.ps1` 运行测试和打包，`migration/` 在升级前检查和备份工程 |
| `website/` | 文档和 VPM 仓库页面 |
| `art/` | 图标源文件 |

测试需要 Windows、PowerShell 7、Unity 2022.3.22f1 和 vrc-get：

~~~powershell
./tools/check.ps1
~~~

## 许可

MIT。APL Next 是 HhotateA 的 [AvatarPoseLibrary](https://github.com/HhotateA/AvatarPoseLibrary) 的分支版本，见 [LICENSE](LICENSE) 和[第三方声明](THIRD_PARTY_NOTICES.md)。