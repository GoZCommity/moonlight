. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { 'Roblox in front: aborting'; exit 1 }
$shell = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
function CountOverlaps {
  $hs=@(TiledNow); $r=@(); foreach($h in $hs){$v=VRect $h;$r+=[pscustomobject]@{L=$v.L;T=$v.T;R=$v.R;B=$v.B}}
  $o=0; for($i=0;$i -lt $r.Count;$i++){for($j=$i+1;$j -lt $r.Count;$j++){ if(($r[$i].L -lt $r[$j].R-10)-and($r[$i].R -gt $r[$j].L+10)-and($r[$i].T -lt $r[$j].B-10)-and($r[$i].B -gt $r[$j].T+10)){$o++}}}
  return $o
}
Write-Host ("tiled now: {0}, overlaps: {1}" -f @(TiledNow).Count, (CountOverlaps))
Write-Host '== forcing Rows layout (the one that overlapped) =='
& $shell tile change-layout rows; Start-Sleep -Milliseconds 1500
Write-Host ("after Rows + guard: overlaps = {0}" -f (CountOverlaps))
Start-Sleep -Milliseconds 800
Write-Host ("recheck (guard settled): overlaps = {0}" -f (CountOverlaps))
Write-Host '== back to BSP =='
& $shell tile change-layout bsp; Start-Sleep -Milliseconds 1200
Write-Host ("after BSP: overlaps = {0}" -f (CountOverlaps))
Get-Content "$env:LOCALAPPDATA\Moonlight\shell.log" | Select-Object -Last 8 | Where-Object { $_ -match 'float|overlap|tiler' }
