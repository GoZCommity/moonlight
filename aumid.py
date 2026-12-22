"""Gives Moonlight's windows their own identity, so the bar's app dock, Alt+Tab and the launcher show the
moon icon instead of Edge's: windows get the AppUserModelID "Moonlight.Settings", and a Start menu
shortcut with that same ID + the moon icon tells Windows (and YASB) what that ID looks like."""
import os, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
AUMID = "Moonlight.Settings"
ICON = HERE / "brand" / "moonlight-app.ico"
PYW = Path(sys.executable).with_name("pythonw.exe")
SHORTCUT = Path(os.environ.get("APPDATA", "")) / "Microsoft" / "Windows" / "Start Menu" / "Programs" / "Moonlight" / "Moonlight Settings.lnk"


def _pv(s):
    import pythoncom
    from win32com.propsys import propsys
    return propsys.PROPVARIANTType(s, pythoncom.VT_LPWSTR)


def make_shortcut():
    """Start menu > Moonlight > Moonlight Settings (moon icon, our AppUserModelID)."""
    import pythoncom
    from win32com.shell import shell
    from win32com.propsys import propsys, pscon
    SHORTCUT.parent.mkdir(parents=True, exist_ok=True)
    link = pythoncom.CoCreateInstance(shell.CLSID_ShellLink, None, pythoncom.CLSCTX_INPROC_SERVER, shell.IID_IShellLink)
    link.SetPath(str(PYW))
    link.SetArguments(f'"{HERE / "settings_app.py"}"')
    link.SetWorkingDirectory(str(HERE))
    link.SetIconLocation(str(ICON), 0)
    link.SetDescription("Moonlight Settings")
    store = link.QueryInterface(propsys.IID_IPropertyStore)
    store.SetValue(pscon.PKEY_AppUserModel_ID, _pv(AUMID))
    store.Commit()
    link.QueryInterface(pythoncom.IID_IPersistFile).Save(str(SHORTCUT), 0)
    return SHORTCUT


def tag(hwnd, name="Moonlight Settings"):
    """Stamp a window with Moonlight's identity (best effort; silently does nothing without pywin32)."""
    try:
        import pythoncom
        from win32com.propsys import propsys, pscon
        pythoncom.CoInitialize()
        store = propsys.SHGetPropertyStoreForWindow(int(hwnd), propsys.IID_IPropertyStore)
        store.SetValue(pscon.PKEY_AppUserModel_ID, _pv(AUMID))
        store.SetValue(pscon.PKEY_AppUserModel_RelaunchIconResource, _pv(f"{ICON},0"))
        store.SetValue(pscon.PKEY_AppUserModel_RelaunchDisplayNameResource, _pv(name))
        store.SetValue(pscon.PKEY_AppUserModel_RelaunchCommand, _pv(f'"{PYW}" "{HERE / "settings_app.py"}"'))
        store.Commit()
        return True
    except Exception:
        return False


if __name__ == "__main__":
    print("shortcut:", make_shortcut())
