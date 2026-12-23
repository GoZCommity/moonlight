. "$PSScriptRoot\mltest.ps1"
if ((Fg).Exe -like 'Roblox*') { 'Roblox in front: aborting'; exit 1 }
$shell = "$env:LOCALAPPDATA\Programs\Moonlight\bin\moonlight-shell.exe"
function Overlaps { $hs=@(TiledNow); $r=@(); foreach($h in $hs){$v=VRect $h;$r+=$v}; $o=0
  for($i=0;$i -lt $r.Count;$i++){for($j=$i+1;$j -lt $r.Count;$j++){ if(($r[$i].L -lt $r[$j].R-10)-and($r[$i].R -gt $r[$j].L+10)-and($r[$i].T -lt $r[$j].B-10)-and($r[$i].B -gt $r[$j].T+10)){$o++}}}; return $o }
Write-Host "== open 3 windows that each refuse to shrink below 760x560 =="
$p1 = Start-Process "$PSScriptRoot\minwin.exe" -PassThru -ArgumentList 'MinA',760,560; Start-Sleep -Milliseconds 900
$p2 = Start-Process "$PSScriptRoot\minwin.exe" -PassThru -ArgumentList 'MinB',760,560; Start-Sleep -Milliseconds 900
$p3 = Start-Process "$PSScriptRoot\minwin.exe" -PassThru -ArgumentList 'MinC',760,560; Start-Sleep -Milliseconds 1200
Write-Host ("BSP: tiled={0} overlaps={1}" -f @(TiledNow).Count,(Overlaps))
& $shell tile change-layout rows; Start-Sleep -Milliseconds 2500
Write-Host ("Rows+guard: tiled={0} overlaps={1}  (overflow should be floated)" -f @(TiledNow).Count,(Overlaps))
& $shell tile change-layout columns; Start-Sleep -Milliseconds 2500
Write-Host ("Columns+guard: tiled={0} overlaps={1}" -f @(TiledNow).Count,(Overlaps))
& $shell tile change-layout bsp; Start-Sleep -Milliseconds 1500
Write-Host ("BSP: overlaps={0}" -f (Overlaps))
Stop-Process -Id $p1.Id,$p2.Id,$p3.Id -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
Get-Content "$env:LOCALAPPDATA\Moonlight\shell.log" | Select-Object -Last 10 | Where-Object { $_ -match 'float|refused|overlap' }
