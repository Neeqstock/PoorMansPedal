namespace PoorMansPedal.Host;

/// <summary>
/// Logs the MIDI messages it would send. Useful when no MIDI system is reachable.
/// </summary>
public sealed class DryRunMidiBackend : IMidiBackend
{
    private readonly Action<string> _log;

    public DryRunMidiBackend(Action<string> log) => _log = log;

    public string Description => "dry run (MIDI messages are only logged)";
    public bool IsAvailable => true;

    public void NoteOn(int channel, int note, int velocity) => _log($"[midi] ch{channel} note {note} on vel {velocity}");
    public void NoteOff(int channel, int note) => _log($"[midi] ch{channel} note {note} off");
    public void ControlChange(int channel, int controller, int value) => _log($"[midi] ch{channel} CC {controller} value {value}");
    public void AllNotesOff() { }
    public void Dispose() { }
}
