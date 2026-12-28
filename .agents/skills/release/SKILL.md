---
name: release
description: 打包和发布本仓库的 VPM 包。生成 ZIP 或 VPM 索引、修改版本号或 versions.json、准备 Release、验证安装与回退时使用。
---

# 打包与发布

## 打包

`tools/check.ps1 Build` 只打包，`Full` 会连同全部测试一起做，见 [testing](../testing/SKILL.md)。打包把 ZIP 和索引写到 `dist/`，不发布。打包时会检查许可、GUID、受限资源和版本，已发布的版本不能重复构建。

## 版本

- 每个包独立编号，标签为 `<包短名>-v<版本>`。包短名取自 `tools/checks/<包名>.json` 的 `tagPrefix`。
- `versions.json` 按包记录已发布版本。已有版本的 URL 和 SHA-256 不改写，要修就发新版本。
- 预发行版只标 prerelease，不标为稳定版。
- 订阅 ID 是 `me.zois.vpm`，索引地址是 `https://vpm.zois.me/index.json`。

## 发布前

1. 跑完发布前那一档测试，见 [testing](../testing/SKILL.md)。
2. 在隔离工程用 vrc-get 验证新装、从官方包迁移、重复安装和回退。不用单独测 ALCOM，它基于 vrc-get。
3. 恢复备份后，核对锁文件与原来一致。
4. 数据丢失、许可、构建或回退问题没解决，就不发布。

## 发布

先征得所有者同意，再做下面的事：

1. 签名提交和标签。
2. 上传已验收的 ZIP，更新索引。
3. 匿名下载，核对 SHA-256，再验证一次安装和回退。
