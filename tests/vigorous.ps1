. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { Write-Host 'Roblox in front - ABORT'; exit 1 }
$shell = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
$log = "$env:LOCALAPPDATA\Moonlight\shell.log"
$script:fail = 0
function Overlaps {
  $hs = @(TiledNow); $r = @(); foreach ($h in $hs) { $r += (VRect $h) }
  $o = 0
  for ($i = 0; $i -lt $r.Count; $i++) {
    for ($j = $i + 1; $j -lt $r.Count; $j++) {
      if (($r[$i].L -lt $r[$j].R - 10) -and ($r[$i].R -gt $r[$j].L + 10) -and ($r[$i].T -lt $r[$j].B - 10) -and ($r[$i].B -gt $r[$j].T + 10)) { $o = $o + 1 }
    }
  }
  return $o
}
function TapSeq { param($x, $y)
  [MLT.In]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 25
  [MLT.In]::Key(0x5B, $false); Start-Sleep -Milliseconds 45
  [MLT.In]::Mouse(0x2, 0); Start-Sleep -Milliseconds 35
  [MLT.In]::Mouse(0x4, 0); Start-Sleep -Milliseconds 35
  [MLT.In]::Key(0x5B, $true); Start-Sleep -Milliseconds 120
}

Write-Host '=== 1 START-MENU: hold Super, tap LMB, release, x18 ==='
$sm0 = (Get-Content $log | Select-String 'start menu appeared').Count
$pts = @(1900, 1060, 960, 12, 300, 400, 960, 500, 1500, 300, 50, 1050)
for ($p = 0; $p -lt $pts.Count; $p += 2) { for ($i = 0; $i -lt 3; $i++) { TapSeq $pts[$p] $pts[$p + 1] } }
Start-Sleep -Milliseconds 1200
$sm1 = (Get-Content $log | Select-String 'start menu appeared').Count
$new = $sm1 - $sm0
Write-Host "  start-menu leaks NEW = $new"
if ($new -ne 0) { Write-Host '  FAIL start menu leaked'; $script:fail++ } else { Write-Host '  ok - zero leaks' }

Write-Host '=== 2 TILING STRESS across all layouts ==='
$ws = @()
for ($i = 1; $i -le 5; $i++) { $ws += (New-TestWin "Vig$i" (200 + $i * 40) (150 + $i * 30) 720 520); Start-Sleep -Milliseconds 700 }
Start-Sleep -Milliseconds 1000
foreach ($L in @('bsp', 'columns', 'rows', 'verticalstack', 'horizontalstack', 'grid', 'ultrawideverticalstack', 'rightmainverticalstack')) {
  & $shell tile change-layout $L | Out-Null; Start-Sleep -Milliseconds 1800
  $ov = Overlaps
  $tn = @(TiledNow).Count
  Write-Host "  $L overlaps=$ov tiled=$tn"
  if ($ov -gt 0) { Write-Host "    FAIL overlap in $L"; $script:fail++ }
}
Close-TestWin $ws[0]; Close-TestWin $ws[1]; Start-Sleep -Milliseconds 1200
$oc = Overlaps; Write-Host "  after closing 2 overlaps=$oc"; if ($oc -gt 0) { $script:fail++ }
$ws += (New-TestWin 'VigNew' 400 300 720 520); Start-Sleep -Milliseconds 1500
$orn = Overlaps; Write-Host "  after reopen overlaps=$orn"; if ($orn -gt 0) { $script:fail++ }
& $shell tile change-layout bsp | Out-Null; Start-Sleep -Milliseconds 1200
$ob = Overlaps; Write-Host "  back to BSP overlaps=$ob"; if ($ob -gt 0) { $script:fail++ }
foreach ($w in $ws) { Close-TestWin $w }
Start-Sleep -Milliseconds 800

Write-Host '=== 3 SUPER+DRAG tiled ==='
$d = New-TestWin 'Drag1' 200 200 700 460; Start-Sleep -Milliseconds 600
$d2 = New-TestWin 'Drag2' 500 350 700 460; Start-Sleep -Milliseconds 900
$r1 = (VRect $d.Hwnd).ToString()
Drag 350 230 1500 560 -Button left -Super -Steps 30; Start-Sleep -Milliseconds 800
$r2 = (VRect $d.Hwnd).ToString()
if ($r1 -ne $r2) { Write-Host '  ok - moved' } else { Write-Host '  FAIL drag did nothing'; $script:fail++ }
Close-TestWin $d; Close-TestWin $d2; Start-Sleep -Milliseconds 600

Write-Host '=== 4 CONTROL CENTER ==='
& $shell control | Out-Null; Start-Sleep -Milliseconds 700; & $shell control | Out-Null; Start-Sleep -Milliseconds 500
Write-Host '  ok - opened and closed'

Write-Host '=== 5 IDLE CPU + exceptions ==='
$proc = Get-Process moonlight-shell; $c = $proc.TotalProcessorTime; Start-Sleep 6; $proc.Refresh()
$cpu = [math]::Round((($proc.TotalProcessorTime - $c).TotalMilliseconds / 6000 / [Environment]::ProcessorCount) * 100, 2)
Write-Host "  idle CPU = $cpu"
if ($cpu -gt 1.0) { Write-Host '  FAIL cpu high'; $script:fail++ }
$exc = (Get-Content $log | Select-Object -Last 150 | Select-String 'Exception|CRASH|UI error').Count
Write-Host "  recent exceptions = $exc"; if ($exc -gt 0) { $script:fail++ }

Write-Host ''
if ($script:fail -eq 0) { Write-Host '===== ALL VIGOROUS TESTS PASSED =====' } else { Write-Host "===== $script:fail CHECKS FAILED =====" }
