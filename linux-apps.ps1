# OPTIONAL, needs admin (one UAC prompt) + a reboot: turns on real Linux app support (WSL + Ubuntu).
# After this, double-clicking .deb/.AppImage/.rpm files can install and run them for real (GUI apps show as normal windows).
# Run it yourself when you want it:   sudo linux-apps      (or: .\linux-apps.ps1 from an admin terminal)
wsl.exe --install --no-distribution
Write-Host ''
Write-Host 'Reboot, then run:  wsl --install -d Ubuntu' -ForegroundColor White
