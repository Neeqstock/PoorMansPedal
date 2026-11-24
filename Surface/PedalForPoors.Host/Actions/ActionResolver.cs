using PedalForPoors.Surface.Core.Protocol;
using PedalForPoors.Surface.Core.Screens;
using PedalForPoors.Surface.Server;

namespace PedalForPoors.Host;

/// <summary>
/// Turns region touches into keyboard actions according to a <see cref="KeyboardProfile"/>.
/// Tap actions fire a full keystroke on touch-down; hold actions keep the key down until release.
/// </summary>
public sealed class ActionResolver : IDisposable
{
    private KeyboardProfile _profile;
    private readonly IKeyboardBackend _backend;
    private readonly IMidiBackend _midi;
    private readonly Dictionary<(Guid Session, byte Pointer), string> _held = new();
    private readonly Dictionary<(Guid Session, byte Pointer), (int Channel, int Note)> _heldNotes = new();
    private readonly Dictionary<(int Channel, int Note), int> _noteCounts = new();
    private readonly object _lock = new();
    private bool _disposed;

    public ActionResolver(KeyboardProfile profile, IKeyboardBackend backend, IMidiBackend? midi = null)
    {
        _profile = profile;
        _backend = backend;
        _midi = midi ?? new NullMidiBackend();
    }

    public KeyboardProfile Profile => _profile;

    /// <summary>
    /// Swaps the profile at runtime. Keys already held keep their original shortcut until release.
    /// </summary>
    public void SetProfile(KeyboardProfile profile)
    {
        lock (_lock)
            _profile = profile;
    }
    public IKeyboardBackend Backend => _backend;
    public IMidiBackend Midi => _midi;

    public void Handle(SurfaceRegionEventArgs e)
    {
        var key = (e.Session.Id, e.Sample.PointerId);

        lock (_lock)
        {
            if (_disposed || e.Session.IsClosed)
                return;

            if (e.Sample.Action is TouchAction.Up or TouchAction.Cancel)
            {
                Release(key);
                return;
            }

            if (e.Sample.Action == TouchAction.Down)
                Release(key);

            if (e.Region.Action is { } midiAction && string.Equals(midiAction.Type, "midi", StringComparison.OrdinalIgnoreCase))
            {
                HandleMidi(key, midiAction, e.Sample.Action);
                return;
            }

            ActionBinding? binding = Resolve(e.Region);

            if (binding is null || string.IsNullOrWhiteSpace(binding.Shortcut))
                return;

            switch (e.Sample.Action)
            {
                case TouchAction.Down:
                    if (binding.IsHold)
                    {
                        _backend.ShortcutDown(binding.Shortcut);
                        _held[key] = binding.Shortcut;
                    }
                    else
                    {
                        _backend.SendShortcut(binding.Shortcut);
                    }
                    break;

            }
        }
    }

    public void ReleaseSession(SurfaceSession session)
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            foreach (var key in _held.Keys.Where(key => key.Session == session.Id).ToArray())
                Release(key);
            foreach (var key in _heldNotes.Keys.Where(key => key.Session == session.Id).ToArray())
                Release(key);
        }
    }

    // The action defined on the region wins over the profile entry for the same region id.
    private ActionBinding? Resolve(RegionDefinition region)
    {
        if (region.Action is { } action && string.Equals(action.Type, "keyboard", StringComparison.OrdinalIgnoreCase))
            return new ActionBinding { Shortcut = action.Shortcut, Mode = action.Mode };

        return _profile.Regions.TryGetValue(region.Id, out ActionBinding? binding) ? binding : null;
    }

    private void Release((Guid Session, byte Pointer) key)
    {
        if (_held.Remove(key, out string? shortcut))
            _backend.ShortcutUp(shortcut);

        if (_heldNotes.TryGetValue(key, out var note))
        {
            int count = _noteCounts[note];
            if (count == 1)
            {
                _midi.NoteOff(note.Channel, note.Note);
                _noteCounts.Remove(note);
            }
            else
                _noteCounts[note] = count - 1;
            _heldNotes.Remove(key);
        }
    }

    private void HandleMidi((Guid Session, byte Pointer) key, ActionDefinition action, TouchAction touch)
    {
        switch (touch)
        {
            case TouchAction.Down:
                var note = (Channel: Math.Clamp(action.Channel, 1, 16), Note: Math.Clamp(action.Note, 0, 127));
                if (!_noteCounts.TryGetValue(note, out int count))
                    _midi.NoteOn(note.Channel, note.Note, action.Velocity);
                _noteCounts[note] = count + 1;
                _heldNotes[key] = note;
                break;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;

            // Release anything still held so no note gets stuck.
            foreach (string shortcut in _held.Values)
                _backend.ShortcutUp(shortcut);

            _held.Clear();

            foreach (var note in _noteCounts.Keys)
                _midi.NoteOff(note.Channel, note.Note);

            _heldNotes.Clear();
            _noteCounts.Clear();
            _backend.ReleaseAll();
            _backend.Dispose();
            _midi.AllNotesOff();
            _midi.Dispose();
        }
    }
}
