namespace PedalForPoors.Host;

/// <summary>
/// Sends MIDI note messages. Channels are 1-16 and notes/velocities 0-127; out-of-range values are clamped.
/// </summary>
public interface IMidiBackend : IDisposable
{
    string Description { get; }
    bool IsAvailable { get; }
    void NoteOn(int channel, int note, int velocity);
    void NoteOff(int channel, int note);

    /// <summary>Shutdown safety net: silences every note this backend started.</summary>
    void AllNotesOff();
}
