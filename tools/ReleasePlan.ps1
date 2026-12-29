#requires -Version 7.2
function Invoke-ReleaseCommand([string]$Program, [string[]]$Arguments) {
    $result = & $Program @Arguments
    if ($LASTEXITCODE) { throw "$Program $($Arguments[0]) failed ($LASTEXITCODE)" }
    $result
}

function Get-ReleasePlan($Prefix, $Id, $Head, $Bump, $Prerelease) {
    $tags = @(Invoke-ReleaseCommand git @('tag','--merged',$Head,'--list',"$Prefix-v*"))
    $versions = @($tags | ForEach-Object {
        [semver]$_.Substring($Prefix.Length + 2)
    } | Sort-Object -Descending)
    $latest = $versions | Select-Object -First 1
    $stable = $versions | Where-Object { !$_.PreReleaseLabel } | Select-Object -First 1
    $boundary = if ($Prerelease -and $latest) { $latest } else { $stable }
    $range = if ($boundary) { "$Prefix-v$boundary..$Head" } else { $Head }
    $dir = "packages/$Id"
    $groups = [ordered]@{'Breaking Changes'=@(); Added=@(); Fixed=@(); Performance=@(); Reverted=@()}
    $types = @{feat='Added'; fix='Fixed'; perf='Performance'; revert='Reverted'}
    $review = @()
    $seen = @{}
    # The first parent defines PR boundaries. Filter individual commits before grouping
    # so a multi-package PR cannot leak another package's changes into these notes.
    foreach ($sha in (Invoke-ReleaseCommand git @('rev-list','--first-parent','--full-history',$range,'--',$dir))) {
        $parents = (Invoke-ReleaseCommand git @('show','-s','--format=%P',$sha)) -split ' '
        $link = ''
        $prTitle = ''
        if ($parents.Count -gt 1) {
            $subject = Invoke-ReleaseCommand git @('show','-s','--format=%s',$sha)
            if ($subject -match '^Merge pull request #(\d+)') {
                $prTitle = Invoke-ReleaseCommand git @('show','-s','--format=%b',$sha) | Select-Object -First 1
                $link = " ([#$($Matches[1])](https://github.com/gcnwm/avatar-qol/pull/$($Matches[1])))"
            }
            $commits = @(Invoke-ReleaseCommand git @('rev-list','--no-merges',"$($parents[0])..$sha",'--',$dir))
            if (!$commits.Count -and (Invoke-ReleaseCommand git @('diff','--name-only',$parents[0],$sha,'--',$dir))) {
                $review += "$sha $subject"
            }
        } else {
            $commits = @($sha)
        }
        foreach ($commit in $commits) {
            if ($seen[$commit]) { continue }
            $seen[$commit] = $true
            $message = (Invoke-ReleaseCommand git @('show','-s','--format=%B',$commit)) -join [Environment]::NewLine
            $subject = ($message -split '[\r\n]')[0]
            $breaking = $message -match '(?m)^BREAKING[ -]CHANGE:'
            # A conventional PR title can classify legacy commit subjects in a merge.
            if ($prTitle -match '^[a-z]+(?:\([^)]+\))?!?: ' -and $subject -notmatch '^[a-z]+(?:\([^)]+\))?!?: ') {
                $subject = $prTitle
            }
            if ($subject -match '^([a-z]+)(?:\([^)]+\))?(!)?: (.+)$') {
                $type, $bang, $summary = $Matches[1], $Matches[2], $Matches[3]
                if ($breaking -or $bang) { $group = 'Breaking Changes' }
                elseif ($types.ContainsKey($type)) { $group = $types[$type] }
                elseif ($type -in 'docs','test','ci','chore','build','refactor','style') { continue }
                else { $review += "$commit $subject"; continue }
            } else {
                $review += "$commit $subject$link"
                if (!$breaking) { continue }
                $summary, $group = $subject, 'Breaking Changes'
            }
            # Commit subjects are text, never executable MDX.
            $safe = [Net.WebUtility]::HtmlEncode($summary).Replace('{','&#123;').Replace('}','&#125;')
            $groups[$group] += "- $safe$link"
        }
    }
    $level = if ($groups['Breaking Changes']) { 'major' } elseif ($groups.Added) { 'minor' }
        elseif ($groups.Fixed -or $groups.Performance -or $groups.Reverted) { 'patch' }
    $levels = @('patch','minor','major')
    if ($Bump -and $level -and $levels.IndexOf($Bump) -lt $levels.IndexOf($level)) { throw "Requires at least $level" }
    if ($Bump) { $level = $Bump }
    $base = if ($stable) { $stable } else { [semver]'0.0.0' }
    $next = switch ($level) {
        major { "$($base.Major+1).0.0" }
        minor { "$($base.Major).$($base.Minor+1).0" }
        patch { "$($base.Major).$($base.Minor).$($base.Patch+1)" }
    }
    if ($latest.PreReleaseLabel -and ($Prerelease -or $next)) {
        $core = "$latest".Split('-')[0]
        if (($next -and [semver]$next -lt [semver]$core) -or (!$next -and $review)) { $next = $core }
    }
    if ($next -and $Prerelease) {
        $n = 1
        if ($latest -and "$latest" -match "^$([regex]::Escape($next))-$Prerelease\.(\d+)$") { $n += [int]$Matches[1] }
        $next = "$next-$Prerelease.$n"
    }
    if ($next -and $latest -and [semver]$next -le $latest) { throw "Version $next must follow $latest" }
    $lines = foreach ($name in $groups.Keys) {
        if ($groups[$name]) { "### $name"; ''; $groups[$name] | Select-Object -Unique; '' }
    }
    [pscustomobject]@{
        Stable = "$stable"; Latest = "$latest"; Suggested = $next
        Notes = ($lines -join [Environment]::NewLine).Trim()
        Review = $review
    }
}
