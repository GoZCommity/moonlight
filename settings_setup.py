"""Moonlight Setup: first-run wizard. Detects what is installed / already on, then applies the user's choices:
per-user changes immediately, admin-only ones in ONE elevated admin.ps1 run (one Yes)."""
import json, os, subprocess, time, winreg
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "Moonlight"
DONE = ROOT / "setup-done"
NOWIN = 0x08000000

# (package name, friendly name, recommended to remove)
BLOAT = [
    ("Microsoft.BingNews", "News", True), ("Microsoft.BingWeather", "Weather", True), ("Microsoft.BingSearch", "Bing Search", True),
    ("Microsoft.GetHelp", "Get Help", True), ("Microsoft.Getstarted", "Tips", True), ("Microsoft.MicrosoftSolitaireCollection", "Solitaire", True),
    ("Microsoft.WindowsFeedbackHub", "Feedback Hub", True), ("Clipchamp.Clipchamp", "Clipchamp", True), ("Microsoft.MicrosoftOfficeHub", "Microsoft 365 (Office hub)", True),
    ("Microsoft.PowerAutomateDesktop", "Power Automate", True), ("Microsoft.Todos", "Microsoft To Do", True), ("Microsoft.People", "People", True),
    ("MicrosoftCorporationII.MicrosoftFamily", "Family Safety", True), ("Microsoft.WindowsMaps", "Maps", True), ("MSTeams", "Teams (personal)", True),
    ("MicrosoftTeams", "Teams (classic)", True), ("Microsoft.Copilot", "Copilot", True), ("Microsoft.Windows.DevHome", "Dev Home", True),
    ("Microsoft.549981C3F5F10", "Cortana", True), ("Microsoft.ZuneVideo", "Movies & TV", True), ("Microsoft.MixedReality.Portal", "Mixed Reality Portal", True),
    ("Microsoft.Microsoft3DViewer", "3D Viewer", True), ("Microsoft.SkypeApp", "Skype", True), ("7EE7776C.LinkedInforWindows", "LinkedIn", True),
    ("AdobeSystemsIncorporated.AdobeExpress", "Adobe Express", True), ("Microsoft.OutlookForWindows", "Outlook (new)", False),
    ("Microsoft.YourPhone", "Phone Link", False), ("Microsoft.MicrosoftStickyNotes", "Sticky Notes", False), ("Microsoft.ZuneMusic", "Media Player", False),
    ("SpotifyAB.SpotifyMusic", "Spotify", False), ("5319275A.WhatsAppDesktop", "WhatsApp", False), ("Disney.37853FC22B2CE", "Disney+", True),
    ("Microsoft.GamingApp", "Xbox app", False), ("Microsoft.XboxGamingOverlay", "Xbox Game Bar", False),
]
ADMIN = [  # (step id in admin.ps1, label, detail, on by default)
    ("adblock", "Block ads everywhere", "AdGuard DNS, encrypted. Every app and browser", True),
    ("sudo", "Real sudo in the terminal", "Windows' own sudo, in the same window like Linux", True),
    ("devmode", "Developer Mode", "Symlinks without admin (ln -s just works)", True),
    ("longpaths", "Long file paths", "No 260-character path limit", True),
    ("fonts", "Moonlight font for every app", "JetBrainsMono Nerd Font system-wide", True),
    ("7zip", "7-Zip", "Open and make .7z .zip .rar .tar and more", True),
    ("wsl", "Linux app support (WSL)", "Run .deb / .AppImage apps for real; needs a reboot", False),
    ("noads", "No Start ads or auto-installed apps", "", True), ("nowebsearch", "No web results in search", "", True),
    ("noai", "Copilot and Recall off", "", True), ("telemetry", "Telemetry to minimum", "", True), ("adid", "No advertising ID or activity history", "", True),
    ("lockscreen", "Moonlight lock and sign-in screen", "", True),
]
PROFILES = {"gaming": "Gaming: Ultimate Performance plan, GPU scheduling, games get priority",
            "balanced": "Balanced: normal power plan, snappy UI", "battery": "Battery: power saving, fewer effects"}


def _installed_appx():
    try:
        out = subprocess.run(["powershell", "-NoProfile", "-Command", "Get-AppxPackage | Select-Object -ExpandProperty Name"],
                             capture_output=True, encoding="utf-8", errors="replace", creationflags=NOWIN, timeout=40).stdout
        return set(out.split())
    except Exception:
        return set()


def _state():
    def reg(hive, path, name):
        try:
            with winreg.OpenKey(hive, path) as k:
                return winreg.QueryValueEx(k, name)[0]
        except OSError:
            return None
    dns = subprocess.run(["powershell", "-NoProfile", "-Command", "(Get-DnsClientServerAddress -AddressFamily IPv4).ServerAddresses -join ' '"],
                         capture_output=True, encoding="utf-8", errors="replace", creationflags=NOWIN, timeout=20).stdout
    hk = winreg.HKEY_LOCAL_MACHINE
    return {"adblock": "94.140.14.14" in dns or "76.76.2.2" in dns, "sudo": reg(hk, r"SOFTWARE\Microsoft\Windows\CurrentVersion\Sudo", "Enabled") == 3,
            "devmode": reg(hk, r"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock", "AllowDevelopmentWithoutDevLicense") == 1,
            "longpaths": reg(hk, r"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled") == 1,
            "fonts": (Path(os.environ.get("SystemRoot", r"C:\Windows")) / "Fonts" / "JetBrainsMonoNerdFont-Regular.ttf").exists(),
            "7zip": (Path(os.environ.get("ProgramFiles", r"C:\Program Files")) / "7-Zip" / "7z.exe").exists(),
            "wsl": (Path(os.environ.get("ProgramFiles", r"C:\Program Files")) / "WSL" / "wsl.exe").exists(),
            "noads": reg(hk, r"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures") == 1,
            "nowebsearch": reg(hk, r"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "DisableWebSearch") == 1,
            "noai": reg(hk, r"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis") == 1,
            "telemetry": reg(hk, r"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry") == 0,
            "adid": reg(hk, r"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy") == 1,
            "lockscreen": reg(hk, r"SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP", "LockScreenImageStatus") == 1}


def page_setup():
    have = _installed_appx(); st = _state()
    return {"done": DONE.exists(),
            "bloat": [{"id": i, "name": n, "rec": r} for i, n, r in BLOAT if i in have],
            "admin": [{"id": i, "label": l, "detail": d, "on": st.get(i, False), "default": dflt} for i, l, d, dflt in ADMIN],
            "profiles": PROFILES, "themes": [{"path": str(f), "name": f.stem.title()} for f in sorted((HERE / "themes").glob("*.mlt"))]}


def run_setup(choice, apply_fn):
    """choice = {bloat:[ids], profile, clock24, theme, admin:[ids]}"""
    log = []
    keep = {i for i, _, _ in BLOAT}
    bloat = [b for b in choice.get("bloat", []) if b in keep]
    if bloat:  # per-user removal needs no admin
        ps = "; ".join(f"Get-AppxPackage -Name '{b}' | Remove-AppxPackage -ErrorAction SilentlyContinue" for b in bloat)
        subprocess.run(["powershell", "-NoProfile", "-Command", ps], creationflags=NOWIN, timeout=300)
        log.append(f"removed {len(bloat)} apps")
    prof = choice.get("profile", "balanced")
    plans = {"balanced": "381b4222-f694-41f0-9685-ff5bb260df2e", "battery": "a1841308-3541-4fab-bc81-f71556f20b4a"}
    admin = [a for a in choice.get("admin", []) if a in {i for i, *_ in ADMIN}]
    if prof == "gaming":
        admin += ["ultimate", "hags", "priority"]
        apply_fn("game_mode", True); apply_fn("anim", True)
    else:
        subprocess.run(["powercfg", "/setactive", plans[prof]], creationflags=NOWIN)
        apply_fn("game_mode", prof != "battery")
        if prof == "battery":
            apply_fn("transparency", False); apply_fn("anim", False)
    log.append(f"profile: {prof}")
    if "clock24" in choice:
        apply_fn("clock24", bool(choice["clock24"])); log.append("clock: " + ("24-hour" if choice["clock24"] else "12-hour"))
    if choice.get("theme"):
        try:
            apply_fn("mlt_install", {"path": choice["theme"], "apply": True}); log.append("theme applied")
        except Exception as e:
            log.append(f"theme skipped: {e}")
    if admin:  # one elevated run for everything that needs admin
        only = ",".join(["restore"] + admin + (["bloat"] if bloat else []))
        args = f"-NoProfile -ExecutionPolicy Bypass -File \"{HERE / 'admin.ps1'}\" -Only {only}" + (f" -Bloat {','.join(bloat)}" if bloat else "")
        subprocess.Popen(["powershell", "-NoProfile", "-Command", f"Start-Process powershell -Verb RunAs -ArgumentList '{args}'"], creationflags=NOWIN)
        log.append(f"{len(admin)} admin changes: approve the prompt")
    ROOT.mkdir(parents=True, exist_ok=True); DONE.write_text(time.strftime("%Y-%m-%d %H:%M") + "\n" + json.dumps(choice))
    return {"msg": "Setup applied", "log": log}
