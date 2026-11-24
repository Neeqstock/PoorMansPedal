namespace PedalForPoors.Host;

public sealed class NullMidiBackend : IMidiBackend
{
    public string Description => "none";
    public bool IsAvailable => false;
    public void NoteOn(int channel, int note, int velocity) { }
    public void NoteOff(int channel, int note) { }
    public void AllNotesOff() { }
    public void Dispose() { }
}
