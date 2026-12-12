using System.Diagnostics;
using PoorMansPedal.Surface.Core.Protocol;

namespace PoorMansPedal.Host;

internal sealed class TouchpadProcessor
{
    private sealed class Pointer
    {
        public required double OriginX { get; init; }
        public required double OriginY { get; init; }
        public required long Order { get; init; }
        public double X { get; set; }
        public double Y { get; set; }
    }

    private readonly Dictionary<Guid, Dictionary<byte, Pointer>> _sessions = new();
    private readonly Dictionary<Guid, long> _lastDownTicks = new();
    private readonly Dictionary<(Guid Session, byte Pointer), long> _lastDragTicks = new();
    private readonly Dictionary<(Guid Session, byte Pointer, int Channel, int Controller), int> _lastDragCc = new();
    private readonly IMidiBackend _midi;
    private readonly MidiNoteTracker _notes;
    private long _pressGuardTicks;
    private long _dragIntervalTicks;
    private TouchpadSettings _settings = new();
    private long _order;

    public TouchpadProcessor(IMidiBackend midi, MidiNoteTracker notes, long pressGuardTicks = 0)
    {
        _midi = midi;
        _notes = notes;
        _pressGuardTicks = pressGuardTicks;
    }

    public void SetPressGuardTicks(long pressGuardTicks) => _pressGuardTicks = pressGuardTicks;

    public void Configure(TouchpadSettings settings)
    {
        _notes.ReleaseTouchpad();
        _sessions.Clear();
        _lastDownTicks.Clear();
        _lastDragTicks.Clear();
        _lastDragCc.Clear();
        _settings = settings;
        _dragIntervalTicks = settings.DragIntervalMs <= 0
            ? 0
            : (long)(TimeSpan.FromMilliseconds(settings.DragIntervalMs).TotalSeconds * Stopwatch.Frequency);
    }

    public void Disconnect(Guid session)
    {
        _notes.ReleaseTouchpad(session);
        _sessions.Remove(session);
        _lastDownTicks.Remove(session);
        ClearSessionDragState(session);
    }

    public void Handle(Guid session, TouchSample sample)
    {
        if (!_settings.MidiEnabled)
            return;

        double x = sample.NormalizedX;
        double y = sample.NormalizedY;
        if (sample.Action == TouchAction.Down && !SurfaceControls.TouchpadRect.Contains(x, y))
            return;

        if (!_sessions.TryGetValue(session, out var pointers))
        {
            if (sample.Action != TouchAction.Down)
                return;
            _sessions.Add(session, pointers = new Dictionary<byte, Pointer>());
        }

        if (sample.Action == TouchAction.Down)
        {
            if (_pressGuardTicks > 0)
            {
                long now = Stopwatch.GetTimestamp();
                if (_lastDownTicks.TryGetValue(session, out long previous) && now - previous < _pressGuardTicks)
                    return;
                _lastDownTicks[session] = now;
            }
            if (pointers.Remove(sample.PointerId))
                _notes.Release(Owner(session, sample.PointerId));
            if (!_settings.Multitouch && pointers.Count > 0)
            {
                var previous = pointers.MaxBy(item => item.Value.Order);
                Release(session, previous.Key, previous.Value);
            }
            var pointer = new Pointer { OriginX = x, OriginY = y, X = x, Y = y, Order = ++_order };
            pointers.Add(sample.PointerId, pointer);
            Send(_settings.Onset, pointer, Owner(session, sample.PointerId));
            return;
        }

        if (!pointers.TryGetValue(sample.PointerId, out Pointer? current))
            return;
        current.X = x;
        current.Y = y;
        bool active = _settings.Multitouch || pointers.MaxBy(item => item.Value.Order).Key == sample.PointerId;
        if (sample.Action == TouchAction.Move)
        {
            if (active && AllowDrag(session, sample.PointerId))
                Send(_settings.Drag, current, Owner(session, sample.PointerId), retrigger: true, isDrag: true);
        }
        else if (sample.Action is TouchAction.Up or TouchAction.Cancel)
        {
            if (sample.Action == TouchAction.Cancel)
            {
                Disconnect(session);
                return;
            }
            pointers.Remove(sample.PointerId);
            ClearPointerDragState(session, sample.PointerId);
            if (active)
            {
                Release(session, sample.PointerId, current);
                if (!_settings.Multitouch && pointers.Count > 0)
                {
                    var previous = pointers.MaxBy(item => item.Value.Order);
                    Send(_settings.Onset, previous.Value, Owner(session, previous.Key));
                }
            }
            if (pointers.Count == 0)
                _sessions.Remove(session);
        }
    }

    private bool AllowDrag(Guid session, byte pointerId)
    {
        if (_dragIntervalTicks <= 0)
            return true;
        long now = Stopwatch.GetTimestamp();
        var key = (session, pointerId);
        if (_lastDragTicks.TryGetValue(key, out long previous) && now - previous < _dragIntervalTicks)
            return false;
        _lastDragTicks[key] = now;
        return true;
    }

    private void ClearPointerDragState(Guid session, byte pointerId)
    {
        _lastDragTicks.Remove((session, pointerId));
        foreach (var key in _lastDragCc.Keys.Where(k => k.Session == session && k.Pointer == pointerId).ToArray())
            _lastDragCc.Remove(key);
    }

    private void ClearSessionDragState(Guid session)
    {
        foreach (var key in _lastDragTicks.Keys.Where(k => k.Session == session).ToArray())
            _lastDragTicks.Remove(key);
        foreach (var key in _lastDragCc.Keys.Where(k => k.Session == session).ToArray())
            _lastDragCc.Remove(key);
    }

    private void Release(Guid session, byte pointerId, Pointer pointer)
    {
        ClearPointerDragState(session, pointerId);
        MidiNoteOwner owner = Owner(session, pointerId);
        if (_settings.Release.Enabled && _settings.Release.NoteMessage == "on")
        {
            _notes.Release(owner);
            Send(_settings.Release, pointer, owner with { Latched = true });
        }
        else
        {
            Send(_settings.Release, pointer, owner);
            _notes.Release(owner);
        }
    }

    private static MidiNoteOwner Owner(Guid session, byte pointer) => new(session, pointer, Touchpad: true);

    private void Send(TouchpadEventMapping mapping, Pointer pointer, MidiNoteOwner owner, bool retrigger = false, bool isDrag = false)
    {
        if (!mapping.Enabled)
            return;
        double x = mapping.Position == "origin" ? pointer.OriginX : pointer.X;
        double y = mapping.Position == "origin" ? pointer.OriginY : pointer.Y;
        var rect = SurfaceControls.TouchpadRect;
        x = Normalize(x, rect.X, rect.Width, _settings.InvertX);
        y = Normalize(y, rect.Y, rect.Height, _settings.InvertY);
        if (mapping.XController is int xController)
            SendCc(owner, mapping.Channel, xController, Scale(x), isDrag);
        if (mapping.YController is int yController)
            SendCc(owner, mapping.Channel, yController, Scale(y), isDrag);
        if (mapping.FixedController is int fixedController)
            SendCc(owner, mapping.Channel, fixedController, mapping.FixedValue, isDrag);
        int note = mapping.NoteSource switch
        {
            "x" => Scale(x),
            "y" => Scale(y),
            _ => mapping.Note,
        };
        if (mapping.NoteMessage == "off")
            _notes.Off(mapping.Channel, note, owner);
        else if (mapping.NoteMessage == "on")
        {
            int velocity = mapping.VelocitySource switch
            {
                "x" => ScaleVelocity(x),
                "y" => ScaleVelocity(y),
                _ => mapping.Velocity,
            };
            _notes.On(mapping.Channel, note, velocity, owner, retrigger || owner.Latched);
        }
    }

    private void SendCc(MidiNoteOwner owner, int channel, int controller, int value, bool isDrag)
    {
        if (isDrag)
        {
            var key = (owner.Session, owner.Pointer, channel, controller);
            if (_lastDragCc.TryGetValue(key, out int previous) && previous == value)
                return;
            _lastDragCc[key] = value;
        }
        _midi.ControlChange(channel, controller, value);
    }

    private static double Normalize(double value, double start, double size, bool invert)
    {
        double normalized = Math.Clamp((value - start) / size, 0, 1);
        return invert ? 1 - normalized : normalized;
    }

    private static int Scale(double value) => (int)Math.Round(value * 127);

    private static int ScaleVelocity(double value) => 1 + (int)Math.Round(value * 126);
}
