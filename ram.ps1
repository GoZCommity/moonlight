# RAM used by each piece of Moonlight (private working set, what Task Manager shows)
$rows = foreach ($p in Get-CimInstance Win32_Process) {
    $name = switch -Regex ($p.Name) {
        '^komorebi\.exe$' { 'tiling (komorebi)' } '^whkd\.exe$' { 'hotkeys (whkd)' } '^yasb\.exe$' { 'top bar (yasb)' }
        '^Flow\.Launcher\.exe$' { 'launcher (Flow)' } '^AltSnap' { 'AltSnap (should be gone)' }
        '^pythonw?\.exe$' { if ($p.CommandLine -match 'moonlightd') { 'moonlightd' } elseif ($p.CommandLine -match 'toasts') { 'toasts' } elseif ($p.CommandLine -match 'settings_app') { 'settings server' } else { $null } }
        '^msedge\.exe$' { if ($p.CommandLine -match 'HyprSettings') { 'settings window (Edge)' } else { $null } }
        default { $null }
    }
    if ($name) {
        $ws = (Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue).WorkingSet64
        [pscustomobject]@{ Part = $name; MB = [math]::Round($ws / 1MB) }
    }
}
$rows | Group-Object Part | ForEach-Object { '{0,-26} {1,6} MB  ({2} process{3})' -f $_.Name, ($_.Group | Measure-Object MB -Sum).Sum, $_.Count, $(if ($_.Count -gt 1) { 'es' } else { '' }) } | Sort-Object
'{0,-26} {1,6} MB' -f 'TOTAL', ($rows | Measure-Object MB -Sum).Sum
$os = Get-CimInstance Win32_OperatingSystem
'system: {0:N1} GB used of {1:N1} GB' -f (($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / 1MB), ($os.TotalVisibleMemorySize / 1MB)
