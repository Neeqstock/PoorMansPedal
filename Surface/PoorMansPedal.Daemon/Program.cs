using System.Runtime.InteropServices;
using System.Security.Cryptography;
using PoorMansPedal.Host;
using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Server;

namespace PoorMansPedal.Daemon;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        DaemonOptions options;
        try
        {
            options = DaemonOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            DaemonOptions.PrintHelp();
            return 2;
        }

        if (options.ShowHelp)
        {
            DaemonOptions.PrintHelp();
            return 0;
        }

        AppSettings settings = SettingsManager.Load();

        if (string.IsNullOrWhiteSpace(settings.SurfaceAccessCode))
        {
            settings.SurfaceAccessCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            SettingsManager.Save(settings);
        }

        string accessCode = options.AccessCode ?? settings.SurfaceAccessCode;

        KeyboardProfile profile = KeyboardProfileLoader.Resolve(options.ProfilePath, settings);
        IKeyboardBackend keyboard = KeyboardBackendFactory.Create(
            options.KeyboardKind,
            "Poor Man's Pedal",
            options.TapHoldMs,
            Log);
        IMidiBackend midi = MidiBackendFactory.Create(options.MidiKind, "Poor Man's Pedal", Log);
        using var actions = new ActionResolver(profile, keyboard, midi);

        var serverOptions = new SurfaceServerOptions
        {
            Port = options.Port ?? settings.SurfacePort,
            DiscoveryPort = options.DiscoveryPort,
            ServerName = Environment.MachineName,
            AccessCode = accessCode,
            VibrateWhilePressed = profile.VibrateWhilePressed,
            EnableDiscovery = !options.NoDiscovery,
            EnableAdbTunnel = !options.NoAdb,
            AdbPath = options.AdbPath,
        };

        Console.WriteLine($"Poor Man's Pedal daemon on {RuntimeInformation.OSDescription}");
        Console.WriteLine($"  surface TCP     : {serverOptions.Port}");
        Console.WriteLine($"  discovery UDP   : {(serverOptions.EnableDiscovery ? serverOptions.DiscoveryPort.ToString() : "off")}");
        Console.WriteLine($"  adb reverse     : {(serverOptions.EnableAdbTunnel ? $"on ({serverOptions.AdbPath})" : "off")}");
        Console.WriteLine($"  LAN address     : {NetworkUtil.GetLocalIPv4()}");
        Console.WriteLine($"  access code     : {accessCode}");
        Console.WriteLine($"  keyboard        : {keyboard.Description}");
        Console.WriteLine($"  midi            : {midi.Description}");
        Console.WriteLine($"  profile         : {profile.Name} ({profile.Regions.Count} regions)");
        Console.WriteLine();
        Console.WriteLine("Waiting for phones. Press Ctrl+C to stop.");

        var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.TrySetResult();
        };

        // systemd stops services with SIGTERM; PosixSignalRegistration is Unix-only.
        using PosixSignalRegistration? sigterm = TryRegisterSigterm(stop);

        await using var host = new SurfaceHost(serverOptions, message => Log(message));

        host.Screen = ScreenLoader.Load(options.ScreenPath ?? settings.ScreenPath, Log);
        var controls = new SurfaceControls(
            host, actions, profile,
            KeyboardProfileLoader.ResolveExistingPath(options.ProfilePath, settings) ?? KeyboardProfileLoader.DefaultPath,
            customScreen: host.Screen is not null);
        if (!controls.CustomScreen)
            host.Screen = controls.CreateScreen(profile);
        host.SessionConnected += session => Log(
            $"{session.DeviceName} connected ({session.Transport}) " +
            $"{session.ScreenWidth}x{session.ScreenHeight} @ {session.DensityDpi}dpi");

        host.SessionDisconnected += session => Log($"{session.DeviceName} disconnected");
        host.SessionDisconnected += actions.ReleaseSession;

        host.SessionResized += session => Log(
            $"{session.DeviceName} resized to {session.ScreenWidth}x{session.ScreenHeight}");

        host.RegionTouched += e =>
        {
            if (e.Sample.Action is not (TouchAction.Down or TouchAction.Up or TouchAction.Cancel))
                return;

            string action = e.Sample.Action switch
            {
                TouchAction.Down => "DOWN",
                TouchAction.Up => "UP",
                _ => "CANCEL",
            };

            Log($"{e.Session.DeviceName}: {e.Region.Id} {action} ({e.DispatchMicroseconds:F1} µs)");
        };

        host.RegionTouched += actions.Handle;
        if (!controls.CustomScreen)
            host.TouchSampleReceived += actions.HandleTouch;

        try
        {
            host.Start();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"failed to start surface server: {ex.Message}");
            return 1;
        }

        WebDashboard? dashboard = null;
        if (!options.NoWeb)
        {
            try
            {
                dashboard = await WebDashboard.StartAsync(options.WebPort, controls, accessCode);
                Console.WriteLine($"Desktop: http://127.0.0.1:{options.WebPort}/");
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                Console.Error.WriteLine($"failed to start desktop interface: {ex.Message}");
                return 1;
            }
        }

        await using var web = dashboard;
        await stop.Task;
        Console.WriteLine("Shutting down...");
        return 0;
    }

    private static PosixSignalRegistration? TryRegisterSigterm(TaskCompletionSource stop)
    {
        if (OperatingSystem.IsWindows())
            return null;

        try
        {
            return PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                stop.TrySetResult();
            });
        }
        catch (PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static void Log(string message) =>
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
}

internal sealed class DaemonOptions
{
    public int? Port { get; private init; }
    public int DiscoveryPort { get; private init; } = 27301;
    public string? AccessCode { get; private init; }
    public string AdbPath { get; private init; } = "adb";
    public KeyboardBackendKind KeyboardKind { get; private init; } = KeyboardBackendKind.Auto;
    public MidiBackendKind MidiKind { get; private init; } = MidiBackendKind.Auto;
    public int TapHoldMs { get; private init; } = KeyboardBackendFactory.DefaultTapHoldMs;
    public string? ProfilePath { get; private init; }
    public string? ScreenPath { get; private init; }
    public int WebPort { get; private init; } = 27302;
    public bool NoWeb { get; private init; }
    public bool NoDiscovery { get; private init; }
    public bool NoAdb { get; private init; }
    public bool ShowHelp { get; private init; }

    public static DaemonOptions Parse(string[] args)
    {
        int? port = null;
        int discoveryPort = 27301;
        string? accessCode = null;
        string adbPath = "adb";
        KeyboardBackendKind keyboardKind = KeyboardBackendKind.Auto;
        MidiBackendKind midiKind = MidiBackendKind.Auto;
        int tapHoldMs = KeyboardBackendFactory.DefaultTapHoldMs;
        string? profilePath = null;
        string? screenPath = null;
        int webPort = 27302;
        bool noWeb = false;
        bool noDiscovery = false;
        bool noAdb = false;
        bool showHelp = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help":
                    showHelp = true;
                    break;
                case "-p" or "--port":
                    port = ParsePort(NextValue(args, ref i, "--port"));
                    break;
                case "-d" or "--discovery-port":
                    discoveryPort = ParsePort(NextValue(args, ref i, "--discovery-port"));
                    break;
                case "-c" or "--code":
                    accessCode = NextValue(args, ref i, "--code");
                    break;
                case "--adb-path":
                    adbPath = NextValue(args, ref i, "--adb-path");
                    break;
                case "--keyboard":
                    keyboardKind = ParseKeyboardKind(NextValue(args, ref i, "--keyboard"));
                    break;
                case "--midi":
                    midiKind = ParseMidiKind(NextValue(args, ref i, "--midi"));
                    break;
                case "--tap-ms":
                    tapHoldMs = ParseTapHoldMs(NextValue(args, ref i, "--tap-ms"));
                    break;
                case "--profile":
                    profilePath = NextValue(args, ref i, "--profile");
                    break;
                case "--screen":
                    screenPath = NextValue(args, ref i, "--screen");
                    break;
                case "--web-port":
                    webPort = ParsePort(NextValue(args, ref i, "--web-port"));
                    break;
                case "--no-web":
                    noWeb = true;
                    break;
                case "--no-discovery":
                    noDiscovery = true;
                    break;
                case "--no-adb":
                    noAdb = true;
                    break;
                default:
                    throw new ArgumentException($"unknown argument '{args[i]}'");
            }
        }

        return new DaemonOptions
        {
            Port = port,
            DiscoveryPort = discoveryPort,
            AccessCode = accessCode,
            AdbPath = adbPath,
            KeyboardKind = keyboardKind,
            MidiKind = midiKind,
            TapHoldMs = tapHoldMs,
            ProfilePath = profilePath,
            ScreenPath = screenPath,
            WebPort = webPort,
            NoWeb = noWeb,
            NoDiscovery = noDiscovery,
            NoAdb = noAdb,
            ShowHelp = showHelp,
        };
    }

    public static void PrintHelp()
    {
        Console.WriteLine(
            """
            poormanspedald - Poor Man's Pedal surface daemon

            Usage: poormanspedald [options]

              -p, --port <n>             surface TCP port (default 27300)
              -d, --discovery-port <n>   discovery UDP port (default 27301)
              -c, --code <code>          access code override (default: saved code)
                  --adb-path <path>      adb executable (default: adb)
                  --keyboard <kind>      auto | uinput | dry-run | none (default: auto)
                  --midi <kind>          auto | alsa | dry-run | none (default: auto)
                  --tap-ms <n>           hold time for a tap, in ms (default 6)
                  --profile <path>       keyboard profile JSON (default: settings, then keyboard-profile.json, then built-in drums)
                  --screen <path>        screen definition JSON (default: settings, then built-in 2x2 pad)
                  --web-port <n>         local desktop UI port (default 27302)
                  --no-web              disable the local desktop UI
                  --no-discovery         disable UDP discovery
                  --no-adb               disable adb reverse management
              -h, --help                 show this help
            """);
    }

    private static string NextValue(string[] args, ref int i, string name)
    {
        if (i + 1 >= args.Length)
            throw new ArgumentException($"{name} requires a value");

        return args[++i];
    }

    private static int ParsePort(string value) =>
        int.TryParse(value, out int port) && port is > 0 and <= 65535
            ? port
            : throw new ArgumentException($"invalid port '{value}'");

    private static KeyboardBackendKind ParseKeyboardKind(string value) =>
        value.Trim().ToLowerInvariant() switch
        {
            "auto" => KeyboardBackendKind.Auto,
            "uinput" => KeyboardBackendKind.Uinput,
            "dry-run" or "dryrun" or "dry" => KeyboardBackendKind.DryRun,
            "none" or "null" => KeyboardBackendKind.None,
            _ => throw new ArgumentException($"invalid keyboard backend '{value}'"),
        };

    private static MidiBackendKind ParseMidiKind(string value) =>
        value.Trim().ToLowerInvariant() switch
        {
            "auto" => MidiBackendKind.Auto,
            "alsa" => MidiBackendKind.Alsa,
            "dry-run" or "dryrun" or "dry" => MidiBackendKind.DryRun,
            "none" or "null" => MidiBackendKind.None,
            _ => throw new ArgumentException($"invalid MIDI backend '{value}'"),
        };

    private static int ParseTapHoldMs(string value) =>
        int.TryParse(value, out int ms) && ms is >= 0 and <= 500
            ? ms
            : throw new ArgumentException($"invalid tap hold time '{value}' (0-500 ms)");
}
