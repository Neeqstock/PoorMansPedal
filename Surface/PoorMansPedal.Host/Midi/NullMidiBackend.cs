namespace PoorMansPedal.Host;

public sealed class NullMidiBackend : IMidiBackend
{
    public string Description => "none";
    public bool IsAvailable => false;
    public void NoteOn(int channel, int note, int velocity) { }
    public void NoteOff(int channel, int note) { }
    public void ControlChange(int channel, int controller, int value) { }
    public void AllNotesOff() { }
    public void Dispose() { }
}
