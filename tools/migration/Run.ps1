#requires -Version 7.2
# Only ever run against a new synthetic project. Offline caches must already exist.
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Unity,[Parameter(Mandatory)][string]$LegacyRepo)
$ErrorActionPreference='Stop'
$q=[IO.Path]::GetFullPath($Root)
$LegacyRepo=(Resolve-Path $LegacyRepo).Path
if(Test-Path -LiteralPath $q){throw '请选择全新目录'}
$id='me.zois.avatar-pose-library'
$o='com.hhotatea.avatar-pose-library'
$e='com.gcnwm.apl-folder-import'
$d="packages/$id"
$pkg="$q/Packages/$o"
Push-Location "$PSScriptRoot/../.."
try{
$src=Get-Content tools/comparison/Run.ps1 -Raw
. ([scriptblock]::Create($src.Substring($src.IndexOf('Add-Type'),$src.IndexOf('Push-Location')-$src.IndexOf('Add-Type'))))
New-Item -ItemType Directory "$q/Assets/Editor","$q/Packages","$q/ProjectSettings"|Out-Null
"m_EditorVersion: 2022.3.22f1"|Set-Content "$q/ProjectSettings/ProjectVersion.txt"
git -C $LegacyRepo show 991d87d:Packages/manifest.json|Set-Content "$q/Packages/manifest.json"
foreach($dep in 'com.vrchat.avatars 3.10.7','nadena.dev.ndmf 1.15.4','nadena.dev.modular-avatar 1.20.1',"$o 1.2.44","$e 1.1.0"){
 $key,$ver=$dep.Split(" ");vrc-get install --offline -p $q -y $key $ver *>> "$q/install.log";if($LASTEXITCODE){throw $key}
}
Get-ChildItem "$pkg/Editor/Analytics/*.cs"|ForEach-Object {(Get-Content $_ -Raw).Replace('[InitializeOnLoad]','').Replace('request.SendWebRequest()', '((UnityWebRequestAsyncOperation)null)')|Set-Content $_ -NoNewline}
$f="$q/Assets/Editor";Copy-Item tools/comparison/Comparison.asmdef $f
(Get-Content tools/comparison/Batch.cs -Raw).Replace('case "create":','case "seed": case "old": case "open": case "edit": case "again": case "back": case "restored": case "late": Comparison.Upgrade(stage); break; case "create":')|Set-Content "$f/Batch.cs"
(Get-Content tools/comparison/Comparison.cs -Raw).Replace('public static class Comparison','public static partial class Comparison')|Set-Content "$f/Comparison.cs"
Copy-Item tools/migration/Exercise.cs $f
$probe=Get-Content "$d/Tests/Editor/InspectorProbe.cs" -Raw
$body=$probe.Substring($probe.IndexOf('        AvatarPoseLibraryEditor inspector;'),$probe.IndexOf('        public static void Measure')-$probe.IndexOf('        AvatarPoseLibraryEditor inspector;')).Replace('AvatarPoseLibraryEditor inspector','Editor inspector')
@"
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
public class MigrationShot : EditorWindow {
$body
public static void Take(GameObject go,string stage){
 var w=CreateInstance<MigrationShot>();
 var target=Instantiate(go);
 try{
 w.inspector=Editor.CreateEditor(target.GetComponent<com.hhotatea.avatar_pose_library.component.AvatarPoseLibrary>());
 w.ShowPopup();w.Save(stage,540,780);
 }finally{DestroyImmediate(w.inspector);w.Close();DestroyImmediate(target);}
}
}
"@|Set-Content "$f/MigrationShot.cs"
Invoke-Comparison $q seed
Invoke-Comparison $q old
tools/migration/Check.ps1 $q|Tee-Object "$q/check.log"
$ErrorActionPreference='Stop'
tools/migration/Snapshot.ps1 -Project $q |Tee-Object "$q/backup.log"
$local=(Resolve-Path $d).Path
if(vrc-get user-package list | Select-String -SimpleMatch $local){throw '本地包已注册，避免修改现有注册'}
vrc-get user-package add $local
if($LASTEXITCODE){throw 'add'}
try {vrc-get install --offline --prerelease -p $q -y $id 2.0.0-alpha.1 *> "$q/swap.log";if($LASTEXITCODE){throw 'install'}}finally{vrc-get user-package remove $local}
function Invoke-Clean($stage){
 try{Invoke-Comparison $q $stage}catch{
 if(!(Select-String -Path "$q/$stage.log" -Pattern 'error CS2001' -Quiet)){throw}
 Move-Item "$q/$stage.log" "$q/$stage-stale.log"
 Invoke-Comparison $q $stage
 }
}
Invoke-Clean open
Copy-Item "$q/Assets/Base.prefab" "$q/Assets/Later.prefab"
Invoke-Comparison $q late
Invoke-Comparison $q edit
Invoke-Comparison $q again
$pkg="$q/Packages/$o"
$scene="$q/Assets/Input/Avatar.unity"
Copy-Item $scene "$q/edited.yaml"
vrc-get remove --offline -p $q -y $id *> "$q/back-install.log"
if($LASTEXITCODE){throw 'remove'}
foreach($dep in "$o 1.2.44","$e 1.1.0"){
 $key,$ver=$dep.Split(" ");vrc-get install --offline -p $q -y $key $ver *>> "$q/back-install.log";if($LASTEXITCODE){throw $key}
}
Get-ChildItem "$pkg/Editor/Analytics/*.cs"|ForEach-Object {(Get-Content $_ -Raw).Replace('[InitializeOnLoad]','').Replace('request.SendWebRequest()', '((UnityWebRequestAsyncOperation)null)')|Set-Content $_ -NoNewline}
if(Test-Path "$q/Library/Bee"){Move-Item "$q/Library/Bee" "$q/back-bee"}
Invoke-Comparison $q back
Copy-Item $scene "$q/back.yaml"
$token=(Get-Content "$q/backup.log").Split(' ')[-1]
tools/migration/Snapshot.ps1 -Project $q -Restore $token -WhatIf *> "$q/whatif.log"
'RESTORE' | pwsh -NoProfile -File tools/migration/Snapshot.ps1 -Project $q -Restore $token *> "$q/restore.log"
if($LASTEXITCODE){throw 'restore'}
Invoke-Comparison $q restored
tools/migration/Verify.ps1 $q |Tee-Object "$q/verified.txt"
}finally{Pop-Location}
