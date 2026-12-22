# Moonlight updater. Updates come from GitHub releases of the repo named in update-source.json
# ({"repo": "owner/name"}; %LOCALAPPDATA%\Moonlight\update-source.json overrides the shipped one).
# A release needs a tag like v2.1.0 and the asset Moonlight-Setup.zip (build-installer.ps1 makes it).
#   update.ps1 -Check            prints {"current","latest","newer","notes","error"} as JSON (and caches it)
#   update.ps1 -Install          downloads the newest release and installs it over this one (settings kept)
#   update.ps1 -Install -Zip X   installs from a Moonlight-Setup.zip you already have (offline)
param([switch]$Check, [switch]$Install, [string]$Zip, [switch]$Quiet)
$ErrorActionPreference = 'Stop'
$P = $PSScriptRoot
$D = Join-Path $env:LOCALAPPDATA 'Moonlight'
New-Item -ItemType Directory -Force $D | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Current { try { (Get-Content (Join-Path $P 'VERSION') -Raw).Trim() } catch { '0.0.0' } }
function Repo {
    foreach ($f in (Join-Path $D 'update-source.json'), (Join-Path $P 'update-source.json')) {
        if (Test-Path $f) { try { $r = (Get-Content $f -Raw | ConvertFrom-Json).repo; if ($r -match '^[\w.-]+/[\w.-]+$') { return $r } } catch {} }
    }
    return ''
}
function Ver([string]$s) { $s = ($s -replace '^[vV]', '') -replace '[^0-9.].*$', ''; try { [version]($s + ('.0' * [math]::Max(0, 2 - ($s.Split('.').Count - 1)))) } catch { [version]'0.0.0' } }
function Latest {
    $repo = Repo
    if (-not $repo) { throw 'No update source yet: set the GitHub repo in Moonlight Settings > Update.' }
    $h = @{ 'User-Agent' = 'Moonlight-Updater'; 'Accept' = 'application/vnd.github+json' }
    $rel = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -Headers $h -TimeoutSec 20
    $asset = $rel.assets | Where-Object name -eq 'Moonlight-Setup.zip' | Select-Object -First 1
    $sum = $rel.assets | Where-Object name -eq 'Moonlight-Setup.zip.sha256' | Select-Object -First 1
    [pscustomobject]@{ tag = $rel.tag_name; notes = [string]$rel.body; url = $asset.browser_download_url; sha = $sum.browser_download_url; page = $rel.html_url; repo = $repo }
}

if ($Check -or -not $Install) {
    $out = [ordered]@{ current = Current; latest = ''; newer = $false; notes = ''; page = ''; repo = (Repo); checked = (Get-Date).ToString('s'); error = '' }
    try {
        $l = Latest
        $out.latest = ($l.tag -replace '^[vV]', ''); $out.notes = $l.notes; $out.page = $l.page
        $out.newer = [bool]($l.url -and (Ver $l.tag) -gt (Ver $out.current))
    } catch { $out.error = $_.Exception.Message }
    $json = $out | ConvertTo-Json -Compress
    [IO.File]::WriteAllText((Join-Path $D 'update.json'), $json, (New-Object Text.UTF8Encoding $false))
    $json; return
}

# ---------------------------------------------------------------- install
$work = Join-Path $env:TEMP 'moonlight-update'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work | Out-Null
if ($Zip) {
    if (-not (Test-Path $Zip)) { throw "not found: $Zip" }
    $file = $Zip
} else {
    $l = Latest
    if (-not $l.url) { throw "release $($l.tag) has no Moonlight-Setup.zip" }
    if ((Ver $l.tag) -le (Ver (Current))) { if (-not $Quiet) { "Already up to date ($(Current))." }; return }
    $file = Join-Path $work 'Moonlight-Setup.zip'
    if (-not $Quiet) { "Downloading Moonlight $($l.tag) ..." }
    Invoke-WebRequest $l.url -OutFile $file -UseBasicParsing -Headers @{ 'User-Agent' = 'Moonlight-Updater' }
    if ($l.sha) {
        $want = ((Invoke-WebRequest $l.sha -UseBasicParsing -Headers @{ 'User-Agent' = 'Moonlight-Updater' }).Content -split '\s')[0].Trim()
        if ($want -and (Get-FileHash $file -Algorithm SHA256).Hash -ne $want.ToUpper()) { throw 'the download does not match its checksum: not installing it' }
    }
}
$pkg = Join-Path $work 'pkg'
Expand-Archive -LiteralPath $file -DestinationPath $pkg -Force
if (-not (Test-Path (Join-Path $pkg 'install.ps1'))) { throw 'that zip is not a Moonlight package (no install.ps1)' }
# run the NEW installer in update mode, from its own folder, after this script lets go of the old files
$args = "-NoProfile -ExecutionPolicy Bypass -File `"$pkg\install.ps1`" -Update -Quiet"
Start-Process powershell -ArgumentList $args -WindowStyle Hidden
if (-not $Quiet) { 'Installing the update: Moonlight restarts by itself in a few seconds.' }
