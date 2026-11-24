using System.Runtime.InteropServices;

namespace PedalForPoors.Host;

/// <summary>
/// Publishes a virtual ALSA sequencer output port. Other apps (synths, DAWs) subscribe to it with
/// aconnect or their own MIDI routing. Events are sent directly, with no queue.
/// </summary>
public sealed class LinuxAlsaMidiBackend : IMidiBackend
{
    private const int SndSeqOpenOutput = 1;
    private const uint PortCapReadSubsRead = 0x01 | 0x20;
    private const uint PortTypeMidiGenericApplication = 0x02 | 0x100000;

    // snd_seq_event_t is 28 bytes: type, flags, tag, queue, time(8), source(2), dest(2), data(12).
    private const int EventSize = 28;
    private const byte EventNoteOn = 6;
    private const byte EventNoteOff = 7;
    private const byte QueueDirect = 253;
    private const byte AddressSubscribers = 254;
    private const byte AddressUnknown = 253;

    private readonly IntPtr _seq;
    private readonly int _port;
    private readonly byte[] _event = new byte[EventSize];
    private readonly object _lock = new();
    private readonly HashSet<(int Channel, int Note)> _active = new();
    private bool _disposed;

    private LinuxAlsaMidiBackend(IntPtr seq, int port, string portName)
    {
        _seq = seq;
        _port = port;
        Description = $"Linux ALSA sequencer (port '{portName}')";
    }

    public string Description { get; }
    public bool IsAvailable => true;

    public static bool TryCreate(string name, out LinuxAlsaMidiBackend? backend, out string? error)
    {
        backend = null;
        error = null;

        try
        {
            if (Native.snd_seq_open(out IntPtr seq, "default", SndSeqOpenOutput, 0) < 0)
            {
                error = "cannot open the ALSA sequencer (is the snd-seq module loaded?)";
                return false;
            }

            Native.snd_seq_set_client_name(seq, name);
            int port = Native.snd_seq_create_simple_port(seq, name, PortCapReadSubsRead, PortTypeMidiGenericApplication);

            if (port < 0)
            {
                Native.snd_seq_close(seq);
                error = "cannot create the ALSA sequencer port";
                return false;
            }

            backend = new LinuxAlsaMidiBackend(seq, port, name);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            error = $"libasound is not available: {ex.Message}";
            return false;
        }
    }

    public void NoteOn(int channel, int note, int velocity)
    {
        channel = Math.Clamp(channel, 1, 16);
        note = Math.Clamp(note, 0, 127);

        lock (_lock)
        {
            if (_disposed)
                return;

            Send(EventNoteOn, channel, note, Math.Clamp(velocity, 1, 127));
            _active.Add((channel, note));
        }
    }

    public void NoteOff(int channel, int note)
    {
        channel = Math.Clamp(channel, 1, 16);
        note = Math.Clamp(note, 0, 127);

        lock (_lock)
        {
            if (_disposed)
                return;

            Send(EventNoteOff, channel, note, 0);
            _active.Remove((channel, note));
        }
    }

    public void AllNotesOff()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            foreach (var (channel, note) in _active)
                Send(EventNoteOff, channel, note, 0);

            _active.Clear();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            foreach (var (channel, note) in _active)
                Send(EventNoteOff, channel, note, 0);

            _active.Clear();
            _disposed = true;
            Native.snd_seq_close(_seq);
        }
    }

    private void Send(byte type, int channel, int note, int velocity)
    {
        byte[] ev = _event; // reused; callers hold _lock
        Array.Clear(ev);
        ev[0] = type;
        ev[3] = QueueDirect;
        ev[13] = (byte)_port;                // source port (client id is filled in by ALSA)
        ev[14] = AddressSubscribers;         // dest client: everyone subscribed to this port
        ev[15] = AddressUnknown;
        ev[16] = (byte)(channel - 1);
        ev[17] = (byte)note;
        ev[18] = (byte)velocity;

        int result = Native.snd_seq_event_output_direct(_seq, ev);
        if (result < 0)
            throw new IOException($"ALSA MIDI output failed: {Marshal.PtrToStringAnsi(Native.snd_strerror(result))} ({result}).");
    }

    private static class Native
    {
        private const string Lib = "libasound.so.2";

        [DllImport(Lib)] public static extern int snd_seq_open(out IntPtr handle, string name, int streams, int mode);
        [DllImport(Lib)] public static extern int snd_seq_close(IntPtr handle);
        [DllImport(Lib)] public static extern int snd_seq_set_client_name(IntPtr handle, string name);
        [DllImport(Lib)] public static extern int snd_seq_create_simple_port(IntPtr handle, string name, uint caps, uint type);
        [DllImport(Lib)] public static extern int snd_seq_event_output_direct(IntPtr handle, byte[] ev);
        [DllImport(Lib)] public static extern IntPtr snd_strerror(int error);
    }
}
