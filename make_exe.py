"""Builds moonlight.exe: Python's windowless launcher (pythonw.exe) copied next to it, with the moon as its icon.
Moonlight's window host runs under it, so the dock, Task Manager and Alt+Tab see "moonlight.exe" with the moon
from the very first frame (the dock grabs a program's icon the instant a window appears).
Usage: python make_exe.py   (re-run after a Python update; harmless to run again)"""
import ctypes, shutil, struct, sys
from ctypes import wintypes
from pathlib import Path

HERE = Path(__file__).resolve().parent
ICO = HERE / "brand" / "moonlight-app.ico"
SRC = Path(sys.executable).with_name("pythonw.exe")
DST = SRC.with_name("moonlight.exe")
RT_ICON, RT_GROUP_ICON = 3, 14
k32 = ctypes.windll.kernel32
k32.BeginUpdateResourceW.restype = wintypes.HANDLE
k32.BeginUpdateResourceW.argtypes = (wintypes.LPCWSTR, wintypes.BOOL)
k32.UpdateResourceW.argtypes = (wintypes.HANDLE, ctypes.c_void_p, ctypes.c_void_p, wintypes.WORD, ctypes.c_void_p, wintypes.DWORD)
k32.EndUpdateResourceW.argtypes = (wintypes.HANDLE, wintypes.BOOL)
k32.LoadLibraryExW.restype = wintypes.HMODULE
k32.LoadLibraryExW.argtypes = (wintypes.LPCWSTR, wintypes.HANDLE, wintypes.DWORD)
ENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HMODULE, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p)
k32.EnumResourceNamesW.argtypes = (wintypes.HMODULE, ctypes.c_void_p, ENUMPROC, ctypes.c_void_p)
k32.FreeLibrary.argtypes = (wintypes.HMODULE,)


def group_names(path):
    """Names of the exe's existing icon groups (the first one is what Explorer and the dock show)."""
    mod = k32.LoadLibraryExW(str(path), None, 0x2 | 0x20)  # as datafile + image resource
    names = []

    def cb(_m, _t, name, _p):
        names.append(name if name < 0x10000 else ctypes.wstring_at(name))
        return True
    k32.EnumResourceNamesW(mod, RT_GROUP_ICON, ENUMPROC(cb), None)
    k32.FreeLibrary(mod)
    return names


def main():
    data = ICO.read_bytes()
    _, kind, count = struct.unpack_from("<HHH", data, 0)
    assert kind == 1 and count, "not an .ico"
    tmp = DST.with_suffix(".new.exe")
    shutil.copy2(SRC, tmp)
    groups = group_names(tmp)
    h = k32.BeginUpdateResourceW(str(tmp), False)
    if not h:
        raise OSError(ctypes.GetLastError(), "BeginUpdateResource failed")
    grp = struct.pack("<HHH", 0, 1, count)
    for i in range(count):
        w, ht, colors, res, planes, bpp, size, off = struct.unpack_from("<BBBBHHII", data, 6 + 16 * i)
        img = data[off:off + size]
        buf = ctypes.create_string_buffer(img, len(img))
        if not k32.UpdateResourceW(h, RT_ICON, 200 + i, 0, buf, len(img)):
            raise OSError(ctypes.GetLastError(), "UpdateResource icon failed")
        grp += struct.pack("<BBBBHHIH", w, ht, colors, res, planes, bpp, size, 200 + i)
    gbuf = ctypes.create_string_buffer(grp, len(grp))
    for name in groups or [1]:  # every existing group shows the moon, whichever one a program picks
        key = ctypes.c_wchar_p(name) if isinstance(name, str) else name
        if not k32.UpdateResourceW(h, RT_GROUP_ICON, key, 0, gbuf, len(grp)):
            raise OSError(ctypes.GetLastError(), "UpdateResource group failed")
    if not k32.EndUpdateResourceW(h, False):
        raise OSError(ctypes.GetLastError(), "EndUpdateResource failed")
    try:
        if DST.exists():
            DST.unlink()
        tmp.replace(DST)
    except PermissionError:  # the old one is running: it is swapped in next time Moonlight starts
        print("moonlight.exe is running; new build left as", tmp)
        return
    print("built", DST, "with", count, "moon icon sizes over", len(groups), "icon group(s)")


if __name__ == "__main__":
    main()
