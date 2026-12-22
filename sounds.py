"""Moonlight sound set: every system sound synthesized from scratch (no Windows samples), installed as a
per-user sound scheme. Soft sine/bell tones with a small room reverb, 48 kHz stereo.

    python sounds.py                 build the WAVs and switch to the Moonlight scheme
    python sounds.py --scheme Windows|Moonlight|Silent
    python sounds.py --play notify   preview one sound
"""
import math, random, struct, sys, wave, winreg
from pathlib import Path

RATE = 48000
OUT = Path.home() / ".local" / "share" / "sounds" / "moonlight"
NAME = "Moonlight"


def note(n):  # MIDI note number -> Hz
    return 440.0 * 2 ** ((n - 69) / 12)


def silence(sec):
    return [0.0] * int(RATE * sec)


def env(i, n, attack, release_curve=4.0):
    a = int(RATE * attack)
    if i < a:
        return (i / a) ** 2
    t = (i - a) / max(1, n - a)
    return math.exp(-release_curve * t)


def bell(freq, dur, amp=0.5, attack=0.004, decay=5.0, partials=((1, 1.0), (2.0, 0.28), (3.01, 0.10), (4.2, 0.05))):
    n = int(RATE * dur); out = []
    for i in range(n):
        t = i / RATE; e = env(i, n, attack, decay)
        s = sum(w * math.sin(2 * math.pi * freq * m * t) * (math.exp(-m * 1.8 * t)) for m, w in partials)
        out.append(amp * e * s)
    return out


def pad(freqs, dur, amp=0.25, attack=0.6):
    n = int(RATE * dur); out = []
    for i in range(n):
        t = i / RATE; e = min(1, t / attack) * min(1, (dur - t) / 1.2)
        s = sum(math.sin(2 * math.pi * f * t + 0.3 * math.sin(2 * math.pi * 0.5 * t)) for f in freqs) / len(freqs)
        s += 0.15 * sum(math.sin(4 * math.pi * f * t) for f in freqs) / len(freqs)
        out.append(amp * max(0, e) * s)
    return out


def glide(f0, f1, dur, amp=0.45):
    n = int(RATE * dur); out = []; ph = 0.0
    for i in range(n):
        f = f0 * (f1 / f0) ** (i / n); ph += 2 * math.pi * f / RATE
        out.append(amp * env(i, n, 0.01, 3.5) * (math.sin(ph) + 0.2 * math.sin(2 * ph)))
    return out


def noise_sweep(dur, amp=0.35, down=True):
    n = int(RATE * dur); out = []; lp = 0.0; rnd = random.Random(7)
    for i in range(n):
        k = i / n; cut = 0.25 * (1 - k) + 0.01 if down else 0.01 + 0.25 * k
        lp += cut * (rnd.uniform(-1, 1) - lp)
        out.append(amp * 3 * lp * env(i, n, 0.02, 3.0))
    return out


def seq(*parts):  # parts: (offset_seconds, samples)
    end = max(int(o * RATE) + len(s) for o, s in parts)
    mix = [0.0] * end
    for o, s in parts:
        b = int(o * RATE)
        for i, v in enumerate(s):
            mix[b + i] += v
    return mix


def reverb(x, mix=0.22):
    out = x + silence(0.6)
    for d, g in ((0.031, 0.55), (0.047, 0.45), (0.071, 0.38), (0.113, 0.3), (0.167, 0.22)):
        k = int(RATE * d)
        for i in range(k, len(out)):
            out[i] += mix * g * out[i - k] * 0.5
    return out


def write(name, mono):
    mono = reverb(mono)
    peak = max(1e-9, max(abs(v) for v in mono)); g = 0.6 / peak
    while mono and abs(mono[-1]) < 1e-4:
        mono.pop()
    w = 0.004 * RATE  # tiny stereo width: right channel delayed by ~4 ms of reverb tail difference
    frames = bytearray()
    for i, v in enumerate(mono):
        l = max(-1, min(1, v * g)); r = max(-1, min(1, (mono[i - 3] if i >= 3 else 0) * g * 0.98))
        frames += struct.pack("<hh", int(l * 32767), int(r * 32767))
    OUT.mkdir(parents=True, exist_ok=True)
    with wave.open(str(OUT / f"{name}.wav"), "wb") as f:
        f.setnchannels(2); f.setsampwidth(2); f.setframerate(RATE); f.writeframes(bytes(frames))


SOUNDS = {
    # name: (builder, description)
    "notify": (lambda: seq((0, bell(note(88), 0.9, 0.5)), (0.09, bell(note(95), 1.1, 0.42))), "Notification"),
    "default": (lambda: bell(note(81), 0.35, 0.5, decay=9), "Default beep"),
    "info": (lambda: seq((0, bell(note(84), 0.7, 0.4)), (0.07, bell(note(88), 0.7, 0.36)), (0.14, bell(note(91), 0.9, 0.34))), "Information"),
    "warn": (lambda: seq((0, bell(note(83), 0.6, 0.5)), (0.14, bell(note(79), 0.8, 0.5))), "Warning"),
    "error": (lambda: seq((0, bell(note(52), 0.45, 0.7, decay=7, partials=((1, 1), (2, .4), (3, .2)))), (0.16, bell(note(47), 0.6, 0.7, decay=6, partials=((1, 1), (2, .4), (3, .2))))), "Error"),
    "question": (lambda: seq((0, bell(note(79), 0.5, 0.45)), (0.12, bell(note(86), 0.8, 0.45))), "Question"),
    "plug": (lambda: glide(380, 980, 0.32), "Device connected"),
    "unplug": (lambda: glide(980, 380, 0.32), "Device disconnected"),
    "fail": (lambda: seq((0, glide(500, 300, 0.25)), (0.22, glide(500, 300, 0.25))), "Device failed"),
    "message": (lambda: seq((0, bell(note(91), 0.25, 0.45, decay=10)), (0.08, bell(note(98), 0.5, 0.35))), "Message"),
    "reminder": (lambda: seq(*[(k * 0.22, bell(note(86), 0.5, 0.4)) for k in range(3)]), "Reminder"),
    "trash": (lambda: seq((0, noise_sweep(0.45)), (0.05, glide(700, 260, 0.3, 0.12))), "Empty bin"),
    "battery": (lambda: seq(*[(k * 0.5, bell(note(69), 0.45, 0.5, decay=8)) for k in range(3)]), "Low battery"),
    "startup": (lambda: seq((0, pad([note(n) for n in (48, 55, 59, 64)], 3.2, 0.3)), (0.5, bell(note(88), 2.0, 0.18, decay=3))), "Sign in"),
    "shutdown": (lambda: seq((0, pad([note(n) for n in (60, 55, 52, 47)], 2.2, 0.28, attack=0.15)),), "Sign out"),
    "alarm": (lambda: seq(*[(k * 0.3, bell(note(93 if k % 2 else 88), 0.4, 0.45)) for k in range(6)]), "Alarm"),
}

# Windows event -> our sound
EVENTS = {
    ".Default": {".Default": "default", "SystemAsterisk": "info", "SystemExclamation": "warn", "SystemHand": "error",
                 "SystemQuestion": "question", "SystemNotification": "notify", "Notification.Default": "notify",
                 "Notification.IM": "message", "Notification.Mail": "message", "Notification.SMS": "message",
                 "Notification.Reminder": "reminder", "MailBeep": "message", "DeviceConnect": "plug",
                 "DeviceDisconnect": "unplug", "DeviceFail": "fail", "LowBatteryAlarm": "battery",
                 "CriticalBatteryAlarm": "battery", "WindowsLogon": "startup", "WindowsLogoff": "shutdown",
                 "SystemExit": "shutdown", "WindowsUAC": "question", "Notification.Looping.Alarm": "alarm",
                 "Notification.Looping.Call": "alarm", "FaxBeep": "message", "PrintComplete": "info"},
    "Explorer": {"EmptyRecycleBin": "trash", "BlockedPopup": "default", "SecurityBand": "warn"},
}
SCHEMES = r"AppEvents\Schemes"


def build():
    for name, (fn, _) in SOUNDS.items():
        write(name, fn())
    return OUT


def _set(path, value):
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, path) as k:
        winreg.SetValueEx(k, "", 0, winreg.REG_EXPAND_SZ if "%" in value else winreg.REG_SZ, value)


def apply_scheme(which, folder=None):
    """Moonlight: our WAVs (or a theme package's folder of WAVs, falling back to ours). Windows: '.Default'. Silent: '.None'."""
    src = Path(folder) if folder else OUT
    if which == "Moonlight":
        _set(SCHEMES + r"\Names\Moonlight", NAME)
    for app, evs in EVENTS.items():
        for ev, snd in evs.items():
            base = rf"{SCHEMES}\Apps\{app}\{ev}"
            if which == "Moonlight":
                p = str(src / f"{snd}.wav" if (src / f"{snd}.wav").exists() else OUT / f"{snd}.wav"); _set(base + r"\Moonlight", p); _set(base + r"\.Current", p)
            elif which == "Silent":
                _set(base + r"\.Current", "")
            else:
                try:
                    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, base + r"\.Default") as k:
                        _set(base + r"\.Current", winreg.QueryValueEx(k, "")[0])
                except OSError:
                    _set(base + r"\.Current", "")
    _set(SCHEMES, {"Moonlight": "Moonlight", "Silent": ".None", "Windows": ".Default"}[which])
    # Windows' own startup sound switch (plays on sign-in when on)
    try:
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, r"Software\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation") as k:
            winreg.SetValueEx(k, "DisableStartupSound", 0, winreg.REG_DWORD, 0 if which == "Moonlight" else 1)
    except OSError:
        pass


def current_scheme():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, SCHEMES) as k:
            v = winreg.QueryValueEx(k, "")[0]
    except OSError:
        v = ".Default"
    return {"Moonlight": "Moonlight", ".None": "Silent"}.get(v, "Windows")


def play(name):
    import winsound
    p = OUT / f"{name}.wav"
    if p.exists():
        winsound.PlaySound(str(p), winsound.SND_FILENAME | winsound.SND_ASYNC)


if __name__ == "__main__":
    a = sys.argv[1:]
    if "--play" in a:
        import winsound
        winsound.PlaySound(str(OUT / f"{a[a.index('--play') + 1]}.wav"), winsound.SND_FILENAME)
    elif "--scheme" in a:
        apply_scheme(a[a.index("--scheme") + 1]); print("scheme:", current_scheme())
    else:
        print("built", build()); apply_scheme("Moonlight"); print("scheme:", current_scheme())
