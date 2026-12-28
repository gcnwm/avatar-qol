# APL Next

[中文](README.zh-CN.md)

APL Next creates pose menus for VRChat avatars in Unity. The current version is 2.0.0-alpha.1 and is not released yet.

## Local usage

The following steps apply to projects that do not have the official package installed. Use Unity 2022.3.22f1. First, install VRChat Avatars SDK 3.10.7, NDMF 1.15.4, and Modular Avatar 1.20.1 in a copy of your project. Then, in the Unity Package Manager, choose **Add package from disk** and open `packages/me.zois.avatar-pose-library/package.json`.

Users who installed an older Folder Import version must uninstall it before installing this package. If the project already has the official AvatarPoseLibrary, back up the full project first and check whether other packages depend on it. Do not allow both sets of component scripts to exist at the same time. Keep using the older version until dependency conflicts are resolved. To roll back, close Unity and restore the full backup.

## Upgrading from the official 1.2.44

**Close Unity and keep a complete copy of your project, including Library, before switching packages.** The snapshot script covers Assets, Packages and ProjectSettings only. Keep the original copy untouched until you have verified the upgrade and rollback.

For projects that already have the official package, follow the package-switching process below. Work on a copy of the project first, close Unity, and run the commands from the root of this repository in PowerShell 7. Change the project path to the actual location of your copy. The tools are under tools/migration in the source repository; release ZIPs do not include these tools.

~~~powershell
$project = Read-Host 'Full path to the Unity project copy'
./tools/migration/Check.ps1 -Project $project
./tools/migration/Snapshot.ps1 -Project $project -WhatIf
./tools/migration/Snapshot.ps1 -Project $project
~~~

1. If you see "Cannot upgrade", resolve hard dependencies or duplicate scripts first. For "Action required", check each listed version, script, and assembly one by one. Duplicate scripts can prevent Unity from compiling and block in-package prompts from running. Back up first, then remove manually imported script copies and their meta files while keeping your own scenes and prefabs. Run the check again before continuing.
2. Note the backup ID. The .apl-backups directory inside the project contains full copies of Assets, Packages, and ProjectSettings along with a SHA-256 manifest. Reserve enough disk space for multiple copies of the project, save an offline copy separately, and do not commit or distribute it. Keep external dependencies separately. The tool stops if it encounters directory links.
3. Register this package locally, then install it. Wait for vrc-get to list the official package to be removed. Cancel if the list does not match or if other removals appear.

~~~powershell
$package = (Resolve-Path packages/me.zois.avatar-pose-library).Path
vrc-get user-package add $package
vrc-get install --offline --prerelease -p $project me.zois.avatar-pose-library 2.0.0-alpha.1
~~~

4. Open the project and check components, menus, parameters, and builds. If CS2001 appears, see Troubleshooting below first. The official default icons for libraries, groups, and poses will appear as this package's own icons, and the settings menu text will differ. Intentionally blank icons and custom icons remain unchanged. Simply opening the project does not rewrite references. Editing items such as pose names may change parameter names according to the legacy rules, so update projects for all platforms accordingly.
5. For a full rollback, close Unity and run the commands below. Verify the manifest, then enter RESTORE. The tool backs up the current project again, then replaces all three directories completely and verifies each item. Switching back to the old package alone preserves scene modifications, and re-saving the component in the old version loses the IDs used for Pose Library matching, which may add duplicates in future updates.

~~~powershell
$backup = Read-Host 'Pre-upgrade backup ID'
./tools/migration/Snapshot.ps1 -Project $project -Restore $backup -WhatIf
./tools/migration/Snapshot.ps1 -Project $project -Restore $backup
~~~

### Troubleshooting

If reinstalling official 1.2.44 leaves its Editor scripts unbound or reports that settings could not be loaded, return to the complete pre-switch copy including Library. This was also observed without APL Next. Clearing Bee and ScriptAssemblies did not resolve it in the affected project.

After switching packages or rolling back, if **CS2001** points to a source file in a removed package, wait for import to finish, then close and reopen Unity. If the same error persists, close Unity, move the `Library/Bee` cache directory in the project copy outside the project, and reopen the project so Unity rebuilds the cache. Do not delete `Assets` or `Packages`. If the error continues, restore the pre-upgrade backup. If the path points to a package that is still in use, check that the installation is complete first.

## Creating pose groups from animations

1. Add the AvatarPoseLibrary component to an object under your Avatar and click "Initialize library".
2. Drag folders, animations, FBXs, or expanded clips from the Project window onto the component. Dropping on a group adds to that group. Dropping on the bar below the poses, or on empty space, creates a group for each folder, including its subfolders. To split them, first check "Create a group for each subfolder" in the "+" menu. That menu also creates an empty group or a group from a folder.
3. Click a pose to view its details below the poses. The slider at the bottom right changes the icon size; at the far left it shows a list. You can set the name, before and after animations, loop, playback speed, audio, tracking, and menu target. To use your own icon, turn off "Auto icon" and assign an icon.
4. Click a group name to edit its name, menu, icon, and order. The arrow folds the group; hold Alt to fold or unfold all groups. The "Advanced" page contains options for parameters, Write Defaults, and animation generation. Global toggles for libraries with the same name under the same Avatar are linked, while parameter overrides and target menus are kept separate.

## Organizing and syncing

- Search by group name, pose name, or animation name. Hold Ctrl for multi-select or Shift for range select to batch rename, change speed, or toggle tracking and loop. A line shows where dragged poses will be inserted. Drag onto a group header to move them to the end of that group, or right-click and choose "Move to group". Arrow keys move the selection. Both deletions and edits can be undone.
- Click a group name, then "Sync", select a source folder inside the project, review the differences, and confirm to append. Duplicates within a group are filtered by asset and clip. Different assets with the same name can coexist, and assets can be reused across groups.
- Syncing preserves existing names, order, and settings. Items that are no longer in the source folder are not deleted. Source and missing markers are only for the current check; select the folder again for the next sync.

## Previews

If Unity has not initialized skybox ambient lighting, APL Next updates it before capturing previews and build icons. This can make them less yellow than official 1.2.44.

Click "Generate previews" to process poses within the current search and expanded groups. With several poses selected, only those are processed. Right-click a pose or group to generate just that one. Auto-preview is in the menu on the right of the toolbar and off by default; when enabled, it only processes visible items. Preparing the avatar for the first time may pause the editor for a few seconds, and you can cancel while images are generated one by one.

Switching views and opening details reuse existing images. When you close the Inspector, cancel, or a single image fails, completed images stay in the 128 MiB memory cache. Manual clearing, switching avatars or scenes, deleting the avatar, entering Play mode, and script reloads clear the cache. After a change, APL Next checks whether existing previews are still correct. Outdated ones are marked, and visible ones update by themselves while auto-preview is on. Otherwise click "Generate previews".

Both previews and build-time Auto icons capture images after Modular Avatar processing and before AAO optimization. Previews are 256 pixels, and default build icons are 64 pixels. Animation paths meant only for other avatars are ignored. If a target disappears after processing, hover to view the warning. Compatibility with other stripping plugins such as VRCFury is not yet verified. Exit animation preview and Play mode first. If animation preview is active during a build, existing icons are kept.

## Moving poses to another avatar

In the menu on the right of the toolbar, choose "Save as library", choose one, multiple, or all groups, and save it as a .asset file inside the project. It references the original animations, audio, and icons without copying assets. Select the asset to inspect the number of groups, poses, and missing items.

On the target component, choose "Apply library" in the "+" menu, choose the asset, and review the differences. "Update poses" is selected by default and keeps your existing changes. To use the source version, check the corresponding pose or group info. "Copy to new group" creates a new independent group, while replacing a selected group removes the poses listed in the confirmation. Library-level toggles and menus must be chosen separately when saving and applying.

When assets are missing, you can reassign or skip them. If only avatar-specific paths are missing, you can choose to ignore missing paths after confirming those curves are not needed. Regenerate previews using the target avatar after applying. Press Ctrl+Z if you need to undo.

Drag the bar below the poses to adjust the height. When the number of images exceeds cache capacity, visible and selected items generate first, and the rest generate as you scroll.

## Language, icons, and checks

Choose the interface language at the bottom of the "Advanced" page; it follows Unity by default. Icon size, list height, and auto-preview are saved locally. Menu language in Advanced is saved with the avatar; choosing "Original English" keeps the original English output, and user-defined names are not translated. Merged groups with the same name use the menu language of the first component. Expand presets to see the target state of each toggle. The option to clear the build cache is also in Advanced.

Open Pose details; enabling Auto icon generates icons during build. When disabled, you can assign a custom image. After generating a preview, click "Save preview as icon" and choose a new PNG inside Assets. This action turns off Auto icon. Undoing restores the previous settings while keeping the exported file.

Click "Check" in the header row to view current issues, click a result to locate it, and expand to see missing animation targets. Parameter budget and menu reachability are estimated from the current component; subsequent processing by other plugins may change the result. General notices are shown only here. During a build, APL reports to NDMF only the issues that affect uploading. Parameters with the same name and type can be shared. Enabling "Sync extra parameters" syncs fingers, motion, and playback state, and also syncs pose FX when the FX layer is generated.

## Compatibility

On a synthetic humanoid avatar in Unity 2022.3.22f1, when tested individually with AAO 1.9.26, lilToon 2.4.1, Floor Adjuster 1.1.2, and NDMF Mesh Simplifier 0.3.0, previews match build icons of the same size. Icons are generated before mesh decimation. With lilycalInventory 1.5.2 Prop used alone or combined with AAO, lilToon, and Floor Adjuster, previews match icons of the same size.

In testing with Av3Emulator 3.5.2, when GoGo Loco 1.8.6 and APL are enabled at the same time, the arms follow APL and locomotion stays locked. Tracking and locomotion return once both are turned off. It is recommended to turn off the current pose before switching systems. For VRCFury, only builds with it installed were checked; specific features are not verified.

Median times on a synthetic humanoid avatar without AAO, in milliseconds. Each size was measured in three separate Unity sessions. The build includes NDMF processing and excludes SDK upload. Actual times depend on the avatar and plugins.

| Poses | First preview | Build |
| ---: | ---: | ---: |
| 50 | 86 | 584 |
| 100 | 121 | 771 |
| 200 | 192 | 1,071 |
| 500 | 359 | 2,079 |

After an unexpected exit, APL Next checks the name and GUID of any temporary preview directory before removing it on startup.
Known limitations: actual audio playback, playback speed multiplier, specific VRCFury features, and Quest builds are not verified.

## Logs and diagnostics

Search for `[APL]` in Unity's **Window → General → Console**. By default, only errors and warnings are logged. When troubleshooting timing or caching, turn on **Verbose logging** in **Advanced** in the APL Next Inspector and reproduce the issue. This toggle is saved locally and not with the avatar.

Click **Advanced → Copy diagnostics** to copy plain text to the clipboard. It includes the version, platform, component settings, animation assets, parameters, check results, and the last 50 APL errors and warnings with exceptions (including severity level and stack trace) from the current Unity Editor session. They remain available after recompilation and entering or exiting Play mode, and are cleared when the editor closes. Nothing is automatically saved to a file, connected to the network, or sent.

**Review the contents before sharing.** Avatar names, object hierarchies, poses, groups, animations, file names, and in-project paths are kept verbatim. Only the project root and user directory prefixes are shortened to `<Project>` and `%USERPROFILE%`. Other paths and raw error messages may contain private information; decide for yourself who to share them with.
