# APL Next

APL Next builds VRChat pose menus in Unity. Version 2.0.0-alpha.1 is unpublished. Test in a project copy with Unity 2022.3.22f1, VRChat Avatars SDK 3.10.7, NDMF 1.15.4 and Modular Avatar 1.20.1.

## Getting started

Uninstall the old Folder Import extension before installing APL Next. If the official package is installed, follow the upgrade steps below. Otherwise, install the dependencies listed above, then choose **Add package from disk** in Unity Package Manager and select `packages/me.zois.avatar-pose-library/package.json`. Add AvatarPoseLibrary under the avatar, initialize it and drag folders or animation clips onto the Inspector. Drop onto a group to append clips. Sync adds new clips after confirmation and leaves existing entries in place.

Use Ctrl or Shift to select poses, drag to reorder and open a pose to edit tracking, playback and audio. Preview generation may pause Unity. Automatic previews are off by default. The interface language, view, list height and automatic preview preference are local. Advanced settings control the built menu language. Original English preserves the previous menu labels. Choose the interface language at the bottom of the Inspector. Custom names stay unchanged.

Auto icons are generated during the build. Turn this off to assign an image or save a generated preview as a new PNG under Assets. Undo restores the previous assignment and keeps the PNG. Use Check in the title row to locate problems. Advisory messages stay in the Inspector. Only upload errors go to the NDMF report. Parameters of the same name and type can be shared. Sync extra parameters shares finger, action and playback states, plus pose FX when the FX layer is enabled. Parameter estimates may change as other plugins process the avatar. Check NDMF reports before uploading.

Save as library stores references to project assets. Apply library compares groups before updating, copying or replacing them. Review removals and missing references before confirming.

## Upgrading and restoring

Work on a copy of the official 1.2.44 project. Close Unity and run PowerShell 7 from the source repository root. The distribution ZIP does not include these tools.

~~~powershell
$project = Read-Host 'Full path to your Unity project copy'
./tools/migration/Check.ps1 -Project $project
./tools/migration/Snapshot.ps1 -Project $project -WhatIf
./tools/migration/Snapshot.ps1 -Project $project
~~~

Resolve dependencies and duplicate scripts before upgrading. Back up before removing manually imported copies and their .meta files. Never install both component scripts together. Keep the backup ID. The project's `.apl-backups` folder contains Assets, Packages, ProjectSettings and a SHA-256 inventory. Allow space for several copies and keep an offline backup, including external dependencies. The tool stops on directory links.

Register the local package and check the removal list before confirming. Cancel unless only the official package will be removed.

~~~powershell
$package = (Resolve-Path packages/me.zois.avatar-pose-library).Path
vrc-get user-package add $package
vrc-get install --offline --prerelease -p $project me.zois.avatar-pose-library 2.0.0-alpha.1
~~~

Reopen the project and check components, menus, parameters and a build. Default icons and settings menu labels change. Custom and deliberately empty icons stay intact. Opening the project leaves references unchanged. Edits such as renaming poses can change parameter names, so keep platform projects in sync.

To roll back, close Unity. Review the inventory before entering `RESTORE`. The tool backs up the current state, replaces all three directories and verifies the restored files. Reinstalling the old package alone keeps scene edits. Saving in the old version loses library matching IDs and can lead to duplicate entries.

~~~powershell
$backup = Read-Host 'Pre-upgrade backup ID'
./tools/migration/Snapshot.ps1 -Project $project -Restore $backup -WhatIf
./tools/migration/Snapshot.ps1 -Project $project -Restore $backup
~~~

### Troubleshooting

If **CS2001** points to source files in a removed package after an upgrade or rollback, let the import finish and restart Unity. If the same error persists, close Unity, move the project copy's `Library/Bee` cache outside the project and reopen it to rebuild the cache. Keep `Assets` and `Packages` intact. Restore the pre-upgrade backup if the error persists. For paths in a package you still use, check its installation first.

## Compatibility

With Unity 2022.3.22f1, synthetic avatars produced matching previews and same-size build icons with AAO 1.9.26, lilToon 2.4.1, Floor Adjuster 1.1.2 and NDMF Mesh Simplifier 0.3.0 in separate tests. Capture precedes mesh simplification. A lilycalInventory 1.5.2 Prop also matched alone and with AAO, lilToon and Floor Adjuster.

In Av3Emulator 3.5.2, enabling GoGo Loco 1.8.6 and APL together left APL controlling the arms and locomotion locked. Turning both off restored tracking and movement. Turn off the current pose before switching systems. With VRCFury installed, only the build was checked. Its features remain unverified.

Generating 10, 85, 500 and 1,000 previews on the synthetic avatar took about 0.43, 0.83, 2.74 and 5.06 seconds on the baseline, or 0.80, 1.14, 3.14 and 5.54 seconds with AAO installed. After an interrupted preview, cleanup checks both the recorded directory name and asset GUID.
Known limitations include unverified audible playback, playback rate, VRCFury features and Quest builds.

## Logs and diagnostics

Search for `[APL]` in **Window → General → Console** in Unity. Errors and warnings appear by default. For timing and cache details, enable **Verbose logging** under **Advanced** in the APL Next Inspector and reproduce the issue. This preference stays on your machine.

**Advanced → Copy diagnostics** copies plain text to the clipboard. It includes versions, platform, component settings, animation references, parameters, check results and up to 50 recent APL errors and exception warnings with severity and stack traces. This history survives recompilation and Play Mode changes until you close the editor. It does not save a file, connect to a network or send a report.

**Review before sharing.** Avatar, hierarchy, pose, group, animation and file names and project-relative paths remain intact. Only the project and user directory prefixes are shortened to `<Project>` and `%USERPROFILE%`. Other paths and error text may contain private information. You choose who receives it.
