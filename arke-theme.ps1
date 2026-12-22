# Gives Arke (Moonlight's file manager, Super+E) Moonlight's monochrome look for the theme in use now. The shell does
# the same right before every Super+E start (Arke reads its settings only when it starts), so it always matches:
# "theme": "system" follows light/dark live, the accent is light gray on dark / dark gray on light, solid background
# (mica would tint it with the wallpaper's colors), no tray icon, and it closes for real (memory back at once).
# Only these keys are touched (plain text replacement); every other Arke setting stays yours.
$f = Join-Path $env:APPDATA 'Arke\settings.json'
$light = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' -ErrorAction SilentlyContinue).AppsUseLightTheme -eq 1
$want = [ordered]@{ theme = '"system"'; accent = $(if ($light) { '"#3a3a3a"' } else { '"#d8d8d8"' }); dark_shade = '"black"'; tint = '"none"'; material = '"solid"'
    tray_icon = 'false'; keep_running = 'false'; win_e_opens_arke = 'false' }
if (-not (Test-Path $f)) {
    # before Arke's first start: just these, Arke fills in the rest
    New-Item -ItemType Directory -Force (Split-Path $f) | Out-Null
    $body = ($want.Keys | ForEach-Object { "  `"$_`": $($want[$_])" }) -join ",`n"
    [IO.File]::WriteAllText($f, "{`n$body`n}", (New-Object Text.UTF8Encoding $false)); 'arke: look set (new settings)'; return
}
if (Get-Process arke -ErrorAction SilentlyContinue) { 'arke: running, the look is applied at its next start'; return }
$t = [IO.File]::ReadAllText($f); $n = $t
foreach ($k in $want.Keys) { $n = [regex]::Replace($n, "(`"$k`"\s*:\s*)(`"[^`"]*`"|true|false|null)", ('${1}' + $want[$k])) }
if ($n -ne $t) { [IO.File]::WriteAllText($f, $n, (New-Object Text.UTF8Encoding $false)); "arke: Moonlight look applied ($(if ($light) { 'light' } else { 'dark' }))" } else { 'arke: already in the Moonlight look' }
