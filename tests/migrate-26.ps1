# 2.6 keys: Super+V clipboard (floating moves to Super+Shift+V), Super+Tab overview (cycle focus moves to Super+Shift+Tab)
param([string]$File = "$HOME\.config\whkdrc")
$wk = [IO.File]::ReadAllText($File)
$wk = $wk -replace '(?m)^(\s*win\s*\+\s*shift\s*\+\s*v\s*:\s*)moonlight ask clip[ \t]*', '${1}komorebic toggle-float'
$wk = $wk -replace '(?m)^(\s*win\s*\+\s*v\s*:\s*)komorebic toggle-float[ \t]*', '${1}moonlight clipboard'
if ($wk -match '(?m)^\s*win\s*\+\s*tab\s*:\s*komorebic cycle-focus next') {
    $wk = $wk -replace '(?m)^(\s*win\s*\+\s*tab\s*:\s*)komorebic cycle-focus next[ \t]*', '${1}moonlight overview'
    if ($wk -notmatch '(?m)^\s*win\s*\+\s*shift\s*\+\s*tab\s*:') { $wk = $wk.TrimEnd() + "`r`nwin + shift + tab : komorebic cycle-focus next`r`n" }
}
if ($wk -notmatch 'moonlight clipboard' -and $wk -notmatch '(?m)^\s*win\s*\+\s*v\s*:') { $wk = $wk.TrimEnd() + "`r`nwin + v : moonlight clipboard`r`n" }
if ($wk -notmatch 'moonlight overview' -and $wk -notmatch '(?m)^\s*win\s*\+\s*tab\s*:') { $wk = $wk.TrimEnd() + "`r`nwin + tab : moonlight overview`r`n" }
if ($wk -notmatch 'moonlight roblox' -and $wk -notmatch '(?m)^\s*win\s*\+\s*b\s*:') { $wk = $wk.TrimEnd() + "`r`nwin + b : moonlight roblox`r`n" }
if ($wk -notmatch 'moonlight control' -and $wk -notmatch '(?m)^\s*win\s*\+\s*shift\s*\+\s*a\s*:') { $wk = $wk.TrimEnd() + "`r`nwin + shift + a : moonlight control`r`n" }
[IO.File]::WriteAllText($File, $wk, (New-Object Text.UTF8Encoding $false))
"keys migrated: $File"
