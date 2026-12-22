# Moonlight installer downloads: one line per file with a live bar that fills by the bytes really received,
#   GoodbyeDPI   ━━━━━━━━━━━━━━━━━━━━──────────   64 %    0.7 / 1.0 MB    2.4 MB/s  /
# plus the speed and a spinner, so it is always clear that something is happening. Every file is checked against
# its published SHA-256 before it is used.   . .\dl.ps1 ; Save-Download 'Name' $url $file $sha256
function Format-MB([double]$b) { '{0:N1}' -f ($b / 1MB) }

function Save-Download([string]$Name, [string]$Url, [string]$OutFile, [string]$Sha256 = '', [int]$Tries = 3) {
    $script:barLen = 0
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $spin = [char[]]'|/-\'; $width = 30
    $fancy = $true; try { [Console]::OutputEncoding = [Text.Encoding]::UTF8; $null = [Console]::CursorLeft } catch { $fancy = $false }
    for ($try = 1; $try -le $Tries; $try++) {
        $resp = $null; $in = $null; $out = $null
        try {
            $req = [Net.HttpWebRequest]::Create($Url)
            $req.UserAgent = 'Moonlight-installer'; $req.Timeout = 30000; $req.ReadWriteTimeout = 30000; $req.AllowAutoRedirect = $true
            $resp = $req.GetResponse(); $total = [double]$resp.ContentLength
            $in = $resp.GetResponseStream(); $out = [IO.File]::Create($OutFile)
            $buf = New-Object byte[] 65536; $got = 0.0; $sw = [Diagnostics.Stopwatch]::StartNew()
            $lastDraw = -1000; $winBytes = 0.0; $winStart = 0.0; $speed = 0.0; $frame = 0
            while (($n = $in.Read($buf, 0, $buf.Length)) -gt 0) {
                $out.Write($buf, 0, $n); $got += $n
                $ms = $sw.Elapsed.TotalMilliseconds
                if ($ms - $winStart -ge 400) { $speed = ($got - $winBytes) / (($ms - $winStart) / 1000); $winBytes = $got; $winStart = $ms }
                if ($ms - $lastDraw -ge 80) { $lastDraw = $ms; $frame++; Show-Bar $Name $got $total $speed $spin[$frame % $spin.Length] $width $fancy }
            }
            $out.Close(); $out = $null
            Show-Bar $Name $got $total ($got / [math]::Max(0.001, $sw.Elapsed.TotalSeconds)) ' ' $width $fancy
            if ($total -gt 0 -and $got -lt $total) { throw "the download stopped early ($(Format-MB $got) of $(Format-MB $total) MB)" }
            if ($Sha256) {
                $h = (Get-FileHash $OutFile -Algorithm SHA256).Hash.ToLower()
                if ($h -ne $Sha256.ToLower()) { throw 'the file does not match its published checksum' }
            }
            if ($fancy) { Write-Host '  ✓' -ForegroundColor White } else { Write-Host "  [ok] $Name" }
            return
        }
        catch {
            if ($fancy) { Write-Host '' }
            Write-Host "  [..] $Name`: $($_.Exception.Message)$(if ($try -lt $Tries) { ' - trying again' })" -ForegroundColor DarkYellow
            Remove-Item $OutFile -Force -ErrorAction SilentlyContinue
            if ($try -ge $Tries) { throw "$Name could not be downloaded: $($_.Exception.Message)" }
            Start-Sleep -Seconds (2 * $try)
        }
        finally { if ($out) { $out.Close() }; if ($in) { $in.Close() }; if ($resp) { $resp.Close() } }
    }
}

function Show-Bar($Name, [double]$got, [double]$total, [double]$speed, $spinner, [int]$width, [bool]$fancy) {
    if (-not $fancy) { return }
    $label = $Name.PadRight(12).Substring(0, 12)
    if ($total -gt 0) {
        $k = [math]::Min(1.0, $got / $total); $fill = [int][math]::Round($k * $width)
        $bar = ('━' * $fill) + ('─' * ($width - $fill))
        $pct = '{0,3} %' -f [int]($k * 100)
        $size = '{0,6} / {1} MB' -f (Format-MB $got), (Format-MB $total)
    } else {
        # size unknown: a block that sweeps back and forth, and the MB so far
        $pos = [int]((Get-Date).Millisecond / 1000 * ($width - 6)); $bar = ('─' * $pos) + '━━━━━━' + ('─' * ($width - 6 - $pos)); $pct = '  … '
        $size = '{0,6} MB' -f (Format-MB $got)
    }
    $spd = if ($speed -gt 0) { '{0,6} MB/s' -f ('{0:N1}' -f ($speed / 1MB)) } else { '          ' }
    $line = "  $label $bar  $pct   $size   $spd  $spinner"
    # pad only over what the previous frame drew, so the tick lands right after the line when it is done
    $pad = [math]::Max($line.Length, $script:barLen); $script:barLen = $line.Length
    [Console]::Write("`r" + $line.PadRight($pad))
}
