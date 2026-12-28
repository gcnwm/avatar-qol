# AGENTS.md

A set of Unity editor tools for VRChat avatars, distributed through VPM. Each package lives in `packages/<package-name>/` with its own version. Currently, only APL Next (`me.zois.avatar-pose-library`) is included. See [README](README.md) for usage.

This file only covers direction and key notes. Put details in the corresponding skill or doc, check git log for progress, and do not append to this file.

## Direction

- **Reuse everything you can.** Extract anything reusable into shared modules, including UI components, editor tools, and test scripts. Check what already exists before writing new code.
- **Check before writing.** Use the actual installed source code in the project as the source of truth for Unity, VRChat SDK, NDMF, and MA APIs. Never guess just to make it compile.

## Non-negotiable constraints

See [compatibility](.agents/skills/compatibility/SKILL.md) for reasons and practices.

- Keep parameter names identical to the official package 1.2.44.
- Keep GUIDs, namespaces, and assembly names of released scripts unchanged.
- Do not include files from the official package's `Resources/` in this repository, and keep HhotateA's MIT copyright notice.
- Preview and build only operate on copies; never modify the user's scenes, prefabs, or assets.
- Own code must not access the network or add telemetry.
- Never rewrite URLs or SHA-256 hashes of released versions.
- Do not use real avatar projects for testing, and do not commit purchased assets.

## Lookup by task

Run `bunx skills install` once after cloning. It restores the skills from other projects listed in `skills-lock.json`.

| Task | See |
|---|---|
| Modify components, serialization, assets, preview, or build | [compatibility](.agents/skills/compatibility/SKILL.md) |
| Run tests or verify changes | [testing](.agents/skills/testing/SKILL.md) |
| Package or release | [release](.agents/skills/release/SKILL.md) |
| Write docs or change the site | [fumadocs](.agents/skills/fumadocs/SKILL.md), [website](website/README.md) |
| Write NDMF plugins and passes | [ndmf-plugin-builder](.agents/skills/ndmf-plugin-builder/SKILL.md) |
| Manage VPM dependencies | [vrc-get](.agents/skills/vrc-get/SKILL.md) |

## Git

- Write commit messages in imperative English, and do one thing per commit.
- Commits and tags must be signed. If signing fails, stop and tell the owner; do not disable signing or switch signing methods.
- Get the owner's approval before pushing, merging, tagging, or releasing. Never force-push or rewrite pushed history.
- Do not submit issues, PRs, or comments to the upstream HhotateA/AvatarPoseLibrary repository.

When done, state what you changed, what you verified, and what you did not verify. Explicitly note if you did not run it in Unity.
