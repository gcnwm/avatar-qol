<#
.SYNOPSIS
Download every released ZIP without credentials and compare it with versions.json (PowerShell 7).
#>
param([switch]$FunctionsOnly)
$ErrorActionPreference = 'Stop'

function Test-ReleaseDownload($Item) {
    $file = New-TemporaryFile
    try {
        Invoke-WebRequest $Item.url -OutFile $file
        if ((Get-FileHash $file).Hash -ne $Item.zipSHA256) { throw "Hash mismatch for $($Item.name) $($Item.version)" }
        "Verified $($Item.name) $($Item.version)"
    } finally { Remove-Item -LiteralPath $file }
}

if ($FunctionsOnly) { return }
$history = Get-Content "$(Split-Path $PSScriptRoot)/versions.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($versions in $history.Values) {
    foreach ($item in $versions.Values) { Test-ReleaseDownload $item }
}
