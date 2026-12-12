namespace PoorMansPedal.Host;

internal readonly record struct MidiNoteOwner(Guid Session, byte Pointer, bool Touchpad, bool Latched = false);

internal sealed class MidiNoteTracker
{
    private readonly IMidiBackend _midi;
    private readonly Dictionary<(int Channel, int Note), HashSet<MidiNoteOwner>> _owners = new();

    public MidiNoteTracker(IMidiBackend midi) => _midi = midi;

    public void On(int channel, int note, int velocity, MidiNoteOwner owner, bool retrigger = false)
    {
        var key = (channel, note);
        if (!_owners.TryGetValue(key, out var owners))
        {
            _midi.NoteOn(channel, note, velocity);
            _owners.Add(key, [owner]);
        }
        else if (!owners.Add(owner) && retrigger && owners.Count == 1)
        {
            _midi.NoteOff(channel, note);
            _midi.NoteOn(channel, note, velocity);
        }
    }

    public void Off(int channel, int note, MidiNoteOwner owner)
    {
        var key = (channel, note);
        if (!_owners.TryGetValue(key, out var owners))
        {
            _midi.NoteOff(channel, note);
            return;
        }

        owners.Remove(owner);
        owners.RemoveWhere(other => other.Touchpad && other.Latched && other.Session == owner.Session);
        if (owners.Count == 0)
        {
            _owners.Remove(key);
            _midi.NoteOff(channel, note);
        }
    }

    public void Release(MidiNoteOwner owner) => ReleaseWhere(item => item == owner);

    public void ReleaseSession(Guid session) => ReleaseWhere(item => item.Session == session);

    public void ReleaseTouchpad(Guid? session = null) =>
        ReleaseWhere(item => item.Touchpad && (!session.HasValue || item.Session == session.Value));

    private void ReleaseWhere(Predicate<MidiNoteOwner> predicate)
    {
        foreach (var (note, owners) in _owners.ToArray())
        {
            if (owners.RemoveWhere(predicate) > 0 && owners.Count == 0)
            {
                _owners.Remove(note);
                _midi.NoteOff(note.Channel, note.Note);
            }
        }
    }

    public void ReleaseAll()
    {
        foreach (var note in _owners.Keys)
            _midi.NoteOff(note.Channel, note.Note);
        _owners.Clear();
    }
}
