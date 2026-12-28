param([Parameter(Mandatory)][string]$Project)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../OfficialRanges.ps1"
function Read-Build($name){
    $raw=Get-Content -LiteralPath "$Project/$name.txt" -Raw
    if ($name -match "^(old|back)-") { $raw = Convert-OfficialRanges $raw $name }
    $lines=$raw.TrimEnd([char]10,[char]13) -split "\r?\n"
    if(!($lines -match '^param AnimPosePlay_') -or !($lines -match '^controller ')){throw $name}
    foreach($line in $lines){
        if($line -notmatch '^menu '){$line;continue}
        if($line -notmatch '^menu (.+?) (SubMenu|Toggle|RadialPuppet|Button|TwoAxisPuppet|FourAxisPuppet) (.*)$'){throw $line}
        $path=$Matches[1]
        $kind=$Matches[2]
        $value=$Matches[3]
        if($path -match '/(Settings|Pose options)(/|$)'){
            $path=$path.Split('/')[1]+'/'+($path.Split('/').Count)
        }
        "$path $kind "+($value -replace ' (128|256)x(128|256) ',' mapped ')
    }
}
function Compare-Build($a,$b){
    $left=@(Read-Build $a)
    $right=@(Read-Build $b)
    if($left.Count -ne $right.Count){throw "length $a $b"}
    for($i=0;$i -lt $left.Count;$i++){
        if($left[$i] -cne $right[$i]){throw "$a $b line $i $($left[$i]) <> $($right[$i])"}
    }
    "$a = $b ($($left.Count) lines, $(($left -match '^param ').Count) parameters)"
}
foreach($name in 'Fixture','Base','Variant','Nested'){
    Compare-Build "old-$name" "open-$name"
    Compare-Build "again-$name" "back-$name"
    if((Get-FileHash "$Project/old-$name.txt").Hash -ne (Get-FileHash "$Project/restored-$name.txt").Hash){throw "rollback $name"}
    "restored $name byte identical"
}
Compare-Build old-Base late-Later
foreach($file in Get-ChildItem -LiteralPath $Project -Filter 'old-*.json'){
    $expected=Get-Content -Raw -LiteralPath $file.FullName
    foreach($stage in 'open','edit','restored'){
        $actual=Get-Content -Raw -LiteralPath ($file.FullName.Replace('old-',"$stage-"))
        if(($actual -replace '"localId":"","sourceKey":"",|"menuLanguage":"",','') -cne $expected){throw "data $stage $file"}
    }
    "verified $($file.Name)"
}
foreach($stage in 'open','again'){
    $menu=Get-Content "$Project/$stage-Fixture.txt"
    foreach($pattern in '/AvatarPoseLibrary SubMenu  1 256x256','/Poses0 SubMenu  1 256x256','/Poses0/.* Toggle .* 1 256x256','/Poses0/Clip1 Toggle .* 2 - ','/Poses1/Clip1 Toggle .* 5 32x32'){
        if(!($menu -match $pattern)){throw "missing $stage $pattern"}
    }
}
if(!(Select-String "$Project/edited.yaml" -Pattern 'localId: \w') -or (Select-String "$Project/back.yaml" -Pattern 'localId:')){throw 'ID rollback'}
'verified icons, edited IDs and removal on legacy save'
