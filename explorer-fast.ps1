# Faster File Explorer, per user (no admin). -Undo puts back what was there before.
#  * folders aren't sniffed to guess their type (the classic "Working on it..." in big folders)
#  * Home and Gallery leave the sidebar (they load recent + cloud files on every open); opens on This PC
#  * no recent / frequent tracking, no OneDrive-style ads in the window
param([switch]$Undo)
$save = Join-Path $env:LOCALAPPDATA 'Moonlight\explorer-before.json'
$items = @(
    @{ K = 'HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell'; N = 'FolderType'; V = 'NotSpecified'; T = 'String' },
    @{ K = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'; N = 'LaunchTo'; V = 1; T = 'DWord' },
    @{ K = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'; N = 'ShowSyncProviderNotifications'; V = 0; T = 'DWord' },
    @{ K = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer'; N = 'ShowRecent'; V = 0; T = 'DWord' },
    @{ K = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer'; N = 'ShowFrequent'; V = 0; T = 'DWord' },
    @{ K = 'HKCU:\Software\Classes\CLSID\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}'; N = 'System.IsPinnedToNameSpaceTree'; V = 0; T = 'DWord' },   # Home
    @{ K = 'HKCU:\Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}'; N = 'System.IsPinnedToNameSpaceTree'; V = 0; T = 'DWord' }    # Gallery
)
if ($Undo) {
    if (-not (Test-Path $save)) { 'explorer: nothing to undo'; return }
    foreach ($b in (Get-Content $save -Raw | ConvertFrom-Json)) {
        if ($null -eq $b.Old) { Remove-ItemProperty $b.K $b.N -ErrorAction SilentlyContinue } else { Set-ItemProperty $b.K $b.N $b.Old }
    }
    Remove-Item $save; 'explorer: settings put back'; return
}
if (-not (Test-Path $save)) {
    $before = foreach ($i in $items) { [pscustomobject]@{ K = $i.K; N = $i.N; Old = (Get-ItemProperty $i.K -Name $i.N -ErrorAction SilentlyContinue).($i.N) } }
    New-Item -ItemType Directory -Force (Split-Path $save) | Out-Null; $before | ConvertTo-Json | Set-Content $save
}
foreach ($i in $items) { if (-not (Test-Path $i.K)) { New-Item $i.K -Force | Out-Null }; New-ItemProperty $i.K -Name $i.N -Value $i.V -PropertyType $i.T -Force | Out-Null }
'explorer: fast settings on (new windows use them)'
