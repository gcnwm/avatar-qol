---
name: release
description: Package and release VPM packages in this repository. Use when generating ZIPs or the VPM index, changing version numbers or versions.json, preparing a release, or verifying installation and rollback.
---

# Packaging and release

## Packaging

`tools/check.ps1 Build` only packages, while `Full` runs all tests as well; see [testing](../testing/SKILL.md). Packaging writes ZIPs and the index to `dist/` without publishing. Packaging checks licenses, GUIDs, restricted assets, and versions. Already-released versions cannot be built again: `Build` stops, and `Full` runs the checks without writing a ZIP.

## Versions

- Each package is versioned independently with the tag `<package-short-name>-v<version>`. The package short name comes from `tagPrefix` in `tools/checks/<package-name>.json`.
- `versions.json` records released versions per package. Never overwrite the URL or SHA-256 of an existing version. Release a new version to fix issues.
- Mark pre-releases only as prerelease, never as stable.
- The feed ID is `me.zois.vpm`, and the index URL is `https://vpm.zois.me/index.json`.

## Before release

1. Run the pre-release test tier; see [testing](../testing/SKILL.md).
2. In an isolated project, use vrc-get to verify fresh installation, migration from the official package, reinstallation, and rollback. No separate ALCOM test is needed since it is based on vrc-get.
3. After restoring the backup, verify that the lockfile matches the original.
4. Do not release if data loss, license, build, or rollback issues remain unresolved.

## Release

Get owner approval before doing the following. Tests and packaging run locally; Vercel only builds the site.

1. Add website/content/changelog/<package>/<version>.yaml with the UTC date and Markdown in every language. Run bun run build in website to validate the export.
2. Set the new version in `package.json` and run `tools/check.ps1 Full`. Copy the entry of the new version from `dist/index.json` to `versions.json`, and commit it without pushing.
3. Create the signed tag, push the tag only, and create the GitHub Release with the verified ZIP.
4. Run `tools/verify-downloads.ps1`. It downloads each released ZIP anonymously and checks its SHA-256.
5. Check that `https://vpm.zois.me/index.json` lists the new version. Vercel builds the site from `main`, so push `versions.json` only after the ZIP is online.
6. Verify installation and rollback again from the public listing.
