param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Root){throw '请使用新目录'}
New-Item -ItemType Directory "$Root/Assets","$Root/ProjectSettings","$Root/Packages/demo","$Root/Packages/official"|Out-Null
'2022.3.22f1'|Set-Content "$Root/ProjectSettings/ProjectVersion.txt"
'{"name":"com.hhotatea.avatar-pose-library","version":"1.2.44"}'|Set-Content "$Root/Packages/official/package.json"
function Expect($result){
    $lines=& "$PSScriptRoot/Check.ps1" $Root
    $lines
    if($lines[-1] -ne $result){throw $result}
}
Expect '可以升级'
'using com.hhotatea.avatar_pose_library.editor;'|Set-Content "$Root/Assets/Dependency.cs"
Expect '需要先处理'
'{"name":"demo","version":"1.0.0","vpmDependencies":{"com.hhotatea.avatar-pose-library":">=1"}}'|Set-Content "$Root/Packages/demo/package.json"
Expect '不能升级'
'class AvatarPoseLibrary {}'|Set-Content "$Root/Assets/Copy.cs"
foreach($file in 'Copy','Dependency'){'guid: 50a4ff4bbe9d7e94d87e1d2b7eb12833'|Set-Content "$Root/Assets/$file.cs.meta"}
$report=Expect '不能升级'
$report
foreach($text in '重复 GUID','重复官方脚本','硬依赖','手动导入'){if(!($report -match $text)){throw $text}}
