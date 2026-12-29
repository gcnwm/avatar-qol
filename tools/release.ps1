#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Position=0,Mandatory)][ValidateSet('Plan','Prepare','Status','Publish','List')][string]$Stage,
    [string]$Package = 'apl',
    [ValidateSet('major','minor','patch')][string]$Bump,
    [ValidateSet('alpha','beta','rc')][string]$Prerelease,
    [switch]$ApprovePublish
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ReleasePlan.ps1"
. "$PSScriptRoot/verify-downloads.ps1" -FunctionsOnly

function Assert-ReleaseTree {
    if (Invoke-ReleaseCommand git @('status','--porcelain')) { throw 'Release requires a clean working tree' }
    if ((Invoke-ReleaseCommand git @('rev-parse','HEAD')) -ne $head) { throw 'HEAD changed during validation' }
}

function Read-ReleaseBody {
    $raw = (Get-Content -Raw -LiteralPath $notes).Replace([string][char]13, '')
    if ($raw -notmatch '(?s)^---\ndate: (\d{4}-\d\d-\d\d)\n---\n(.+)$') { throw "Invalid notes: $notes" }
    $body = $Matches[2].Trim()
    [void][datetime]::ParseExact($Matches[1], 'yyyy-MM-dd', [cultureinfo]::InvariantCulture)
    if (!$body -or $body.Contains('REVIEW_REQUIRED')) { throw "Incomplete notes: $notes" }
    $body
}

function Get-RemoteRelease {
    $tags = Invoke-ReleaseCommand gh @('release','list','-R',$repo,'--limit','1000','--json','tagName','--jq','.[].tagName')
    if ($tags -ccontains $tag) {
        (Invoke-ReleaseCommand gh @('release','view',$tag,'-R',$repo,'--json','tagName,isDraft,isPrerelease,assets,body')) -join [Environment]::NewLine | ConvertFrom-Json
    }
}

function Assert-ReleaseTag {
    Invoke-ReleaseCommand git @('verify-tag',$tag) | Out-Host
    if ((Invoke-ReleaseCommand git @('rev-parse',"refs/tags/$tag^{commit}")) -ne $head) { throw "Conflicting tag $tag" }
    if ($remoteTag -and (Invoke-ReleaseCommand git @('rev-parse',"refs/tags/$tag")) -ne $remoteTag) {
        throw "Remote tag differs from local $tag"
    }
}

function Assert-ReleaseAsset($Release, $Record) {
    if (!$Release -or $Release.isDraft -or $Release.tagName -cne $tag -or $Release.isPrerelease -ne $isPreview) {
        throw "Missing or incorrect release $tag"
    }
    $asset = @($Release.assets | Where-Object name -CEQ $filename)
    if ($asset.Count -ne 1 -or $asset[0].url -cne $Record.url -or
        ($asset[0].digest -and $asset[0].digest -ne "sha256:$($Record.zipSHA256)")) { throw "Asset mismatch for $tag" }
    Test-ReleaseDownload $Record
}

Push-Location (Split-Path $PSScriptRoot)
try {
    $repo = 'gcnwm/avatar-qol'
    $ruleFile = Get-ChildItem tools/checks -Filter '*.json' | Where-Object {
        $_.BaseName -ceq $Package -or (Get-Content $_.FullName -Raw | ConvertFrom-Json).alias -ceq $Package
    }
    if (@($ruleFile).Count -ne 1) { throw "Unknown or ambiguous package $Package" }
    $id = $ruleFile.BaseName
    $prefix = (Get-Content $ruleFile.FullName -Raw | ConvertFrom-Json).tagPrefix
    $manifest = "packages/$id/package.json"
    $raw = Get-Content -Raw $manifest
    $pkg = $raw | ConvertFrom-Json -AsHashtable
    $v = $pkg.version
    if ($pkg.name -cne $id -or $v -cnotmatch '^\d+\.\d+\.\d+(-(alpha|beta|rc)\.[1-9]\d*)?$' -or
        [semver]$v -eq $null) { throw "Invalid manifest $manifest" }
    if ($Stage -eq 'Publish' -and !$ApprovePublish) { throw 'Owner approval and -ApprovePublish required' }
    $head = Invoke-ReleaseCommand git @('rev-parse','HEAD')
    if ((Invoke-ReleaseCommand git @('rev-parse','--is-shallow-repository')) -eq 'true') { throw 'Fetch full history and tags first' }
    $history = Get-Content versions.json -Raw | ConvertFrom-Json -AsHashtable
    $versions = $history[$id]
    if (!$versions) { $versions = [ordered]@{} }
    $dir = "website/content/changelog/$($id.Split('.')[-1])"
    if ($Stage -in 'Plan','Prepare','Status') {
        $plan = Get-ReleasePlan $prefix $id $head ($Bump.ToLowerInvariant()) ($Prerelease.ToLowerInvariant())
        if ($versions.Count -and $Stage -ne 'Status') {
            $listed = $versions.Keys | ForEach-Object { [semver]$_ } | Sort-Object -Descending | Select-Object -First 1
            if (!$plan.Latest -or [semver]$plan.Latest -lt $listed) { throw "Fetch missing tags through $listed" }
        }
        if ($Stage -eq 'Plan') { return $plan }
        if ($Stage -eq 'Prepare') {
            Assert-ReleaseTree
            if ($plan.Latest -and ($plan.Latest -ne $v -or !$versions[$v])) { throw 'Finish the previous release first' }
            $next = $plan.Suggested
            if (!$next) { throw 'No automatic bump. Review changes with Plan and select -Bump if appropriate.' }
            $path = "$dir/$next.md"
            if ($versions[$next] -or (Test-Path $path) -or (Invoke-ReleaseCommand git @('tag','--list',"$prefix-v$next"))) {
                throw "Version $next already exists"
            }
            $content = $plan.Notes
            if ($plan.Review -or !$content) {
                $content += [Environment]::NewLine + 'REVIEW_REQUIRED' + [Environment]::NewLine + ($plan.Review -join [Environment]::NewLine)
            }
            $date = [datetime]::UtcNow.ToString('yyyy-MM-dd')
            $updated = $raw -replace '("version"\s*:\s*")[^"]+"', ('${1}' + $next + '"')
            if (($updated | ConvertFrom-Json).version -ne $next) { throw 'Cannot update manifest' }
            @('---',"date: $date",'---','',$content) | Set-Content $path -Encoding utf8NoBOM
            Set-Content $manifest -Value $updated -NoNewline -Encoding utf8NoBOM
            $plan
            if ($content.Contains('REVIEW_REQUIRED')) { throw "Resolve review items in $path before committing" }
            & "$PSScriptRoot/check.ps1" Full
            return
        }
    }
    $tag = "$prefix-v$v"
    $notes = "$dir/$v.md"
    $filename = "$id-$v.zip"
    $isPreview = $v.Contains('-')
    $localTag = Invoke-ReleaseCommand git @('tag','--list',$tag)
    $remoteTag = ((Invoke-ReleaseCommand git @('ls-remote','--refs','origin',"refs/tags/$tag")) -split '\s+')[0]
    $release = Get-RemoteRelease
    if ($Stage -eq 'Status') {
        $signed = $false
        if ($localTag) {
            Invoke-ReleaseCommand git @('verify-tag',$tag) | Out-Host
            $signed = (Invoke-ReleaseCommand git @('rev-parse',"refs/tags/$tag")) -eq $remoteTag
        }
        if ($versions[$v]) { Assert-ReleaseAsset $release $versions[$v] }
        return [pscustomobject]@{
            Package=$id; Current=$v; Plan=$plan; SignedRemoteTag=$signed
            Published=[bool]($release -and !$release.isDraft); VerifiedListing=[bool]$versions[$v]
            Notes=(Test-Path $notes)
        }
    }
    Assert-ReleaseTree
    if ($versions[$v]) { throw "Already listed: $v" }
    $body = Read-ReleaseBody
    if ($remoteTag -and !$localTag) { throw "Fetch and verify $tag before continuing" }
    if ($localTag) { Assert-ReleaseTag }
    if ($versions.Keys | Where-Object { [semver]$_ -ge [semver]$v }) { throw 'Version must advance' }
    if ($Stage -eq 'List') {
        if (!$remoteTag -or !$release -or $release.isDraft) { throw "Publish $tag first" }
        if ($release.body.Trim().Replace([string][char]13,'') -cne $body) { throw 'Published notes differ' }
        $asset = $release.assets | Where-Object name -CEQ $filename
        if ($asset.digest -notmatch '^sha256:([a-f0-9]{64})$') { throw 'Missing GitHub SHA-256' }
        $pkg.zipSHA256 = $Matches[1]
        $verified = Get-Content "dist/$tag.json" -Raw | ConvertFrom-Json
        if ($verified.head -ne $head -or $verified.record.zipSHA256 -ne $pkg.zipSHA256) {
            throw 'Published ZIP differs from the verified merge build'
        }
        $pkg.url = "https://github.com/$repo/releases/download/$tag/$filename"
        Assert-ReleaseAsset $release $pkg
        $versions[$v] = $pkg
        $history[$id] = $versions
        $history | ConvertTo-Json -Depth 32 | Set-Content versions.json -Encoding utf8NoBOM
        return
    }
    if ((Invoke-ReleaseCommand git @('remote','get-url','--push','origin')) -notin "https://github.com/$repo","https://github.com/$repo.git") {
        throw 'Unexpected push destination'
    }
    $main = ((Invoke-ReleaseCommand git @('ls-remote','origin','refs/heads/main')) -split '\s+')[0]
    if (!$main -or $main -ne $head) { throw 'Publish from the reviewed merge on origin/main' }
    if ((Invoke-ReleaseCommand git @('rev-list','--parents','-n','1',$head)).Split(' ').Count -lt 3) {
        throw 'Expected the reviewed release PR merge commit'
    }
    $stamp = "dist/$tag.json"
    $zip = "dist/$filename"
    if (!$localTag) {
        Invoke-ReleaseCommand git @('verify-commit',$head) | Out-Host
        if ($release) { throw 'Existing release without a matching signed tag' }
        & "$PSScriptRoot/check.ps1" Full
        Assert-ReleaseTree
        $record = (Get-Content dist/index.json -Raw | ConvertFrom-Json -AsHashtable).packages[$id].versions[$v]
        if (!$record -or (Get-FileHash $zip).Hash -ne $record.zipSHA256) { throw 'Full build artifact mismatch' }
        @{head=$head; record=$record} | ConvertTo-Json -Depth 32 | Set-Content $stamp
        Invoke-ReleaseCommand git @('tag','-s',$tag,$head,'-m',"$($pkg.displayName) $v")
        Assert-ReleaseTag
    }
    $receipt = Get-Content $stamp -Raw | ConvertFrom-Json -AsHashtable
    if ($receipt.head -ne $head -or (Get-FileHash $zip).Hash -ne $receipt.record.zipSHA256) { throw 'Restore verified build artifacts' }
    if (!$remoteTag) { Invoke-ReleaseCommand git @('push','origin',"refs/tags/$tag") }
    if (!$release) {
        $file = "dist/$tag.md"
        Set-Content $file $body -NoNewline -Encoding utf8NoBOM
        $options = @('release','create',$tag,'-R',$repo,'--verify-tag','--draft','--title',"$($pkg.displayName) $v",'--notes-file',$file)
        if ($isPreview) { $options += '--prerelease' }
        Invoke-ReleaseCommand gh $options
        $release = Get-RemoteRelease
    }
    if (!$release -or $release.isPrerelease -ne $isPreview -or $release.body.Trim().Replace([string][char]13,'') -cne $body) {
        throw 'Release notes or prerelease flag differ'
    }
    if ($release.isDraft) {
        if (!($release.assets | Where-Object name -CEQ $filename)) {
            Invoke-ReleaseCommand gh @('release','upload',$tag,$zip,'-R',$repo)
            $release = Get-RemoteRelease
        }
        $asset = $release.assets | Where-Object name -CEQ $filename
        if ($asset.digest -ne "sha256:$($receipt.record.zipSHA256)") { throw 'Draft asset mismatch' }
        Invoke-ReleaseCommand gh @('release','edit',$tag,'-R',$repo,'--draft=false')
    }
    Assert-ReleaseAsset (Get-RemoteRelease) $receipt.record
} finally { Pop-Location }
