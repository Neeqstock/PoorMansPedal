# AGENTS.md

Wayfinding and plan for **Poor Man's Pedal**. The product vision, in the author's own words, lives in
[TODO.md](./TODO.md) — read it first. This file records what was surveyed, what was decided, and the
order of work.

## Maintainer reference

The [README](./README.md) is a user-facing description, installation guide, and control guide.
Keep protocol, architecture, JSON examples, developer commands, and implementation details here.
The historical phased plan below is not a complete inventory of the current implementation.

### Current hosts and branding

- `Surface/PoorMansPedal.Desktop` is the standalone Avalonia editor on Linux and Windows.
  It hosts its own server, supports two/four pads and a touchpad, and has an interactive preview.
- `Surface/PoorMansPedal.Daemon` is the headless host, with an optional local web editor.
  The web editor edits button layouts only; the daemon can run a saved touchpad profile.
- The root WPF application retains the legacy NITH UDP button path. The Avalonia app does not
  handle that legacy path. Run only one host at a time because they share surface ports.
- Product display name: **Poor Man's Pedal**. Projects/namespaces/assemblies: `PoorMansPedal`.
  Android application ID: `com.poormanspedal.surface`; the package rename installs a separate app,
  requiring a new pairing. The daemon executable is `poormanspedald`.
- Native desktop and web backgrounds are plain black. Light wood panel trim and phone screen
  textures are independent and unchanged.
- Ports and the `PFPDISCOVER1` discovery token remain unchanged for protocol compatibility.
- Settings: `%AppData%/PoorMansPedal` on Windows, `$XDG_CONFIG_HOME/PoorMansPedal`
  (normally `~/.config/PoorMansPedal`) on Linux. On upgrade, copy the previous settings and
  `keyboard-profile.json` there before starting, updating custom absolute paths if necessary.
  There is no automatic migration. Preserve the access code and user mappings.

### Building and validating

The Avalonia desktop, core, server, host, and daemon use the .NET 9 SDK. The root WPF project
also references sibling NITHlibrary, NITHdmis, and NITHemulation repositories.
Android uses Android Studio's SDK and a full JDK, not a runtime-only Java installation.

```bash
dotnet run --project Surface/PoorMansPedal.Desktop -c Release
dotnet publish Surface/PoorMansPedal.Desktop -c Release -r linux-x64 --self-contained true
dotnet publish Surface/PoorMansPedal.Desktop -c Release -r win-x64 --self-contained true
dotnet run --project Surface/PoorMansPedal.Surface.Tests
dotnet build PoorMansPedal.csproj -c Release -p:EnableWindowsTargeting=true
```

The surface tests are a console lifecycle suite, not an xUnit project. They cover networking,
MIDI ownership, timing options, guards, preview input, touchpad mapping, and axis inversion.
InputSimulatorPlus can produce the existing NU1701 compatibility warning.
Publishing does not update an installed launcher's target automatically.

Android, with the SDK configured and `adb` on PATH:

```bash
cd android-surface
./gradlew :app:assembleDebug
adb install -r app/build/outputs/apk/debug/app-debug.apk
adb reverse tcp:27300 tcp:27300
```

On Windows use `gradlew.bat`; when needed, set `JAVA_HOME` to Android Studio's `jbr` directory.

### Daemon and local web editor

```bash
dotnet run --project Surface/PoorMansPedal.Daemon
dotnet build Surface/PoorMansPedal.Daemon -c Release
bash Surface/PoorMansPedal.Daemon/poormanspedal-launch.sh --install
```

The KDE launcher starts the daemon as a user service and opens `http://127.0.0.1:27302/`.
Stop it with `systemctl --user stop poormanspedal`. It requires .NET 9 and ASP.NET Core 9
runtimes, found at `~/.local/share/poormanspedal/dotnet` or on PATH.
This browser launcher is distinct from a launcher pointing to the native Avalonia executable.

Daemon options include `--keyboard auto|uinput|dry-run|none`, `--midi auto|alsa|dry-run|none`,
`--tap-ms <n>` (default 6), `--profile <path>`, `--screen <path>`, `--web-port <n>`, and `--no-web`.
The web UI is loopback-only, bundles Pico CSS, and works without internet access.
An explicit `ScreenPath` or `--screen` disables built-in authoring and preview, not vibration.

### Action profiles and backends

Profile lookup order: `--profile`, `KeyboardProfilePath` in `settings.json`,
`keyboard-profile.json` in the settings folder, then built-in `drums`
(kick→J, snare→K, hat→L, clap→P). Screen-embedded actions override profile entries.
Editor pad numbers 1–4 preserve `kick`, `snare`, `hat`, and `clap` region IDs.

```json
{
  "name": "my-profile",
  "regions": {
    "kick": { "shortcut": "J", "mode": "hold" },
    "snare": { "shortcut": "Ctrl+Shift+K", "mode": "tap" }
  }
}
```

Screen-embedded action examples:

```json
{ "type": "keyboard", "shortcut": "Ctrl+Shift+K", "mode": "tap" }
{ "type": "midi", "note": 64, "channel": 3, "velocity": 90 }
{ "type": "midiCc", "channel": 1, "controller": 7, "pressValue": 127, "releaseValue": 0 }
```

These are separate example objects, not one JSON document. MIDI channels are 1–16; note,
controller, and CC values are 0–127; note-on velocity is 1–127. Defaults for notes are
note 60, channel 1, velocity 100. Omit a CC edge value to disable that edge.
Buttons support press-only, release-only, or both; keyboard hold always requires down/up.
Press-only and release-only note-ons latch; both sends note-on/down and note-off/up.

- Windows keyboard output uses SendInput; Linux uses `/dev/uinput` on X11 and Wayland.
  Install [99-poormanspedal.rules](./Surface/PoorMansPedal.Daemon/99-poormanspedal.rules)
  and grant the user input-group membership. Missing permission causes the auto backend
  to report dry-run. Backends implement `IKeyboardBackend`; null and logging backends exist.
- Real MIDI currently uses Linux ALSA, with port **Poor Man's Pedal**. Route it using
  `aconnect`, PipeWire's ALSA MIDI bridge, Carla, or the destination's router. Windows has
  no real MIDI backend; the native desktop reports dry-run and WPF ignores MIDI actions.
- `SurfaceHost.RegionTouched` runs on the session read task; handlers must not block.
- Notes are shared by channel/note: the first owner sends on and the last owner sends off.
  One phone disconnecting does not cut off another phone's held note.
- A press-and-release CC sends its release value during cancellation/disconnection.
  Release-only mappings are not fired on cancellation/disconnection.

### Touchpad, guards, and preview implementation

Touchpad settings are persisted with the profile. Each onset/drag/release mapping can select
origin/current position, X/Y CCs, fixed CC, note on/off, and fixed/X/Y note and velocity.
Coordinates are normalized over the active rectangle and clamped. `InvertX` defaults false;
`InvertY` defaults true, including when absent from an older profile.

Touches starting in the dead border stay ignored. With multitouch disabled, the newest finger
takes over, releases the previous finger's mappings, and sends onset. The most recent remaining
finger resumes with its original ingress position when the controlling finger lifts.
With multitouch enabled, ownership is independent per finger and phone.

Onset/drag notes are released on up, cancellation, takeover, or disconnect. Release note-ons
latch until matching note-off, disconnect, profile change, or shutdown. A matching note-off
from the owning phone clears its latched note without interrupting other owners.
Untracked explicit note-offs are still sent. Drag retriggers the same held note only when
there is no other owner. Cancellation does not fire release mappings, but cleans held notes.

`pressGuardMs` defaults to 10; the selector offers 0/5/10/20/50/100 ms.
Drag interval defaults to 15; the selector offers 0/5/10/15/25/50/100 ms.
Drag throttling is per pointer, not a global MIDI message budget; a mapping can send several
messages per accepted sample. Unchanged drag CC values are suppressed. Dropped samples are
not queued for a later flush.

The native preview sends synthetic-session touches through the same resolver and saved profile.
It does not add a connected phone. Pointer capture ensures release outside the preview.
Focus/capture loss, layout changes, saving, and shutdown cancel simulated input.
The preview aggregates touches across phones; LEDs and LCD display activity and connection state.
Unsaved layouts must be saved before preview testing.

Vibration is local on the phone while at least one pad is held. `Welcome.vibrateWhilePressed`
and `ClientSettings` (frame type `0x31`) communicate the setting; older clients may ignore them.
Custom phone screen JSON may set `"backgroundTexture": "wood"`; older clients use its plain
`background` color. This is separate from the desktop's black application background.

### Legacy WPF operation

The root WPF app receives NITHphoneWrapper UDP data, parses
`NithSensorData.GetExtraData()` (`button1=true&button2=false`), edge-detects button states,
and injects keyboard input. Identical consecutive states do not retrigger.
`ButtonPressBehavior` implements this; `PhoneDiscoveryBehavior` wraps discovery;
`KeyboardEmulator` wraps SendInput; `SettingsManager` persists JSON.

Build the root project and run `bin/Debug/net9.0-windows/PoorMansPedal.exe`.
Configure UDP port (default 20103) and shortcuts, save settings, then start listening.
**Find Phone Devices** discovers the legacy wrapper and advertises the PC address.
Shortcuts use `+` separators: Ctrl/Control, Shift, Alt, Win/Windows plus letters, digits,
function keys, arrows, or navigation keys.

Legacy settings example:

```json
{ "Port": 20103, "Button1Shortcut": "Ctrl+C", "Button2Shortcut": "Ctrl+V" }
```

Legacy enhancement ideas remain uncommitted: tray support, macros, application-specific
profiles, usage statistics, and a hotkey to toggle listening. Button counts and touch feedback
are already implemented in the new surface path, not future features.

Third-party notices: Pico CSS 2.1.1 (MIT) and Caveat (SIL OFL 1.1) are bundled with the web
assets. Legacy dependencies include NITHlibrary and NITHdmis. Resolve the new app's licensing
before distributing binaries; see the licensing notes below.

> **Status:** architecture locked. Phase 0 (connection spine + latency baseline) is complete for USB
> and the emulator Wi-Fi/NAT path; a physical Wi-Fi phone is still pending. Phase 2 (transport
> hardening) is the next build step. A cross-platform host split landed: the surface server now also
> runs as a Linux console daemon with a `uinput` keyboard backend and JSON region→shortcut profiles
> (implemented and verified with real `uinput` events). Results:
> [Surface/PHASE0.md](./Surface/PHASE0.md).
> **Supersedes:** the earlier SuperDisplay/Sunshine Phase 0 and the WebView/PWA shell proposal. See
> [Superseded decisions](#superseded-decisions).

## Goal

Turn the phone into a **surface**: the PC decides what the phone renders, the phone reports touch
coordinates back. The PC knows what was touched because the PC drew it.

Target end state: one PC driving **many phones at once**, each with its own screen or a shared one.

## Constraints

| Constraint | Detail |
|---|---|
| Standalone | No SuperDisplay, Sunshine/Moonlight, spacedesk, Duet, or any third-party display driver. Both halves are ours. |
| Transport | Wi-Fi **and** USB. Bluetooth is excluded — latency rules it out for musical use. |
| Latency | Touch-to-effect must feel immediate. This is an instrument, not a form. |
| Multi-phone | Several phones simultaneously, different or shared screens. |
| Stack | C#/.NET 9 on the PC, Kotlin on Android. Rust / cross-platform is a later goal; the wire protocol and screen model stay portable. |
| FOSS | The new app is free and open source. Study other FOSS repos; respect their licenses. |

## Current state

Poor Man's Pedal is a WPF `.NET 9` app (`PoorMansPedal.csproj`, `net9.0-windows`) that receives UDP
packets from the Android app [NITHphoneWrapper](../NITHphoneWrapper) and turns button presses into
keystrokes.

**NITHphoneWrapper is not the base for the new surface app.** It is study material only. The new
Android shell is a separate app, written from scratch. The existing UDP button path stays working
alongside the surface (see [Phase 6](#phase-6--coexist-with-the-existing-behavior-pipeline)).

**Legacy NITH wire format** (kept for coexistence, not extended):

```
$NITHphoneWrapper-v0.2.0|OPR|head_pos_pitch=..&head_pos_roll=..&head_vel_yaw=..^dev=..&phone_ip=..&button1=true&button2=false
```

Everything after `^` is free-form `key=value&key=value`, parsed by `NithSensorData.GetExtraData()` in
[NithSensorData.cs](../NITHlibrary/Nith/Internals/NithSensorData.cs).

**Legacy ports** (from [NithWrappersReceiverPorts.cs](../NITHlibrary/Nith/Wrappers/NithWrappersReceiverPorts.cs)):

| Port | Direction | Purpose |
|---|---|---|
| 20103 | phone → PC | sensor + button data |
| 21103 | PC → phone | vibration commands |
| 20500 | phone → PC broadcast | discovery; PC replies with its IP and expected port |

**Surface (Phase 0) is implemented.** `Surface/` holds the UI-free protocol core and server; the WPF
app hosts it and shows the access code, sessions, and last touch; `android-surface/` is the native
Kotlin client. The same server also runs headless through `Surface/PoorMansPedal.Daemon` on Linux.
The legacy UDP path below is untouched. See
[Surface/PHASE0.md](./Surface/PHASE0.md) for the validated behaviour and measured latency.

**What exists today**

- [MainWindow.xaml.cs](./MainWindow.xaml.cs) — wires `UDPreceiver` → `NithModule` → behaviors
- [ButtonPressBehavior.cs](./Behaviors/ButtonPressBehavior.cs) — edge-detects `button1`/`button2`, fires keystrokes
- [KeyboardEmulator.cs](./Services/KeyboardEmulator.cs) — SendInput wrapper
- [TouchpadActivity.java](../NITHphoneWrapper/app/src/main/java/com/example/nithphonewrapper/TouchpadActivity.java) — existing multi-touch surface; already sends normalized coordinates at 20 Hz
- [NithDeviceDiscoveryService.cs](../NITHlibrary/Tools/Ports/Discovery/NithDeviceDiscoveryService.cs) — discovery responder

`TouchpadActivity` proves the input half of the goal: it reports `touch_count`, `touchN_id`,
`touchN_x`, `touchN_y` normalized to 0–100. What is missing is the **output** half — the PC telling
the phone what to draw. That output half is the new app.

## Wayfinding results

### scrcpy is the wrong direction — but copy its transport

scrcpy streams **phone → PC**. Its `--new-display` flag (v3.0+) creates a *virtual Android display on
the phone*, filled by Android apps running on the phone, then mirrored to the PC. It does not put
PC-rendered content on the phone. Confirmed against the local scrcpy 5.0.1 `--help` and
[doc/virtual-display.md](https://raw.githubusercontent.com/Genymobile/scrcpy/master/doc/virtual-display.md).

**But copy its transport.** scrcpy's client listens on the PC and the device dials out through
`adb reverse`; it falls back to `adb forward` when reverse is unavailable. Default tunnel port 27183.
This is the proven USB pattern and it is exactly the shape we want: **PC listens, phone dials in.**

### `adb forward` / `adb reverse` carry TCP only

The [AOSP adb man page](https://android.googlesource.com/platform/packages/modules/adb/+/refs/heads/main/docs/user/adb.1.md)
lists `tcp:`, `localabstract:`, `localreserved:`, `localfilesystem:` — no UDP. The legacy UDP
protocol cannot cross a USB cable through adb. The surface channel therefore uses TCP.

### No turnkey FOSS app exists

Surveyed August–November 2026. Nothing is a drop-in for "PC-authored semantic surface on many phones,
Wi-Fi + USB, lowest latency". The useful projects:

| Project | License | Stack | What it is | What we take |
|---|---|---|---|---|
| [DroidDeck](https://github.com/ggfto/DroidDeck) | Apache-2.0 | **.NET 8** tray + Flutter | PC-authored button deck, PC browser configurator, QR pairing, UDP discovery, USB mode | Discovery, pairing, per-device persistence, USB-without-Wi-Fi, local deck cache |
| [Android Stream Desk](https://github.com/aniadev/android-stream-desk) | Apache-2.0 | Tauri v2 + WebSocket | Macro pad; layout broadcast; `adb reverse` USB; <30 ms claimed LAN | State-based layout sync, PC-driven USB tunnel |
| [Thirai](https://github.com/Nightshade-22/thirai) | MIT | Win/macOS server, browser client | Config-driven touch panel; USB by default, Wi-Fi optional; tokened | "Dumb client, PC-defined UI" model; USB-first posture |
| [PhoneBox](https://github.com/ersinkoc/phonebox) | MIT | .NET agent + Android | Desk panel / touch deck; USB and Wi-Fi pairing | .NET + Android dual-transport reference |
| [Open Dock](https://github.com/RDK456/open-dock) | GPL-3.0 | Tauri + Expo | Control deck, pages/profiles, Wi-Fi/USB | Session/pages model (ideas only; GPL) |
| [ezdisplay](https://github.com/LibreStatic/ezdisplay) | MIT OR Apache-2.0 | Rust + Kotlin | USB extended display, hardware H.264, touch/pen back, ~26 ms capture→decode | USB transport and latency discipline |
| [dskcpy](https://github.com/subtlesayak/dskcpy) | Apache-2.0 | scrcpy fork + Android companion | Reverse scrcpy: desktop video to Android, touch back | Reverse-transport variants, companion pattern |
| [Weylus](https://github.com/H-M-H/Weylus) | AGPL-3.0-or-later | Rust + browser | Tablet as graphic tablet/touch screen; PointerEvents + WebSocket; pixel stream | Pointer-event input capture, WS latency lessons (ideas only; AGPL) |
| [OpenDisplay Android](https://github.com/josepacelli/opendisplay-android) | GPL-3.0 | Kotlin client | H.264 extended display + touch over TCP | Framing/protocol reference (ideas only; GPL) |

**Conclusion:** no existing app gives us the screen/region model, multi-phone sessioning, and NITH
behavior integration together. Build a focused core and reuse *patterns*, not wholesale code.

### DroidDeck study (closest ecosystem fit)

DroidDeck is the most relevant reference because its PC side is already **.NET** and it solves
PC-authored UI, pairing, discovery, and USB.

How it works: REST + SignalR on TCP **4787**, UDP discovery on **7573**, QR pairing that yields an
API key. The PC serves a browser configurator; the phone is a Flutter client; the deck is cached
locally.

**Take:**

- UDP broadcast discovery on a fixed port, with a manual-IP fallback.
- QR pairing / shared-secret authentication.
- Per-device persistence (a device reconnects to its own deck).
- A USB mode that needs no Wi-Fi.
- A local copy of the screen on the phone so it renders instantly before the first sync.

**Do not take:**

- REST + SignalR. It is the right shape for a configurator and third-party integrations, but it adds
  HTTP semantics and framing to the touch hot path. Our control messages are a few dozen bytes on a
  raw socket.
- Flutter. A native shell is smaller and has a shorter input-to-photon path.

### Rejected: third-party virtual displays

SuperDisplay and Sunshine are installed on this machine and were the original Phase 0 shortcut. The
user rejected them: the product must be a **standalone app**, not a WPF window rendered onto someone
else's virtual monitor. They also solve pixels, not semantics, and touch arrives as OS input rather
than as PC-authored regions.

### Architecture choice: state-based, native shell

| | **state-based** | **pixel-based** |
|---|---|---|
| PC sends | UI state (JSON screen definitions) | encoded video (H.264) |
| Phone renders | native `Canvas` | MediaCodec → SurfaceView |
| Phone-side code | one small Kotlin app | a decoder app |
| Bandwidth | tiny | high |
| Multi-phone cost | one connection each | one encode each |
| Fidelity | whatever we can draw | pixel-exact PC output |
| PC knows the widget | **yes, by construction** | only if a semantic layer is reintroduced |

**Decision: state-based.** It is the lowest-latency route because there is no capture, encode,
decode, or video buffering, and it preserves the core property: the PC authored the regions, so it
knows what was touched.

**The shell is native Kotlin, not a WebView or PWA.** A WebView adds compositing and a JS event loop,
and its wake-lock/fullscreen behavior depends on a secure context. A single Activity with a custom
`View` is smaller, faster, and reliable over both Wi-Fi and USB.

## Locked decisions

| Decision | Choice | Rationale |
|---|---|---|
| Render model | State-based | No video pipeline; PC owns semantics. |
| Phone shell | Native Kotlin, single Activity, custom `View` | Fastest and smallest; reliable immersive/keep-awake. |
| Transport | Raw TCP, `TCP_NODELAY`, length-prefixed frames | Lowest overhead; one connection per phone; works over LAN and `adb reverse`. |
| Topology | PC listens, phone dials in | Proven by scrcpy and DroidDeck; USB and Wi-Fi share one code path. |
| Surface ports | **TCP 27300**, **UDP 27301** | Avoids scrcpy 27183, DroidDeck 4787/7573, and all NITH ports. |
| Hot-path encoding | Binary | 17 bytes per touch sample, no parsing allocations. |
| Control encoding | JSON (UTF-8) | Readable, portable, easy to debug; not on the hot path. |
| Auth | Shared access code in `Hello` (v1); QR later | Prevents LAN keystroke injection. |
| Legacy path | Keep UDP/NITH running alongside | No reason to break existing pedals. |
| Rust rewrite | Postponed | Protocol stays language-neutral. |

### Why TCP, not UDP

`adb reverse` carries TCP only, so USB forces TCP anyway. On a healthy LAN with `TCP_NODELAY`, TCP
latency is effectively UDP latency. And a lost touch-**up** means a stuck note — TCP's reliability is
a feature for an instrument, not a compromise. WebTransport/QUIC is rejected: TLS complexity, no
`adb reverse`, and no latency win on a local link.

## Connection management

### Topology and ports

```
                 ┌──────────────────────────────┐
                 │ PC — PoorMansPedal           │
                 │  TCP listener 0.0.0.0:27300  │
                 │  UDP discovery      :27301   │
                 └───────────┬──────────────────┘
        LAN Wi-Fi            │            USB (adb reverse)
   ┌─────────────────────────┴─────────────────────────┐
   │                                                   │
┌──▼──────────────┐                          ┌─────────▼─────────┐
│ Phone A         │                          │ Phone B           │
│ dials LAN IP    │                          │ dials 127.0.0.1   │
│ 27300           │                          │ 27300 (tunneled)  │
└─────────────────┘                          └───────────────────┘
```

One `TcpListener` bound to `0.0.0.0:27300` serves both paths: `adb reverse` connects to the PC's
loopback, LAN phones connect to the LAN IP. One accept loop, one session type, no branching.

Each phone holds **one persistent TCP connection**, multiplexed by frame type. There is no second
channel for touch.

### Phone connection state machine

```
Idle
 └─ ProbingUsb      127.0.0.1:27300, 500 ms timeout
     └─ Discovering UDP broadcast 27301, 2 s window
         └─ Connecting   TCP connect, 2 s timeout
             └─ Handshaking  Hello → Welcome, 2 s timeout
                 └─ Ready    read loop + 1 Hz ping
                     └─ on error: Reconnecting
                         backoff 100 ms → 2 s (×2, ±20 % jitter)
                         then ProbingUsb again
```

USB is probed first because it is the lowest-latency path and needs no discovery. If no cable is
present the phone falls through to Wi-Fi automatically. Manual IP entry is the fallback when the
router blocks broadcast.

### PC server model

```
SurfaceServer
 ├─ AcceptLoop            TcpListener.AcceptSocketAsync, one Task per socket
 ├─ SessionRegistry       ConcurrentDictionary<Guid, SurfaceSession>
 ├─ ScreenRegistry        ConcurrentDictionary<string, ScreenDefinition> (+ rev)
 ├─ DiscoveryResponder    UDP 27301, replies to PFPDISCOVER1
 └─ AdbTunnelService      adb devices -l → adb -s <serial> reverse tcp:27300 tcp:27300
```

Each `SurfaceSession` owns:

- the `Socket` (`NoDelay = true`),
- a bounded outbound `Channel<Frame>` (capacity 256) drained by one writer task,
- one read-loop task,
- device info, assigned screen id, last-seen timestamp.

No shared mutable state on the hot path. UI marshaling happens only for status/list updates, never
for touch dispatch. Buffers come from `ArrayPool<byte>` to keep GC out of the audio path.

### Handshake

```
Phone → Hello     { protocol:1, deviceId, deviceName, screenW, screenH,
                    densityDpi, transport:"usb"|"wifi", accessCode,
                    knownScreens:[{id,rev}], appVersion }
PC   → Welcome    { sessionId, serverName, protocol:1, heartbeatMs:1000 }
PC   → ScreenSet  { screenId, rev, definition }   // only if the phone lacks that rev
Phone→ ScreenAck  { screenId, rev }
```

`deviceId` is a stable hash of `ANDROID_ID` (or a generated UUID persisted in app storage). It
survives reconnects, app restarts, and IP changes.

### Session identity and duplicates

Sessions are keyed by a runtime `sessionId` (GUID), but **assignment is keyed by `deviceId`**. If a
new connection arrives with a `deviceId` that is already live, the newest wins: the old socket is
closed and its session removed. This handles the common "app restarted while the old socket lingered"
case without ghost phones in the UI.

### Screen sync

- Screens are authored **only on the PC** in v1. The phone never edits.
- A screen is a background plus a list of regions in **normalized 0–1 coordinates**, so it is
  resolution- and rotation-independent.
- Definitions are versioned as `(id, rev)`. The phone reports the revisions it already has in
  `Hello`; the PC sends only missing or changed definitions.
- A screen shared by several phones is serialized **once**, and the same immutable buffer is queued
  to every session showing it. Fan-out is nearly free.
- On rotation the phone sends `Resize`; no redefinition is needed, only a re-render.
- Editing a screen bumps its `rev`; the PC pushes the new definition to every session currently
  showing that screen. Phones acknowledge with `ScreenAck`.

### Touch hot path

Each `MotionEvent` batch becomes one binary frame. Historical samples are included, so fast strokes
are not lost to batching.

```
[u16 count] then count × 12 bytes:
  [u8 action][u8 pointerId][u8 flags][u16 x][u16 y][u8 pressure][u32 timestampMs]
```

- `action`: 0 down, 1 move, 2 up, 3 cancel.
- `x`,`y`: normalized 0–65535 across the phone's current surface.
- `flags`: bit 0 pressure valid, bit 1 historical sample, bit 2 predicted.
- `timestampMs`: `SystemClock.elapsedRealtime()` low 32 bits (client clock; used for diagnostics, not
  for ordering).

Touches are **fire-and-forget**: no per-touch acknowledgement. The shell draws the pressed state
locally on `ACTION_DOWN`, before the network, so perceived latency is one display frame regardless of
link latency. The PC remains authoritative for the action.

Hit-test semantics (PC): a pointer binds to the region hit at `ACTION_DOWN` and releases on
`ACTION_UP`, even if it leaves the region. Leaving does not cancel and re-entering does not retrigger.
This prevents stuck notes and double triggers. Pointers that hit no region are ignored.

### Liveness and RTT

- Phone sends `Ping{ts}` every 1 s; PC echoes `Pong{ts}`.
- Phone computes RTT from the echo and shows it in a debug overlay.
- PC drops a session after 5 s without any frame.
- Reconnect restores the persisted screen assignment with no user action.

### Backpressure and ordering

- Outbound per-session channel is bounded. If a phone stalls, **coalesce screen updates to the
  latest** (drop stale `ScreenSet`s) but never drop control frames.
- Inbound touches are read promptly on a dedicated task. If the phone cannot keep up, TCP
  backpressure applies; we do not drop touch-up frames.
- Frames on one connection are ordered by TCP. Screen definitions and touches are independent; a
  touch that arrives before its screen definition is ignored and logged (it can only happen during a
  race after a screen swap).

### Wi-Fi discovery

```
Phone → broadcast 255.255.255.255:27301   "PFPDISCOVER1"
PC    → unicast to sender:27301           {"name":"...","ip":"192.168.x.x","port":27300,"protocol":1}
```

The phone takes the first reply or shows a small picker when several PCs answer. Manual IP entry is
always available. mDNS/NSD is deliberately not used in v1: Android multicast locks and router
differences add failure modes for no latency benefit.

### USB via `adb reverse`

`AdbTunnelService` on the PC:

1. Locate `adb` (configured path, then `PATH`).
2. Run `adb devices -l` on startup, on manual refresh, and on a 2 s poll for hot-plug.
3. For each authorized device run `adb -s <serial> reverse tcp:27300 tcp:27300`.
4. Cache applied serials so the command is not re-run every poll.
5. On shutdown run `adb -s <serial> reverse --remove tcp:27300`.

The phone does nothing special for USB: it dials `127.0.0.1:27300`. `adb reverse` mappings do not
survive a device disconnect or an adb server restart, which is why the poll exists.

### Authentication

The PC shows a short access code (generated on first run, stored in settings). The phone sends it in
`Hello`; the PC rejects a mismatch with `Error{code:"bad_access_code"}` and closes. The phone stores
the code after the first successful connection. A "trusted LAN" toggle can disable the check for
development. QR pairing (DroidDeck-style) is a later convenience, not a v1 requirement.

### Error handling

| Situation | Behaviour |
|---|---|
| Protocol version mismatch | `Error{protocol_mismatch}` then close; phone shows "update the app". |
| Bad access code | `Error{bad_access_code}` then close; phone re-prompts. |
| Frame larger than 1 MiB | `Error{frame_too_large}` then close; guards against corruption. |
| Malformed frame | `Error{malformed}` then close. |
| Duplicate `deviceId` | Old session closed silently; new one takes over. |
| Unknown screen id | `Error{unknown_screen}`; phone keeps its last screen and retries on next assignment. |
| Phone disappears | Session removed after 5 s; UI updates; assignment stays persisted. |

## Wire protocol v1

**Frame on the TCP stream:**

```
[u32 payloadLength, little-endian][u8 type][payload …]
```

`payloadLength` counts the payload only, not the header. Maximum payload 1 MiB.

| Type | Direction | Encoding | Payload |
|---|---|---|---|
| `0x01` | C→S | JSON | `Hello` |
| `0x02` | S→C | JSON | `Welcome` |
| `0x03` | S→C | JSON | `ScreenSet` |
| `0x04` | S→C | JSON | `ScreenClear` |
| `0x05` | C→S | JSON | `ScreenAck` |
| `0x10` | C→S | Binary | Touch batch |
| `0x20` | C→S | Binary | `Ping` — `[u32 timestampMs]` |
| `0x21` | S→C | Binary | `Pong` — `[u32 timestampMs]` (echo) |
| `0x30` | C→S | JSON | `Resize` |
| `0x40` | S→C | Binary | `Haptic` (reserved) |
| `0x7F` | S→C | JSON | `Error` |

JSON payloads are UTF-8, one object per frame, no trailing data. Unknown types are ignored with a
warning so the protocol can grow.

**Versioning:** `protocol:1` is carried in `Hello`/`Welcome`. Breaking changes bump the number; the
PC supports the current and previous version during a transition. Additive message types are safe
without a bump.

## Screen model v1

```json
{
  "id": "main",
  "rev": 3,
  "background": "#101014",
  "regions": [
    {
      "id": "kick",
      "rect": [0.02, 0.05, 0.46, 0.40],
      "shape": "rounded",
      "radius": 0.03,
      "color": "#2a2a35",
      "pressedColor": "#e05a2b",
      "label": "KICK",
      "labelColor": "#ffffff",
      "labelSize": 0.12
    },
    {
      "id": "snare",
      "rect": [0.52, 0.05, 0.46, 0.40],
      "shape": "rounded",
      "radius": 0.03,
      "color": "#2a2a35",
      "pressedColor": "#3ba7e0",
      "label": "SNARE",
      "labelColor": "#ffffff",
      "labelSize": 0.12
    }
  ]
}
```

- `rect`: `[x, y, w, h]` in 0–1 of the phone's drawable area.
- `shape`: `rect` | `rounded` | `circle` | `ellipse`.
- `radius`: corner radius as a fraction of the shorter side (rounded only).
- `labelSize`: fraction of the region height.
- Regions are hit-tested in reverse order (last drawn wins).
- The phone draws a pressed state immediately; the PC does not send per-touch visual updates.

## Latency budget

| Stage | Target | Notes |
|---|---|---|
| Touch event → socket write (phone) | < 1 ms | Native `onTouchEvent`, no JS, no batching delay. |
| USB transport (`adb reverse`) | 1–3 ms RTT | USB 2/3 + adb tunnel. |
| Wi-Fi transport (same AP) | 2–10 ms RTT | 5 GHz preferred; 2.4 GHz worse. |
| Frame parse + hit-test (PC) | < 0.2 ms | Binary parse, rectangle test. |
| Action dispatch (keystroke/MIDI) | < 1 ms | `SendInput` / MIDI out. |
| Local pressed feedback (phone) | 1 frame (8–16 ms) | Independent of network; this is what the finger sees. |

End-to-end perceived latency = local feedback (one frame) + RTT/2 + PC dispatch. On USB that is
roughly 1 frame + 1–2 ms + < 1 ms. Phase 0 records the measured numbers.

## Project structure

```
PoorMansPedal/
  PoorMansPedal.csproj                 existing WPF app (net9.0-windows)
  PoorMansPedal.sln
  Surface/
    PoorMansPedal.Surface.Core/        protocol, framing, screen model (net9.0, no UI)
    PoorMansPedal.Surface.Server/      listener, sessions, discovery, adb (net9.0)
    PoorMansPedal.Host/                shared settings + server bootstrap (net9.0, no UI)
    PoorMansPedal.Daemon/              console daemon for Linux/headless (net9.0)
  android-surface/                     new Kotlin app, from scratch
    app/src/main/java/…/
      MainActivity.kt                  single Activity, immersive, keep-awake
      SurfaceClient.kt                 connect/handshake/read/write/ping/backoff
      SurfaceView.kt                   Canvas renderer + touch capture + local feedback
      Protocol.kt                      frame codec, message types
  AGENTS.md
  TODO.md
```

`Surface.Core` has **no WPF and no Windows dependency**, so the Rust rewrite can port the protocol
cleanly. `Surface.Server` is also UI-free; the WPF app hosts it. The Android app may later move to
its own repository; keeping it in this one during Phase 0–3 makes protocol changes atomic.

## Plan

### Phase 0 — Connection spine and latency baseline

Build the smallest thing that proves the link, with no authoring UI.

- `Surface.Core`: frame codec, `Hello`/`Welcome`/`ScreenSet`/`Touch`, JSON helpers.
- `Surface.Server`: `TcpListener` on 27300, accept loop, session, read/write loops, `NoDelay`.
- Kotlin client: connect, handshake, render one hardcoded screen, send touches, show RTT.
- PC: log frame receipt → dispatch time.

**Done when:** two phones connect simultaneously (one USB via `adb reverse`, one Wi-Fi), a touch on
either raises a PC-side event identifying the region, and RTT + dispatch numbers are recorded for
both links.

**Status: complete.** Two Android clients connected simultaneously (one USB via `adb reverse`, one
over the emulator's Wi-Fi/NAT path); region events, RTT, and dispatch were recorded for both. A
physical phone on a real Wi-Fi AP is still pending hardware. See
[Surface/PHASE0.md](./Surface/PHASE0.md).

### Phase 1 — Lock the architecture

Done. State-based, native shell, raw TCP. This file records the decision and the reasoning.

### Phase 2 — Transport hardening

- Wi-Fi discovery responder + phone discovery, manual IP fallback.
- `AdbTunnelService` with hot-plug polling and cleanup.
- Access-code authentication.
- Reconnect with backoff, duplicate-device takeover, ping/pong liveness.
- Backpressure/coalescing rules.

**Done when:** killing the PC, the phone app, Wi-Fi, or the USB cable recovers automatically; a wrong
access code is rejected; two phones are distinguishable in the PC UI; no ghost sessions remain.

### Phase 3 — Phone shell

- Immersive fullscreen, `FLAG_KEEP_SCREEN_ON`, no browser chrome.
- Render `ScreenSet` with `Canvas`: background, shapes, labels, pressed colors.
- Multi-touch with pointer ids; historical samples; local pressed feedback.
- Rotation → `Resize`; reconnect → re-render cached screen before the first sync.
- Debug overlay: RTT, connection state, frames/s, dropped samples.

**Done when:** the shell renders a PC-supplied screen fullscreen, survives screen-off and rotation,
and forwards multi-touch with pointer ids.

### Phase 4 — PC screen model and actions

- `ScreenRegistry`, region model, hit-testing, pointer capture semantics.
- Action binding: keystroke first (`KeyboardEmulator`), MIDI next.
- Authoring: JSON files first, then a minimal WPF editor (drag regions, set colors/labels/actions).
- Revision bump + push on edit.

**Done when:** a screen defined on the PC renders on the phone, and touching a region fires the
mapped action with no phone-side change.

### Phase 5 — Multi-phone

- Per-session assignment, `deviceId` persistence, default screen for unknown devices.
- Broadcast a screen to all, assign one screen to one phone, swap at runtime.
- Sessions panel in the WPF UI: name, transport, assigned screen, RTT, last seen.

**Done when:** two phones are connected at once, one showing screen A and one showing screen B, and
the PC can swap either to a shared screen.

### Phase 6 — Coexist with the existing behavior pipeline

- Route surface region events through the existing behavior layer so a region can fire a keystroke, a
  NITH behavior, or a MIDI message.
- Keep the legacy UDP button path (20103/20500/21103) working unchanged.
- Document both paths in [README.md](./README.md).

**Done when:** the surface and the legacy button path both drive the same behaviors, and the README
documents the surface.

### Phase 7 — Packaging and polish

- Windows installer or self-contained publish; firewall rule for 27300/27301.
- Android signed APK, app icon, first-run pairing flow.
- License, third-party notices, and attribution for studied projects.
- Optional QR pairing.

**Done when:** a fresh PC and a fresh phone can be set up without a terminal, and the apps are
distributable.

## Testing matrix

| Scenario | Expected |
|---|---|
| USB only, one phone | Connects to `127.0.0.1:27300`; RTT recorded; touch works. |
| Wi-Fi only, one phone | Discovery finds the PC; manual IP also works. |
| Both links, two phones | Both sessions live; assignments independent. |
| Wi-Fi drops mid-session | Reconnect within ~2 s; screen restored. |
| USB unplugged, Wi-Fi available | Falls back to Wi-Fi on the next attempt. |
| Phone backgrounded/foregrounded | Socket survives or reconnects; screen re-renders. |
| Phone rotation | `Resize` sent; no disconnect; layout correct. |
| PC restart | Phones reconnect; assignments restored by `deviceId`. |
| Duplicate `deviceId` | Old socket closed; one session remains. |
| Wrong access code | Rejected with a clear error; no session. |
| Router blocks broadcast | Manual IP path works. |
| Screen edit while two phones show it | Both receive the new `rev`; both ack. |
| Stalled phone (outbound full) | Screen updates coalesce; control frames intact. |

## Open questions

- **License:** MIT or Apache-2.0 for the new app? Apache-2.0 matches DroidDeck/Android Stream Desk
  and includes a patent grant; MIT is simpler.
- **MIDI backend:** Windows MIDI API directly, or a virtual loopback port (loopMIDI) so other apps can
  route it? This affects the action model.
- **Authoring UX:** JSON-only for Phase 4, or build the WPF editor in the same phase?
- **Screen caching:** should the phone persist screens to disk (DroidDeck does) so a cold start
  renders instantly offline, or is in-memory + reconnect enough?
- **Haptics:** reuse legacy 21103, or add a `Haptic` frame on the surface connection?
- **Repo split:** keep `android-surface/` in this repo, or split it once the protocol stabilizes?
- **Rust rewrite:** postponed. Revisit after Phase 6; the protocol is designed to port.

## Licensing notes

- **Safe to study and reuse with attribution:** DroidDeck (Apache-2.0), Android Stream Desk
  (Apache-2.0), Thirai (MIT), PhoneBox (MIT), ezdisplay (MIT OR Apache-2.0), dskcpy (Apache-2.0).
- **Ideas only unless we adopt the license:** Open Dock (GPL-3.0), Weylus (AGPL-3.0-or-later),
  OpenDisplay Android (GPL-3.0). Copying their code would force the same license on this project.
- **Our license:** TBD. Decide before distributing binaries.

## Superseded decisions

| Old plan | Now | Why |
|---|---|---|
| Phase 0 uses SuperDisplay or Sunshine + Moonlight | Standalone connection spine | User requires a standalone app; third-party displays solve pixels, not semantics. |
| Phone shell is a WebView/PWA | Native Kotlin shell | Lower latency, reliable fullscreen/keep-awake, no secure-context issues. |
| Extend `TouchpadActivity` in NITHphoneWrapper | New Android app from scratch | NITHphoneWrapper is legacy study material, not the product base. |
| Surface channel is WebSocket over TCP | Raw TCP with binary frames | Less framing overhead on the hot path; same USB/Wi-Fi reach. |
| Rust rewrite soon | Postponed | C#/Kotlin first; protocol stays portable. |

**Resolved open questions from the previous version of this file:**

- Web route vs pixel-based → **state-based**, native shell.
- Native shell vs plain browser → **native shell**; browser is not a target.
- Replace or coexist with the UDP button path → **coexist**.
- NITH-shaped wire protocol for the rewrite → **own surface protocol**; NITH stays legacy.
