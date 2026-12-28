#requires -Version 7.2
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot/Packaging.ps1"
. "$PSScriptRoot/OfficialRanges.ps1"
$next = 'me.zois.avatar-pose-library'
$official = 'com.hhotatea.avatar-pose-library'
$packageDir = (Resolve-Path "$PSScriptRoot/../packages/$next").Path
$aao = 'com.anatawa12.avatar-optimizer'
$versions = [ordered]@{
    'com.vrchat.avatars' = '3.10.7'
    'nadena.dev.ndmf' = '1.15.4'
    'nadena.dev.modular-avatar' = '1.20.1'
    $aao = '1.9.26'
}

function Get-ReferenceZip {
    $cache = "$PSScriptRoot/cache"
    [void][IO.Directory]::CreateDirectory($cache)
    $file = "$cache/1.2.44.zip"
    $hash = '66C43F4B322B7C589C040227CD603B4B7435CAE6767C666C576D3AC4304BD843'
    if (!(Test-Path -LiteralPath $file)) {
        $url = "https://github.com/HhotateA/AvatarPoseLibrary/releases/download/1.2.44/$official-1.2.44.zip"
        $temp = "$file.$([guid]::NewGuid()).part"
        try {
            Invoke-WebRequest $url -OutFile $temp
            if ((Get-FileHash $temp).Hash -ne $hash) { throw "Invalid download $url" }
            Move-Item -LiteralPath $temp $file
        } finally { if (Test-Path $temp) { Remove-Item -LiteralPath $temp } }
    }
    if ((Get-FileHash $file).Hash -ne $hash) { throw "Invalid SHA256, inspect $file" }
    $file
}

function Invoke-Vpm($dir, [string[]]$arguments) {
    $log = "$dir/vpm.log"
    "vrc-get $arguments" | Add-Content $log
    $PSNativeCommandUseErrorActionPreference = $false
    $messages = @(vrc-get @arguments 2>&1)
    $code = $LASTEXITCODE
    $messages | Add-Content $log
    if ($code -eq 1 -and $arguments[0] -eq 'upgrade' -and
        ($messages -join [Environment]::NewLine).Trim() -ceq 'nothing to do') {
        Write-Host "No upgrade available for $($arguments[-1])"
        return
    }
    if ($code) { throw "vrc-get exited with $code, see $log" }
}

function Install-Dependency($dir, $key) {
    Invoke-Vpm $dir @('install','--offline','-p',$dir,'-y',$key,$versions[$key])
    $installed = Get-Content "$dir/Packages/$key/package.json" -Raw | ConvertFrom-Json
    if ($installed.version -ne $versions[$key]) { throw "Unexpected $key $($installed.version)" }
}

function Disable-Analytics($dir) {
    foreach ($file in Get-ChildItem "$dir/Packages/$official/Editor/Analytics/*.cs") {
        (Get-Content $file -Raw).Replace('[InitializeOnLoad]', '').Replace('request.SendWebRequest()', '((UnityWebRequestAsyncOperation)null)') |
            Set-Content $file -NoNewline
    }
}

function New-TestProject($dir, $kind = 'next', $copyFrom) {
    New-Item -ItemType Directory "$dir/Assets/Editor","$dir/ProjectSettings","$dir/Packages" | Out-Null
    'm_EditorVersion: 2022.3.22f1' | Set-Content "$dir/ProjectSettings/ProjectVersion.txt"
    if ($copyFrom) {
        Copy-Item "$copyFrom/Packages/*" "$dir/Packages" -Recurse
    } else {
        Copy-Item "$PSScriptRoot/manifest.json" "$dir/Packages"
        foreach ($key in $versions.Keys) { if ($key -ne $aao) { Install-Dependency $dir $key } }
    }
    $path = "$dir/Packages/manifest.json"
    $manifest = Get-Content $path -Raw | ConvertFrom-Json -AsHashtable
    if ($kind -eq 'next') {
        $manifest.dependencies[$next] = "file:$($packageDir.Replace('\','/'))"
        $manifest.testables = @($next)
    } else {
        $manifest.dependencies.Remove($next)
        $manifest.Remove('testables')
        if ($kind -eq 'reference') {
            [IO.Compression.ZipFile]::ExtractToDirectory((Get-ReferenceZip), "$dir/Packages/$official")
            Disable-Analytics $dir
            Copy-Item "$packageDir/Editor/Defaults/Labels.asset","$packageDir/Editor/Defaults/Icons" "$dir/Assets" -Recurse
        }
    }
    $manifest | ConvertTo-Json -Depth 8 | Set-Content $path
    Copy-Item "$PSScriptRoot/comparison/*.cs","$PSScriptRoot/comparison/Comparison.asmdef" "$dir/Assets/Editor"
    if ($kind -eq 'migration') { Copy-Item "$PSScriptRoot/migration/*.cs" "$dir/Assets/Editor" }
}

Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
public static class BatchErrorMode {
    [DllImport("kernel32.dll")] public static extern uint GetErrorMode();
    [DllImport("kernel32.dll")] public static extern uint SetErrorMode(uint mode);
}
"@

function Invoke-UnityStage($dir, $stage, $label = $stage) {
    $log = "$dir/$label.log"
    $info = [Diagnostics.ProcessStartInfo]::new($unityPath)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WindowStyle = 'Hidden'
    foreach ($arg in '-batchmode','-projectPath',$dir,'-logFile',$log,'-executeMethod','Batch.Start','-stage',$stage) {
        $info.ArgumentList.Add($arg)
    }
    # Inherit critical error handling only across this process launch.
    if (Get-Process Unity -ErrorAction Ignore) { Write-Host 'Waiting for Unity to exit...' }
    while (Get-Process Unity -ErrorAction Ignore) { Start-Sleep 5 }
    $previous = [BatchErrorMode]::GetErrorMode()
    try {
        [void][BatchErrorMode]::SetErrorMode($previous -bor 0x8003)
        $process = [Diagnostics.Process]::Start($info)
    } finally { [void][BatchErrorMode]::SetErrorMode($previous) }
    $overlap = $false
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!$process.WaitForExit(1000)) {
        if ($timer.Elapsed.TotalSeconds -ge $timeoutSeconds) {
            if (!$process.HasExited) { $process.Kill() }
            $process.WaitForExit()
            throw "Unity PID=$($process.Id) exceeded $timeoutSeconds seconds in $stage. Inspect $log"
        }
        if ($stage -eq 'measure' -and (Get-Process Unity -ErrorAction Ignore | Where-Object Id -ne $process.Id)) { $overlap = $true }
    }
    if ($overlap) { throw 'Concurrent Unity detected, discarding timing' }
    Write-Host "$stage PID=$($process.Id) exit=$($process.ExitCode) $log"
    $errors = Select-String -Path $log -Context 1,0 -Pattern 'error CS|\w+Exception:|GUID .*conflicts|Aborting batchmode|Shader error|Tundra build failed|Scripts have compiler errors'
    foreach ($hit in $errors) {
        if ($hit.Context.PreContext -eq 'warn: Unity.AspNetCore.NamedPipeSupport.NamedPipeServer[0]' -and
            $hit.Line.Trim() -eq 'Exception occured while accepting client connection: System.IO.IOException: The pipe is being closed.') {
            Write-Warning "Unity named pipe closed during startup, see $log"
            continue
        }
        throw "Inspect $log line $($hit.LineNumber)"
    }
    if ($process.ExitCode -or !(Select-String -Path $log -Quiet -SimpleMatch 'Comparison finished compiling=false updating=false')) {
        throw "Inspect $log"
    }
}
function Read-TestResults($xml, $list) {
    $suite = ([xml](Get-Content $xml -Raw)).'test-suite'
    $assembly = $suite.SelectSingleNode("./test-suite[@name='com.hhotatea.avatar-pose-library.Tests.Editor.dll']")
    $cases = @($assembly.SelectNodes('.//test-case'))
    $expected = @(Get-Content $list)
    if (!$cases.Count -or $suite.result -ne 'Passed' -or [int]$suite.skipped -or
        $cases.Count -ne [int]$assembly.testcasecount -or $cases.Count -ne [int]$suite.passed -or
        ($cases | Where-Object result -ne Passed) -or
        (Compare-Object $expected $cases.fullname -CaseSensitive)) { throw "Incomplete or failed tests in $xml" }
    Write-Host "Verified $($cases.Count) tests, no skips"
}

function Invoke-Tests($dir, $mode) {
    foreach ($file in 'tests.xml','discovered.txt') {
        if (Test-Path "$dir/$file") { Move-Item "$dir/$file" "$dir/previous-$file" -Force }
    }
    Invoke-UnityStage $dir tests "tests-$mode"
    Move-Item "$dir/tests.xml" "$dir/tests-$mode.xml" -Force
    Move-Item "$dir/discovered.txt" "$dir/discovered-$mode.txt" -Force
    Read-TestResults "$dir/tests-$mode.xml" "$dir/discovered-$mode.txt"
}

function Invoke-Timing($dir, $sizes) {
    New-TestProject $dir
    foreach ($size in $sizes) {
        $size | Set-Content "$dir/size.txt"
        $rows = foreach ($i in 1..3) {
            $label = "measure-$size-$i"
            Invoke-UnityStage $dir measure $label
            Move-Item "$dir/sample.json" "$dir/$label.json"
            $row = Get-Content "$dir/$label.json" -Raw | ConvertFrom-Json
            if ($row.count -ne $size -or $row.previewMs -le 0 -or $row.buildMs -le 0) { throw $label }
            $row
        }
        $preview = ($rows.previewMs | Sort-Object)[1]
        $build = ($rows.buildMs | Sort-Object)[1]
        "$size median preview=$preview ms build=$build ms" | Tee-Object "$dir/medians.txt" -Append
    }
}

function Compare-Snapshots($dir, $ref, $mode) {
    foreach ($wd in 'MatchAvatar','OverrideTrue','OverrideFalse') {
        $name = "$wd-$mode.txt"
        $hash = (Get-FileHash "$dir/$name").Hash
        if ($hash -ne (Get-FileHash "$ref/$name").Hash) {
            if ($mode -ne 'plain') { throw "Snapshot mismatch $name" }
            $original = Get-Content "$ref/$name" -Raw
            if ((Convert-OfficialRanges $original $name) -cne (Get-Content "$dir/$name" -Raw)) {
                throw "Snapshot mismatch $name"
            }
            "$name differs only by official zero Y/Z duration marker pairs" | Tee-Object "$dir/snapshots.log" -Append
            continue
        }
        "Matched $name $hash" | Tee-Object "$dir/snapshots.log" -Append
    }
}

function Test-DressedDelta($dir, $ref, $case) {
    $file = "dressed-$case.txt.normalized.txt"
    $original = Get-Content "$ref/$file"
    $actual = Get-Content "$dir/$file"
    $delta = "$dir/delta-$case.txt"
    $labels = [Collections.Generic.List[string]]::new()
    $markers = 0
    $swaps = @{ Other = 0; Paint = 0 }
    $j = 0
    for ($i = 0; $i -lt $original.Count; $i++) {
        $line = $original[$i]
        # The official build drops the poses' material swap. APL Next keeps it
        # in the four poses and restores the original material in Reset.
        while ($line -cne $actual[$j] -and
            $actual[$j] -cmatch '^\s+object \S*Proxy\S* \| MeshRenderer m_Materials\.Array\.data\[0\] 0=(Other|Paint)$') {
            $swaps[$Matches[1]]++
            "+$($actual[$j])" | Add-Content $delta
            $j++
        }
        if ($line -cmatch '^(menu /Dressed/Settings.*?) ((?:SubMenu|Toggle|RadialPuppet) .*?) 128x128 (.*)$') {
            $labels.Add($Matches[1])
            $expected = $Matches[2] + ' 256x256 ' + $Matches[3]
            if ($actual[$j] -cnotmatch '^(menu /Dressed/Pose options.*?) ((?:SubMenu|Toggle|RadialPuppet) .*)$' -or
                $Matches[2] -cne $expected) { return $false }
            $labels.Add($Matches[1])
            "-$line","+$( $actual[$j] )" | Add-Content $delta
        } elseif ($line -cne $actual[$j]) { return $false }
        $j++
        # Unity expands the official SetCurve duration marker to XYZ. APL Next
        # writes X only. Require both extra tracks to duplicate X exactly.
        if ($case -ne 'aao' -and $line -cmatch '^(\s+curve FakeAnimationKey \| Transform m_LocalPosition\.)x( ClampForever/ClampForever 0=0/[^;]+;[\d.]+=0/[^;]+)$') {
            foreach ($axis in 'y','z') {
                $i++
                if ($original[$i] -cne ($Matches[1] + $axis + $Matches[2])) { return $false }
                "-$($original[$i])" | Add-Content $delta
            }
            $markers++
        }
    }
    $names = [Text.Encoding]::UTF8.GetBytes(($labels -join [char]10))
    $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($names))
    $posed = $case -notin 'icons','yaw'
    return $j -eq $actual.Count -and $swaps.Other -eq $(if ($posed) { 4 } else { 0 }) -and
        $swaps.Paint -eq [int]$posed -and $markers -eq $(if ($case -eq 'aao') { 0 } elseif ($case -in 'icons','yaw') { 49 } else { 33 }) -and
        $labels.Count -eq 26 -and $digest -eq 'DE445A59E6D35E7498F9B2BF90917320672AE4B98FA1C86188C200F482D084E8'
}

function Compare-Dressed($dir, $ref) {
    foreach ($icon in @("icon-icons-P0.png","icon-icons-P1.png","icon-icons-P2.png","icon-icons-P3.png","icon-yaw-P0.png","icon-yaw-P1.png","icon-yaw-P2.png","icon-yaw-P3.png")) {
        $hash = (Get-FileHash "$dir/$icon").Hash
        if ($hash -ne (Get-FileHash "$ref/$icon").Hash) { throw "Dressed icon mismatch $icon" }
        "$icon identical 64x64 PNG $hash" | Add-Content "$dir/dressed-comparison.log"
    }
    $failed = @()
    foreach ($case in 'match','on','off','cache-first','cache-second','rename','aao','icons','yaw') {
        $hashes = foreach ($project in $dir,$ref) {
            $path = "$project/dressed-$case.txt"
            # MA appends a new random UUID to relocated bones on each build.
            $text = (Get-Content $path -Raw) -creplace '\$[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}', '$ID'
            $text | Set-Content "$path.normalized.txt" -NoNewline
            (Get-FileHash "$path.normalized.txt").Hash
        }
        if (!(Test-DressedDelta $dir $ref $case)) { $failed += $case }
        else { Write-Host "$case verified expected menu, duration marker and material swap differences. See delta-$case.txt" }
        "$case Next=$($hashes[0]) Reference=$($hashes[1])" | Add-Content "$dir/dressed-comparison.log"
    }
    if ($failed) { throw "Dressed differences: $failed" }
}

function Invoke-Matrix($root, $source, $upgrade = @()) {
    $dir = "$root/Next"
    $ref = "$root/Reference"
    New-TestProject $dir next $source
    New-TestProject $ref reference $source
    foreach ($project in $dir,$ref) {
        foreach ($key in $upgrade) {
            if ($key -ne $aao) { Invoke-Vpm $project @('upgrade','-p',$project,'-y',$key) }
        }
    }
    Invoke-UnityStage $dir create
    Copy-Item "$dir/Assets/Input","$dir/Assets/DressedInput" "$ref/Assets" -Recurse
    foreach ($mode in 'plain','aao') {
        foreach ($project in $dir,$ref) {
            if ($mode -eq 'aao') {
                if ($aao -in $upgrade) { Invoke-Vpm $project @('install','-p',$project,'-y',$aao) }
                else { Install-Dependency $project $aao }
            }
            Copy-Item "$project/Packages/vpm-manifest.json" "$project/locked-$mode.json"
            Invoke-UnityStage $project $mode
        }
        Invoke-Tests $dir $mode
        Compare-Snapshots $dir $ref $mode
    }
    foreach ($project in $dir,$ref) { Invoke-UnityStage $project dressed }
    Compare-Dressed $dir $ref
    Copy-Item "$PSScriptRoot/fixtures/names.txt" $dir
    Get-ChildItem "$PSScriptRoot/fixtures" -Exclude names.txt | Copy-Item -Destination "$dir/Assets"
    foreach ($stage in 'legacy','ids','reopen','ui','lifecycle') { Invoke-UnityStage $dir $stage }
}

function Invoke-Upstream($root) {
    $base = "$root/Baseline"
    New-TestProject $base
    try { Invoke-Matrix "$root/All" $base $versions.Keys }
    catch {
        $failure = $_
        "All: $_" | Set-Content "$root/isolation.log"
        foreach ($key in $versions.Keys) {
            try {
                # Keep the SDK's longest asset path below Unity's Windows path limit.
                $slot = [array]::IndexOf(@($versions.Keys), $key)
                "Case $slot = $key" | Add-Content "$root/isolation.log"
                Invoke-Matrix "$root/$slot" $base @($key)
                "$key passed" | Add-Content "$root/isolation.log"
            } catch { "$key failed: $_" | Add-Content "$root/isolation.log" }
        }
        throw $failure
    }
}

function Install-Local($dir, $local) {
    $meta = Get-Content "$local/package.json" -Raw | ConvertFrom-Json
    $local = (Resolve-Path $local).Path
    $registered = vrc-get user-package list | Select-String -SimpleMatch $local
    if (!$registered) { Invoke-Vpm $dir @('user-package','add',$local) }
    try {
        Invoke-Vpm $dir @('install','--offline','--prerelease','-p',$dir,'-y',$meta.name,$meta.version)
    } finally {
        if (!$registered) { Invoke-Vpm $dir @('user-package','remove',$local) }
    }
    $target = "$dir/Packages/$($meta.name)"
    foreach ($file in Get-ChildItem -LiteralPath $local -File -Recurse) {
        $rel = [IO.Path]::GetRelativePath($local,$file.FullName)
        if ((Get-FileHash -LiteralPath "$target/$rel").Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
            throw "Incorrect installed package $target/$rel"
        }
    }
    if ($meta.name -eq $official) { Disable-Analytics $dir }
}

function Reset-CompilerCache($dir) {
    # Bee retains response files with paths into the package that was just removed.
    $bee = "$dir/Library/Bee"
    if (Test-Path -LiteralPath $bee) {
        Move-Item -LiteralPath $bee -Destination "$dir/previous-bee-$([guid]::NewGuid())"
    }
}

function Invoke-Migration($root) {
    $scripts = "$PSScriptRoot/migration"
    $dir = "$root/Migration"
    $upstream = "$root/Original"
    [IO.Compression.ZipFile]::ExtractToDirectory((Get-ReferenceZip), $upstream)
    New-TestProject $dir migration
    Install-Local $dir $upstream
    Invoke-UnityStage $dir seed
    Invoke-UnityStage $dir old
    & "$scripts/Check.ps1" $dir | Tee-Object "$dir/check.log"
    $backup = & "$scripts/Snapshot.ps1" -Project $dir
    $backup | Set-Content "$dir/backup.log"
    if ($backup -notmatch ' ([0-9a-f]{32})$') { throw 'Backup token missing' }
    $token = $Matches[1]
    Install-Local $dir $packageDir
    if (Test-Path "$dir/Packages/$official") { throw 'Official package still installed' }
    Reset-CompilerCache $dir
    Invoke-UnityStage $dir open
    Copy-Item "$dir/Assets/Base.prefab" "$dir/Assets/Later.prefab"
    foreach ($stage in 'late','edit','again') { Invoke-UnityStage $dir $stage }
    $scene = "$dir/Assets/Input/Avatar.unity"
    Copy-Item $scene "$dir/edited.yaml"
    Invoke-Vpm $dir @('remove','--offline','-p',$dir,'-y',$next)
    Install-Local $dir $upstream
    Reset-CompilerCache $dir
    Invoke-UnityStage $dir back
    Copy-Item $scene "$dir/back.yaml"
    & "$scripts/Snapshot.ps1" -Project $dir -Restore $token -WhatIf *> "$dir/whatif.log"
    'RESTORE' | pwsh -NoProfile -File "$scripts/Snapshot.ps1" -Project $dir -Restore $token *> "$dir/restore.log"
    if ($LASTEXITCODE) { throw 'Restore failed' }
    Reset-CompilerCache $dir
    Invoke-UnityStage $dir restored
    & "$scripts/Verify.ps1" $dir | Tee-Object "$dir/verified.txt"
}

function Save-Evidence($work, $output) {
    foreach ($dir in Get-ChildItem $work -Directory -Recurse -Depth 1 | Where-Object {
        $_.Name -in 'Next','Reference','Migration','Timing','Baseline' -and (Test-Path "$($_.FullName)/ProjectSettings/ProjectVersion.txt")
    }) {
        $dest = Join-Path $output ([IO.Path]::GetRelativePath($work,$dir.FullName))
        [void][IO.Directory]::CreateDirectory($dest)
        Get-ChildItem $dir.FullName -File | Where-Object Extension -in '.xml','.txt','.log','.png','.json','.yaml' |
            Copy-Item -Destination $dest
        foreach ($folder in 'InspectorEvidence','PreviewEvidence') {
            if (Test-Path "$dir/$folder") { Copy-Item "$dir/$folder" $dest -Recurse }
        }
    }
    if (Test-Path "$work/isolation.log") { Copy-Item "$work/isolation.log" $output }
}

function Initialize-Daily($work) {
    $dir = Join-Path $work Next
    $stamp = Join-Path $work inputs.json
    $inputs = [ordered]@{
        dependencies = $versions
        manifest = (Get-FileHash "$PSScriptRoot/manifest.json").Hash
        package = (Get-FileHash "$packageDir/package.json").Hash
    } | ConvertTo-Json -Compress
    if (Test-Path -LiteralPath $dir) {
        $project = Get-Item -LiteralPath $dir
        if ($project.LinkType -or $project.Parent.FullName -ne $work -or (Test-Path "$dir/Temp/UnityLockfile")) {
            throw "Cannot safely reuse $dir"
        }
        if ((Test-Path $stamp) -and (Get-Content $stamp -Raw).Trim() -ceq $inputs) {
            Copy-Item "$PSScriptRoot/comparison/*.cs","$PSScriptRoot/comparison/Comparison.asmdef" "$dir/Assets/Editor" -Force
            return
        }
        Write-Host 'Rebuilding daily project for current dependencies and manifests'
        Remove-Item -LiteralPath $project.FullName -Recurse -Force
    }
    if (Test-Path $stamp) { Remove-Item -LiteralPath $stamp }
    New-TestProject $dir
    $inputs | Set-Content $stamp
}

function Invoke-AplCheck($mode, $unityPath, $root, $sizes, $package, $timeoutSeconds) {
    $root = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($root))
    if (Test-Path "$root/ProjectSettings/ProjectVersion.txt") { throw 'Choose a workspace outside Unity projects' }
    $id = [guid]::NewGuid().ToString('N').Remove(16)
    $daily = $mode -eq 'Daily'
    $work = Join-Path $root $(if ($daily) { 'Daily' } else { "tmp-$id" })
    $output = Join-Path $root "results/$(Get-Date -Format yyyyMMdd-HHmmss)-$mode-$($id.Remove(6))"
    New-Item -ItemType Directory $output | Out-Null
    Write-Host "Evidence $output"
    $watch = [Diagnostics.Stopwatch]::StartNew()
    if ($daily -and (Test-Path $work)) {
        if ((Get-Item $work).LinkType -or (Get-Content "$work/.owner" -Raw).Trim() -ne $packageDir) {
            throw "Not our daily project: $work"
        }
    } else {
        New-Item -ItemType Directory $work | Out-Null
        if ($daily) { $packageDir | Set-Content "$work/.owner" }
        else { $id | Set-Content "$work/.owner" }
    }
    try {
        switch ($mode) {
            Daily {
                Initialize-Daily $work
                Invoke-Tests "$work/Next" plain
            }
            Full {
                Invoke-Matrix $work
                New-Distribution -VerifyReleased | Tee-Object "$output/build.log"
                & "$PSScriptRoot/migration/Conflicts.ps1" "$work/Conflicts" | Tee-Object "$output/conflicts.log"
                Invoke-Migration $work
            }
            Upstream { Invoke-Upstream $work }
            Timing { Invoke-Timing "$work/Timing" $sizes }
            Build { New-Distribution $package | Tee-Object "$output/build.log" }
        }
    } finally {
        Save-Evidence $work $output
        if (!$daily) {
            $item = Get-Item -LiteralPath $work
            if ($item.LinkType -or $item.Parent.FullName -ne $root -or $item.Name -ne "tmp-$id" -or
                (Get-Content "$work/.owner" -Raw).Trim() -ne $id -or
                (Get-ChildItem $work -Recurse -Filter UnityLockfile -Force)) { throw "Unsafe cleanup $work" }
            Remove-Item -LiteralPath $item.FullName -Recurse -Force
        }
        "$mode elapsed $($watch.Elapsed)" | Tee-Object "$output/elapsed.log"
    }
}

Export-ModuleMember -Function Invoke-AplCheck
