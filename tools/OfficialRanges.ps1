function Convert-OfficialRanges([string]$text, [string]$name) {
    $pattern = '(?m)^(range FakeAnimationKey m_LocalPosition\.)x( 0 (?:0\.0166666675|0\.3|1) 0 0 [^\r\n]+)(\r?\n)\1y\2\3\1z\2\3'
    $pairs = [regex]::Matches($text, $pattern)
    Write-Host "$name official redundant Y/Z duration marker pairs = $($pairs.Count)"
    return $text -creplace $pattern, '$1x$2$3'
}

# The official build turns the FX layer off when After starts, so After and Reset
# do not play. APL Next leaves out that transition when a library has After clips.
function Remove-OfficialPlayEdge([string]$text, [string]$name) {
    # The Space layer has the same transition and keeps it, so match the one after AnimPoseFace.
    $pattern = '(?m)^(edge OnIdle -> OnToOff False 0 0 True 0 AnimPose)Face(_[^/\s]+/IfNot/0\r?\n)\1Play\2'
    $count = [regex]::Matches($text, $pattern).Count
    if ($count -ne 1) { throw "Expected one official FX layer transition in $name, found $count" }
    return $text -creplace $pattern, '$1Face$2'
}
