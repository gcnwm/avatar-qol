<#
.SYNOPSIS
Download every released ZIP without credentials and compare it with versions.json (PowerShell 7).
#>
$ErrorActionPreference = 'Stop'
$history = Get-Content "$(Split-Path $PSScriptRoot)/versions.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($id in $history.Keys) {
    foreach ($item in $history[$id].Values) {
        $file = New-TemporaryFile
        try {
            Invoke-WebRequest $item.url -OutFile $file
            if ((Get-FileHash $file).Hash -ne $item.zipSHA256) { throw "Hash mismatch for $id $($item.version)" }
            "Verified $id $($item.version)"
        } finally { Remove-Item -LiteralPath $file }
    }
}
