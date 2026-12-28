---
name: compatibility
description: Compatibility constraints between APL Next and the official AvatarPoseLibrary 1.2.44, plus licensing, non-destructiveness, and editor code requirements. Use before modifying component fields, serialization, default assets, script .meta files, namespaces, assemblies, preview, build, or logging.
---

# Compatibility constraints

APL Next replaces the official package `com.hhotatea.avatar-pose-library` using `legacyPackages`. Existing user scenes, prefabs, and parameters must continue to work.

## Parameter names

When `parameterOverride` is empty, the parameter name comes from the SHA-256 of the serialized `AvatarPoseData`. The fields, order, types, and default asset references from 1.2.44 all affect it. If a parameter name changes, saved user values and OSC configs will break.

- Do not rename, retype, or reorder existing fields.
- Do not include new fields in the calculation. The calculation entry point is the fixed legacy structure in `ParameterModel`.
- Map default icons to our own icons only during display and build, and keep the original GUID and fileID in serialization.
- After changes, parameter names in comparison tests must match one by one, and build snapshots must be byte-for-byte identical. The only exceptions are the differences that `Test-DressedDelta` and `Compare-Snapshots` in `tools/Checks.psm1` allow.

## Script identity

- Do not change the `.meta` GUID of shipped scripts. The component script is `50a4ff4bbe9d7e94d87e1d2b7eb12833`.
- Keep the `com.hhotatea` namespace, assembly name, and plugin QualifiedName for types carried over from the official package. Third-party plugins rely on them for references and ordering.
- Use `Zois.AvatarPoseLibrary` for our own code, and `Zois.AvatarPoseLibrary.Tests` for tests.
- Every new file and directory in `packages/` must include a `.meta` file.

## Licensing

- Files in the official `Resources/` folder can only be distributed with the official package. Icons, presets, and text copy must be self-made.
- The rest of the official code is MIT, and `LICENSE` in the package keeps `Copyright (c) 2025 HhotateA`.
- The packaging script blocks restricted files using a hash and GUID manifest (`tools/checks/`). Do not bypass it.

## Non-destructiveness

- Preview and build only operate on copies and only destroy objects they created.
- Support Undo and record Prefab Overrides when modifying components.

## Code

- Put Editor code in Editor-only assemblies.
- Do not add telemetry, remote version checks, or other implicit network calls to our own code.
- Keep original names in diagnostics. See the README for sharing reminders.
