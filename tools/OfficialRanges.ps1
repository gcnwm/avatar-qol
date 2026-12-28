function Convert-OfficialRanges([string]$text, [string]$name) {
    $pattern = '(?m)^(range FakeAnimationKey m_LocalPosition\.)x( 0 (?:0\.0166666675|0\.3|1) 0 0 [^\r\n]+)(\r?\n)\1y\2\3\1z\2\3'
    $pairs = [regex]::Matches($text, $pattern)
    Write-Host "$name official redundant Y/Z duration marker pairs = $($pairs.Count)"
    return $text -creplace $pattern, '$1x$2$3'
}
