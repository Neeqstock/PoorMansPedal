# ![Poor Man's Pedal](docs/images/title.png)

![Desktop editor with button mappings and phone preview](docs/images/desktop.png)

*So, you never had a damn MIDI pedal for your loopstation? Yeh, here we go. If you don't mind putting your feet on your smartphone screen. Softly, of course.*

A control-surface app that turns a smartphone into a PC-defined touch panel. You can put buttons, and touchpad-like surfaces, and it will send MIDI message through the desktop server application. You can connect your phone through WiFi or USB. It lets the PC define the phone's screen and receives region-resolved multi-touch. The desktop app runs on Windows and Linux; a headless server is also available.

## What you can do

- Turn your phone into **two buttons, four buttons, or a touchpad**.
- Assign **keyboard shortcuts, MIDI notes, or MIDI Control Change (CC) messages**.
- Decide whether a button sends its action **on press, on release, or on both**.
- Use touch position to control a synth parameter, choose a note, or change its velocity.
- Test your mappings by clicking and dragging on the desktop phone preview, without a phone.
- Connect through **WiFi or USB**, and use several phones with the same server.

**Current limitations:** real MIDI output is available on Linux. Windows MIDI is not implemented
yet; its desktop app can still send keyboard shortcuts. Bluetooth is not supported.

## Install

There is no ready-made release installer yet. For now, build the desktop app and phone app
from this repository.

### 1. Desktop app

Install [Git](https://git-scm.com/downloads) and the
[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0), then run:

```bash
git clone https://github.com/Neeqstock/PoorMansPedal.git
cd PoorMansPedal
dotnet run --project Surface/PoorMansPedal.Desktop -c Release
```

This opens the standalone desktop interface on Linux or Windows. It starts the server itself;
you do not need to start a separate daemon.

### 2. Android app

1. Install [Android Studio](https://developer.android.com/studio).
2. Open the repository's `android-surface` folder in Android Studio.
3. Let Android Studio install the requested SDK components and finish syncing.
4. Connect your phone with USB, enable **Developer options > USB debugging**, and accept the
   phone's debugging permission prompt.
5. Select your phone in Android Studio and click **Run** to install and open the app.

Android 7.0 or newer is required. You can also build an APK in Android Studio, copy it to the
phone, and install it there instead.

### Linux keyboard permissions

**Skip this if you only want MIDI.** Keyboard shortcuts need permission to create a virtual
keyboard. From the repository folder:

```bash
sudo cp Surface/PoorMansPedal.Daemon/99-poormanspedal.rules /etc/udev/rules.d/
sudo usermod -aG input "$USER"
sudo modprobe uinput
sudo udevadm control --reload-rules
sudo udevadm trigger --subsystem-match=misc --sysname-match=uinput
```

Log out and back in, then restart the app. Membership in the `input` group also grants access
to other input devices; only do this for a user you trust.

## Run and connect

1. Start the desktop app with the command above, or open your installed **Poor Man's Pedal**
   launcher.
2. Choose a layout, configure its actions, and click **Save and send**.
3. Open **Poor Man's Pedal** on your phone.
4. Connect using either method:
   - **WiFi:** put the PC and phone on the same network, enter the PC's LAN IP address and
     the access code shown on the desktop, then connect.
   - **USB:** leave USB debugging enabled, connect the cable, and choose **USB** in the phone
     app. Android Studio's `adb` tool must be available on the PC's `PATH`.
5. Touch a button or move across the touchpad. The desktop preview shows your touches.

For **MIDI on Linux**, connect the **Poor Man's Pedal** MIDI output to your synth or DAW using
its MIDI routing controls, Carla's patchbay, or your system MIDI router. Connecting the phone
alone does not connect the MIDI output to an instrument.

For **keyboard shortcuts**, give the target application focus before using the phone.

Keep only one desktop/server instance running at a time.

## Set up your controls

### Buttons

Choose **Two buttons** or **Four buttons**, then configure each pad:

- **Keyboard:** enter a shortcut such as `J`, `Space`, or `Ctrl+Shift+K`. A tap fires a
  shortcut; hold mode keeps the key down until you release the pad.
- **MIDI note:** choose the channel, note number, and velocity.
- **MIDI CC:** choose the channel, controller number, and press/release values.
- **Send on:** select **Only press**, **Only release**, or **Press & release**.
  Keyboard hold mode always uses both edges so keys can be released.

With **Press & release**, a MIDI note starts when you press and stops when you release.
Press-only or release-only note-ons stay on until cleanup, such as disconnecting the phone
or closing the app.

Click **Save and send** after changing the configuration.

### Touchpad

The touchpad fills the phone surface with a narrow inactive border. Touches starting in that
border do not trigger actions.

Enable **MIDI mapping**, then configure any combination of:

- **Onset:** when a finger first touches the surface.
- **Drag:** while it moves.
- **Release:** when it lifts.

For each event, choose **the original contact position** or **the current position**. Send
X and Y as CC values, add a fixed CC value, or send a **Note on** or **Note off**. Note number
and note-on velocity can be fixed or controlled by X or Y. Disable an event or leave an
optional mapping blank if you do not want it to send anything.

For example, map drag X to a filter CC and drag Y to a volume CC, or use onset X to choose
a note and onset Y to choose its velocity.

By default, **X increases left to right** and **Y increases bottom to top**. Use **Invert X**
and **Invert Y** to change either direction independently.

Enable **Multitouch** for independent fingers. With it disabled, the newest finger takes
control; when it lifts, a remaining finger can resume control.

Notes started on onset or drag are released when the touch ends. Note-ons sent on release
stay on until a matching note-off or cleanup. Closing the app or disconnecting a phone
releases its held notes.

### Guards, vibration, and testing

- **Press guard:** ignores presses that arrive too close together. The default is **10 ms**;
  select **0** to disable it.
- **Drag rate:** limits how often each finger sends movement updates. The default is **15 ms**;
  increase it if dragging floods your MIDI destination.
- **Vibrate while pressed:** enables phone feedback while a button is held.
- **Phone preview:** click and hold a pad, or drag on the touchpad, to test your saved mappings.
  Save changes first. Release outside the preview still releases the simulated touch.

## If something does not work

- **Phone cannot connect:** check the IP and access code, use the same WiFi network, and allow
  the app through the PC firewall on private networks. It needs TCP **27300** and UDP **27301**.
- **USB cannot connect:** check USB debugging permission and that `adb devices` lists your phone.
  If necessary, run `adb reverse tcp:27300 tcp:27300`, then try **USB** again.
- **No MIDI sound:** check the MIDI output routing and backend status. **Dry-run** only logs
  messages; it does not send them. Windows MIDI is not available yet.
- **No keyboard output on Linux:** check the permissions above and restart your login session.
- **Old interface after rebuilding:** your launcher may point to an older published executable;
  rebuilding the source does not update that copy.

## For developers

Architecture, protocol, JSON profiles, daemon setup, build and test commands, and
implementation notes are in [AGENTS.md](./AGENTS.md). Latency measurements are in
[Surface/PHASE0.md](./Surface/PHASE0.md).

The project's own work is licensed under **GPL-3.0-only**; see [LICENSE](./LICENSE).
Third-party components have their own licenses; see [third-party notices](./third-party/README.md).
