# Handoff — Poor Man's Pedal session dump

> Historical record: the WPF host, legacy UDP path, and InputSimulatorPlus dependency
> have since been removed. See [AGENTS.md](./AGENTS.md) for current instructions.

> **Purpose.** This file is a complete handoff of the work done in one AI session, written so another
> agent (or a human) can continue without the original chat. It records the objective, the decisions,
> the exact state of the repository, what was verified, what is still broken or unverified, and the
> next steps in order. Everything here was true at the end of the session; re-check with `git status`
> and a build before trusting it.
>
> **Repository:** `Neeqstock/PoorMansPedal` (branch `main`, changes uncommitted).
> **Date of session:** 24 Nov 2026.

---

## 0. TL;DR for the next agent

1. The surface server was extracted into a shared, UI-free library `Surface/PoorMansPedal.Host`
   (`net9.0`) and a console daemon `Surface/PoorMansPedal.Daemon` (`net9.0`, binary
   `poormanspedald`) was added. Both build and were tested end-to-end on Linux.
2. A keyboard-injection layer was then added on top: `IKeyboardBackend` with a **Linux `uinput`
   backend** (P/Invoke, in-process, lowest latency), a dry-run backend, a null backend, a factory,
   an evdev key map, JSON keyboard profiles, and an `ActionResolver` that turns region touches into
   keystrokes. The Windows `KeyboardEmulator` now implements the same interface.
3. **Everything compiles** (Daemon + Host: 0 warnings / 0 errors; WPF with
   `-p:EnableWindowsTargeting=true`: 0 errors, only pre-existing `NU1701` warnings).
4. **Everything except real uinput injection is tested.** Real injection cannot be tested on this
   machine because `/dev/uinput` is `root:root 0600`, the user is not in group `input`, and `sudo`
   needs a password. The code path is verified up to `open("/dev/uinput")`, which fails with
   `EACCES` and correctly falls back to the dry-run backend.
5. **Next concrete steps:** (a) add the udev rule / `input` group so uinput can be exercised for
   real, (b) decide whether the WPF host should keep firing the built-in drums profile by default,
   (c) update `README.md`/`AGENTS.md` with the keyboard backend and profile format, (d) consider
   MIDI next to keyboard.

---

## 1. Product in one paragraph

PoorMansPedal turns a phone into a **surface**: the PC decides what the phone renders, the phone
sends touch coordinates back, and because the PC authored the regions it knows exactly what was
touched. Target end state: one PC driving many phones at once, each with its own or a shared screen.
Transport is raw TCP (works over Wi-Fi and over USB through `adb reverse`), the phone shell is native
Kotlin, the PC side is C#/.NET 9. The legacy NITH UDP button path (ports 20103 / 20500 / 21103) must
keep working unchanged. Full architecture: `AGENTS.md`; Phase 0 measurements: `Surface/PHASE0.md`.

## 2. Locked architecture (do not re-litigate)

| Decision | Choice |
|---|---|
| Render model | State-based (PC sends UI state as JSON, phone draws with `Canvas`), **not** video |
| Phone shell | Native Kotlin, single Activity, custom `View` — no WebView/PWA, no Compose |
| Transport | Raw TCP, `TCP_NODELAY`, length-prefixed frames; `[u32 len LE][u8 type][payload]` |
| Topology | PC listens, phone dials in (works for LAN and for `adb reverse`) |
| Ports | Surface TCP **27300**, discovery UDP **27301** (avoid scrcpy 27183, DroidDeck 4787/7573) |
| Hot path | Binary touch batches, 12 bytes/sample, no allocations |
| Control path | JSON (UTF-8) |
| Auth | Six-digit access code in `Hello` |
| Legacy | UDP/NITH path stays working alongside |
| Rust rewrite | Postponed; protocol stays language-neutral |

## 3. What happened in this session, in order

1. **Linux support request.** Goal: make PoorMansPedal usable on Linux without a big-bang rewrite.
2. **Extraction (done, tested).** `AppSettings`, `SettingsManager`, `SurfaceHost` were moved out of
   the WPF project into a new cross-platform library `Surface/PoorMansPedal.Host`. A console daemon
   `Surface/PoorMansPedal.Daemon` was added. WPF call sites were updated. `Models/` was removed.
   Solution file, README and AGENTS.md updated.
3. **Verification.** A temporary .NET 9 SDK (9.0.321) was installed under `/tmp/opencode/dotnet`
   (not on `PATH`, not persistent). Host+Daemon built clean. A Python E2E client
   (`/tmp/opencode/pfp_e2e.py`) proved Hello → Welcome → ScreenSet → touch → Pong against the
   daemon, wrong access code was rejected, SIGTERM produced a clean `exit 0`.
4. **Keyboard backend discussion.** The user asked for the best backend given "many different
   keyboards" and "the least input lag possible". Recommendation accepted: **direct in-process
   `uinput`**, no `xdotool`/`ydotool` (process spawn / daemon hop), with automatic fallback.
5. **Implementation (this is the newest, least-reviewed part).**
   - `IKeyboardBackend` + `NullKeyboardBackend` + `DryRunKeyboardBackend`
   - `KeyMap` (name → Linux evdev keycode)
   - `LinuxUinputKeyboardBackend` (P/Invoke `open`/`ioctl`/`write`)
   - `KeyboardBackendFactory` (Auto / Uinput / DryRun / None)
   - `ActionBinding`, `KeyboardProfile`, `KeyboardProfileLoader`, `ActionResolver`
   - `KeyboardEmulator` (WPF/Windows) now implements `IKeyboardBackend`
   - Daemon gained `--keyboard`, `--tap-ms`, `--profile`
6. **A first attempt at the backend was written and then deleted** (it put a Windows-only backend in
   the cross-platform library and had a broken `SendModifiedKeyStroke`). It was removed to keep the
   tree green, then re-implemented correctly. Do not resurrect the deleted version.

## 4. Repository state right now

```
$ git status --short
 M AGENTS.md
 M App.xaml.cs
 M MainWindow.xaml.cs
 M PoorMansPedal.csproj
 M PoorMansPedal.sln
 M README.md
 M Services/KeyboardEmulator.cs
RM Models/AppSettings.cs      -> Surface/PoorMansPedal.Host/AppSettings.cs
RM Services/SettingsManager.cs -> Surface/PoorMansPedal.Host/SettingsManager.cs
RM Services/SurfaceHost.cs     -> Surface/PoorMansPedal.Host/SurfaceHost.cs
?? Surface/PoorMansPedal.Daemon/
?? Surface/PoorMansPedal.Host/Actions/
?? Surface/PoorMansPedal.Host/Keyboard/
?? Surface/PoorMansPedal.Host/PoorMansPedal.Host.csproj
```

Nothing is committed. `git mv` was used for the three moved files, so history is preserved.

## 5. Files and responsibilities

### 5.1 New library — `Surface/PoorMansPedal.Host/` (`net9.0`, no UI, no Windows dependency)

| File | Responsibility |
|---|---|
| `PoorMansPedal.Host.csproj` | References `Surface.Core` + `Surface.Server`. |
| `AppSettings.cs` | Settings model (surface port, access code, button shortcuts, …). |
| `SettingsManager.cs` | Cross-platform JSON load/save in the user's app-data folder. |
| `SurfaceHost.cs` | Bootstraps `SurfaceServer` + discovery + adb; exposes `SessionConnected`, `SessionDisconnected`, `SessionResized`, `RegionTouched`; `CreateDefaultScreen()` is `public static`. Two constructors: `(int port, string? accessCode, Action<string> log)` and `(SurfaceServerOptions options, Action<string> log)`. |
| `Keyboard/IKeyboardBackend.cs` | The backend contract (see §6.1). |
| `Keyboard/NullKeyboardBackend.cs` | No-op; `IsAvailable => false`. |
| `Keyboard/DryRunKeyboardBackend.cs` | Logs the events it would inject; `IsAvailable => true`. |
| `Keyboard/KeyMap.cs` | Name → evdev code table, modifier detection, `Parse("Ctrl+Shift+K")`, `Describe(code)`. |
| `Keyboard/LinuxUinputKeyboardBackend.cs` | Real injection via `/dev/uinput`. See §6.3. |
| `Keyboard/KeyboardBackendFactory.cs` | Chooses the backend; `DefaultTapHoldMs = 6`. |
| `Actions/ActionBinding.cs` | `{ "shortcut": "Ctrl+C", "mode": "tap" \| "hold" }`. |
| `Actions/KeyboardProfile.cs` | `{ "name": "...", "regions": { "<regionId>": ActionBinding } }`. |
| `Actions/KeyboardProfileLoader.cs` | Loads JSON (comments + trailing commas allowed) or returns the built-in `drums` profile: kick→J, snare→K, hat→L, clap→P. |
| `Actions/ActionResolver.cs` | Subscribes to `RegionTouched`; tap fires on DOWN, hold presses on DOWN and releases on UP/CANCEL; tracks held keys per `(deviceId, pointerId)`; `Dispose()` releases everything. |

### 5.2 New host — `Surface/PoorMansPedal.Daemon/` (`net9.0`)

| File | Responsibility |
|---|---|
| `PoorMansPedal.Daemon.csproj` | `AssemblyName=poormanspedald`, `RootNamespace=PoorMansPedal.Daemon`. |
| `Program.cs` | Arg parsing, settings load, keyboard backend + profile wiring, startup banner, session/touch logging, Ctrl+C and SIGTERM shutdown. |

Startup banner prints: OS, surface TCP port, discovery UDP port (or `off`), adb reverse (or `off`),
LAN address, access code, keyboard backend description, profile name + region count.

### 5.3 Changed files

| File | Change |
|---|---|
| `PoorMansPedal.csproj` | Project reference to `PoorMansPedal.Host`. |
| `PoorMansPedal.sln` | Added Host and Daemon (9 projects total), nested under the `Surface` solution folder. |
| `MainWindow.xaml.cs` | Uses `PoorMansPedal.Host` namespaces; adds `using PoorMansPedal.Services;`; creates an `ActionResolver` with `KeyboardEmulator` + default profile; logs the backend; disposes the resolver on close. |
| `App.xaml.cs` | Settings call sites moved to `PoorMansPedal.Host`. |
| `Services/KeyboardEmulator.cs` | Now `: IKeyboardBackend`; added `ShortcutDown`, `ShortcutUp`, `ReleaseAll`, held-key tracking; `Dispose()` releases held keys. Existing `SimulateKeystroke` untouched. |
| `README.md`, `AGENTS.md` | Document Host + Daemon and the Linux status. **Not yet updated for the keyboard backend / profiles / `--tap-ms`.** |

## 6. Keyboard layer in detail

### 6.1 The contract

```csharp
public interface IKeyboardBackend : IDisposable
{
    string Description { get; }
    bool IsAvailable { get; }
    void SendShortcut(string shortcut);   // tap: down now, up scheduled
    void ShortcutDown(string shortcut);   // hold start
    void ShortcutUp(string shortcut);     // hold end
    void ReleaseAll();                    // shutdown safety net
}
```

Deliberate design points:

- **No `KeyDown(string[])` by raw key name.** Holds need chords (`Ctrl+Shift+K`), so down/up take a
  shortcut string and the backend parses it. This keeps key-name knowledge inside the backend.
- `SendShortcut` is the only latency-critical call. On Linux the key-down is written synchronously;
  the key-up is deferred to a background thread (see §6.3).

### 6.2 `KeyMap`

Human names → Linux evdev codes, case-insensitive, aliases included (`CTRL`/`CONTROL`,
`ESC`/`ESCAPE`, `PGUP`/`PAGEUP`, symbol aliases like `-`/`MINUS`, …). Letters A–Z, digits 0–9,
F1–F12, modifiers (left/right variants), navigation, editing keys, and common punctuation are
covered. `Parse` splits on `+`, classifies modifiers, skips unknown names silently.
`Describe(code)` gives the canonical name for logs (`"J (36)"`).

Note: this map is Linux/evdev-specific. The Windows backend does **not** use it — it keeps its own
`VirtualKeyCode` parser. The names are shared by convention, not by code.

### 6.3 `LinuxUinputKeyboardBackend` — the important one

Why `uinput`:

| Backend | Added latency | Wayland | X11 | Multiple devices | Permissions |
|---|---|---|---|---|---|
| **uinput (chosen)** | ~10–50 µs | yes | yes | yes | udev / `input` group |
| ydotool | ~0.5–2 ms | yes | yes | partial | udev |
| xdotool | ~5–20 ms (process spawn) | no | yes | no | none |
| XTest | ~0.1–1 ms | XWayland only | yes | no | none |

Implementation facts (all verified against the local kernel headers, see §12):

- Opens `/dev/uinput` once with `O_WRONLY | O_CLOEXEC`; keeps the fd for the process lifetime.
- Registers `EV_KEY` and every keycode in `KeyMap` via `UI_SET_EVBIT` / `UI_SET_KEYBIT`.
- Writes the legacy `struct uinput_user_dev` (1116 bytes) with a UTF-8 name (max 79 bytes), then
  `UI_DEV_CREATE`. The device appears as `PoorMansPedal` in the kernel input layer.
- Events are `struct input_event` (24 bytes on x86_64); the `timeval` is left zero and the kernel
  stamps it. Each packet ends with `EV_SYN/SYN_REPORT`.
- **Latency split:** `SendShortcut` writes the down packet on the caller's thread (a few µs) and
  hands the up packet to a dedicated `pfp-uinput-release` thread (`AboveNormal` priority) that
  sleeps until `TapHoldMs` elapses. This keeps the surface read loop free: `RegionTouched` is raised
  **synchronously on the session read task**, so a `Thread.Sleep` there would delay the next
  touch/up frame.
- `TapHoldMs` default 6 ms, configurable with `--tap-ms` (0–500). 0 means down and up go out
  back-to-back. The hold exists because some apps poll key state once per frame and would miss a
  zero-duration press.
- Lock order is always `_writeLock` → `_heldLock`. `Dispose` completes the release queue, joins the
  release thread (so owed key-ups actually reach the kernel), releases still-held keys, then
  `UI_DEV_DESTROY` + `close`.
- `ReleaseAll` exists so a cancelled session cannot leave a note stuck.

### 6.4 Factory

`KeyboardBackendFactory.Create(kind, deviceName, tapHoldMs, log)`:

- `None` → `NullKeyboardBackend`
- `DryRun` → `DryRunKeyboardBackend`
- `Uinput` → uinput, or dry-run with a warning
- `Auto` (default) → on Linux try uinput, else dry-run + two log lines (one explains the udev rule
  and the `input` group); on other OSes dry-run with a message pointing at the WPF host.

### 6.5 Windows backend

`Services/KeyboardEmulator.cs` (WPF project, `net9.0-windows`) implements `IKeyboardBackend` on top
of `InputSimulatorPlus`/`SendInput`. `SendShortcut` delegates to the pre-existing
`SimulateKeystroke` (which uses `ModifiedKeyStroke` for chords). `ShortcutDown`/`ShortcutUp` press
and release modifiers in the correct order and track held keys for `ReleaseAll`.
**It cannot live in `PoorMansPedal.Host`** — that project is `net9.0` and must stay Windows-free.

### 6.6 Profiles and resolution

```json
{
  "name": "test-hold",
  "regions": {
    "kick":  { "shortcut": "J", "mode": "hold" },
    "snare": { "shortcut": "Ctrl+Shift+K", "mode": "tap" }
  }
}
```

- Built-in fallback (`drums`): kick→J, snare→K, hat→L, clap→P. Used when no `--profile` is given or
  the file is missing/invalid.
- `ActionResolver` binds a pointer at DOWN and releases it at UP **or CANCEL**, keyed by
  `(session.DeviceId, pointerId)` so two phones cannot collide on pointer id 0.
- Tap mode fires on DOWN (not on UP) — that is what makes it feel immediate.
- Regions with no binding are ignored silently.

## 7. Daemon CLI

```
poormanspedald [options]

  -p, --port <n>             surface TCP port (default 27300)
  -d, --discovery-port <n>   discovery UDP port (default 27301)
  -c, --code <code>          access code override (default: saved code)
      --adb-path <path>      adb executable (default: adb)
      --keyboard <kind>      auto | uinput | dry-run | none (default: auto)
      --tap-ms <n>           hold time for a tap, in ms (default 6)
      --profile <path>       keyboard profile JSON (default: built-in drums)
      --no-discovery         disable UDP discovery
      --no-adb               disable adb reverse management
  -h, --help                 show this help
```

Access code: taken from `--code`, otherwise from the shared settings file; if that is empty a random
six-digit code is generated and saved, so the WPF host and the daemon agree.

## 8. Build and test evidence

SDK used: `/tmp/opencode/dotnet/dotnet` (9.0.321). Export before building:

```bash
export DOTNET_ROOT=/tmp/opencode/dotnet
export PATH=/tmp/opencode/dotnet:$PATH
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
```

| Check | Command | Result |
|---|---|---|
| Host + Daemon build | `dotnet build Surface/PoorMansPedal.Daemon/PoorMansPedal.Daemon.csproj -c Release` | **0 warnings, 0 errors** |
| WPF build (cross-targeting) | `dotnet build PoorMansPedal.csproj -c Release -p:EnableWindowsTargeting=true` | **0 errors**; 8 pre-existing `NU1701` warnings only |
| E2E handshake | daemon on 27399 + `pfp_e2e.py` | Welcome, `ScreenSet phase0 rev1 [kick,snare,hat,clap]`, Pong echo ok |
| Touch → region | same | `kick DOWN` (351–490 µs), `kick UP` (410 µs) |
| Wrong access code | `--code 123456`, client sends `000000` | `Error{bad_access_code}`, socket closed |
| SIGTERM | `kill -TERM` | prints `Shutting down...`, exit 0 |
| Dry-run backend, default profile | `--keyboard dry-run` | logs `J (36) down` / `J (36) up` |
| Hold mode | profile `kick: J hold` | DOWN → `J down`, UP → `J up` (no spurious tap) |
| Chord tap | profile `snare: Ctrl+Shift+K tap`, touch at (0.74, 0.25) | `CTRL down`, `SHIFT down`, `K down`, `K up`, `SHIFT up`, `CTRL up` |
| Auto fallback | `--keyboard auto` as non-root | `uinput unavailable: open /dev/uinput: Permission denied`, falls back to dry run, hint logged |
| uinput constants | C program against kernel headers | sizes/offsets/ioctls all match the C# constants (§12) |
| **Real uinput injection** | — | **NOT TESTED** (permissions) |

## 9. Environment gotchas

- **No persistent .NET SDK on this machine.** It lives in `/tmp/opencode/dotnet` and will disappear
  on reboot. `dotnet` is not on `PATH`. Install properly before real use.
- **`/dev/uinput` is `crw------- root root`.** The user is in `lp, dialout, cdrom, floppy, sudo,
  audio, dip, video, plugdev, users, netdev, lpadmin, scanner, pipewire, vboxsf, sambashare, kvm` —
  **not** `input`. `sudo` requires a password, so the udev rule was not installed by the agent.
- Machine is a VM-ish Debian 13 (`trixie`) with kernel uinput module loaded
  (`/proc/misc` shows `223 uinput`, `lsmod` shows `uinput`).
- Build output and `obj/` folders for the new projects are untracked and will show up in
  `git status` unless a `.gitignore` covers them (check before committing).
- The WPF build requires `-p:EnableWindowsTargeting=true` on Linux.

## 10. Pending work, in order

### 10.1 Enable and verify real uinput injection (highest priority)

```udev
# /etc/udev/rules.d/99-poormanspedal.rules
KERNEL=="uinput", SUBSYSTEM=="misc", MODE="0660", GROUP="input", OPTIONS+="static_node=uinput"
```

```bash
sudo udevadm control --reload-rules
sudo udevadm trigger /dev/uinput
sudo usermod -aG input "$USER"      # then log out and back in
```

Then verify:

```bash
ls -l /dev/uinput                  # expect crw-rw---- root input
# run the daemon with --keyboard uinput, then watch a terminal or `evtest`:
sudo evtest                        # the device should be listed as "PoorMansPedal"
```

Acceptance: a touch on `kick` types `j` into a focused text editor, and the daemon banner says
`Linux uinput (PoorMansPedal)` instead of the dry-run description.

Also worth adding: a `--device-name` flag, and a check that the created device is readable by the
session user (some distros need `uinput` in the `input` group but a different group for
`/dev/input/event*`).

### 10.2 Decide the WPF default profile

`MainWindow.xaml.cs` now wires `ActionResolver(KeyboardProfileLoader.Load(null), new KeyboardEmulator())`,
so **the WPF host fires J/K/L/P on surface touches by default**. That is a behaviour change from
"log only". Options:

- keep it (product intent, but surprising during a demo), or
- load a profile only when configured, and default to `NullKeyboardBackend` on the WPF side.

Pick one and document it. The daemon side is fine either way.

### 10.3 Documentation

`README.md` and `AGENTS.md` describe the Host/Daemon split but **not** the keyboard layer. Add:

- the `IKeyboardBackend` contract and why uinput;
- the udev rule and `input` group;
- the profile JSON schema and the built-in drums mapping;
- `--keyboard`, `--tap-ms`, `--profile` in the daemon section;
- a note that `SurfaceHost.RegionTouched` is raised on the read task, so handlers must not block.

### 10.4 Phase 4 proper: region → action in the screen definition

`RegionDefinition` still has **no action field**. The current binding is by region **id** through a
profile file, which is a Phase 4 stopgap. The planned shape is an `action` object on the region
(keystroke / NITH behaviour / MIDI) plus a revision bump that pushes the change to phones. Do not
add a half-abstract `IActionDispatcher` before the model exists.

### 10.5 MIDI

For musical use, ALSA sequencer (MIDI) is usually better than keystrokes: no layout, no autorepeat,
real note-on/note-off. Add an `IMidiBackend` **alongside** `IKeyboardBackend`, not instead of it,
and let a binding choose its target.

### 10.6 Smaller items

- `--keyboard` fallback currently logs a hint but exits successfully; consider a non-zero "degraded"
  flag or a status line in the banner (already printed via `Description`).
- The release thread is one thread per backend; if profiles ever need different tap times, key the
  queue by due time instead of FIFO.
- `KeyMap` has no `KEY_KP0..9` (numpad digits) and no media keys; add if profiles need them.
- Consider `UI_DEV_SETUP` (modern API) instead of the legacy `uinput_user_dev` write; the legacy path
  still works and is simpler, but the modern one is what current kernels document.

## 11. Test harness source (kept here because `/tmp` is volatile)

### 11.1 `/tmp/opencode/pfp_e2e.py`

```python
#!/usr/bin/env python3
"""Minimal PoorMansPedal surface client used to smoke-test the daemon."""
import argparse, json, socket, struct, sys, time

FRAME_HELLO, FRAME_WELCOME, FRAME_SCREEN_SET = 0x01, 0x02, 0x03
FRAME_TOUCH, FRAME_PING, FRAME_PONG, FRAME_ERROR = 0x10, 0x20, 0x21, 0x7F
NAMES = {FRAME_HELLO: "Hello", FRAME_WELCOME: "Welcome", FRAME_SCREEN_SET: "ScreenSet",
         FRAME_TOUCH: "Touch", FRAME_PING: "Ping", FRAME_PONG: "Pong", FRAME_ERROR: "Error"}

def send_frame(sock, ftype, payload=b""):
    sock.sendall(struct.pack("<I", len(payload)) + bytes([ftype]) + payload)

def recv_exact(sock, n):
    buf = b""
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            raise EOFError("socket closed")
        buf += chunk
    return buf

def recv_frame(sock):
    header = recv_exact(sock, 5)
    (length,) = struct.unpack("<I", header[:4])
    ftype = header[4]
    payload = recv_exact(sock, length) if length else b""
    return ftype, payload

def touch(action, pointer_id, x_norm, y_norm, pressure=128):
    x = max(0, min(65535, int(x_norm * 65535)))
    y = max(0, min(65535, int(y_norm * 65535)))
    ts = int(time.monotonic() * 1000) & 0xFFFFFFFF
    return struct.pack("<BBBHHBI", action, pointer_id, 1, x, y, pressure, ts)

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=27300)
    ap.add_argument("--code", required=True)
    ap.add_argument("--x", type=float, default=0.25)
    ap.add_argument("--y", type=float, default=0.25)
    args = ap.parse_args()

    with socket.create_connection((args.host, args.port), timeout=5) as sock:
        hello = {"protocol": 1, "deviceId": "e2e-test-device", "deviceName": "Python E2E",
                 "screenW": 1080, "screenH": 2400, "densityDpi": 420, "transport": "wifi",
                 "accessCode": args.code, "knownScreens": [], "appVersion": "e2e"}
        send_frame(sock, FRAME_HELLO, json.dumps(hello).encode())

        welcome = screen = None
        for _ in range(4):
            ftype, payload = recv_frame(sock)
            if ftype == FRAME_WELCOME:
                welcome = json.loads(payload); print(f"<- Welcome: {welcome}")
            elif ftype == FRAME_SCREEN_SET:
                screen = json.loads(payload)
                print(f"<- ScreenSet: id={screen['screenId']} rev={screen['rev']} "
                      f"regions={[r['id'] for r in screen['definition']['regions']]}")
            elif ftype == FRAME_ERROR:
                print(f"<- Error: {payload.decode(errors='replace')}"); return 1
            else:
                print(f"<- {NAMES.get(ftype, hex(ftype))} ({len(payload)} bytes)")
            if welcome is not None and screen is not None:
                break

        if welcome is None or screen is None:
            print("missing Welcome or ScreenSet", file=sys.stderr); return 1

        batch = touch(0, 1, args.x, args.y) + touch(2, 1, args.x, args.y)
        send_frame(sock, FRAME_TOUCH, struct.pack("<H", 2) + batch)
        print(f"-> Touch DOWN+UP at ({args.x}, {args.y})")

        ts = int(time.monotonic() * 1000) & 0xFFFFFFFF
        send_frame(sock, FRAME_PING, struct.pack("<I", ts))

        deadline, pong = time.time() + 5, False
        while time.time() < deadline:
            sock.settimeout(max(0.1, deadline - time.time()))
            try:
                ftype, payload = recv_frame(sock)
            except (socket.timeout, EOFError):
                break
            if ftype == FRAME_PONG:
                (echo,) = struct.unpack("<I", payload)
                pong = echo == ts
                print(f"<- Pong echo={'ok' if pong else 'mismatch'}"); break
            print(f"<- {NAMES.get(ftype, hex(ftype))} ({len(payload)} bytes)")

        print("E2E_OK" if pong else "E2E_NO_PONG")
        return 0 if pong else 1

if __name__ == "__main__":
    sys.exit(main())
```

Region geometry on the default `phase0` screen: `kick` (0.25, 0.25), `snare` (0.74, 0.25),
`hat` (0.25, 0.74), `clap` (0.74, 0.74) — pass with `--x/--y`.

### 11.2 `/tmp/opencode/run_keyboard_test.sh`

```bash
#!/usr/bin/env bash
set -u
cd "$(git rev-parse --show-toplevel)" || exit 1
export DOTNET_ROOT=/tmp/opencode/dotnet
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

DLL=Surface/PoorMansPedal.Daemon/bin/Release/net9.0/poormanspedald.dll
KIND="${1:-dry-run}"; PROFILE="${2:-}"; PORT="${3:-27399}"
X="${4:-0.25}"; Y="${5:-0.25}"
LOG="/tmp/opencode/keyboard_test_${PORT}.log"

ARGS=(--port "$PORT" --discovery-port $((PORT - 1)) --code 123456 --no-adb --no-discovery --keyboard "$KIND")
[ -n "$PROFILE" ] && ARGS+=(--profile "$PROFILE")

dotnet "$DLL" "${ARGS[@]}" > "$LOG" 2>&1 &
P=$!
sleep 2
python3 /tmp/opencode/pfp_e2e.py --port "$PORT" --code 123456 --x "$X" --y "$Y"
RC=$?
kill -TERM "$P"; wait "$P"; DEXIT=$?
echo "python_rc=$RC daemon_exit=$DEXIT"
echo "=== daemon log ==="; cat "$LOG"
exit "$RC"
```

Usage: `run_keyboard_test.sh <kind> <profile|""> <port> [x] [y]`.

### 11.3 Sample profiles used in the tests

```json
{ "name": "test-chord",
  "regions": { "kick": { "shortcut": "Ctrl+C", "mode": "tap" },
               "snare": { "shortcut": "K", "mode": "hold" } } }
```

```json
{ "name": "test-hold",
  "regions": { "kick": { "shortcut": "J", "mode": "hold" },
               "snare": { "shortcut": "Ctrl+Shift+K", "mode": "tap" } } }
```

## 12. Reference data verified against the kernel headers

```c
sizeof(struct input_event)     = 24
sizeof(struct uinput_user_dev) = 1116
UI_DEV_CREATE  = 0x5501
UI_DEV_DESTROY = 0x5502
UI_SET_EVBIT   = 0x40045564
UI_SET_KEYBIT  = 0x40045565
EV_SYN=0  EV_KEY=1  SYN_REPORT=0
uinput_user_dev: name=0, id=80, ff_effects_max=88, absmax=92, absmin=348,
                 absfuzz=604, absflat=860
input_event: type=16, code=18, value=20
```

Evdev codes used by `KeyMap` (spot-checked): `KEY_J=36`, `KEY_C=46`, `KEY_K=37`, `KEY_L=38`,
`KEY_P=25`, `KEY_LEFTCTRL=29`, `KEY_LEFTSHIFT=42`, `KEY_LEFTALT=56`, `KEY_LEFTMETA=125`,
`KEY_ENTER=28`, `KEY_SPACE=57`, `KEY_ESC=1`, `KEY_TAB=15`, `KEY_F1=59`, `KEY_F12=88`.

C# constants in `LinuxUinputKeyboardBackend` match all of the above exactly.

## 13. Open questions for the user

1. **License** — MIT or Apache-2.0? Must be decided before distributing binaries (see `AGENTS.md`).
2. **WPF default profile** — should the Windows host inject J/K/L/P out of the box (§10.2)?
3. **MIDI backend** — Windows MIDI API directly, or a virtual loopback port (loopMIDI)? And for
   Linux, ALSA sequencer directly?
4. **Screen caching** — should the phone persist screens to disk for an instant cold start?
5. **Repo split** — keep `android-surface/` in this repo until the protocol stabilises?

## 14. How to resume in one command

```bash
cd "$(git rev-parse --show-toplevel)"
export DOTNET_ROOT=/tmp/opencode/dotnet PATH=/tmp/opencode/dotnet:$PATH
dotnet build Surface/PoorMansPedal.Daemon/PoorMansPedal.Daemon.csproj -c Release
./Surface/PoorMansPedal.Daemon/bin/Release/net9.0/poormanspedald --keyboard dry-run --no-adb
```

Then, in another shell:

```bash
python3 /tmp/opencode/pfp_e2e.py --code <code printed by the daemon>
```

If `/tmp/opencode/dotnet` is gone, install .NET 9 SDK first
(`https://dot.net/v1/dotnet-install.sh --channel 9.0` or the distro package).
