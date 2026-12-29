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

Use PowerShell 7 in the repository root with full history and fetched tags. Keep Unity closed for Full. Use the package ID or its alias from tools/checks. Run tools/test-release.ps1 after changes to the workflow.

### Version policy

- Use Conventional Commits on individual changes. Scope APL changes with apl. Package paths determine inclusion. First-parent merges supply PR links and the commits inside them supply summaries.
- Breaking changes require major and compatibility review. Features require minor. Fixes, performance improvements and reverts suggest patch. Review reverts for their actual impact. Internal refactors, tests, documentation, style, chores, build and CI have no automatic bump.
- Use alpha.1, beta.1 and rc.1 in order when needed. A prerelease uses changes since the last tag. Stable notes include changes since the last stable tag. A higher explicit bump is allowed. Omit build metadata.
- Plan reads local Git history only. Status additionally uses GitHub and checks the recorded release download. Status verifies the local listing. Check the live listing separately after deployment.

### Prepare a release PR

1. Run tools/release.ps1 Plan -Package apl | Format-List *. Inspect Review explicitly, including nonconventional changes. No suggestion means no classified changes. Use -Bump minor or -Prerelease beta on Plan and Prepare as needed.
2. Run tools/release.ps1 Prepare -Package apl on a clean release branch. It updates the manifest, creates the English Markdown file and runs Full. If notes need review, it stops with REVIEW_REQUIRED. Resolve the marked items in English, remove the marker and run tools/check.ps1 Full manually. Do not rerun Prepare over the edited files.
3. Confirm the UTC date, version and user-facing wording. The Markdown body is shared with GitHub. Translations are optional. Run bun run build in website. Commit the manifest and release file together with a signed chore(release) commit. Get approval to push and merge the release PR. Keep versions.json unchanged.

### Publish and list

1. After explicit owner approval for the tag, push and release, check out the exact clean merge on origin/main. Run tools/release.ps1 Publish -Package apl -ApprovePublish. It repeats Full, records the checked artifact in dist, signs and pushes only the package tag, uploads a verified draft asset, publishes it and verifies the anonymous download. Preserve dist until listing finishes.
2. After interruption inspect Status. Retry Publish on the same commit with approval and the original dist files. Restore missing receipts or ZIPs from the verified build. Stop on mismatches. Never replace an asset or move a tag.
3. Create a listing branch at the tagged commit. Run tools/release.ps1 List -Package apl in the same checkout. This verifies the published notes, digest and download before writing versions.json. Run tools/verify-downloads.ps1 and the website build. Review the diff for exactly one new version. Commit and request approval to push and merge a separate listing PR.
4. Verify the public feed from website/listing.json after deployment, then check installation, migration and rollback again from the public listing.
