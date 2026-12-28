#requires -Version 7.2
<#
.SYNOPSIS
Run APL checks on synthetic projects only (PowerShell 7, Unity 2022.3.22f1, vrc-get).
.DESCRIPTION
Daily reuses one project. Full starts fresh, compares plain/AAO, checks legacy
parameters, lifecycle, ZIP, conflicts and vrc-get migration/restore.
Upstream upgrades disposable copies online, retrying individual upgrades on failure.
Timing takes three independent cold previews and builds per size (median, ms).
Build only writes local distributions. No publishing. Baseline VPM packages must
be cached for offline installation. The pinned official ZIP is fetched on demand.
Root is a workspace parent, never pass an existing Unity project. See results/
under Root. Temporary projects are removed even on failure. Daily is retained.
.PARAMETER TimeoutSeconds
Seconds per Unity process, excluding the wait for other editors. Default 900.
.PARAMETER Sizes
Comma-separated counts or a PowerShell array. Each count must be 1 through 500.
.EXAMPLE
pwsh -NoProfile -File tools/check.ps1 Timing -Sizes 50,100
.EXAMPLE
pwsh -NoProfile -File tools/check.ps1
.EXAMPLE
./tools/check.ps1 Full
.EXAMPLE
./tools/check.ps1 Upstream
.EXAMPLE
./tools/check.ps1 Timing -Sizes 50,100,200,500
.EXAMPLE
./tools/check.ps1 Build -Package me.zois.avatar-pose-library
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Position = 0)]
    [ValidateSet('Daily','Full','Upstream','Timing','Build')][string]$Mode = 'Daily',
    [string]$Unity = 'D:\Apps\Unity\2022.3.22f1\Editor\Unity.exe',
    [string]$Root = "$env:LOCALAPPDATA\APL-Checks",
    [string[]]$Sizes = '50,100,200,500',
    [ValidateRange(1,86400)][int]$TimeoutSeconds = 900,
    [string]$Package,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$ExtraSizes = @()
)
$ErrorActionPreference = 'Stop'
if ($ExtraSizes -and ($Mode -ne 'Timing' -or !$PSBoundParameters.ContainsKey('Sizes'))) {
    throw "Unexpected positional arguments: $ExtraSizes. Use named options such as -Unity or -Sizes."
}
Import-Module "$PSScriptRoot/Checks.psm1" -Force
$counts = foreach ($value in (($Sizes + $ExtraSizes) -split ',')) {
    if ($value.Trim() -notmatch '^[1-9][0-9]{0,2}$' -or [int]$value -gt 500) {
        throw "Expected comma-separated sizes from 1 to 500, got '$value'"
    }
    [int]$value
}
Invoke-AplCheck $Mode $Unity $Root ($counts | Select-Object -Unique) $Package $TimeoutSeconds
