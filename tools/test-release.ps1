#requires -Version 7.2
# Exercise release decisions without creating refs, touching Unity or contacting GitHub.
$ErrorActionPreference = 'Stop'
function Assert-Equal($Actual, $Expected) {
    if ($Actual -cne $Expected) { throw "Expected [$Expected], got [$Actual]" }
}
function Assert-Failure([scriptblock]$Action, $Pattern) {
    try { & $Action } catch {
        if ($_.Exception.Message -match $Pattern) { return }
        throw
    }
    throw "Expected failure matching $Pattern"
}
$root = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))).FullName
$state = @{
    tags=@('demo-v1.0.0'); subject='fix(demo): restore clips'; remote=$false; head='abc'
    published=$false; draft=$false; uploads=0; builds=0; corrupt=$false
}
function git {
    $global:LASTEXITCODE = 0
    switch ($args[0]) {
        'status' { return }
        'tag' {
            if ($args[1] -eq '--merged') { return $state.tags }
            if ($args[1] -eq '--list') { $wanted = $args[2]; return $state.tags | Where-Object { $_ -eq $wanted } }
            if ($args[1] -ne '-s') { throw 'Expected signed tag' }
            $state.tags += $args[2]
        }
        'rev-parse' {
            if ($args[1] -eq '--is-shallow-repository') { return 'false' }
            if ($args[1] -eq 'refs/tags/demo-v1.0.1') { return 'object' }
            if ($args[1] -like '*commit*') { return $state.head }
            return 'abc'
        }
        'verify-commit' { return }
        'verify-tag' { return }
        'remote' { return 'https://github.com/gcnwm/avatar-qol.git' }
        'ls-remote' {
            if ($args[-1] -eq 'refs/heads/main') { return 'abc' }
            if ($state.remote) { return 'object' }
        }
        'push' { Assert-Equal $args[-1] 'refs/tags/demo-v1.0.1'; $state.remote = $true }
        'rev-list' {
            if ($args[1] -eq '--parents') { return 'abc left right' }
            if ($args[-1] -eq 'packages/other') { return }
            if ($args[-1] -ne 'packages/demo') { throw 'Missing package filter' }
            return 'commit'
        }
        'show' {
            if ($args[2] -eq '--format=%P') { return 'parent' }
            return $state.subject
        }
        'diff-tree' { return 'packages/demo/feature.cs' }
        default { throw "Unexpected Git call $args" }
    }
}
function gh {
    $global:LASTEXITCODE = 0
    switch ($args[1]) {
        'list' { if ($state.draft -or $state.published) { return 'demo-v1.0.1' } }
        'view' {
            $assets = if ($state.uploads) { @{name='demo-1.0.1.zip';url=$state.url;digest="sha256:$($state.hash)"} }
            @{tagName='demo-v1.0.1';isDraft=$state.draft;isPrerelease=$false;assets=@($assets);body=$state.body} | ConvertTo-Json -Depth 6
        }
        'create' {
            if (!$state.remote -or '--draft' -notin $args -or '--verify-tag' -notin $args) { throw 'Unexpected release creation' }
            $state.draft = $true
            $state.body = Get-Content 'dist/demo-v1.0.1.md' -Raw
            throw 'Simulated interruption'
        }
        'upload' { $state.uploads++ }
        'edit' { $state.published = $true; $state.draft = $false }
        default { throw "Unexpected GitHub call $args" }
    }
}
function Invoke-WebRequest($Uri, $OutFile) {
    Assert-Equal $Uri $state.url
    if ($state.corrupt) { 'invalid' | Set-Content $OutFile }
    else { Copy-Item 'dist/demo-1.0.1.zip' $OutFile }
}
Push-Location $root
try {
    New-Item -ItemType Directory tools/checks,packages/demo,website/content/changelog/demo,dist | Out-Null
    foreach ($name in 'release','ReleasePlan','verify-downloads') { Copy-Item "$PSScriptRoot/$name.ps1" tools }
    '{"alias":"demo","tagPrefix":"demo"}' | Set-Content tools/checks/demo.json
    '{"name":"demo","version":"1.0.0","displayName":"Demo"}' | Set-Content packages/demo/package.json
    '{"demo":{"1.0.0":{"version":"1.0.0"}}}' | Set-Content versions.json
    @'
$state.builds++
'verified' | Set-Content dist/demo-1.0.1.zip
$state.hash = (Get-FileHash dist/demo-1.0.1.zip).Hash.ToLowerInvariant()
$state.url = 'https://github.com/gcnwm/avatar-qol/releases/download/demo-v1.0.1/demo-1.0.1.zip'
@{packages=@{demo=@{versions=@{'1.0.1'=@{name='demo';version='1.0.1';url=$state.url;zipSHA256=$state.hash}}}}} |
    ConvertTo-Json -Depth 8 | Set-Content dist/index.json
'@ | Set-Content tools/check.ps1
    . ./tools/ReleasePlan.ps1
    Assert-Equal (Get-ReleasePlan demo other HEAD).Suggested $null
    foreach ($pair in @(
        @('feat: add poses','1.1.0'), @('perf: batch','1.0.1'), @('fix!: remove','2.0.0'),
        @('docs: example',$null), @('chore: update',$null), @('other',$null)
    )) {
        $state.subject = $pair[0]
        Assert-Equal (Get-ReleasePlan demo demo HEAD).Suggested $pair[1]
    }
    $state.subject = 'fix: keep <tag> {literal}'
    if ((Get-ReleasePlan demo demo HEAD).Notes -notlike '*&lt;tag&gt; &#123;literal&#125;*') { throw 'Unsafe Markdown' }
    $state.subject = 'feat(demo): add poses'
    $state.tags += 'demo-v1.1.0-beta.1'
    Assert-Equal (Get-ReleasePlan demo demo HEAD '' beta).Suggested '1.1.0-beta.2'
    Assert-Equal (Get-ReleasePlan demo demo HEAD).Suggested '1.1.0'
    Assert-Failure { Get-ReleasePlan demo demo HEAD '' alpha } 'must follow'
    Assert-Failure { Get-ReleasePlan demo demo HEAD patch } 'Requires at least'
    $state.tags = @('demo-v1.0.0')
    $state.subject = 'fix(demo): restore clips'
    $run = './tools/release.ps1'
    & $run Prepare -Package demo | Out-Null
    Assert-Equal (Get-Content packages/demo/package.json -Raw | ConvertFrom-Json).version '1.0.1'
    Assert-Failure { & $run Publish -Package demo } 'approval'
    Assert-Failure { & $run List -Package demo } 'Publish .* first'
    Assert-Failure { & $run Publish -Package demo -ApprovePublish } 'Simulated interruption'
    $state.head = 'wrong'
    Assert-Failure { & $run Publish -Package demo -ApprovePublish } 'Conflicting tag'
    $state.head = 'abc'
    & $run Publish -Package demo -ApprovePublish
    & $run Publish -Package demo -ApprovePublish
    Assert-Equal $state.uploads 1
    Assert-Equal $state.builds 2
    $state.corrupt = $true
    Assert-Failure { & $run List -Package demo } 'Hash mismatch'
    $state.corrupt = $false
    & $run List -Package demo
    Assert-Failure { & $run List -Package demo } 'Already listed'
    Assert-Equal (Get-Content versions.json -Raw | ConvertFrom-Json).demo.'1.0.1'.zipSHA256 $state.hash
    'Release simulations passed'
} finally {
    Pop-Location
    if ((Split-Path $root -Parent) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
