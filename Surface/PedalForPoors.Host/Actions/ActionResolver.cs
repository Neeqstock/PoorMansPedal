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
    private readonly Dictionary<(string Device, byte Pointer), string> _held = new();
    private readonly Dictionary<(string Device, byte Pointer), (int Channel, int Note)> _heldNotes = new();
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
        var key = (e.Session.DeviceId, e.Sample.PointerId);

        lock (_lock)
        {
            if (_disposed)
                return;

            if (e.Region.Action is { } midiAction && string.Equals(midiAction.Type, "midi", StringComparison.OrdinalIgnoreCase))
            {
                HandleMidi(key, midiAction, e.Sample.Action);
                return;
            }

            ActionBinding? binding = Resolve(e.Region);

            // Releases must work even when the binding no longer resolves.
            if (binding is null || string.IsNullOrWhiteSpace(binding.Shortcut))
            {
                if (e.Sample.Action is TouchAction.Up or TouchAction.Cancel)
                    Release(key);
                return;
            }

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

                case TouchAction.Up:
                case TouchAction.Cancel:
                    Release(key);
                    break;
            }
        }
    }

    // The action defined on the region wins over the profile entry for the same region id.
    private ActionBinding? Resolve(RegionDefinition region)
    {
        if (region.Action is { } action && string.Equals(action.Type, "keyboard", StringComparison.OrdinalIgnoreCase))
            return new ActionBinding { Shortcut = action.Shortcut, Mode = action.Mode };

        return _profile.Regions.TryGetValue(region.Id, out ActionBinding? binding) ? binding : null;
    }

    private void Release((string Device, byte Pointer) key)
    {
        if (_held.Remove(key, out string? shortcut))
            _backend.ShortcutUp(shortcut);

        if (_heldNotes.Remove(key, out var note))
            _midi.NoteOff(note.Channel, note.Note);
    }

    private void HandleMidi((string Device, byte Pointer) key, ActionDefinition action, TouchAction touch)
    {
        switch (touch)
        {
            case TouchAction.Down:
                _midi.NoteOn(action.Channel, action.Note, action.Velocity);
                _heldNotes[key] = (action.Channel, action.Note);
                break;

            case TouchAction.Up:
            case TouchAction.Cancel:
                Release(key);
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

            foreach (var note in _heldNotes.Values)
                _midi.NoteOff(note.Channel, note.Note);

            _heldNotes.Clear();
            _backend.ReleaseAll();
            _backend.Dispose();
            _midi.AllNotesOff();
            _midi.Dispose();
        }
    }
}
