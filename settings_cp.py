"""Native Moonlight pages that replace classic Control Panel applets: about, accounts, event log, scheduled tasks,
disks, default apps, firewall, advanced (proxy / AutoPlay / accessibility hotkeys)."""
import json, re, subprocess, winreg
from pathlib import Path

NOWIN = 0x08000000


def ps_json(script, timeout=40):
    try:
        out = subprocess.run(["powershell", "-NoProfile", "-Command", f"$ErrorActionPreference='SilentlyContinue'; {script} | ConvertTo-Json -Depth 4 -Compress"],
                             capture_output=True, encoding="utf-8", errors="replace", creationflags=NOWIN, timeout=timeout).stdout
        v = json.loads(out) if out.strip() else []
        return v if isinstance(v, list) else [v]
    except Exception:
        return []


def run(cmd, timeout=20):
    try:
        return subprocess.run(cmd, capture_output=True, encoding="utf-8", errors="replace", creationflags=NOWIN, timeout=timeout, shell=isinstance(cmd, str)).stdout
    except Exception:
        return ""


def rget(path, name, default=None, hive=winreg.HKEY_CURRENT_USER):
    try:
        with winreg.OpenKey(hive, path) as k:
            return winreg.QueryValueEx(k, name)[0]
    except OSError:
        return default


def rset(path, name, value, kind=winreg.REG_DWORD):
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, path) as k:
        winreg.SetValueEx(k, name, 0, kind, value)


def elevated(ps):
    """Run a PowerShell command as admin (Windows shows its Yes/No prompt)."""
    subprocess.Popen(["powershell", "-NoProfile", "-Command", f"Start-Process powershell -Verb RunAs -WindowStyle Hidden -ArgumentList '-NoProfile','-Command','{ps}'"],
                     creationflags=NOWIN)


# ---------------------------------------------------------------- pages
def page_about():
    d = ps_json("$o=Get-CimInstance Win32_OperatingSystem; $c=Get-CimInstance Win32_Processor | Select-Object -First 1; "
                "$b=Get-CimInstance Win32_BaseBoard; $bi=Get-CimInstance Win32_BIOS; $cs=Get-CimInstance Win32_ComputerSystem; "
                "[pscustomobject]@{os=$o.Caption; ver=$o.Version; build=$o.BuildNumber; installed=$o.InstallDate.ToString('yyyy-MM-dd'); "
                "boot=$o.LastBootUpTime.ToString('yyyy-MM-dd HH:mm'); name=$cs.Name; model=\"$($cs.Manufacturer) $($cs.Model)\"; "
                "cpu=$c.Name.Trim(); cores=$c.NumberOfCores; threads=$c.NumberOfLogicalProcessors; ram=[math]::Round($cs.TotalPhysicalMemory/1GB,1); "
                "board=\"$($b.Manufacturer) $($b.Product)\"; bios=\"$($bi.SMBIOSBIOSVersion) ($($bi.ReleaseDate.ToString('yyyy-MM-dd')))\"}")
    gpus = ps_json("Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion,@{n='vram';e={[math]::Round($_.AdapterRAM/1GB,1)}}")
    rp = ps_json("Get-ComputerRestorePoint | Select-Object Description,@{n='when';e={$_.ConvertToDateTime($_.CreationTime).ToString('yyyy-MM-dd HH:mm')}}")
    return {**(d[0] if d else {}), "gpus": gpus, "restore": rp}


def page_accounts():
    users = ps_json("Get-LocalUser | Select-Object Name,Enabled,Description,@{n='last';e={if($_.LastLogon){$_.LastLogon.ToString('yyyy-MM-dd HH:mm')}else{''}}}")
    creds, cur = [], None
    for line in run("cmdkey /list").splitlines():
        m = re.match(r"\s*Target:\s*(.+)", line)
        if m:
            cur = {"target": m.group(1).strip(), "user": "", "type": ""}; creds.append(cur)
        elif cur and (m := re.match(r"\s*(Type|User):\s*(.+)", line)):
            cur[m.group(1).lower()] = m.group(2).strip()
    admin = "S-1-5-32-544" in run("whoami /groups")
    return {"users": users, "creds": creds, "me": run("whoami").strip(), "admin": admin}


def page_logs():
    ev = ps_json("Get-WinEvent -FilterHashtable @{LogName='System','Application'; Level=1,2,3; StartTime=(Get-Date).AddDays(-3)} -MaxEvents 120 | "
                 "Select-Object @{n='t';e={$_.TimeCreated.ToString('MM-dd HH:mm')}},LevelDisplayName,ProviderName,Id,@{n='msg';e={($_.Message -split \"`n\")[0]}}")
    return {"events": ev}


def page_tasks():
    t = ps_json("Get-ScheduledTask | Where-Object { $_.TaskPath -notlike '\\Microsoft\\*' } | Select-Object TaskName,TaskPath,@{n='state';e={[string]$_.State}},"
                "@{n='author';e={$_.Author}},@{n='what';e={($_.Actions | ForEach-Object { $_.Execute }) -join ', '}}")
    return {"tasks": sorted(t, key=lambda x: (x.get("TaskName") or "").lower())}


def page_disks():
    vols = ps_json("Get-Volume | Where-Object DriveLetter | Select-Object DriveLetter,FileSystemLabel,FileSystem,HealthStatus,Size,SizeRemaining")
    phys = ps_json("Get-PhysicalDisk | Select-Object FriendlyName,MediaType,HealthStatus,BusType,Size")
    for v in vols:
        v["pct"] = round(100 - (v.get("SizeRemaining") or 0) / max(1, v.get("Size") or 1) * 100)
    return {"volumes": vols, "disks": phys}


DEFAULTS = [("http", "Web browser", True), ("mailto", "Email", True), (".pdf", "PDF files", False), (".html", "Web pages", False),
            (".txt", "Text files", False), (".jpg", "Photos (.jpg)", False), (".png", "Images (.png)", False), (".mp4", "Video (.mp4)", False),
            (".mp3", "Music (.mp3)", False), (".zip", "Archives (.zip)", False), (".7z", "Archives (.7z)", False), (".json", "JSON files", False)]


def _friendly(progid):
    if not progid:
        return "Windows default"
    for path, name in ((progid + r"\Application", "ApplicationName"), (progid, "")):
        v = rget(path, name, None, winreg.HKEY_CLASSES_ROOT)
        if v and not str(v).startswith("@"):
            return str(v)
    return progid.split(".")[0].split("_")[0] or progid


def page_defaults():
    out = []
    for key, label, proto in DEFAULTS:
        path = (rf"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\{key}\UserChoice" if proto
                else rf"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{key}\UserChoice")
        out.append({"key": key, "label": label, "app": _friendly(rget(path, "ProgId"))})
    return {"defaults": out}


def page_firewall():
    return {"profiles": ps_json("Get-NetFirewallProfile | Select-Object Name,Enabled,@{n='inbound';e={[string]$_.DefaultInboundAction}}"),
            "rules": len(ps_json("Get-NetFirewallRule -Enabled True | Select-Object -First 4000 Name"))}


INET = r"Software\Microsoft\Windows\CurrentVersion\Internet Settings"
ACC = r"Control Panel\Accessibility"


def page_advanced():
    return {"proxy_on": rget(INET, "ProxyEnable", 0) == 1, "proxy": rget(INET, "ProxyServer", "") or "",
            "autoplay": rget(r"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 0) == 0,
            "sticky": rget(ACC + r"\StickyKeys", "Flags", "510") not in ("506", "26"),
            "filter": rget(ACC + r"\Keyboard Response", "Flags", "126") not in ("122", "98"),
            "toggle": rget(ACC + r"\ToggleKeys", "Flags", "62") not in ("58", "34")}


PAGES = {"about": page_about, "accounts": page_accounts, "logs": page_logs, "tasks": page_tasks, "disks": page_disks,
         "defaults": page_defaults, "firewall": page_firewall, "advanced": page_advanced}


# ---------------------------------------------------------------- actions
def apply(key, val):
    if key == "cred_del":
        t = str(val)
        if not re.fullmatch(r"[\w:=./@\- ]+", t):
            raise ValueError("bad target")
        run(["cmdkey", f"/delete:{t}"]); return {"msg": "Credential removed"}
    if key == "task_toggle":
        name, path, on = val["name"], val["path"], bool(val["on"])
        if not re.fullmatch(r"[\w .\-()]+", name) or not re.fullmatch(r"[\\\w .\-()]+", path):
            raise ValueError("bad task")
        r = run(["powershell", "-NoProfile", "-Command", f"{'Enable' if on else 'Disable'}-ScheduledTask -TaskName '{name}' -TaskPath '{path}' | Out-Null; $?"])
        if "True" not in r:
            elevated(f"{'Enable' if on else 'Disable'}-ScheduledTask -TaskName \"{name}\" -TaskPath \"{path}\"")
            return {"msg": "Needs admin: approve the prompt"}
        return {"msg": "Task " + ("enabled" if on else "disabled")}
    if key == "firewall":
        prof, on = val["name"], bool(val["on"])
        if prof not in ("Domain", "Private", "Public"):
            raise ValueError("bad profile")
        elevated(f"Set-NetFirewallProfile -Profile {prof} -Enabled {'True' if on else 'False'}")
        return {"msg": "Approve the admin prompt to change the firewall"}
    if key == "proxy_on":
        rset(INET, "ProxyEnable", int(bool(val))); return {}
    if key == "proxy":
        v = str(val).strip()
        if v and not re.fullmatch(r"[\w.\-]+:\d{1,5}", v):
            raise ValueError("use host:port")
        rset(INET, "ProxyServer", v, winreg.REG_SZ); return {"msg": "Proxy saved"}
    if key == "autoplay":
        rset(r"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 0 if val else 1); return {}
    if key in ("sticky", "filter", "toggle"):
        path, on, off = {"sticky": (ACC + r"\StickyKeys", "510", "506"), "filter": (ACC + r"\Keyboard Response", "126", "122"),
                         "toggle": (ACC + r"\ToggleKeys", "62", "58")}[key]
        rset(path, "Flags", on if val else off, winreg.REG_SZ); return {}
    return None
