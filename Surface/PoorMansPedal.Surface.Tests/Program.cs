using System.Net;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using PoorMansPedal.Daemon;
using PoorMansPedal.Desktop;
using PoorMansPedal.Host;
using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Core.Screens;
using PoorMansPedal.Surface.Server;

await SharedNoteAcrossPhones();
await SharedNoteAcrossPointers();
await DisconnectReleasesOnlyItsNotes();
await ReconnectAndCancel();
await TimeoutReleasesNote();
await ShutdownReleasesNote();
await DashboardUpdatesPhones();
await DashboardMidiActions();
await DashboardVibration();
await TouchpadMappings();
await TouchpadNotes();
await TouchpadAndPadShareNote();
await ButtonWhenOptions();
await PressGuardSuppressesBounce();
await PressGuardConfigurable();
await TouchpadDragRateGuard();
ScreenTextureCompatibility();
TouchFeedbackLifecycle();
PreviewInputLifecycle();
TouchpadAxisInversion();
WindowsKeyboardLifecycle();
Console.WriteLine("All MIDI lifecycle tests passed.");

static void WindowsKeyboardLifecycle()
{
    var events = new List<string>();
    bool fail = false;
    bool failRelease = false;
    using var keyboard = new WindowsKeyboardBackend((key, up) =>
    {
        if (fail && key == 0x4B && !up)
            throw new Win32Exception("test failure");
        if (failRelease && key == 0x4B && up)
            throw new Win32Exception("test release failure");
        events.Add($"{key:X2} {(up ? "up" : "down")}");
    });
    void Expect(params string[] expected)
    {
        if (!events.SequenceEqual(expected))
            throw new InvalidOperationException($"Windows keyboard: expected {string.Join(", ", expected)}, got {string.Join(", ", events)}.");
        events.Clear();
    }

    if (!WindowsKeyboardBackend.SupportsShortcut("Ctrl+Shift+K") ||
        !WindowsKeyboardBackend.SupportsShortcut("Win+F12") ||
        WindowsKeyboardBackend.SupportsShortcut("Ctrl++K") ||
        WindowsKeyboardBackend.SupportsShortcut("Ctrl+unknown"))
        throw new InvalidOperationException("Windows shortcut validation failed.");
    if (Marshal.SizeOf<WindowsKeyboardBackend.Input>() != (IntPtr.Size == 8 ? 40 : 28) ||
        WindowsKeyboardBackend.CreateInput(0x25, true).Data.Keyboard.Flags != 3 ||
        WindowsKeyboardBackend.CreateInput(0x4B, false).Data.Keyboard.Flags != 0)
        throw new InvalidOperationException("Windows input structure or key flags are incorrect.");

    keyboard.SendShortcut("Ctrl+Shift+K");
    Expect("11 down", "10 down", "4B down", "4B up", "10 up", "11 up");
    keyboard.ShortcutDown("Ctrl+Left");
    keyboard.ShortcutUp("Ctrl+Left");
    Expect("11 down", "25 down", "25 up", "11 up");
    keyboard.ShortcutDown("Shift+K");
    keyboard.ReleaseAll();
    Expect("10 down", "4B down", "4B up", "10 up");
    fail = true;
    try
    {
        keyboard.ShortcutDown("Ctrl+K");
        throw new InvalidOperationException("Expected key injection failure.");
    }
    catch (Win32Exception) { }
    Expect("11 down", "11 up");
    fail = false;
    keyboard.ShortcutDown("Ctrl+K");
    failRelease = true;
    try
    {
        keyboard.ShortcutUp("Ctrl+K");
        throw new InvalidOperationException("Expected key release failure.");
    }
    catch (AggregateException) { }
    Expect("11 down", "4B down", "11 up");
    failRelease = false;
    keyboard.ReleaseAll();
    Expect("4B up");
}

static void TouchpadAxisInversion()
{
    var legacy = JsonSerializer.Deserialize<TouchpadSettings>("{}")
        ?? throw new InvalidOperationException("Could not load legacy touchpad settings.");
    if (legacy.InvertX || !legacy.InvertY)
        throw new InvalidOperationException("Default touchpad direction must be X rightward and Y upward.");

    foreach (bool invertX in new[] { false, true })
    foreach (bool invertY in new[] { false, true })
    foreach (bool noteFromY in new[] { false, true })
    {
        var midi = new RecordingMidi();
        var settings = new TouchpadSettings
        {
            MidiEnabled = true, DragIntervalMs = 0, InvertX = invertX, InvertY = invertY,
            Onset = new TouchpadEventMapping
            {
                Enabled = true, XController = 7, YController = 8, FixedController = 9, FixedValue = 42,
                NoteMessage = "on", NoteSource = noteFromY ? "y" : "x", VelocitySource = noteFromY ? "x" : "y",
            },
            Drag = new TouchpadEventMapping { Enabled = true, XController = 7, YController = 8 },
            Release = new TouchpadEventMapping
            {
                Enabled = true, Position = "origin", XController = 7, YController = 8,
                NoteMessage = "off", NoteSource = noteFromY ? "y" : "x",
            },
        };
        var profile = new KeyboardProfile { SurfaceLayout = "touchpad", Touchpad = settings };
        var restored = JsonSerializer.Deserialize<KeyboardProfile>(JsonSerializer.Serialize(profile))
            ?? throw new InvalidOperationException("Could not restore inverted axes.");
        if (restored.Touchpad.InvertX != invertX || restored.Touchpad.InvertY != invertY)
            throw new InvalidOperationException("Axis settings did not round-trip.");
        using var actions = new ActionResolver(restored, new RecordingKeyboard(), midi, TimeSpan.Zero);
        var preview = new PreviewInput(actions);
        var screen = new ScreenDefinition
        {
            Id = "touchpad",
            Regions = [new RegionDefinition
            {
                Id = "touchpad", Rect = SurfaceControls.TouchpadRect, Action = new ActionDefinition(),
            }],
        };
        void Touch(TouchAction action, ushort x, ushort y) =>
            preview.Handle(screen, new TouchSample(action, 0, TouchFlags.None, x, y, 0, 0));
        void Expect(string expected)
        {
            if (!midi.Events.Reader.TryRead(out string? actual) || actual != expected)
                throw new InvalidOperationException($"Axis mapping: expected {expected}, got {actual}.");
        }

        int left = invertX ? 127 : 0, top = invertY ? 127 : 0;
        int note = noteFromY ? top : left;
        int velocity = (noteFromY ? invertX : invertY) ? 127 : 1;
        Touch(TouchAction.Down, 2000, 2000);
        Expect($"cc 1 7 {left}");
        Expect($"cc 1 8 {top}");
        Expect("cc 1 9 42");
        Expect($"on 1 {note} {velocity}");
        Touch(TouchAction.Move, 65535, 65535);
        Expect($"cc 1 7 {127 - left}");
        Expect($"cc 1 8 {127 - top}");
        Touch(TouchAction.Up, 65535, 65535);
        Expect($"cc 1 7 {left}");
        Expect($"cc 1 8 {top}");
        Expect($"off 1 {note}");
        if (midi.Events.Reader.TryRead(out string? extra))
            throw new InvalidOperationException($"Unexpected axis mapping message: {extra}");
    }
}

static void PreviewInputLifecycle()
{
    var keyboard = new RecordingKeyboard();
    var midi = new RecordingMidi();
    var profile = new KeyboardProfile
    {
        SurfaceLayout = "touchpad",
        Touchpad = new TouchpadSettings
        {
            MidiEnabled = true, DragIntervalMs = 0,
            Drag = new TouchpadEventMapping { Enabled = true, XController = 7 },
        },
    };
    using var actions = new ActionResolver(profile, keyboard, midi, TimeSpan.Zero);
    var preview = new PreviewInput(actions);
    var screen = new ScreenDefinition
    {
        Id = "buttons",
        Regions =
        [
            new RegionDefinition
            {
                Id = "hold", Rect = new NormalizedRect(0, 0, 0.5, 1),
                Action = new ActionDefinition { Type = "keyboard", Shortcut = "J", Mode = "hold" },
            },
            new RegionDefinition
            {
                Id = "release", Rect = new NormalizedRect(0.5, 0, 0.5, 1),
                Action = new ActionDefinition { Type = "keyboard", Shortcut = "K", When = "release" },
            },
        ],
    };
    void Touch(TouchAction action, ushort x) =>
        preview.Handle(screen, new TouchSample(action, 0, TouchFlags.None, x, 32768, 0, 0));
    void Expect(ChannelReader<string> reader, string expected)
    {
        if (!reader.TryRead(out string? actual) || actual != expected)
            throw new InvalidOperationException($"Preview: expected {expected}, got {actual}.");
    }

    Touch(TouchAction.Down, 1000);
    Expect(keyboard.Events.Reader, "down J");
    Touch(TouchAction.Move, 60000);
    Touch(TouchAction.Up, 60000);
    Expect(keyboard.Events.Reader, "up J");
    Touch(TouchAction.Down, 60000);
    Touch(TouchAction.Up, 1000);
    Expect(keyboard.Events.Reader, "tap K");
    Touch(TouchAction.Down, 60000);
    preview.Cancel();
    if (keyboard.Events.Reader.TryRead(out _))
        throw new InvalidOperationException("Preview cancellation fired a release action.");
    Touch(TouchAction.Down, 1000);
    Expect(keyboard.Events.Reader, "down J");
    preview.Cancel();
    Expect(keyboard.Events.Reader, "up J");

    screen.Id = "touchpad";
    screen.Regions = [new RegionDefinition
    {
        Id = "touchpad", Rect = SurfaceControls.TouchpadRect,
        Action = new ActionDefinition { Shortcut = "" },
    }];
    Touch(TouchAction.Down, 32768);
    Touch(TouchAction.Move, 63500);
    Expect(midi.Events.Reader, "cc 1 7 127");
    Touch(TouchAction.Up, 63500);
    Touch(TouchAction.Down, 0);
    Touch(TouchAction.Move, 32768);
    if (midi.Events.Reader.TryRead(out _))
        throw new InvalidOperationException("Preview must ignore touches starting in the deadzone.");
    preview.Cancel();
}

static async Task TouchpadNotes()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-touchpad-notes-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var phone = await test.Connect("notes");
        using var second = await test.Connect("notes-second");
        SurfaceControls controls = test.Controls(path);
        var settings = new TouchpadSettings
        {
            MidiEnabled = true,
            Multitouch = true,
            InvertY = false,
            DragIntervalMs = 0,
            Onset = new TouchpadEventMapping
            {
                Enabled = true, Channel = 2, NoteMessage = "on", NoteSource = "x", VelocitySource = "y",
                FixedController = 5, FixedValue = 7,
            },
            Drag = new TouchpadEventMapping
            {
                Enabled = true, Channel = 2, NoteMessage = "on", NoteSource = "x", VelocitySource = "y",
            },
            Release = new TouchpadEventMapping
            {
                Enabled = true, Channel = 2, NoteMessage = "off", Position = "origin", NoteSource = "x",
            },
        };
        var update = new ControlsUpdate("touchpad", controls.CurrentControls().Regions, settings);
        if (await controls.UpdateAsync(update) is string error)
            throw new InvalidOperationException(error);
        await TestServer.ReadScreen(phone);
        await TestServer.ReadScreen(second);

        await test.Touch(phone, TouchAction.Down, 0, 2000, 2000);
        await test.ExpectMidi("cc 2 5 7");
        await test.ExpectMidi("on 2 0 1");
        await test.Touch(phone, TouchAction.Move, 0, 63500, 63500);
        await test.ExpectMidi("on 2 127 127");
        await test.Touch(phone, TouchAction.Move, 0, 63500, 63500);
        await test.ExpectMidi("off 2 127");
        await test.ExpectMidi("on 2 127 127");
        await test.Touch(phone, TouchAction.Up, 0, 63500, 63500);
        await test.ExpectMidi("off 2 0");
        await test.ExpectMidi("off 2 127");
        test.ExpectNoMidi();

        await test.Touch(phone, TouchAction.Down, 0, 2000, 2000);
        await test.ExpectMidi("cc 2 5 7");
        await test.ExpectMidi("on 2 0 1");
        await test.Touch(second, TouchAction.Down, 0, 2000, 2000);
        await test.ExpectMidi("cc 2 5 7");
        await test.Touch(phone, TouchAction.Move, 0, 2000, 2000);
        test.ExpectNoMidi();
        await test.Touch(phone, TouchAction.Up, 0, 2000, 2000);
        test.ExpectNoMidi();
        await test.Touch(second, TouchAction.Up, 0, 2000, 2000);
        await test.ExpectMidi("off 2 0");

        await test.Touch(phone, TouchAction.Down, 0, 63500, 2000);
        await test.ExpectMidi("cc 2 5 7");
        await test.ExpectMidi("on 2 127 1");
        await test.Touch(phone, TouchAction.Cancel, 0, 63500, 2000);
        await test.ExpectMidi("off 2 127");

        var singleSettings = new TouchpadSettings
        {
            MidiEnabled = true,
            Onset = new TouchpadEventMapping { Enabled = true, NoteMessage = "on", Note = 65 },
        };
        if (await controls.UpdateAsync(update with { Touchpad = singleSettings }) is string singleError)
            throw new InvalidOperationException(singleError);
        await TestServer.ReadScreen(phone);
        await TestServer.ReadScreen(second);
        await test.Touch(phone, TouchAction.Down, 0, 2000);
        await test.ExpectMidi("on 1 65 100");
        await test.Touch(phone, TouchAction.Down, 1, 63500);
        await test.ExpectMidi("off 1 65");
        await test.ExpectMidi("on 1 65 100");
        await test.Touch(phone, TouchAction.Up, 1, 63500);
        await test.ExpectMidi("off 1 65");
        await test.ExpectMidi("on 1 65 100");
        await test.Touch(phone, TouchAction.Up, 0, 2000);
        await test.ExpectMidi("off 1 65");

        await test.Touch(second, TouchAction.Down, 0, 32768);
        await test.ExpectMidi("on 1 65 100");
        var latchSettings = new TouchpadSettings
        {
            MidiEnabled = true,
            Onset = new TouchpadEventMapping { Enabled = true, NoteMessage = "off", Note = 60 },
            Release = new TouchpadEventMapping
            {
                Enabled = true, NoteMessage = "on", Note = 60, VelocitySource = "x",
            },
        };
        if (await controls.UpdateAsync(update with { Touchpad = latchSettings }) is string latchError)
            throw new InvalidOperationException(latchError);
        await test.ExpectMidi("off 1 65");
        await TestServer.ReadScreen(phone);
        await TestServer.ReadScreen(second);
        await test.Touch(phone, TouchAction.Down, 0, 2000);
        await test.ExpectMidi("off 1 60");
        await test.Touch(phone, TouchAction.Up, 0, 63500);
        await test.ExpectMidi("on 1 60 127");
        await test.Touch(phone, TouchAction.Down, 0, 2000);
        await test.ExpectMidi("off 1 60");
        await test.Touch(phone, TouchAction.Up, 0, 2000);
        await test.ExpectMidi("on 1 60 1");
        phone.Dispose();
        await test.ExpectDisconnect("notes");
        await test.ExpectMidi("off 1 60");

        var saved = KeyboardProfileLoader.Load(path);
        if (saved.Touchpad.Release.NoteMessage != "on" || saved.Touchpad.Release.VelocitySource != "x")
            throw new InvalidOperationException("Note mapping was not persisted.");

        var invalid = new TouchpadSettings { Onset = new TouchpadEventMapping { Velocity = 0 } };
        if (await controls.UpdateAsync(update with { Touchpad = invalid }) is null)
            throw new InvalidOperationException("Invalid note velocity was accepted.");
    }
    finally
    {
        if (File.Exists(path))
            File.Delete(path);
        Directory.Delete(directory);
    }
}

static async Task TouchpadAndPadShareNote()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-shared-note-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var pad = await test.Connect("pad");
        using var touchpad = await test.Connect("touchpad-share");
        await test.Touch(pad, TouchAction.Down, 0, 1000);
        await test.ExpectMidi("on 1 60 100");

        SurfaceControls controls = test.Controls(path);
        var settings = new TouchpadSettings
        {
            MidiEnabled = true,
            Onset = new TouchpadEventMapping { Enabled = true, NoteMessage = "on", Note = 60 },
            Release = new TouchpadEventMapping { Enabled = true, NoteMessage = "off", Note = 60 },
        };
        if (await controls.UpdateAsync(new ControlsUpdate("touchpad", controls.CurrentControls().Regions, settings)) is string error)
            throw new InvalidOperationException(error);
        await TestServer.ReadScreen(pad);
        await TestServer.ReadScreen(touchpad);
        await test.Touch(touchpad, TouchAction.Down, 0, 32768);
        test.ExpectNoMidi();
        await test.Touch(touchpad, TouchAction.Up, 0, 32768);
        test.ExpectNoMidi();
        await test.Touch(pad, TouchAction.Up, 0, 1000);
        await test.ExpectMidi("off 1 60");
    }
    finally
    {
        if (File.Exists(path))
            File.Delete(path);
        Directory.Delete(directory);
    }
}

static async Task TouchpadMappings()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-touchpad-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var phone = await test.Connect("touchpad");
        SurfaceControls controls = test.Controls(path);
        var settings = new TouchpadSettings
        {
            MidiEnabled = true,
            InvertY = false,
            Onset = new TouchpadEventMapping { Enabled = true, Position = "origin", XController = 10 },
            Drag = new TouchpadEventMapping { Enabled = true, XController = 11, YController = 14, FixedController = 12, FixedValue = 42 },
            Release = new TouchpadEventMapping { Enabled = true, Position = "origin", XController = 13 },
        };
        var update = new ControlsUpdate("touchpad", controls.CurrentControls().Regions, settings);
        if (await controls.UpdateAsync(update) is string error)
            throw new InvalidOperationException(error);
        ScreenSetMessage screen = await TestServer.ReadScreen(phone);
        if (screen.Definition.Id != "touchpad" || screen.Definition.Regions.Count != 1 ||
            screen.Definition.Regions[0].Rect != SurfaceControls.TouchpadRect)
            throw new InvalidOperationException("Touchpad screen or deadzone was not sent.");
        await test.Touch(phone, TouchAction.Down, 9, 0);
        await test.Touch(phone, TouchAction.Move, 9, 32768);
        await test.Touch(phone, TouchAction.Up, 9, 32768);
        test.ExpectNoMidi();

        await test.Touch(phone, TouchAction.Down, 0, 2000);
        await test.ExpectMidi("cc 1 10 0");
        await test.Touch(phone, TouchAction.Move, 0, 32768, 65535);
        await test.ExpectMidi("cc 1 11 64");
        await test.ExpectMidi("cc 1 14 127");
        await test.ExpectMidi("cc 1 12 42");
        await test.Touch(phone, TouchAction.Down, 1, 63500);
        await test.ExpectMidi("cc 1 13 0");
        await test.ExpectMidi("cc 1 10 127");
        await test.Touch(phone, TouchAction.Move, 0, 63500);
        test.ExpectNoMidi();
        await test.Touch(phone, TouchAction.Up, 1, 32768);
        await test.ExpectMidi("cc 1 13 127");
        await test.ExpectMidi("cc 1 10 0");
        await test.Touch(phone, TouchAction.Up, 0, 63500);
        await test.ExpectMidi("cc 1 13 0");

        using var second = await test.Connect("second-touchpad");
        await test.Touch(phone, TouchAction.Down, 0, 2000);
        await test.ExpectMidi("cc 1 10 0");
        await test.Touch(second, TouchAction.Down, 0, 63500);
        await test.ExpectMidi("cc 1 10 127");
        await test.Touch(phone, TouchAction.Up, 0, 2000);
        await test.ExpectMidi("cc 1 13 0");
        await test.Touch(second, TouchAction.Up, 0, 63500);
        await test.ExpectMidi("cc 1 13 127");

        settings.Multitouch = true;
        if (await controls.UpdateAsync(update) is string multiError)
            throw new InvalidOperationException(multiError);
        await TestServer.ReadScreen(phone);
        await TestServer.ReadScreen(second);
        await test.Touch(phone, TouchAction.Down, 0, 2000);
        await test.ExpectMidi("cc 1 10 0");
        await test.Touch(phone, TouchAction.Down, 1, 63500);
        await test.ExpectMidi("cc 1 10 127");
        await test.Touch(phone, TouchAction.Up, 0, 2000);
        await test.ExpectMidi("cc 1 13 0");
        await test.Touch(phone, TouchAction.Cancel, 1, 63500);
        test.ExpectNoMidi();

        await test.Touch(phone, TouchAction.Down, 0, 2000);
        await test.ExpectMidi("cc 1 10 0");
        await test.Touch(phone, TouchAction.Down, 1, 63500);
        await test.ExpectMidi("cc 1 10 127");
        await test.Touch(phone, TouchAction.Cancel, 0, 2000);
        await test.Touch(phone, TouchAction.Up, 1, 63500);
        test.ExpectNoMidi();

        await controls.SetVibrationAsync(true);
        await TestServer.ExpectVibration(phone, true);
        await TestServer.ExpectVibration(second, true);
        KeyboardProfile saved = KeyboardProfileLoader.Load(path);
        if (saved.SurfaceLayout != "touchpad" || !saved.Touchpad.Multitouch ||
            saved.Touchpad.InvertY || saved.Touchpad.Drag.FixedController != 12 || !saved.VibrateWhilePressed)
            throw new InvalidOperationException("Touchpad settings were not persisted.");

        var invalidSettings = new TouchpadSettings
        {
            Onset = new TouchpadEventMapping { XController = 128 },
        };
        if (await controls.UpdateAsync(update with { Touchpad = invalidSettings }) is null ||
            KeyboardProfileLoader.Load(path).Touchpad.Drag.FixedController != 12)
            throw new InvalidOperationException("Invalid touchpad mapping was saved.");

        settings.MidiEnabled = false;
        if (await controls.UpdateAsync(update) is string disabledError)
            throw new InvalidOperationException(disabledError);
        await TestServer.ReadScreen(phone);
        await TestServer.ReadScreen(second);
        await test.Touch(phone, TouchAction.Down, 0, 32768);
        await test.Touch(phone, TouchAction.Up, 0, 32768);
        test.ExpectNoMidi();
    }
    finally
    {
        if (File.Exists(path))
            File.Delete(path);
        Directory.Delete(directory);
    }
}

static async Task ButtonWhenOptions()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-when-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var phone = await test.Connect("when-phone");
        SurfaceControls controls = test.Controls(path);
        var update = new ControlsUpdate("four",
        [
            new("kick", "J", "tap", "keyboard", When: "release"),
            new("snare", "K", "tap", "keyboard", When: "both"),
            new("hat", "", "tap", "midi", Channel: 1, Note: 60, Velocity: 100, When: "press"),
            new("clap", "", "tap", "midi", Channel: 2, Note: 62, Velocity: 90, When: "release"),
        ]);
        if (await controls.UpdateAsync(update) is string error)
            throw new InvalidOperationException(error);
        await TestServer.ReadScreen(phone);

        // Kick (keyboard tap on release): Down does nothing, Up sends tap, Cancel does nothing.
        await test.Touch(phone, TouchAction.Down, 0, 10000, 10000);
        await test.Touch(phone, TouchAction.Cancel, 0, 10000, 10000);
        await test.Touch(phone, TouchAction.Down, 0, 10000, 10000);
        await test.Touch(phone, TouchAction.Up, 0, 10000, 10000);
        await test.ExpectKeyboard("tap J");

        // Snare (keyboard tap on both): Down sends tap, Up sends tap.
        await test.Touch(phone, TouchAction.Down, 0, 50000, 10000);
        await test.ExpectKeyboard("tap K");
        await test.Touch(phone, TouchAction.Up, 0, 50000, 10000);
        await test.ExpectKeyboard("tap K");

        // Hat (MIDI note on press only): Down sends NoteOn, Up does NOT send NoteOff.
        await test.Touch(phone, TouchAction.Down, 0, 10000, 50000);
        await test.ExpectMidi("on 1 60 100");
        await test.Touch(phone, TouchAction.Up, 0, 10000, 50000);
        test.ExpectNoMidi();

        // Clap (MIDI note on release only): Down does nothing, Up sends NoteOn.
        await test.Touch(phone, TouchAction.Down, 0, 50000, 50000);
        test.ExpectNoMidi();
        await test.Touch(phone, TouchAction.Up, 0, 50000, 50000);
        await test.ExpectMidi("on 2 62 90");

        // Disconnect releases latched notes from press/release-only MIDI note buttons.
        phone.Dispose();
        await test.ExpectDisconnect("when-phone");
        await test.ExpectMidi("off 1 60");
        await test.ExpectMidi("off 2 62");
    }
    finally
    {
        if (File.Exists(path))
            File.Delete(path);
        Directory.Delete(directory);
    }
}

static async Task PressGuardSuppressesBounce()
{
    await using var test = new TestServer(pressGuard: TimeSpan.FromMilliseconds(200));
    using var phone = await test.Connect("guard-phone");

    // First press succeeds; bounced Down->Up->Down within the guard window is suppressed.
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(phone, TouchAction.Up, 0, 1000);
    await test.ExpectMidi("off 1 60");
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    test.ExpectNoMidi();
    await test.Touch(phone, TouchAction.Up, 0, 1000);
    test.ExpectNoMidi();

    // After the guard window expires, a new press works again, and a second pointer within the window is suppressed.
    await Task.Delay(220);
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(phone, TouchAction.Down, 1, 1000);
    test.ExpectNoMidi();
    await test.Touch(phone, TouchAction.Up, 1, 1000);
    test.ExpectNoMidi();
    await test.Touch(phone, TouchAction.Up, 0, 1000);
    await test.ExpectMidi("off 1 60");
}

static async Task PressGuardConfigurable()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-guard-cfg-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer(useProfilePressGuard: true);
        using var phone = await test.Connect("guard-cfg");
        SurfaceControls controls = test.Controls(path);
        await controls.SetPressGuardAsync(150);

        if (KeyboardProfileLoader.Load(path).PressGuardMs != 150)
            throw new InvalidOperationException("Press guard was not persisted.");

        await test.Touch(phone, TouchAction.Down, 0, 1000);
        await test.ExpectMidi("on 1 60 100");
        await test.Touch(phone, TouchAction.Up, 0, 1000);
        await test.ExpectMidi("off 1 60");
        await test.Touch(phone, TouchAction.Down, 0, 1000);
        test.ExpectNoMidi();
        await test.Touch(phone, TouchAction.Up, 0, 1000);
        test.ExpectNoMidi();

        await controls.SetPressGuardAsync(0);
        await test.Touch(phone, TouchAction.Down, 0, 1000);
        await test.ExpectMidi("on 1 60 100");
        await test.Touch(phone, TouchAction.Up, 0, 1000);
        await test.ExpectMidi("off 1 60");
    }
    finally
    {
        if (File.Exists(path))
            File.Delete(path);
        Directory.Delete(directory);
    }
}

static async Task TouchpadDragRateGuard()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-drag-rate-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var phone = await test.Connect("drag-rate");
        SurfaceControls controls = test.Controls(path);
        var settings = new TouchpadSettings
        {
            MidiEnabled = true,
            InvertY = false,
            DragIntervalMs = 120,
            Drag = new TouchpadEventMapping { Enabled = true, XController = 11, YController = 14, FixedController = 12, FixedValue = 42 },
        };
        if (await controls.UpdateAsync(new ControlsUpdate("touchpad", controls.CurrentControls().Regions, settings)) is string error)
            throw new InvalidOperationException(error);
        await TestServer.ReadScreen(phone);

        await test.Touch(phone, TouchAction.Down, 0, 2000, 2000);
        await test.Touch(phone, TouchAction.Move, 0, 32768, 2000);
        await test.ExpectMidi("cc 1 11 64");
        await test.ExpectMidi("cc 1 14 0");
        await test.ExpectMidi("cc 1 12 42");

        // Immediate second Move within DragIntervalMs is throttled.
        await test.Touch(phone, TouchAction.Move, 0, 63500, 63500);
        test.ExpectNoMidi();

        // After DragIntervalMs elapses, only changed CC values (X=127, Y=127) are sent; unchanged Fixed CC is deduplicated.
        await Task.Delay(140);
        await test.Touch(phone, TouchAction.Move, 0, 63500, 63500);
        await test.ExpectMidi("cc 1 11 127");
        await test.ExpectMidi("cc 1 14 127");
        test.ExpectNoMidi();
    }
    finally
    {
        if (File.Exists(path))
            File.Delete(path);
        Directory.Delete(directory);
    }
}

static void TouchFeedbackLifecycle()
{
    var feedback = new TouchFeedback();
    Guid first = Guid.NewGuid(), second = Guid.NewGuid();
    feedback.Handle(first, 0, "kick", TouchAction.Down);
    feedback.Handle(first, 1, "kick", TouchAction.Down);
    feedback.Handle(second, 0, "kick", TouchAction.Down);
    feedback.Handle(first, 0, "kick", TouchAction.Up);
    if (!feedback.Snapshot().SetEquals(["kick"]))
        throw new InvalidOperationException("Releasing one pointer must not clear other touches.");
    feedback.Disconnect(first);
    if (!feedback.Snapshot().SetEquals(["kick"]))
        throw new InvalidOperationException("Disconnecting one phone must not clear another phone's touch.");
    feedback.Handle(second, 0, "snare", TouchAction.Down);
    if (!feedback.Snapshot().SetEquals(["snare"]))
        throw new InvalidOperationException("A repeated pointer down must replace its previous region.");
    feedback.Handle(second, 0, "snare", TouchAction.Cancel);
    if (feedback.Snapshot().Count != 0)
        throw new InvalidOperationException("Cancellation must clear the feedback.");
    feedback.Handle(second, 1, "hat", TouchAction.Down);
    feedback.Disconnect(second);
    if (feedback.Snapshot().Count != 0)
        throw new InvalidOperationException("Disconnection must clear held feedback.");
}

static void ScreenTextureCompatibility()
{
    const string legacy = """{"id":"custom","rev":1,"background":"#123456","regions":[]}""";
    var screen = JsonSerializer.Deserialize<ScreenDefinition>(legacy, SurfaceJson.Options)
        ?? throw new InvalidOperationException("Could not read legacy screen.");
    using var serialized = JsonDocument.Parse(SurfaceJson.Serialize(screen));
    if (screen.BackgroundTexture is not null ||
        serialized.RootElement.TryGetProperty("backgroundTexture", out _) ||
        screen.Background != "#123456")
        throw new InvalidOperationException("Legacy screen changed when reading or writing it.");
}

static async Task SharedNoteAcrossPhones()
{
    await using var test = new TestServer();
    using var first = await test.Connect("first");
    using var second = await test.Connect("second");
    await test.Touch(first, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(second, TouchAction.Down, 0, 1000);
    test.ExpectNoMidi();
    await test.Touch(first, TouchAction.Up, 0, 1000);
    test.ExpectNoMidi();
    await test.Touch(second, TouchAction.Up, 0, 1000);
    await test.ExpectMidi("off 1 60");
    test.ExpectNoMidi();
}

static async Task SharedNoteAcrossPointers()
{
    await using var test = new TestServer();
    using var phone = await test.Connect("phone");
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(phone, TouchAction.Down, 1, 1000);
    test.ExpectNoMidi();
    await test.Touch(phone, TouchAction.Cancel, 0, 1000);
    test.ExpectNoMidi();
    await test.Touch(phone, TouchAction.Up, 1, 1000);
    await test.ExpectMidi("off 1 60");
}

static async Task DisconnectReleasesOnlyItsNotes()
{
    await using var test = new TestServer();
    using var first = await test.Connect("first");
    using var second = await test.Connect("second");
    await test.Touch(first, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(first, TouchAction.Down, 1, 60000);
    await test.ExpectMidi("on 2 65 100");
    await test.Touch(second, TouchAction.Down, 0, 1000);
    test.ExpectNoMidi();
    first.Dispose();
    await test.ExpectDisconnect("first");
    await test.ExpectMidi("off 2 65");
    test.ExpectNoMidi();
    await test.Touch(second, TouchAction.Cancel, 0, 1000);
    await test.ExpectMidi("off 1 60");
}

static async Task ReconnectAndCancel()
{
    await using var test = new TestServer();
    using var original = await test.Connect("phone");
    await test.Touch(original, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    using var replacement = await test.Connect("phone");
    await test.ExpectDisconnect("phone");
    await test.ExpectMidi("off 1 60");
    await test.Touch(replacement, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(replacement, TouchAction.Cancel, 0, 1000);
    await test.ExpectMidi("off 1 60");
    test.ExpectNoMidi();
}

static async Task TimeoutReleasesNote()
{
    await using var test = new TestServer(livenessTimeoutMs: 200);
    using var phone = await test.Connect("phone");
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.ExpectDisconnect("phone");
    await test.ExpectMidi("off 1 60");
}

static async Task ShutdownReleasesNote()
{
    var test = new TestServer();
    using var phone = await test.Connect("phone");
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.DisposeAsync();
    await test.ExpectMidi("off 1 60");
    test.ExpectNoMidi();
}

static async Task DashboardUpdatesPhones()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-dashboard-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string profilePath = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var first = await test.Connect("first");
        using var second = await test.Connect("second");
        await test.Touch(first, TouchAction.Down, 1, 1000);
        await test.ExpectMidi("on 1 60 100");
        int port = TestServer.FreePort();
        const string accessCode = "test-code-123";
        await using var web = await WebDashboard.StartAsync(port, test.Controls(profilePath), accessCode);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        JsonElement state = await http.GetFromJsonAsync<JsonElement>("/api/state");
        if (state.GetProperty("accessCode").GetString() != accessCode)
            throw new InvalidOperationException("Dashboard did not expose the active access code.");
        var update = new ControlsUpdate("two",
        [
            new("kick", "Ctrl+J", "tap"),
            new("snare", "K", "hold"),
            new("hat", "L", "tap"),
            new("clap", "P", "tap"),
        ]);
        using var denied = await http.PostAsJsonAsync("/api/controls", update);
        if (denied.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Cross-origin protection did not reject missing Origin.");
        using var hostile = new HttpRequestMessage(HttpMethod.Post, "/api/controls") { Content = JsonContent.Create(update) };
        hostile.Headers.Add("Origin", "http://attacker.invalid");
        using var rejected = await http.SendAsync(hostile);
        if (rejected.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Cross-origin protection did not reject a hostile Origin.");
        using var badHost = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        badHost.Headers.Host = $"attacker.invalid:{port}";
        using var hostResult = await http.SendAsync(badHost);
        if (hostResult.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Host validation did not reject an untrusted hostname.");
        using var hostileState = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        hostileState.Headers.Add("Origin", "http://attacker.invalid");
        using var hostileStateResult = await http.SendAsync(hostileState);
        if (hostileStateResult.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("State must reject a cross-origin request.");
        using var crossSiteState = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        crossSiteState.Headers.Add("Sec-Fetch-Site", "cross-site");
        using var crossSiteResult = await http.SendAsync(crossSiteState);
        if (crossSiteResult.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("State must reject cross-site navigation.");
        var invalid = update with
        {
            Regions =
            [
                new("kick", "UnknownKey", "tap"),
                new("snare", "K", "hold"),
                new("hat", "L", "tap"),
                new("clap", "P", "tap"),
            ],
        };
        using var invalidRequest = new HttpRequestMessage(HttpMethod.Post, "/api/controls") { Content = JsonContent.Create(invalid) };
        invalidRequest.Headers.Add("Origin", $"http://127.0.0.1:{port}");
        using var invalidResult = await http.SendAsync(invalidRequest);
        if (invalidResult.StatusCode != HttpStatusCode.BadRequest || File.Exists(profilePath))
            throw new InvalidOperationException("Invalid shortcuts must be rejected without saving.");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/controls") { Content = JsonContent.Create(update) };
        request.Headers.Add("Origin", $"http://127.0.0.1:{port}");
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        JsonElement updatedState = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (updatedState.GetProperty("accessCode").GetString() != accessCode)
            throw new InvalidOperationException("Updated state lost the active access code.");

        foreach (TcpClient client in new[] { first, second })
        {
            ScreenSetMessage screen = await TestServer.ReadScreen(client);
            if (screen.Definition.Regions.Count != 2 || screen.Definition.Regions[0].Label != "Ctrl+J")
                throw new InvalidOperationException("Updated screen was not delivered to both phones.");
            if (screen.Definition.BackgroundTexture != "wood" ||
                screen.Definition.Regions.Any(region => region.Shape != "rect" || region.Color != "#0A0A0A"))
                throw new InvalidOperationException("Built-in screen did not carry the wood-and-dark-pad style.");
        }
        await test.Touch(first, TouchAction.Up, 1, 5000);
        await test.ExpectMidi("off 1 60");
        await test.Touch(first, TouchAction.Down, 0, 5000);
        await test.ExpectKeyboard("tap Ctrl+J");
        await test.Touch(second, TouchAction.Down, 0, 50000);
        await test.ExpectKeyboard("down K");
        await test.Touch(second, TouchAction.Up, 0, 50000);
        await test.ExpectKeyboard("up K");
        KeyboardProfile saved = KeyboardProfileLoader.Load(profilePath);
        if (saved.SurfaceLayout != "two" || saved.Regions["kick"].Shortcut != "Ctrl+J" || saved.SurfaceRevision != 2)
            throw new InvalidOperationException("Updated surface was not persisted.");
        ScreenDefinition restored = test.Controls(profilePath, saved).CreateScreen(saved);
        if (restored.Regions.Count != 2 || restored.Regions[0].Label != "Ctrl+J")
            throw new InvalidOperationException("Saved surface was not restored.");
    }
    finally
    {
        if (File.Exists(profilePath))
            File.Delete(profilePath);
        Directory.Delete(directory);
    }
}

static async Task DashboardMidiActions()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-midi-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string profilePath = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var first = await test.Connect("first");
        using var second = await test.Connect("second");
        int port = TestServer.FreePort();
        await using var web = await WebDashboard.StartAsync(port, test.Controls(profilePath), "code");
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        http.DefaultRequestHeaders.Add("Origin", $"http://127.0.0.1:{port}");
        var update = new ControlsUpdate("four",
        [
            new("kick", "J", "tap", "midi", Channel: 3, Note: 64, Velocity: 90),
            new("snare", "K", "hold", "midiCc", Channel: 2, Controller: 7, PressValue: 127, ReleaseValue: 0),
            new("hat", "L", "tap", "midiCc", Channel: 4, Controller: 10, ReleaseValue: 99),
            new("clap", "P", "tap", "midiCc", Channel: 5, Controller: 11, PressValue: 1),
        ]);
        var invalid = update with { Regions = update.Regions.ToList() };
        invalid.Regions[1] = invalid.Regions[1] with { PressValue = null, ReleaseValue = null };
        using (var response = await http.PostAsJsonAsync("/api/controls", invalid))
            if (response.StatusCode != HttpStatusCode.BadRequest || File.Exists(profilePath))
                throw new InvalidOperationException("CC without press or release must be rejected.");
        invalid.Regions[1] = invalid.Regions[1] with { PressValue = 128 };
        using (var response = await http.PostAsJsonAsync("/api/controls", invalid))
            if (response.StatusCode != HttpStatusCode.BadRequest || File.Exists(profilePath))
                throw new InvalidOperationException("Out-of-range CC must be rejected.");

        using (var response = await http.PostAsJsonAsync("/api/controls", update))
            response.EnsureSuccessStatusCode();
        foreach (TcpClient client in new[] { first, second })
        {
            ScreenSetMessage screen = await TestServer.ReadScreen(client);
            if (screen.Definition.Regions[0].Label != "N64 V90 CH3" ||
                screen.Definition.Regions[1].Label != "CC7 ON127 OFF0 CH2")
                throw new InvalidOperationException("Phone labels do not match MIDI actions.");
        }
        KeyboardProfile saved = KeyboardProfileLoader.Load(profilePath);
        if (saved.Regions["kick"].Shortcut != "J" || saved.SurfaceActions["snare"].ReleaseValue != 0 ||
            test.Controls(profilePath, saved).CreateScreen(saved).Regions[2].Label != "CC10 OFF99 CH4")
            throw new InvalidOperationException("MIDI actions or previous keyboard bindings were not restored.");
        ControlsUpdate restored = test.Controls(profilePath, saved).CurrentControls();
        if (restored.Layout != update.Layout ||
            !restored.Regions.Select((r, i) => r with { When = update.Regions[i].When }).SequenceEqual(update.Regions))
            throw new InvalidOperationException("Desktop controls did not restore the saved keyboard and MIDI actions.");

        await test.Touch(first, TouchAction.Down, 0, 10000);
        await test.ExpectMidi("on 3 64 90");
        await test.Touch(second, TouchAction.Down, 0, 10000);
        test.ExpectNoMidi();
        await test.Touch(first, TouchAction.Up, 0, 10000);
        test.ExpectNoMidi();
        await test.Touch(second, TouchAction.Up, 0, 10000);
        await test.ExpectMidi("off 3 64");

        await test.Touch(first, TouchAction.Down, 1, 50000);
        await test.ExpectMidi("cc 2 7 127");
        update.Regions[1] = update.Regions[1] with { PressValue = 10, ReleaseValue = 30 };
        using (var response = await http.PostAsJsonAsync("/api/controls", update))
            response.EnsureSuccessStatusCode();
        await TestServer.ReadScreen(first);
        await TestServer.ReadScreen(second);
        await test.Touch(first, TouchAction.Up, 1, 50000);
        await test.ExpectMidi("cc 2 7 0");
        await test.Touch(first, TouchAction.Down, 1, 50000);
        await test.ExpectMidi("cc 2 7 10");
        await test.Touch(first, TouchAction.Cancel, 1, 50000);
        await test.ExpectMidi("cc 2 7 30");

        await test.Touch(first, TouchAction.Down, 2, 10000, 50000);
        test.ExpectNoMidi();
        await test.Touch(first, TouchAction.Up, 2, 10000, 50000);
        await test.ExpectMidi("cc 4 10 99");
        await test.Touch(first, TouchAction.Down, 2, 10000, 50000);
        await test.Touch(first, TouchAction.Cancel, 2, 10000, 50000);
        test.ExpectNoMidi();
        await test.Touch(first, TouchAction.Down, 3, 50000, 50000);
        await test.ExpectMidi("cc 5 11 1");
        await test.Touch(first, TouchAction.Up, 3, 50000, 50000);
        test.ExpectNoMidi();
        await test.Touch(first, TouchAction.Down, 1, 50000);
        await test.ExpectMidi("cc 2 7 10");
        await test.Touch(first, TouchAction.Down, 2, 10000, 50000);
        first.Dispose();
        await test.ExpectDisconnect("first");
        await test.ExpectMidi("cc 2 7 30");
        test.ExpectNoMidi();
    }
    finally
    {
        if (File.Exists(profilePath))
            File.Delete(profilePath);
        Directory.Delete(directory);
    }
}

static async Task DashboardVibration()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-vibration-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string profilePath = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var first = await test.Connect("first", expectedVibration: false);
        using var second = await test.Connect("second", expectedVibration: false);
        int port = TestServer.FreePort();
        await using var web = await WebDashboard.StartAsync(port, test.Controls(profilePath, customScreen: true), "code");
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        using (var denied = await http.PostAsJsonAsync("/api/vibration", new { enabled = true }))
            if (denied.StatusCode != HttpStatusCode.Forbidden)
                throw new InvalidOperationException("Vibration update must require same-origin requests.");
        http.DefaultRequestHeaders.Add("Origin", $"http://127.0.0.1:{port}");
        using (var invalid = await http.PostAsJsonAsync("/api/vibration", new { enabled = "yes" }))
            if (invalid.StatusCode != HttpStatusCode.BadRequest || File.Exists(profilePath))
                throw new InvalidOperationException("Invalid vibration setting must not be saved.");
        using (var response = await http.PostAsJsonAsync("/api/vibration", new { enabled = true }))
            response.EnsureSuccessStatusCode();
        await TestServer.ExpectVibration(first, true);
        await TestServer.ExpectVibration(second, true);
        if (!KeyboardProfileLoader.Load(profilePath).VibrateWhilePressed)
            throw new InvalidOperationException("Vibration setting was not persisted.");
        using var reconnect = await test.Connect("third", expectedVibration: true);
        using (var response = await http.PostAsJsonAsync("/api/vibration", new { enabled = false }))
            response.EnsureSuccessStatusCode();
        await TestServer.ExpectVibration(first, false);
        await TestServer.ExpectVibration(second, false);
        await TestServer.ExpectVibration(reconnect, false);
        if (KeyboardProfileLoader.Load(profilePath).VibrateWhilePressed)
            throw new InvalidOperationException("Disabled vibration setting was not persisted.");
    }
    finally
    {
        if (File.Exists(profilePath))
            File.Delete(profilePath);
        Directory.Delete(directory);
    }
}

sealed class TestServer : IAsyncDisposable
{
    private readonly SurfaceHost _host;
    private readonly ActionResolver _actions;
    private readonly RecordingMidi _midi = new();
    private readonly RecordingKeyboard _keyboard = new();
    private readonly Channel<string> _disconnects = Channel.CreateUnbounded<string>();
    private readonly int _port;

    public TestServer(int livenessTimeoutMs = 5000, TimeSpan? pressGuard = null, bool useProfilePressGuard = false)
    {
        _port = FreePort();
        _actions = new ActionResolver(new KeyboardProfile(), _keyboard, _midi,
            useProfilePressGuard ? null : pressGuard ?? TimeSpan.Zero);
        _host = new SurfaceHost(new SurfaceServerOptions
        {
            Port = _port,
            EnableDiscovery = false,
            EnableAdbTunnel = false,
            LivenessTimeoutMs = livenessTimeoutMs,
        }, message => Console.WriteLine(message));
        _host.Screen = new ScreenDefinition
        {
            Id = "test",
            Revision = 1,
            Regions =
            [
                new RegionDefinition
                {
                    Id = "first",
                    Rect = new NormalizedRect(0, 0, 0.5, 1),
                    Action = new ActionDefinition { Type = "midi", Note = 60, Channel = 1 },
                },
                new RegionDefinition
                {
                    Id = "second",
                    Rect = new NormalizedRect(0.5, 0, 0.5, 1),
                    Action = new ActionDefinition { Type = "midi", Note = 65, Channel = 2 },
                },
            ],
        };
        _host.RegionTouched += _actions.Handle;
        _host.TouchSampleReceived += _actions.HandleTouch;
        _host.SessionDisconnected += session =>
        {
            _actions.ReleaseSession(session);
            _disconnects.Writer.TryWrite(session.DeviceId);
        };
        _host.Start();
    }

    public static int FreePort()
    {
        var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        int port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        return port;
    }

    public SurfaceControls Controls(string profilePath, KeyboardProfile? profile = null, bool customScreen = false) =>
        new(_host, _actions, profile ?? KeyboardProfileLoader.Default(), profilePath, customScreen);

    public async Task<TcpClient> Connect(string deviceId, bool? expectedVibration = null)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _port);
        NetworkStream stream = client.GetStream();
        await FrameCodec.WriteAsync(stream, FrameType.Hello, SurfaceJson.Serialize(new HelloMessage { DeviceId = deviceId }));
        Frame welcomeFrame = await ReadFrame(stream, FrameType.Welcome);
        WelcomeMessage welcome = SurfaceJson.Deserialize<WelcomeMessage>(welcomeFrame.Payload)
            ?? throw new InvalidOperationException("Invalid Welcome.");
        if (expectedVibration.HasValue && welcome.VibrateWhilePressed != expectedVibration.Value)
            throw new InvalidOperationException("Welcome carried the wrong vibration setting.");
        await ReadFrame(stream, FrameType.ScreenSet);
        return client;
    }

    public async Task Touch(TcpClient client, TouchAction action, byte pointer, ushort x, ushort y = 30000)
    {
        NetworkStream stream = client.GetStream();
        var sample = new TouchSample(action, pointer, TouchFlags.None, x, y, 0, 0);
        await FrameCodec.WriteAsync(stream, FrameType.Touch, TouchCodec.Encode([sample]));
        await FrameCodec.WriteAsync(stream, FrameType.Ping, TouchCodec.EncodePing(1));
        await ReadFrame(stream, FrameType.Pong);
    }

    public async Task ExpectMidi(string expected)
    {
        string actual = await _midi.Events.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        if (actual != expected)
            throw new InvalidOperationException($"Expected MIDI '{expected}', got '{actual}'.");
    }

    public async Task ExpectKeyboard(string expected)
    {
        string actual = await _keyboard.Events.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        if (actual != expected)
            throw new InvalidOperationException($"Expected keyboard '{expected}', got '{actual}'.");
    }

    public static async Task<ScreenSetMessage> ReadScreen(TcpClient client)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Frame? frame = await FrameCodec.ReadAsync(client.GetStream(), timeout.Token);
        if (frame?.Type != FrameType.ScreenSet)
            throw new InvalidOperationException($"Expected ScreenSet, got {frame?.Type}.");
        return SurfaceJson.Deserialize<ScreenSetMessage>(frame.Value.Payload)
            ?? throw new InvalidOperationException("Invalid ScreenSet.");
    }

    public void ExpectNoMidi()
    {
        if (_midi.Events.Reader.TryRead(out string? actual))
            throw new InvalidOperationException($"Unexpected MIDI: {actual}");
    }

    public async Task ExpectDisconnect(string deviceId)
    {
        string actual = await _disconnects.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        if (actual != deviceId)
            throw new InvalidOperationException($"Expected disconnect '{deviceId}', got '{actual}'.");
    }

    public static async Task ExpectVibration(TcpClient client, bool enabled)
    {
        Frame frame = await ReadFrame(client.GetStream(), FrameType.ClientSettings);
        var settings = SurfaceJson.Deserialize<ClientSettingsMessage>(frame.Payload)
            ?? throw new InvalidOperationException("Invalid client settings.");
        if (settings.VibrateWhilePressed != enabled)
            throw new InvalidOperationException("Phone received the wrong vibration setting.");
    }

    private static async Task<Frame> ReadFrame(NetworkStream stream, FrameType expected)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Frame? frame = await FrameCodec.ReadAsync(stream, timeout.Token);
        if (frame?.Type != expected)
            throw new InvalidOperationException($"Expected {expected}, got {frame?.Type}.");
        return frame.Value;
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _actions.Dispose();
    }
}

sealed class RecordingKeyboard : IKeyboardBackend
{
    public Channel<string> Events { get; } = Channel.CreateUnbounded<string>();
    public string Description => "recording";
    public bool IsAvailable => true;
    public void SendShortcut(string shortcut) => Events.Writer.TryWrite($"tap {shortcut}");
    public void ShortcutDown(string shortcut) => Events.Writer.TryWrite($"down {shortcut}");
    public void ShortcutUp(string shortcut) => Events.Writer.TryWrite($"up {shortcut}");
    public void ReleaseAll() { }
    public void Dispose() { }
}

sealed class RecordingMidi : IMidiBackend
{
    public Channel<string> Events { get; } = Channel.CreateUnbounded<string>();
    public string Description => "recording";
    public bool IsAvailable => true;
    public void NoteOn(int channel, int note, int velocity) => Events.Writer.TryWrite($"on {channel} {note} {velocity}");
    public void NoteOff(int channel, int note) => Events.Writer.TryWrite($"off {channel} {note}");
    public void ControlChange(int channel, int controller, int value) => Events.Writer.TryWrite($"cc {channel} {controller} {value}");
    public void AllNotesOff() { }
    public void Dispose() { }
}
