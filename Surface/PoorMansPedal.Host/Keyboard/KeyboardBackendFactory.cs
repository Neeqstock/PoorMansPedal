namespace PoorMansPedal.Host;

public enum KeyboardBackendKind
{
    Auto,
    Uinput,
    DryRun,
    None,
}

/// <summary>
/// Chooses a keyboard backend. On Linux, Auto prefers uinput and falls back to a dry run
/// (with a loud log line) when /dev/uinput is not accessible.
/// </summary>
public static class KeyboardBackendFactory
{
    /// <summary>Default time a tap keeps the key down, in milliseconds.</summary>
    public const int DefaultTapHoldMs = 6;

    public static IKeyboardBackend Create(
        KeyboardBackendKind kind,
        string deviceName,
        int tapHoldMs,
        Action<string> log)
    {
        switch (kind)
        {
            case KeyboardBackendKind.None:
                return new NullKeyboardBackend();

            case KeyboardBackendKind.DryRun:
                return new DryRunKeyboardBackend(log);

            case KeyboardBackendKind.Uinput:
                if (LinuxUinputKeyboardBackend.TryCreate(deviceName, tapHoldMs, out var backend, out string? error))
                    return backend!;

                log($"[keyboard] uinput unavailable: {error}. Falling back to dry run.");
                log("[keyboard] install the udev rule and add your user to the 'input' group to enable injection.");
                return new DryRunKeyboardBackend(log);

            default: // Auto
                if (OperatingSystem.IsLinux())
                {
                    if (LinuxUinputKeyboardBackend.TryCreate(deviceName, tapHoldMs, out var linuxBackend, out string? autoError))
                        return linuxBackend!;

                    log($"[keyboard] uinput unavailable: {autoError}. Falling back to dry run.");
                    log("[keyboard] install the udev rule and add your user to the 'input' group to enable injection.");
                    return new DryRunKeyboardBackend(log);
                }

                log("[keyboard] no keyboard backend in this host on this OS; the desktop app supports Windows keyboard output.");
                return new DryRunKeyboardBackend(log);
        }
    }
}
