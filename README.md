# Pedal for Poors

A control-surface app that turns a smartphone into a PC-defined touch panel. The legacy path
receives button presses from NITHphoneWrapper and converts them to keyboard shortcuts; the new
**surface** lets the PC define the phone's screen and receives region-resolved multi-touch over Wi-Fi
or USB. The surface server runs on Windows (WPF UI) and on Linux (console daemon).

> **Phase 0 surface is implemented.** The PC defines the screen, the phone renders it natively, and
> the PC knows which region was touched. The legacy NITH button path below still works unchanged.
> Architecture: [AGENTS.md](./AGENTS.md). Phase 0 results: [Surface/PHASE0.md](./Surface/PHASE0.md).

## Surface (Phase 0)

- **PC core:** `Surface/PedalForPoors.Surface.Core` — framing, messages, screen model, touch codecs.
- **PC server:** `Surface/PedalForPoors.Surface.Server` — TCP **27300**, UDP discovery **27301**,
  `adb reverse` lifecycle, hit-testing and pointer capture.
- **PC host:** `Surface/PedalForPoors.Host` — shared, UI-free settings, server bootstrap, and the
  default screen. No Windows dependency.
- **Linux/headless host:** `Surface/PedalForPoors.Daemon` — console daemon (`pedalforpoorsd`) that
  runs the same server on Linux or Windows without the WPF UI.
- **WPF host:** starts the server and shows the access code, connected phones, and the last touched
  region with its PC dispatch time.
- **Android shell:** `android-surface/` — a native Kotlin app (no WebView, no Compose), locked to landscape, that renders
  the PC-supplied screen and sends binary multi-touch with local pressed feedback.
- **Transports:** Wi-Fi (TCP to the PC's LAN IP) and USB (`adb reverse tcp:27300 tcp:27300`). USB is
  probed first; Wi-Fi discovery or manual IP is the fallback.
- **Auth:** a six-digit access code shown in the WPF Surface panel.

### Run it

```powershell
dotnet build PedalForPoors.csproj
.\bin\Debug\net9.0-windows\PedalForPoors.exe
```

On Linux (or any OS with the .NET 9 SDK), run the console daemon instead:

```bash
dotnet run --project Surface/PedalForPoors.Daemon
```

The daemon prints the LAN address and the access code, then logs sessions and region touches. The
access code is persisted in the shared settings file, so the WPF host and the daemon agree.

Open **http://127.0.0.1:27302/** on the PC to use Surface Studio. The Devices panel shows the
active access code for connecting phones. Choose two or four pads,
edit their shortcuts and tap/hold modes, and select **Salva e invia**. The labels and actions
update on connected phones; the profile and layout are saved for the next start. The page is
available only locally and includes Pico CSS without requiring an internet connection.

The daemon needs the .NET 9 ASP.NET Core runtime as well as .NET. Use `--web-port <n>` to
change the local UI port or `--no-web` to disable it. An explicit custom screen (`--screen` or
`ScreenPath`) is left unchanged, so the built-in layout editor is disabled while it is active.

```powershell
cd android-surface
$env:JAVA_HOME = "C:\Program Files\Android\Android Studio\jbr"
.\gradlew.bat :app:assembleDebug
adb install -r app\build\outputs\apk\debug\app-debug.apk
```

Enter the PC's IP and access code in the phone app, or press **USB** with the cable attached. The
default Phase 0 screen is a 2×2 pad (`kick`, `snare`, `hat`, `clap`); the WPF log shows the region
and PC dispatch time for every touch.

On first run, allow PedalForPoors through Windows Firewall for **TCP 27300** and **UDP 27301** on
private networks, or Wi-Fi phones will not reach the surface.

### Keyboard actions

Touching a region can fire a keyboard shortcut. Bindings are by region id, defined in a JSON profile:

```json
{
  "name": "my-profile",
  "regions": {
    "kick":  { "shortcut": "J", "mode": "hold" },
    "snare": { "shortcut": "Ctrl+Shift+K", "mode": "tap" }
  }
}
```

- `tap` fires on touch-down (key held for `--tap-ms`, default 6 ms); `hold` presses on down and
  releases on up or cancel.
- Profile lookup order: `--profile`, `KeyboardProfilePath` in `settings.json`,
  `keyboard-profile.json` in the settings folder, then the built-in `drums` profile
  (kick→J, snare→K, hat→L, clap→P). The WPF **Edit keyboard profile...** button edits and saves the
  profile and applies it immediately.
- A region can carry its own action in the screen JSON; it wins over the profile entry. Phones
  ignore the field:

```json
{ "id": "custom", "rev": 1, "regions": [
  { "id": "a", "rect": [0, 0, 0.5, 1], "label": "A",
    "action": { "type": "keyboard", "shortcut": "Ctrl+Shift+K", "mode": "tap" } } ] }
```

  Load it with `--screen <path>` or `ScreenPath` in `settings.json`.

  The built-in surface uses a wood background and dark pads. Custom screen JSON can opt in with
  `"backgroundTexture": "wood"`; older clients ignore this field and use the `background` color.

### MIDI actions

A region can send MIDI instead of a keystroke: note on at touch-down, note off at release.

```json
"action": { "type": "midi", "note": 64, "channel": 3, "velocity": 90 }
```

`note` and `velocity` are 0–127 and `channel` is 1–16 (defaults: 60, 1, 100). On Linux the daemon
publishes an ALSA sequencer port named `PedalForPoors`; connect it to a synth or DAW with
`aconnect` or the app's own MIDI routing. Option: `--midi auto|alsa|dry-run|none`. There is no
Windows MIDI backend yet (the WPF host ignores MIDI actions).

If several touches hold the same channel and note, only the first sends note-on and the last
release sends note-off. Disconnecting a phone releases its held notes without interrupting
notes still held by another phone.

Run the MIDI lifecycle tests with:

```bash
dotnet run --project Surface/PedalForPoors.Surface.Tests
```
- Backends implement `IKeyboardBackend`: Windows `SendInput` (WPF host), Linux `uinput`, a dry-run
  logger, and a null backend. `SurfaceHost.RegionTouched` is raised on the session read task, so
  handlers must not block.

Daemon options: `--keyboard auto|uinput|dry-run|none`, `--tap-ms <n>`, `--profile <path>`, `--screen <path>`.

On Linux the daemon writes directly to `/dev/uinput` (lowest latency, works on X11 and Wayland). It
needs permission: install [99-pedalforpoors.rules](./Surface/PedalForPoors.Daemon/99-pedalforpoors.rules)
and add your user to the `input` group. Without it, `--keyboard auto` falls back to dry-run.

Phase 0 is deliberately small: one hardcoded screen and no authoring UI. See
[AGENTS.md](./AGENTS.md) for the phased plan.

---

## Features

- **Receive Button Data**: Listens for UDP packets containing button press/release events from NITHphoneWrapper on smartphones
- **Keyboard Emulation**: Simulates keyboard shortcuts using Windows SendInput API
- **Configurable Shortcuts**: Map each button to any keyboard shortcut (e.g., Ctrl+C, Alt+Tab, F5)
- **Device Discovery**: Find NITHphoneWrapper devices on the local network
- **Minimal UI**: Clean interface showing connection status, configuration, and activity log
- **Background Operation**: Can run minimized while processing button events

## Architecture

### Components

- **ButtonPressBehavior**: NITH sensor behavior that processes button data from ExtraData field
- **KeyboardEmulator**: Windows API wrapper for simulating keyboard input
- **PhoneDiscoveryBehavior**: Device discovery behavior for finding phones
- **SettingsManager**: JSON-based settings persistence
- **MainWindow**: WPF interface for configuration and monitoring

### Data Flow

1. Smartphone with 2 buttons sends data via NITHphoneWrapper
2. Data format in ExtraData: `"button1=true&button2=false"`
3. PedalForPoors receives UDP packets on port 20103 (configurable)
4. Parses button states using `NithSensorData.GetExtraData()`
5. Detects state changes (press/release)
6. Triggers Windows keyboard events via SendInput

## Usage

### Starting the Application

1. Launch PedalForPoors
2. Configure the listening port (default: 20103)
3. Set keyboard shortcuts for Button 1 and Button 2
4. Click "Save Settings"
5. Click "Start Listening"

### Device Discovery

1. Click "Find Phone Devices" to discover NITHphoneWrapper devices
2. The application will broadcast its IP address to discovered devices
3. Devices will appear in the discovered devices list

### Configuring Shortcuts

Shortcuts are specified as text strings with modifiers and keys separated by `+`:

**Examples:**
- `Ctrl+C` - Copy
- `Ctrl+V` - Paste
- `Alt+Tab` - Switch windows
- `Ctrl+Shift+A` - Modifier combination
- `F5` - Single key
- `Win+D` - Show desktop

**Supported Modifiers:**
- `Ctrl` or `Control`
- `Shift`
- `Alt`
- `Win` or `Windows`

**Supported Keys:**
- Letters: A-Z
- Numbers: 0-9
- Function keys: F1-F12
- Special keys: Enter, Tab, Esc, Space, Backspace, Delete, etc.
- Arrow keys: Left, Up, Right, Down
- Navigation: Home, End, PageUp, PageDown

## Configuration

Settings are stored in JSON format at:
```
%AppData%/PedalForPoors/settings.json
```

Example configuration:
```json
{
  "Port": 20103,
  "Button1Shortcut": "Ctrl+C",
  "Button2Shortcut": "Ctrl+V"
}
```

## Requirements

- Windows for the WPF UI (uses Windows SendInput API for keyboard emulation)
- Linux for the console daemon (surface server and `uinput` key injection; see Keyboard actions)
- .NET 9.0
- NITHlibrary
- NITHdmis (optional)

## Technical Details

### Button State Detection

The application tracks button states and triggers keyboard events only on state changes:

| Previous State | Current State | Action |
|---------------|---------------|--------|
| false (released) | true (pressed) | Key DOWN |
| true (pressed) | false (released) | Key UP |
| false | false | No action |
| true | true | No action |

This ensures proper key press/release simulation, allowing held buttons to work correctly.

### Network Protocol

- **UDP Port**: 20103 (configurable)
- **Data Format**: NITH sensor data with ExtraData containing button states
- **Button Parameters**: `button1=true/false`, `button2=true/false`

### Discovery Protocol

- Uses `NithDeviceDiscoveryService` from NITHlibrary
- Broadcasts discovery messages to find NITHphoneWrapper devices
- Sends local IP address to discovered devices
- Discovery port: From `NithWrappersDevicePorts.NITHphoneWrapper` (21103)

## Development

### Project Structure

```
PedalForPoors/
├── Behaviors/
│   ├── ButtonPressBehavior.cs       # Button event handler
│   └── PhoneDiscoveryBehavior.cs    # Device discovery
├── Services/
│   └── KeyboardEmulator.cs          # Windows API wrapper
├── Surface/
│   ├── PedalForPoors.Surface.Core/   # Protocol, framing, screen model (net9.0)
│   ├── PedalForPoors.Surface.Server/ # TCP/UDP server, sessions, adb (net9.0)
│   ├── PedalForPoors.Host/           # Shared settings + server bootstrap (net9.0)
│   └── PedalForPoors.Daemon/         # Console daemon for Linux/headless (net9.0)
├── android-surface/                  # Native Kotlin client
├── App.xaml / App.xaml.cs            # Application entry
├── MainWindow.xaml / MainWindow.xaml.cs  # Main UI (Windows)
└── IMPLEMENTATION_PLAN.md            # Detailed implementation plan
```

### Building

```bash
dotnet build
```

### Running

```bash
dotnet run
```

## Future Enhancements

- System tray support with context menu
- Multiple button mappings (more than 2 buttons)
- Macro support (sequences of keys)
- Application-specific profiles
- Visual feedback overlay on button press
- Statistics/logging of button usage
- Hotkey to enable/disable listening

## License

[Your License Here]

## Credits

Built using:
- [Pico CSS](https://picocss.com/) 2.1.1 — MIT license; see
  [PICO-LICENSE.md](./Surface/PedalForPoors.Daemon/Web/PICO-LICENSE.md).
- [Caveat](https://github.com/googlefonts/caveat) — SIL Open Font License 1.1; see
  [CAVEAT-LICENSE.txt](./Surface/PedalForPoors.Daemon/Web/CAVEAT-LICENSE.txt).
- NITHlibrary - NITH sensor framework
- NITHdmis - DMIS framework
