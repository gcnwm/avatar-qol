#requires -Version 7.2
param([Parameter(Mandatory)][string]$Project)
$ErrorActionPreference='Stop'
$root=(Get-Item -LiteralPath $Project).FullName
if(!(Test-Path -LiteralPath "$root/ProjectSettings/ProjectVersion.txt")){throw 'Select a Unity project directory'}
$official='com.hhotatea.avatar-pose-library'
$next='me.zois.avatar-pose-library'
$level=0
function Report($severity,$reason){
    $script:level=[Math]::Max($script:level,$severity)
    Write-Output $reason
}
if((Test-Path -LiteralPath "$root/Temp/UnityLockfile") -or (Get-CimInstance Win32_Process -Filter "Name='Unity.exe'"|Where-Object {
    $_.CommandLine.Replace('/','\').Contains($root,[StringComparison]::OrdinalIgnoreCase)
})){Report 1 "$root is open. Close Unity first."}
$packages=@{}
foreach($dir in Get-ChildItem -Directory -LiteralPath "$root/Packages"){
    $path=Join-Path $dir.FullName package.json
    if(!(Test-Path -LiteralPath $path)){continue}
    $meta=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json -AsHashtable
    $packages[$meta.name]=$meta.version
    if($meta.name -in $official,$next){Report 0 "$path $($meta.version)";continue}
    if($meta.vpmDependencies.$official -or $meta.dependencies.$official){
        Report 2 "$path has a hard dependency on the official package. Update or remove $($meta.name)"
    }
}
if($packages[$next] -and ($packages[$official])){Report 2 'Both packages are installed. Restore your backup and retry the upgrade.'}
if(!$packages[$next] -and $packages[$official] -ne '1.2.44'){Report 1 'Official 1.2.44 was not found. Check Packages and the installation method.'}
$seen=@{}
foreach($file in Get-ChildItem -Recurse -File -LiteralPath "$root/Assets","$root/Packages"){
    $path=$file.FullName
    if($file.Extension -eq '.meta'){
        $m=Select-String -LiteralPath $path -Pattern '^guid:\s*(\w{32})'|Select-Object -First 1
        if(!$m){continue}
        $guid=$m.Matches[0].Groups[1].Value
        if($seen[$guid]){Report 2 "Duplicate GUID $guid $path and $($seen[$guid]). Remove the duplicate first."}
        $seen[$guid]=$path
        if($guid -eq '50a4ff4bbe9d7e94d87e1d2b7eb12833' -and $path.StartsWith("$root\Assets\")){Report 2 "$path manually imported component. Back up and remove the duplicate script."}
    }
    if($file.Extension -notin '.cs','.asmdef','.asmref'){continue}
    if($path.StartsWith("$root\Packages\") -and [IO.Path]::GetRelativePath("$root/Packages",$path).Split('\')[0] -in $official,$next){continue}
    $code=Get-Content -Raw -LiteralPath $path
    if($code -match 'class\s+AvatarPoseLibrary\b|class\s+DataConvertPlugin\b'){Report 2 "$path possible duplicate official script. Verify and remove the copy."}
    elseif($code -match 'com\.hhotatea\.avatar[_-]pose[_-]library|AnimPosePlay_'){Report 1 "$path uses the original API. Check compilation and build order in a project copy."}
}
Write-Output @('Ready to upgrade','Action required','Cannot upgrade')[$level]
