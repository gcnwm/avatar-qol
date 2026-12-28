# avatar-qol

[中文](README.zh-CN.md)

Unity editor tools for VRChat avatars, distributed through VPM.

| Package | What it does |
| --- | --- |
| [APL Next](https://vpm.zois.me/docs/avatar-pose-library/) | Builds pose menus from your animations and shows every pose on your own avatar |

## Installing

Add this repository to ALCOM or VCC, then install the package:

~~~text
https://vpm.zois.me/index.json
~~~

If your project has the official AvatarPoseLibrary, read [Upgrading from 1.2.44](https://vpm.zois.me/docs/avatar-pose-library/upgrading/) first.

The [documentation](https://vpm.zois.me/docs/) is available in English, Chinese and Japanese.

## Developing

| Folder | Content |
| --- | --- |
| `packages/` | One folder per package, each with its own version |
| `tools/` | `check.ps1` runs tests and packaging; `migration/` checks and backs up projects before an upgrade |
| `website/` | The documentation and the VPM listing |
| `art/` | Sources of the icons |

Tests need Windows, PowerShell 7, Unity 2022.3.22f1 and vrc-get:

~~~powershell
./tools/check.ps1
~~~

## License

MIT. APL Next is a fork of [AvatarPoseLibrary](https://github.com/HhotateA/AvatarPoseLibrary) by HhotateA. See [LICENSE](LICENSE) and [third-party notices](THIRD_PARTY_NOTICES.md).