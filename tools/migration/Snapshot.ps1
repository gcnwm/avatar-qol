#requires -Version 7.2
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Project,[string]$Restore)
$ErrorActionPreference='Stop'
$root=(Get-Item -LiteralPath $Project).FullName
$parts='Assets','Packages','ProjectSettings'
function Assert-Closed {
    if(Test-Path -LiteralPath "$root/Temp/UnityLockfile"){throw '请关闭工程，确认 UnityLockfile 已释放'}
    if(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {
        $_.CommandLine.Replace('/','\').Contains($root,[StringComparison]::OrdinalIgnoreCase)
    }){throw '请先关闭此工程'}
}
function Assert-Directory($dir) {
    $entry=Get-Item -Force -LiteralPath $dir
    if(!$entry.PSIsContainer -or $entry.LinkType){throw "拒绝链接或非目录 $dir"}
}
function Get-Inventory($dir) {
    foreach($part in $parts){
        Assert-Directory "$dir/$part"
        foreach($file in Get-ChildItem -Force -Recurse -LiteralPath "$dir/$part"){
            if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "拒绝链接 $file"}
            $key=[IO.Path]::GetRelativePath($dir,$file.FullName)
            if($file.PSIsContainer){"DIR  $key"}
            else{"$((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash)  $key"}
        }
    }
}
function Confirm-Inventory($dir,$expected){
    $actual=@(Get-Inventory $dir)
    if(!$actual.Count -or (Compare-Object $expected $actual -CaseSensitive)){throw "清单校验失败 $dir"}
}
Assert-Directory $root
if(!(Test-Path -LiteralPath "$root/ProjectSettings/ProjectVersion.txt")){throw '不是 Unity 工程'}
Assert-Closed
$homeDir="$root/.apl-backups"
if(Test-Path -LiteralPath $homeDir){Assert-Directory $homeDir}
$token=[guid]::NewGuid().ToString('N')
$backup="$homeDir/$token"
if($Restore){
    if($Restore -notmatch '^[a-f0-9]{32}$'){throw '请输入本工程备份编号'}
    $source="$homeDir/$Restore"
    Assert-Directory $source
    $manifest=Get-Content -LiteralPath "$source/SHA256.txt"
    Confirm-Inventory $source $manifest
    Write-Host "将完整替换 $root 下的 $parts，包括移除备份后新增的文件。当前内容将保留到 $backup"
    $manifest|ForEach-Object {Write-Host "恢复 $_"}
}
$current=@(Get-Inventory $root)
if($Restore){$current|ForEach-Object {Write-Host "当前 $_"}}
if(!$PSCmdlet.ShouldProcess($root,"备份 $parts 到 $backup 并按请求恢复 $Restore")){return}
if($Restore -and !(Read-Host "确认覆盖请输入 RESTORE" | Where-Object {$_ -ceq 'RESTORE'})){throw '取消恢复'}
Assert-Closed
[void][IO.Directory]::CreateDirectory($backup)
foreach($part in $parts){Copy-Item -LiteralPath "$root/$part" -Destination $backup -Recurse -Force}
Confirm-Inventory $backup $current
$current|Set-Content -LiteralPath "$backup/SHA256.txt"
Write-Output "已校验备份 $token"
if(!$Restore){return}
$stage="$backup/stage"
$prior="$backup/prior"
foreach($folder in $stage,$prior){[void][IO.Directory]::CreateDirectory($folder)}
foreach($part in $parts){Copy-Item -LiteralPath "$source/$part" -Destination $stage -Recurse -Force}
Confirm-Inventory $stage $manifest
Confirm-Inventory $root $current
Assert-Closed
try{
    foreach($part in $parts){
        [IO.Directory]::Move("$root/$part","$prior/$part")
        [IO.Directory]::Move("$stage/$part","$root/$part")
    }
    Confirm-Inventory $root $manifest
    Write-Output "已恢复并逐项核验 $($manifest.Count) 项"
}catch{
    foreach($part in $parts){
        if(Test-Path -LiteralPath "$prior/$part"){
            if(Test-Path -LiteralPath "$root/$part"){[IO.Directory]::Move("$root/$part","$stage/$part")}
            [IO.Directory]::Move("$prior/$part","$root/$part")
        }
    }
    throw
}
