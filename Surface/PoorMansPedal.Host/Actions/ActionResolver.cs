using System.Diagnostics;
using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Core.Screens;
using PoorMansPedal.Surface.Server;

namespace PoorMansPedal.Host;

/// <summary>
/// Turns region touches into keyboard actions according to a <see cref="KeyboardProfile"/>.
/// Tap actions fire a full keystroke on touch-down; hold actions keep the key down until release.
/// </summary>
public sealed class ActionResolver : IDisposable
{
    private KeyboardProfile _profile;
    private readonly IKeyboardBackend _backend;
    private readonly IMidiBackend _midi;
    private readonly TouchpadProcessor _touchpad;
    private readonly MidiNoteTracker _notes;
    private readonly Dictionary<(Guid Session, byte Pointer), string> _held = new();
    private readonly Dictionary<(Guid Session, byte Pointer), string> _releaseShortcuts = new();
    private readonly Dictionary<(Guid Session, byte Pointer), (int Channel, int Note)> _heldNotes = new();
    private readonly Dictionary<(Guid Session, byte Pointer), (int Channel, int Note, int Velocity)> _releaseNotes = new();
    private readonly Dictionary<(Guid Session, byte Pointer), (int Channel, int Controller, int Value, bool ResetOnCancel)> _heldControls = new();
    private readonly Dictionary<(Guid Session, string Region), long> _lastDownTicks = new();
    private readonly Dictionary<(Guid Session, string Region), long> _lastUpTicks = new();
    private readonly bool _pressGuardOverridden;
    private long _pressGuardTicks;
    private readonly object _lock = new();
    private bool _disposed;

    public ActionResolver(KeyboardProfile profile, IKeyboardBackend backend, IMidiBackend? midi = null, TimeSpan? pressGuard = null)
    {
        _profile = profile;
        _backend = backend;
        _midi = midi ?? new NullMidiBackend();
        _pressGuardOverridden = pressGuard.HasValue;
        TimeSpan guard = pressGuard ?? TimeSpan.FromMilliseconds(Math.Clamp(profile.PressGuardMs, 0, 1000));
        _pressGuardTicks = guard <= TimeSpan.Zero ? 0 : (long)(guard.TotalSeconds * Stopwatch.Frequency);
        _notes = new MidiNoteTracker(_midi);
        _touchpad = new TouchpadProcessor(_midi, _notes, _pressGuardTicks);
        _touchpad.Configure(profile.Touchpad);
    }

    public KeyboardProfile Profile => _profile;

    /// <summary>
    /// Swaps the profile at runtime. Keys already held keep their original shortcut until release.
    /// </summary>
    public void SetProfile(KeyboardProfile profile)
    {
        lock (_lock)
        {
            _profile = profile;
            if (!_pressGuardOverridden)
            {
                TimeSpan guard = TimeSpan.FromMilliseconds(Math.Clamp(profile.PressGuardMs, 0, 1000));
                _pressGuardTicks = guard <= TimeSpan.Zero ? 0 : (long)(guard.TotalSeconds * Stopwatch.Frequency);
                _touchpad.SetPressGuardTicks(_pressGuardTicks);
            }
            _touchpad.Configure(profile.Touchpad);
        }
    }
    public IKeyboardBackend Backend => _backend;
    public IMidiBackend Midi => _midi;

    public void HandleTouch(SurfaceSession session, ScreenDefinition screen, TouchSample sample)
    {
        if (!session.IsClosed)
            HandleTouch(session.Id, screen, sample);
    }

    public void HandleTouch(Guid sessionId, ScreenDefinition screen, TouchSample sample)
    {
        lock (_lock)
        {
            if (!_disposed && screen.Id == "touchpad" && _profile.SurfaceLayout == "touchpad")
                _touchpad.Handle(sessionId, sample);
        }
    }

    public void Handle(SurfaceRegionEventArgs e)
    {
        if (!e.Session.IsClosed)
            Handle(e.Session.Id, e.Region, e.Sample);
    }

    public void Handle(Guid sessionId, RegionDefinition region, TouchSample sample)
    {
        var key = (Session: sessionId, Pointer: sample.PointerId);

        lock (_lock)
        {
            if (_disposed)
                return;

            if (sample.Action is TouchAction.Up or TouchAction.Cancel)
            {
                bool releaseGuarded = sample.Action == TouchAction.Up &&
                    IsGuarded(_lastUpTicks, (sessionId, region.Id));
                Release(key, sample.Action == TouchAction.Cancel, suppressReleaseActions: releaseGuarded);
                return;
            }

            if (sample.Action == TouchAction.Down)
            {
                if (IsGuarded(_lastDownTicks, (sessionId, region.Id)))
                    return;
                Release(key, cancelled: true);
            }

            if (region.Action is { } midiAction && string.Equals(midiAction.Type, "midi", StringComparison.OrdinalIgnoreCase))
            {
                HandleMidi(key, midiAction, sample.Action);
                return;
            }

            if (region.Action is { } ccAction && string.Equals(ccAction.Type, "midiCc", StringComparison.OrdinalIgnoreCase))
            {
                if (sample.Action == TouchAction.Down)
                    HandleControlChange(key, ccAction);
                return;
            }

            ActionBinding? binding = Resolve(region);

            if (binding is null || string.IsNullOrWhiteSpace(binding.Shortcut))
                return;

            switch (sample.Action)
            {
                case TouchAction.Down:
                    if (binding.IsHold)
                    {
                        _backend.ShortcutDown(binding.Shortcut);
                        _held[key] = binding.Shortcut;
                    }
                    else
                    {
                        string when = string.IsNullOrWhiteSpace(binding.When) ? "press" : binding.When;
                        if (when is "press" or "both")
                            _backend.SendShortcut(binding.Shortcut);
                        if (when is "release" or "both")
                            _releaseShortcuts[key] = binding.Shortcut;
                    }
                    break;

            }
        }
    }

    public void ReleaseSession(SurfaceSession session) => ReleaseSession(session.Id);

    public void ReleaseSession(Guid sessionId)
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _touchpad.Disconnect(sessionId);
            _notes.ReleaseSession(sessionId);

            foreach (var key in _held.Keys.Where(key => key.Session == sessionId).ToArray())
                Release(key, cancelled: true);
            foreach (var key in _releaseShortcuts.Keys.Where(key => key.Session == sessionId).ToArray())
                Release(key, cancelled: true);
            foreach (var key in _heldNotes.Keys.Where(key => key.Session == sessionId).ToArray())
                Release(key, cancelled: true);
            foreach (var key in _releaseNotes.Keys.Where(key => key.Session == sessionId).ToArray())
                Release(key, cancelled: true);
            foreach (var key in _heldControls.Keys.Where(key => key.Session == sessionId).ToArray())
                Release(key, cancelled: true);
            foreach (var key in _lastDownTicks.Keys.Where(key => key.Session == sessionId).ToArray())
                _lastDownTicks.Remove(key);
            foreach (var key in _lastUpTicks.Keys.Where(key => key.Session == sessionId).ToArray())
                _lastUpTicks.Remove(key);
        }
    }

    // The action defined on the region wins over the profile entry for the same region id.
    private ActionBinding? Resolve(RegionDefinition region)
    {
        if (region.Action is { } action && string.Equals(action.Type, "keyboard", StringComparison.OrdinalIgnoreCase))
            return new ActionBinding { Shortcut = action.Shortcut, Mode = action.Mode, When = action.When ?? "press" };

        return _profile.Regions.TryGetValue(region.Id, out ActionBinding? binding) ? binding : null;
    }

    private bool IsGuarded(Dictionary<(Guid Session, string Region), long> lastTicks, (Guid Session, string Region) key)
    {
        if (_pressGuardTicks <= 0)
            return false;
        long now = Stopwatch.GetTimestamp();
        if (lastTicks.TryGetValue(key, out long previous) && now - previous < _pressGuardTicks)
            return true;
        lastTicks[key] = now;
        return false;
    }

    private void Release((Guid Session, byte Pointer) key, bool cancelled, bool suppressReleaseActions = false)
    {
        if (_held.Remove(key, out string? shortcut))
            _backend.ShortcutUp(shortcut);

        if (_releaseShortcuts.Remove(key, out string? releaseShortcut) && !cancelled && !suppressReleaseActions)
            _backend.SendShortcut(releaseShortcut);

        if (_heldNotes.ContainsKey(key))
        {
            _notes.Release(new MidiNoteOwner(key.Session, key.Pointer, Touchpad: false));
            _heldNotes.Remove(key);
        }

        if (_releaseNotes.Remove(key, out var releaseNote) && !cancelled && !suppressReleaseActions)
            _notes.On(releaseNote.Channel, releaseNote.Note, releaseNote.Velocity,
                new MidiNoteOwner(key.Session, key.Pointer, Touchpad: false, Latched: true), retrigger: true);

        if (_heldControls.Remove(key, out var control) && (!cancelled || control.ResetOnCancel))
            _midi.ControlChange(control.Channel, control.Controller, control.Value);
    }

    private void HandleControlChange((Guid Session, byte Pointer) key, ActionDefinition action)
    {
        int channel = Math.Clamp(action.Channel, 1, 16);
        int controller = Math.Clamp(action.Controller, 0, 127);
        if (action.PressValue is int press)
            _midi.ControlChange(channel, controller, Math.Clamp(press, 0, 127));
        if (action.ReleaseValue is int release)
            _heldControls[key] = (channel, controller, Math.Clamp(release, 0, 127), action.PressValue.HasValue);
    }

    private void HandleMidi((Guid Session, byte Pointer) key, ActionDefinition action, TouchAction touch)
    {
        switch (touch)
        {
            case TouchAction.Down:
                var note = (Channel: Math.Clamp(action.Channel, 1, 16), Note: Math.Clamp(action.Note, 0, 127));
                string when = string.IsNullOrWhiteSpace(action.When) ? "both" : action.When;
                if (when == "release")
                {
                    _releaseNotes[key] = (note.Channel, note.Note, action.Velocity);
                }
                else
                {
                    bool latched = when == "press";
                    _notes.On(note.Channel, note.Note, action.Velocity,
                        new MidiNoteOwner(key.Session, key.Pointer, Touchpad: false, Latched: latched), retrigger: latched);
                    if (!latched)
                        _heldNotes[key] = note;
                }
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

            _notes.ReleaseAll();

            foreach (var control in _heldControls.Values)
                if (control.ResetOnCancel)
                    _midi.ControlChange(control.Channel, control.Controller, control.Value);

            _heldNotes.Clear();
            _releaseNotes.Clear();
            _releaseShortcuts.Clear();
            _heldControls.Clear();
            _backend.ReleaseAll();
            _backend.Dispose();
            _midi.AllNotesOff();
            _midi.Dispose();
        }
    }
}
