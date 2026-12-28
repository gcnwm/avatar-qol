#requires -Version 7.2
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Project,[string]$Restore)
$ErrorActionPreference='Stop'
$root=(Get-Item -LiteralPath $Project).FullName
$parts='Assets','Packages','ProjectSettings'
function Assert-Closed {
    if(Test-Path -LiteralPath "$root/Temp/UnityLockfile"){throw 'Close the project and check that UnityLockfile has been released.'}
    if(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {
        $_.CommandLine.Replace('/','\').Contains($root,[StringComparison]::OrdinalIgnoreCase)
    }){throw 'Close this project first.'}
}
function Assert-Directory($dir) {
    $entry=Get-Item -Force -LiteralPath $dir
    if(!$entry.PSIsContainer -or $entry.LinkType){throw "Expected a directory without links at $dir"}
}
function Get-Inventory($dir) {
    foreach($part in $parts){
        Assert-Directory "$dir/$part"
        foreach($file in Get-ChildItem -Force -Recurse -LiteralPath "$dir/$part"){
            if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Cannot back up a link at $file"}
            $key=[IO.Path]::GetRelativePath($dir,$file.FullName)
            if($file.PSIsContainer){"DIR  $key"}
            else{"$((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash)  $key"}
        }
    }
}
function Confirm-Inventory($dir,$expected){
    $actual=@(Get-Inventory $dir)
    if(!$actual.Count -or (Compare-Object $expected $actual -CaseSensitive)){throw "Inventory verification failed for $dir"}
}
Assert-Directory $root
if(!(Test-Path -LiteralPath "$root/ProjectSettings/ProjectVersion.txt")){throw 'Select a Unity project'}
Assert-Closed
$homeDir="$root/.apl-backups"
if(Test-Path -LiteralPath $homeDir){Assert-Directory $homeDir}
$token=[guid]::NewGuid().ToString('N')
$backup="$homeDir/$token"
if($Restore){
    if($Restore -notmatch '^[a-f0-9]{32}$'){throw 'Enter a backup ID for this project'}
    $source="$homeDir/$Restore"
    Assert-Directory $source
    $manifest=Get-Content -LiteralPath "$source/SHA256.txt"
    Confirm-Inventory $source $manifest
    Write-Host "Restoring $parts under $root removes files added since the backup. Current contents will be saved to $backup"
    $manifest|ForEach-Object {Write-Host "Restore $_"}
}
$current=@(Get-Inventory $root)
if($Restore){$current|ForEach-Object {Write-Host "Current $_"}}
if(!$PSCmdlet.ShouldProcess($root,"Back up $parts to $backup and restore $Restore if requested")){return}
if($Restore -and !(Read-Host "Type RESTORE to confirm replacement" | Where-Object {$_ -ceq 'RESTORE'})){throw 'Restore cancelled'}
Assert-Closed
[void][IO.Directory]::CreateDirectory($backup)
foreach($part in $parts){Copy-Item -LiteralPath "$root/$part" -Destination $backup -Recurse -Force}
Confirm-Inventory $backup $current
$current|Set-Content -LiteralPath "$backup/SHA256.txt"
Write-Output "Verified backup $token"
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
    Write-Output "Restored and verified $($manifest.Count) entries"
}catch{
    foreach($part in $parts){
        if(Test-Path -LiteralPath "$prior/$part"){
            if(Test-Path -LiteralPath "$root/$part"){[IO.Directory]::Move("$root/$part","$stage/$part")}
            [IO.Directory]::Move("$prior/$part","$root/$part")
        }
    }
    throw
}
