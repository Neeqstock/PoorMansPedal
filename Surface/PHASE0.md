# Phase 0 — Connection spine and latency baseline

> Historical record: the WPF host and its legacy UDP path have since been removed.
> Use [AGENTS.md](../AGENTS.md) for current build and host instructions.

**Status: complete for the connection spine (19 Nov 2026); physical Wi-Fi radio test pending.**
Phase 0 proved the link, not the authoring UI: a PC-hosted surface server, a native Android client,
state-based screen definitions, binary multi-touch, and measured dispatch and RTT.

## What was built

| Piece | Location | Role |
|---|---|---|
| `Surface.Core` | `Surface/PoorMansPedal.Surface.Core` | Framing, JSON control messages, screen model, touch/ping codecs. No UI or Windows dependency. |
| `Surface.Server` | `Surface/PoorMansPedal.Surface.Server` | TCP listener on 27300, session lifecycle, UDP discovery on 27301, `adb reverse` lifecycle, hit-testing, pointer capture. |
| WPF host | `MainWindow.xaml(.cs)`, `Services/SurfaceHost.cs` | Starts the server, persists/shows the access code, lists sessions, logs the last region and PC dispatch time. |
| Android shell | `android-surface/` | Single Activity, native `Canvas` renderer, multi-touch with pointer ids, local pressed feedback, reconnect/backoff, RTT overlay, setup panel, cached screen. |

## Validated behaviour

| Check | Result |
|---|---|
| Handshake with the correct access code | `Welcome` + `ScreenSet`; phone renders `phase0` rev 1 (4 regions). |
| Wrong access code | `Error{bad_access_code}` and the socket closes; phone shows the error and re-prompts. |
| Touch down/up | PC raises the correct region (`kick`, `snare`); pointer binding survives a drag across regions. |
| Two simultaneous clients | One USB and one Wi-Fi/NAT session live at once; each touch is attributed to the right session. |
| Duplicate `deviceId` | New connection replaces the old socket; no ghost session. |
| USB transport | Phone dials `127.0.0.1:27300`; WPF applies `adb reverse tcp:27300 tcp:27300` on hot-plug. |
| Wi-Fi transport | Phone dials the host over TCP; the manual-IP path is validated end-to-end. |
| Wi-Fi discovery | PC responder answered a synthetic `PFPDISCOVER1` probe with its name, IP, and port. Phone-side discovery on a real LAN is still pending. |
| Rotation | Phone sends `Resize`; PC session list updates to the new dimensions; touches still map correctly. |
| PC restart | Both phones reconnect automatically and their screens/touches keep working. |
| Cached screen | The phone persists the last screen and loads it on start; a cold-start render with no PC was not separately observed. |

## Measured latency

Environment: Windows, .NET 9, Android emulator API 36 (x86_64), 1080×2400 @ 420 dpi. Two emulators:

- `emulator-5554` over `adb reverse` (USB path).
- `emulator-5556` over `10.0.2.2` (the emulator's NAT path to the host, reported as `wifi`).

| Path | RTT (Ping/Pong) | PC dispatch (parse + hit-test + event) |
|---|---|---|
| USB (`adb reverse`) | 3–4 ms steady (5 ms observed) | 4.2–26.9 µs warm; one 433.6 µs `up` outlier; 683–1017 µs first touch |
| Emulated Wi-Fi (`10.0.2.2`) | 4–10 ms | 3.1–13.0 µs |

Representative WPF log (USB phone hits `kick`, Wi-Fi phone hits `snare`):

```text
[17:37:30] Surface: Google sdk_gphone64_x86_64 connected (usb) from 127.0.0.1:56310
[17:38:40] Surface: Google sdk_gphone64_x86_64 connected (wifi) from 127.0.0.1:60663
[17:38:51] Surface Google sdk_gphone64_x86_64: kick DOWN (26,9 µs)
[17:38:51] Surface Google sdk_gphone64_x86_64: kick UP (433,6 µs)
[17:38:52] Surface Google sdk_gphone64_x86_64: snare DOWN (13,0 µs)
[17:38:52] Surface Google sdk_gphone64_x86_64: snare UP (3,1 µs)
```

Caveats:

- The second client used the emulator's virtual network, not a real Wi-Fi radio. The functional
  path is proven; a physical phone on a real 5 GHz AP is still the representative radio test.
- The first touch after a process start includes one-time JIT of the touch/hit-test/event path
  (≈0.7–1.0 ms). Subsequent touches are single-digit microseconds. A startup warm-up can remove
  that spike if it ever becomes audible.
- Local pressed feedback is drawn on the phone at `ACTION_DOWN` and does not wait for the network;
  the numbers above are the PC-side path, not what the finger sees.

## Reproduction

1. Build and run the PC app:

   ```powershell
   dotnet build PoorMansPedal.csproj
   .\bin\Debug\net9.0-windows\PoorMansPedal.exe
   ```

   Read the access code in the **Surface (Phase 0)** panel.

2. Build the Android app:

   ```powershell
   cd android-surface
   $env:JAVA_HOME = "C:\Program Files\Android\Android Studio\jbr"
   .\gradlew.bat :app:assembleDebug
   ```

   Install `app/build/outputs/apk/debug/app-debug.apk`.

3. USB: `adb reverse tcp:27300 tcp:27300` (the WPF host also applies this automatically when `adb`
   is on `PATH`), then launch the app. It probes USB first.

4. Wi-Fi: enter the PC's LAN IP and the access code, or use **Find PC** for UDP discovery.

5. Two phones: repeat steps 3–4 on a second device. The WPF sessions list shows each transport and
   the live `width x height`.

## Phase 0 done criteria

- [x] Two clients connect simultaneously, one USB via `adb reverse`, one over the Wi-Fi/NAT path.
- [x] A touch on either raises a PC-side event identifying the region.
- [x] RTT and dispatch numbers are recorded for both links.
- [ ] Physical phone over a real Wi-Fi AP (pending hardware; the emulator path is not a radio test).
