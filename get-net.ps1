# Fetches Arke (the Super+E file manager, %LOCALAPPDATA%\Moonlight\bin\arke) and the tools behind Moonlight VPN into %LOCALAPPDATA%\Moonlight\bin\net (no prompts, nothing installed
# system-wide; Moonlight Net's one-time setup copies them into Program Files the first time a button is used).
#   GoodbyeDPI  gets past DPI site blocking          github.com/ValdikSS/GoodbyeDPI
#   Tor         free country exits, no account       torproject.org
#   sing-box    sends each app where you choose      github.com/SagerNet/sing-box
# Versions and SHA-256 are pinned: a file that doesn't match is thrown away.
param([switch]$Force)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'dl.ps1')
$net = Join-Path $env:LOCALAPPDATA 'Moonlight\bin\net'
$pins = [ordered]@{
    goodbyedpi = @{ Name = 'GoodbyeDPI'; Ver = '0.2.3rc3-2'; Url = 'https://github.com/ValdikSS/GoodbyeDPI/releases/download/0.2.3rc3/goodbyedpi-0.2.3rc3-2.zip'; Sha = '37f96b32d050dadcc930a639eba68e1ccd57ed5c04a5f77dfca908f01905a4c5' }
    tor        = @{ Name = 'Tor'; Ver = '16.0.4'; Url = 'https://dist.torproject.org/torbrowser/16.0.4/tor-expert-bundle-windows-x86_64-16.0.4.tar.gz'; Sha = 'a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9' }
    arke       = @{ Name = 'Arke'; Ver = '0.14.0'; Url = 'https://github.com/Koimsurai/Arke/releases/download/v0.14.0/arke-0.14.0.exe'; Sha = 'e6e59683c9317b58821ac49db95beecd17528d2f611eec4ef2f40e6fca0b92c7'; Dir = 'arke' }
    'sing-box' = @{ Name = 'sing-box'; Ver = '1.14.10'; Url = 'https://github.com/SagerNet/sing-box/releases/download/v1.14.10/sing-box-1.14.10-windows-amd64.zip'; Sha = 'd7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77' }
}
New-Item -ItemType Directory -Force $net | Out-Null
foreach ($k in $pins.Keys) {
    $p = $pins[$k]; $home2 = if ($p.Dir) { Join-Path (Split-Path $net) $p.Dir } else { $net }; New-Item -ItemType Directory -Force $home2 | Out-Null; $mark = Join-Path $home2 "$k.version"
    if (-not $Force -and (Test-Path $mark) -and (Get-Content $mark -Raw).Trim() -eq $p.Ver) { Write-Host "  [ok] $($p.Name) $($p.Ver) already here" -ForegroundColor DarkGray; continue }
    # each download gets its own empty folder; nothing in it runs until it has passed its checksum
    $work = Join-Path $env:TEMP ("moonlight-net-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force $work | Out-Null
    try {
        $file = Join-Path $work ([IO.Path]::GetFileName($p.Url))
        Save-Download $p.Name $p.Url $file $p.Sha
        $x = Join-Path $work 'x'; New-Item -ItemType Directory $x | Out-Null
        if ($k -eq 'arke') { Copy-Item $file (Join-Path $home2 'arke.exe') -Force; Set-Content $mark $p.Ver; continue }   # portable: the exe is the app
        if ($file -like '*.tar.gz') { tar -xzf $file -C $x } else { Expand-Archive $file $x -Force }
        switch ($k) {
            'goodbyedpi' {
                $src = Get-ChildItem $x -Recurse -Directory -Filter x86_64 | Select-Object -First 1
                $d = Join-Path $net 'goodbyedpi'; New-Item -ItemType Directory -Force $d | Out-Null
                Copy-Item "$($src.FullName)\*" $d -Force
                $lic = Get-ChildItem $x -Recurse -Directory -Filter licenses | Select-Object -First 1; if ($lic) { Copy-Item $lic.FullName $d -Recurse -Force }
                if ((Get-AuthenticodeSignature "$d\WinDivert64.sys").Status -ne 'Valid') { throw 'the WinDivert driver is not properly signed' }
            }
            'tor' {
                $t = Join-Path $net 'tor'; if (Test-Path $t) { Remove-Item $t -Recurse -Force }; Copy-Item (Join-Path $x 'tor') $t -Recurse -Force
                # country database where the helper reads it (tor-data\tor\geoip), plus Tor's own fallback in AppData
                $geo = Get-ChildItem $x -Recurse -Filter geoip | Select-Object -First 1
                foreach ($gd in (Join-Path $net 'tor-data\tor'), (Join-Path $env:APPDATA 'tor')) { New-Item -ItemType Directory -Force $gd | Out-Null; Copy-Item (Join-Path $geo.DirectoryName 'geoip*') $gd -Force }
            }
            'sing-box' {
                $exe = Get-ChildItem $x -Recurse -Filter sing-box.exe | Select-Object -First 1
                $d = Join-Path $net 'sing-box'; New-Item -ItemType Directory -Force $d | Out-Null
                Copy-Item $exe.FullName $d -Force; Get-ChildItem $exe.DirectoryName -Filter LICENSE* | Copy-Item -Destination $d -Force
            }
        }
        Set-Content $mark $p.Ver
    }
    finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
}
"Moonlight VPN tools ready in $net"
