namespace PoorMansPedal.Host;

public enum MidiBackendKind
{
    Auto,
    Alsa,
    DryRun,
    None,
}

/// <summary>
/// Chooses a MIDI backend. Auto uses the ALSA sequencer on Linux and a dry run elsewhere.
/// </summary>
public static class MidiBackendFactory
{
    public static IMidiBackend Create(MidiBackendKind kind, string portName, Action<string> log)
    {
        switch (kind)
        {
            case MidiBackendKind.None:
                return new NullMidiBackend();

            case MidiBackendKind.DryRun:
                return new DryRunMidiBackend(log);

            case MidiBackendKind.Alsa:
            case MidiBackendKind.Auto when OperatingSystem.IsLinux():
                if (LinuxAlsaMidiBackend.TryCreate(portName, out var backend, out string? error))
                    return backend!;

                log($"[midi] ALSA unavailable: {error}. Falling back to dry run.");
                return new DryRunMidiBackend(log);

            default:
                log("[midi] no MIDI backend on this OS yet; messages are only logged.");
                return new DryRunMidiBackend(log);
        }
    }
}
