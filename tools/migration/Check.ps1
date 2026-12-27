#requires -Version 7.2
param([Parameter(Mandatory)][string]$Project)
$ErrorActionPreference='Stop'
$root=(Get-Item -LiteralPath $Project).FullName
if(!(Test-Path -LiteralPath "$root/ProjectSettings/ProjectVersion.txt")){throw '请选择 Unity 工程目录'}
$official='com.hhotatea.avatar-pose-library'
$extension='com.gcnwm.apl-folder-import'
$next='me.zois.avatar-pose-library'
$level=0
function Report($severity,$reason){
    $script:level=[Math]::Max($script:level,$severity)
    Write-Output $reason
}
if((Test-Path -LiteralPath "$root/Temp/UnityLockfile") -or (Get-CimInstance Win32_Process -Filter "Name='Unity.exe'"|Where-Object {
    $_.CommandLine.Replace('/','\').Contains($root,[StringComparison]::OrdinalIgnoreCase)
})){Report 1 "$root 正在使用，请先关闭 Unity"}
$packages=@{}
foreach($dir in Get-ChildItem -Directory -LiteralPath "$root/Packages"){
    $path=Join-Path $dir.FullName package.json
    if(!(Test-Path -LiteralPath $path)){continue}
    $meta=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json -AsHashtable
    $packages[$meta.name]=$meta.version
    if($meta.name -in $official,$extension,$next){Report 0 "$path $($meta.version)";continue}
    if($meta.vpmDependencies.$official -or $meta.dependencies.$official){
        Report 2 "$path 硬依赖官方包，请先更新或移除 $($meta.name)"
    }
}
if($packages[$next] -and ($packages[$official] -or $packages[$extension])){Report 2 '新旧包同时存在，请恢复备份后重新换包'}
if(!$packages[$next] -and $packages[$official] -ne '1.2.44'){Report 1 '未找到官方 1.2.44，请核对 Packages 和安装方式'}
if($packages[$extension] -and $packages[$extension] -ne '1.1.0'){Report 1 '旧扩展版本未经验证，请先在副本演练'}
if(!$packages[$extension]){Report 0 '未安装旧扩展'}
$seen=@{}
foreach($file in Get-ChildItem -Recurse -File -LiteralPath "$root/Assets","$root/Packages"){
    $path=$file.FullName
    if($file.Extension -eq '.meta'){
        $m=Select-String -LiteralPath $path -Pattern '^guid:\s*(\w{32})'|Select-Object -First 1
        if(!$m){continue}
        $guid=$m.Matches[0].Groups[1].Value
        if($seen[$guid]){Report 2 "重复 GUID $guid $path 和 $($seen[$guid])，先移除重复副本"}
        $seen[$guid]=$path
        if($guid -eq '50a4ff4bbe9d7e94d87e1d2b7eb12833' -and $path.StartsWith("$root\Assets\")){Report 2 "$path 手动导入组件，请备份后移除脚本副本"}
    }
    if($file.Extension -notin '.cs','.asmdef','.asmref'){continue}
    if($path.StartsWith("$root\Packages\") -and [IO.Path]::GetRelativePath("$root/Packages",$path).Split('\')[0] -in $official,$extension,$next){continue}
    $code=Get-Content -Raw -LiteralPath $path
    if($code -match 'class\s+AvatarPoseLibrary\b|class\s+DataConvertPlugin\b'){Report 2 "$path 疑似重复官方脚本，请先核对并移除副本"}
    elseif($code -match 'com\.hhotatea\.avatar[_-]pose[_-]library|Gcnwm\.AplFolderImport|AnimPosePlay_'){Report 1 "$path 引用了旧接口，请在副本检查编译及构建顺序"}
}
Write-Output @('可以升级','需要先处理','不能升级')[$level]
