function New-Distribution {
#requires -Version 7.2
# VerifyReleased checks a package whose version is already released, without writing its ZIP.
param([string]$Package, [switch]$VerifyReleased)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$base = 'https://github.com/gcnwm/avatar-qol/releases'
$out = "$root/dist"
New-Item -ItemType Directory -Force $out | Out-Null
$history = Get-Content "$root/versions.json" -Raw | ConvertFrom-Json -AsHashtable
$packages = [ordered]@{}
foreach ($key in $history.Keys) {
    foreach ($version in $history[$key].Keys) {
        $item = $history[$key][$version]
        if ($item.name -ne $key -or $item.version -ne $version) { throw "Invalid history $key $version" }
    }
    $packages[$key] = @{ versions = $history[$key] }
}
$folders = Get-ChildItem "$root/packages" -Directory | Where-Object { !$Package -or $_.Name -ceq $Package }
if (!$folders) { throw "No matching package $Package" }
foreach ($folder in $folders) {
    $pkg = Get-Content "$folder/package.json" -Raw | ConvertFrom-Json
    $id = $pkg.name
    $v = $pkg.version
    if ($id -cne $folder.Name -or $v -notmatch '^\d+\.\d+\.\d+([-+][a-zA-Z0-9.+-]+)?$') { throw "Invalid manifest $folder" }
    $rule = Get-Content "$PSScriptRoot/checks/$id.json" -Raw | ConvertFrom-Json -AsHashtable
    $blocked = @()
    if ($rule.denyList) {
        $blocked = Get-Content "$PSScriptRoot/checks/$($rule.denyList)"
        if ($blocked.Count -ne $rule.denyCount) { throw "Incomplete exclusion list for $id" }
    }
    if (!$packages[$id]) { $packages[$id] = @{ versions = @{} } }
    $released = [bool]$packages[$id].versions[$v]
    if ($released -and !$VerifyReleased) { throw "Version $id $v already released" }
    $file = "$id-$v.zip"
    $zip = "$out/$file"
    $temp = "$zip.$([guid]::NewGuid()).tmp"
    try {
        [IO.Compression.ZipFile]::CreateFromDirectory($folder.FullName, $temp)
        $archive = [IO.Compression.ZipFile]::OpenRead($temp)
        try {
            $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            $guids = @{}
            foreach ($entry in $archive.Entries) {
                $path = $entry.FullName.TrimEnd('/')
                while ($path) {
                    [void]$paths.Add($path)
                    $path = [IO.Path]::GetDirectoryName($path).Replace('\','/')
                }
                if (!$entry.Name) { continue }
                $stream = $entry.Open()
                try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
                finally { $stream.Dispose() }
                if ($hash -in $blocked) { throw "Restricted content in $entry" }
                if ($entry.Name -eq 'LICENSE' -or $entry.Name.EndsWith('.meta')) {
                    $reader = [IO.StreamReader]::new($entry.Open())
                    try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
                    if ($entry.FullName -eq 'LICENSE') {
                        if (!$text.Contains($rule.license)) { throw 'Missing license attribution' }
                        if ($pkg.license -eq 'MIT') {
                            $mit = (Get-Content "$root/LICENSE" -Raw) -creplace '(?s)^.*?\nMIT License','MIT License'
                            if ($text.Trim().Replace("`r",'') -cne $mit.Trim().Replace("`r",'')) { throw 'Invalid MIT license' }
                        }
                    } elseif ($entry.Name.EndsWith('.meta')) {
                        if ($text -notmatch '(?m)^guid: ([a-f0-9]{32})\s*$') { throw "Invalid GUID in $entry" }
                        $guid = $Matches[1]
                        foreach ($reference in [regex]::Matches($text, '(?i)\bguid:\s*([a-f0-9]{32})\b')) {
                            if ($reference.Groups[1].Value -in $blocked) {
                                throw "Restricted GUID $($reference.Groups[1].Value) in $entry"
                            }
                        }
                        if ($guid -in $blocked -or $guids[$guid]) { throw "Restricted or duplicate GUID in $entry" }
                        $guids[$guid] = $entry.FullName
                    }
                }
            }
            foreach ($path in $paths) {
                $other = if ($path.EndsWith('.meta')) { $path.Substring(0,$path.Length-5) } else { "$path.meta" }
                if (!$paths.Contains($other)) { throw "Missing $other for $path" }
            }
            foreach ($required in (@('package.json','LICENSE') + $rule.required)) {
                if (!$archive.GetEntry($required)) { throw "Missing $required" }
            }
            foreach ($guid in $rule.guids.Keys) {
                if ($guids[$guid] -cne $rule.guids[$guid]) { throw "Identity changed for $guid" }
            }
            Write-Output "Verified license, $($guids.Count) GUIDs, $($archive.Entries.Count) entries and $($blocked.Count) exclusion checks"
        } finally { $archive.Dispose() }
        if (!$released) { Move-Item -LiteralPath $temp -Destination $zip -Force }
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
    if ($released) {
        Write-Output "Version $id $v already released, checked without writing a ZIP. Set a new version before releasing."
        continue
    }
    $pkg | Add-Member url "$base/download/$($rule.tagPrefix)-v$v/$file"
    $pkg | Add-Member zipSHA256 (Get-FileHash $zip).Hash.ToLowerInvariant()
    $packages[$id].versions[$v] = $pkg
    Get-FileHash $zip
}
$listing = Get-Content "$root/website/listing.json" -Raw | ConvertFrom-Json -AsHashtable
$listing.packages = $packages
$listing | ConvertTo-Json -Depth 14 | Set-Content "$out/index.json" -Encoding utf8NoBOM

}
