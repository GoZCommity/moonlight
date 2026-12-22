# Finds Start menu / desktop shortcuts whose icon or target points at a file that no longer exists
# (Roblox and other self-updating apps move to a new versioned folder on every update) and repairs them.
# Usage: .\fix-icons.ps1 [-WhatIf]
param([switch]$WhatIf)
$sh = New-Object -ComObject WScript.Shell
$roots = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs", "$env:USERPROFILE\Desktop", "$env:USERPROFILE\Documents\Desktop Shortcuts"
$fixed = 0
foreach ($lnk in Get-ChildItem $roots -Recurse -Filter *.lnk -ErrorAction SilentlyContinue) {
    try { $s = $sh.CreateShortcut($lnk.FullName) } catch { continue }
    $iconPath = ($s.IconLocation -split ',')[0]
    $iconOk = (-not $iconPath) -or (Test-Path -LiteralPath ([Environment]::ExpandEnvironmentVariables($iconPath)))
    $targetOk = (-not $s.TargetPath) -or (Test-Path -LiteralPath $s.TargetPath)
    if ($iconOk -and $targetOk) { continue }
    # look for the same exe in the newest sibling version folder (e.g. Roblox\Versions\version-xxxx\RobloxPlayerBeta.exe)
    $want = if (-not $targetOk) { Split-Path $s.TargetPath -Leaf } else { Split-Path $iconPath -Leaf }
    $base = Split-Path (Split-Path $(if (-not $targetOk) { $s.TargetPath } else { $iconPath }) -Parent) -Parent
    $new = Get-ChildItem $base -Recurse -Filter $want -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    "{0}`n  target: {1} ({2})`n  icon:   {3} ({4})`n  newest: {5}" -f $lnk.Name, $s.TargetPath, $(if ($targetOk) { 'ok' } else { 'MISSING' }), $s.IconLocation, $(if ($iconOk) { 'ok' } else { 'MISSING' }), $new.FullName
    if ($new -and -not $WhatIf) {
        if (-not $targetOk) { $s.TargetPath = $new.FullName; $s.WorkingDirectory = $new.DirectoryName }
        $s.IconLocation = "$($new.FullName),0"; $s.Save(); $fixed++; '  -> repaired'
    }
}
"repaired $fixed shortcut(s)"
