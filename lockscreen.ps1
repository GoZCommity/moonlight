# Sets the lock screen picture (per-user, no admin) and turns off Spotlight "fun facts" ads on it.
# Must run in Windows PowerShell 5.1 (WinRT projection). Usage: .\lockscreen.ps1 -Path C:\...\eclipse.png
param([string]$Path, [switch]$Revert)
$cdm = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'
if ($Revert) {   # Windows' own lock screen back: Spotlight on, the default picture
    foreach ($n in 'RotatingLockScreenEnabled', 'RotatingLockScreenOverlayEnabled', 'SubscribedContent-338387Enabled') { Remove-ItemProperty $cdm $n -ErrorAction SilentlyContinue }
    $Path = "$env:SystemRoot\Web\Screen\img100.jpg"
    if (-not (Test-Path $Path)) { 'no default picture'; exit 0 }
} else {
    foreach ($n in 'RotatingLockScreenEnabled', 'RotatingLockScreenOverlayEnabled', 'SubscribedContent-338387Enabled') {
        Set-ItemProperty $cdm $n 0 -Type DWord -ErrorAction SilentlyContinue
    }
}
$Path = (Resolve-Path $Path).ProviderPath
Add-Type -AssemblyName System.Runtime.WindowsRuntime
[void][Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
[void][Windows.System.UserProfile.LockScreen, Windows.System.UserProfile, ContentType = WindowsRuntime]
$ext = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
$opT = ($ext | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
$actT = ($ext | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' })[0]
$t = $opT.MakeGenericMethod([Windows.Storage.StorageFile]).Invoke($null, @([Windows.Storage.StorageFile]::GetFileFromPathAsync($Path)))
[void]$t.Wait(-1); $file = $t.Result
$t2 = $actT.Invoke($null, @([Windows.System.UserProfile.LockScreen]::SetImageFileAsync($file)))
[void]$t2.Wait(-1)
"lockscreen: $Path"
