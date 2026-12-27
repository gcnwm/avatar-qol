#requires -Version 7.2
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][string]$Unity,
    [string]$LegacyRepo = 'E:\AvatarPoseLibrary',
    [string]$LegacyProject
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!(Test-Path "$LegacyRepo/.git")) { throw "Missing reference repository: $LegacyRepo" }
try { git -C $LegacyRepo cat-file -e '991d87d:Packages/com.hhotatea.avatar-pose-library/package.json' }
catch { throw "Missing upstream 991d87d in $LegacyRepo" }
$Root = [IO.Path]::GetFullPath($Root)
if (Test-Path $Root) { throw 'Use a fresh directory' }
$p = "$Root/Standalone"
$old = "$Root/Reference"
$up = 'com.hhotatea.avatar-pose-library'
$id = 'me.zois.avatar-pose-library'
Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
public static class BatchErrorMode {
    [DllImport("kernel32.dll")] public static extern uint GetErrorMode();
    [DllImport("kernel32.dll")] public static extern uint SetErrorMode(uint mode);
}
"@

function Invoke-Comparison($dir, $stage) {
    $log = "$dir/$stage.log"
    $info = [Diagnostics.ProcessStartInfo]::new($Unity)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WindowStyle = 'Hidden'
    foreach ($arg in '-batchmode','-projectPath',$dir,'-logFile',$log,'-executeMethod','Batch.Start','-stage',$stage) {
        $info.ArgumentList.Add($arg)
    }
    # Inherit critical error handling only across this process launch.
    $previous = [BatchErrorMode]::GetErrorMode()
    try {
        [void][BatchErrorMode]::SetErrorMode($previous -bor 0x8003)
        $process = [Diagnostics.Process]::Start($info)
    } finally { [void][BatchErrorMode]::SetErrorMode($previous) }
    $process.WaitForExit()
    Write-Output "$stage PID=$($process.Id) exit=$($process.ExitCode) $log"
    if ($process.ExitCode -or !(Select-String -Path $log -Quiet -SimpleMatch 'Comparison finished compiling=false updating=false') -or
        (Select-String -Path $log -Quiet -Pattern 'error CS|\w+Exception:|GUID .*conflicts|Aborting batchmode|Shader error|Tundra build failed|Scripts have compiler errors')) {
        throw "Inspect $log"
    }
}

Push-Location "$PSScriptRoot/../.."
try {
    foreach ($dir in $p,$old) {
        New-Item -ItemType Directory "$dir/Assets/Editor","$dir/ProjectSettings","$dir/Packages" | Out-Null
        'm_EditorVersion: 2022.3.22f1' | Set-Content "$dir/ProjectSettings/ProjectVersion.txt"
        $m = git -C $LegacyRepo show 991d87d:Packages/manifest.json | ConvertFrom-Json -AsHashtable
        if ($dir -eq $p) {
            $m.dependencies[$id] = "file:$((Resolve-Path "packages/$id").Path.Replace('\','/'))"
            $m.testables = @($id)
        }
        $m | ConvertTo-Json -Depth 6 | Set-Content "$dir/Packages/manifest.json"
        foreach ($dep in 'com.vrchat.avatars 3.10.7','nadena.dev.ndmf 1.15.4','nadena.dev.modular-avatar 1.20.1') {
            $key,$version = $dep.Split(' ')
            vrc-get install --offline -p $dir -y $key $version
        }
        Copy-Item "$PSScriptRoot/*.cs","$PSScriptRoot/Comparison.asmdef" "$dir/Assets/Editor"
    }
    git -C $LegacyRepo archive -o "$old/reference.tar" 991d87d Packages/$up/Runtime Packages/$up/Editor Packages/$up/package.json LICENSE
    tar -xf "$old/reference.tar" -C $old
    Get-ChildItem "$old/Packages/$up/Editor/Analytics/*.cs" | ForEach-Object {
        (Get-Content $_ -Raw).Replace('[InitializeOnLoad]', '').Replace('request.SendWebRequest()', '((UnityWebRequestAsyncOperation)null)') | Set-Content $_
    }
    Copy-Item packages/$id/Editor/Defaults/Labels.asset,packages/$id/Editor/Defaults/Icons "$old/Assets" -Recurse
    Invoke-Comparison $p create
    Copy-Item "$p/Assets/Input" "$old/Assets" -Recurse
    foreach ($mode in 'plain','aao') {
        foreach ($dir in $p,$old) {
            if ($mode -eq 'aao') { vrc-get install --offline -p $dir -y com.anatawa12.avatar-optimizer 1.9.26 }
            Invoke-Comparison $dir $mode
        }
        Invoke-Comparison $p tests
        $run = ([xml](Get-Content "$p/tests.xml" -Raw)).'test-suite'
        Copy-Item "$p/tests.xml" "$p/tests-$mode.xml"
        Copy-Item "$p/tests.log" "$p/tests-$mode.log"
        if ($run.result -ne 'Passed' -or [int]$run.passed -lt 73 -or [int]$run.skipped) { throw "Check tests-$mode.xml" }
        Write-Output "$mode passed $($run.passed) tests"
        foreach ($wd in 'MatchAvatar','OverrideTrue','OverrideFalse') {
            $name = "$wd-$mode.txt"
            if ((Get-FileHash "$p/$name").Hash -ne (Get-FileHash "$old/$name").Hash) {
                throw "Different snapshots for $name in $Root"
            }
            Write-Output "Matched $name"
        }
    }
    if ($LegacyProject) {
        foreach ($asset in 'M0.unity','Base.prefab','Variant.prefab','Later.prefab','Icon.asset','Other.asset','Pose.anim') {
            Copy-Item "$LegacyProject/Assets/$asset","$LegacyProject/Assets/$asset.meta" "$p/Assets"
        }
        Copy-Item "$LegacyProject/names.txt" $p
        Invoke-Comparison $p legacy
        Invoke-Comparison $p ids
        Invoke-Comparison $p reopen
    }
    Invoke-Comparison $p ui
    Invoke-Comparison $p lifecycle
} finally { Pop-Location }
