. "$PSScriptRoot\mltest.ps1"
Write-Host ("fg: {0}" -f (Fg).Exe)
if ((Fg).Exe -like 'Roblox*') { 'Roblox in front: skipping (safe)'; exit 0 }
$hs = @(TiledNow)
Write-Host ("tiled windows on current workspaces: {0}" -f $hs.Count)
$rects = @()
foreach ($h in $hs) {
    $r = VRect $h
    $t = [MLT.In]::Title([IntPtr]$h)
    $rects += [pscustomobject]@{ H=$h; T=$t; L=$r.L; Top=$r.T; R=$r.R; B=$r.B }
    Write-Host ("  {0,-28} {1},{2} {3}x{4}" -f ($t.Substring(0,[Math]::Min(28,$t.Length))), $r.L, $r.T, ($r.R-$r.L), ($r.B-$r.T))
}
# detect overlaps among windows on the same monitor
function Overlaps($a,$b){ return ($a.L -lt $b.R-8) -and ($a.R -gt $b.L+8) -and ($a.Top -lt $b.B-8) -and ($a.B -gt $b.Top+8) }
$ov = 0
for ($i=0;$i -lt $rects.Count;$i++){ for ($j=$i+1;$j -lt $rects.Count;$j++){ if (Overlaps $rects[$i] $rects[$j]) { Write-Host ("  OVERLAP: [{0}] <> [{1}]" -f $rects[$i].T, $rects[$j].T) -ForegroundColor Yellow; $ov++ } } }
Write-Host ("overlaps found: {0}" -f $ov)
