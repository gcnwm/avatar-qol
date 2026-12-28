<#
.SYNOPSIS
Build vpm.zois.me into website/out: the docs plus index.json (PowerShell 7). Publishes nothing.
.DESCRIPTION
index.json lists only what versions.json records as released. With -Verify, every
listed ZIP is downloaded without credentials and compared with its SHA-256.
#>
param([switch]$Verify)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot/Packaging.ps1"
$root = Split-Path $PSScriptRoot
$history = Get-Content "$root/versions.json" -Raw | ConvertFrom-Json -AsHashtable
$packages = [ordered]@{}
foreach ($id in $history.Keys | Sort-Object) { $packages[$id] = @{ versions = $history[$id] } }
if ($Verify) {
    foreach ($id in $packages.Keys) {
        foreach ($item in $packages[$id].versions.Values) {
            $file = New-TemporaryFile
            try {
                Invoke-WebRequest $item.url -OutFile $file
                if ((Get-FileHash $file).Hash -ne $item.zipSHA256) { throw "Hash mismatch for $id $($item.version)" }
                "Verified $id $($item.version)"
            } finally { Remove-Item -LiteralPath $file }
        }
    }
}
Push-Location "$root/website"
try {
    bun install --frozen-lockfile
    bun run build
} finally { Pop-Location }
Write-VpmIndex $packages "$root/website/out/index.json"
if (!$packages.Count) { Write-Warning 'versions.json records no release, so index.json is empty.' }
"Built $root/website/out"
