param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Root){throw 'Use a new directory'}
New-Item -ItemType Directory "$Root/Assets","$Root/ProjectSettings","$Root/Packages/demo","$Root/Packages/official"|Out-Null
'2022.3.22f1'|Set-Content "$Root/ProjectSettings/ProjectVersion.txt"
'{"name":"com.hhotatea.avatar-pose-library","version":"1.2.44"}'|Set-Content "$Root/Packages/official/package.json"
function Expect($result){
    $lines=& "$PSScriptRoot/Check.ps1" $Root
    $lines
    if($lines[-1] -ne $result){throw $result}
}
Expect 'Ready to upgrade'
'using com.hhotatea.avatar_pose_library.editor;'|Set-Content "$Root/Assets/Dependency.cs"
Expect 'Action required'
'{"name":"demo","version":"1.0.0","vpmDependencies":{"com.hhotatea.avatar-pose-library":">=1"}}'|Set-Content "$Root/Packages/demo/package.json"
Expect 'Cannot upgrade'
'class AvatarPoseLibrary {}'|Set-Content "$Root/Assets/Copy.cs"
foreach($file in 'Copy','Dependency'){'guid: 50a4ff4bbe9d7e94d87e1d2b7eb12833'|Set-Content "$Root/Assets/$file.cs.meta"}
$report=Expect 'Cannot upgrade'
$report
foreach($text in 'Duplicate GUID','duplicate official script','hard dependency','manually imported'){if(!($report -match $text)){throw $text}}
