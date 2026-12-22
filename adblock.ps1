# System-wide ad + tracker blocking via AdGuard DNS (encrypted DNS-over-HTTPS).
# Blocks ads in every app and browser, games included, with no software running.
# Needs admin once (Windows only lets admins change DNS):   sudo .\adblock.ps1
# Undo:                                                     sudo .\adblock.ps1 -Off
param([switch]$Off)
$ErrorActionPreference = 'Stop'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'adblock: needs admin. Run:  sudo .\adblock.ps1' -ForegroundColor Yellow; return
}
$v4 = '94.140.14.14', '94.140.15.15'
$v6 = '2a10:50c0::ad1:ff', '2a10:50c0::ad2:ff'
$doh = 'https://dns.adguard-dns.com/dns-query'
$adapters = Get-NetAdapter | Where-Object Status -eq 'Up'

if ($Off) {
    # every adapter, connected or not (so switching to Wi-Fi later doesn't bring the blocking back)
    foreach ($a in Get-NetAdapter) { Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ResetServerAddresses -ErrorAction SilentlyContinue }
    foreach ($ip in $v4 + $v6) { Remove-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue }
    Clear-DnsClientCache
    Restart-Service Dnscache -Force -ErrorAction SilentlyContinue
    Start-Sleep 2
    $r = (Resolve-DnsName doubleclick.net -Type A -ErrorAction SilentlyContinue | Select-Object -First 1).IPAddress
    $msg = "adblock: off (DNS back to automatic). Ad test: doubleclick.net -> $r"
    Write-Host $msg -ForegroundColor White
    New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\Moonlight" | Out-Null
    "$(Get-Date -Format s) $msg" | Out-File "$env:LOCALAPPDATA\Moonlight\adblock.log" -Encoding utf8
    return
}

# register DoH templates so Windows encrypts the lookups
foreach ($ip in $v4 + $v6) {
    if (-not (Get-DnsClientDohServerAddress -ServerAddress $ip -ErrorAction SilentlyContinue)) {
        Add-DnsClientDohServerAddress -ServerAddress $ip -DohTemplate $doh -AllowFallbackToUdp $true -AutoUpgrade $true
    }
}
foreach ($a in $adapters) {
    Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ServerAddresses ($v4 + $v6)
    Write-Host "  $($a.Name): AdGuard DNS" -ForegroundColor Gray
}
Clear-DnsClientCache
Write-Host 'adblock: on. Test at https://adblock-tester.com  (undo: sudo .\adblock.ps1 -Off)' -ForegroundColor White
