using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace PedalForPoors.Host;

/// <summary>
/// Injects keys through a virtual Linux input device created with /dev/uinput.
/// This is the lowest-latency backend: one write() syscall per key packet, no process spawn,
/// no display-server round-trip, and it works on both X11 and Wayland.
/// </summary>
/// <remarks>
/// The key-down packet is written synchronously on the caller's thread (a few microseconds).
/// The matching key-up is handed to a dedicated release thread so the touch read loop is never
/// blocked by the hold delay.
/// </remarks>
public sealed class LinuxUinputKeyboardBackend : IKeyboardBackend
{
    // linux/uinput.h
    private const int O_WRONLY = 0x1;
    private const int O_CLOEXEC = 0x80000;

    private const nuint UiDevCreate = 0x5501;
    private const nuint UiDevDestroy = 0x5502;
    private const nuint UiSetEvBit = 0x40045564;
    private const nuint UiSetKeyBit = 0x40045565;

    private const ushort EvSyn = 0x00;
    private const ushort EvKey = 0x01;
    private const ushort SynReport = 0x00;

    private const int InputEventSize = 24; // x86_64: timeval(16) + type(2) + code(2) + value(4)
    private const int UserDevSize = 1116;  // uinput_user_dev: name(80) + id(8) + ff(4) + 4*64*4

    private readonly int _fd;
    private readonly string _deviceName;
    private readonly object _writeLock = new();
    private readonly object _heldLock = new();
    private readonly HashSet<ushort> _held = new();
    private readonly BlockingCollection<ReleaseRequest> _releases = new();
    private readonly Thread _releaseThread;
    private bool _disposed;

    private readonly record struct ReleaseRequest(ushort[] Codes, long DueTimestamp);

    private LinuxUinputKeyboardBackend(int fd, string deviceName, int tapHoldMs)
    {
        _fd = fd;
        _deviceName = deviceName;
        TapHoldMs = tapHoldMs;

        _releaseThread = new Thread(ReleaseLoop)
        {
            IsBackground = true,
            Name = "pfp-uinput-release",
            Priority = ThreadPriority.AboveNormal,
        };
        _releaseThread.Start();
    }

    public string Description => $"Linux uinput ({_deviceName})";
    public bool IsAvailable => true;

    /// <summary>How long a tap holds the key down. The down packet is sent first.</summary>
    public int TapHoldMs { get; }

    public static bool TryCreate(
        string deviceName,
        int tapHoldMs,
        out LinuxUinputKeyboardBackend? backend,
        out string? error)
    {
        backend = null;
        error = null;

        if (!OperatingSystem.IsLinux())
        {
            error = "not running on Linux";
            return false;
        }

        int fd = open("/dev/uinput", O_WRONLY | O_CLOEXEC);
        if (fd < 0)
        {
            error = $"open /dev/uinput: {LastError()}";
            return false;
        }

        try
        {
            if (ioctl(fd, UiSetEvBit, EvKey) < 0)
                throw new IOException($"UI_SET_EVBIT: {LastError()}");

            foreach (ushort code in KeyMap.AllCodes)
            {
                if (ioctl(fd, UiSetKeyBit, code) < 0)
                    throw new IOException($"UI_SET_KEYBIT {code}: {LastError()}");
            }

            byte[] userDev = BuildUserDev(deviceName);
            if (write(fd, userDev, (nint)userDev.Length) < 0)
                throw new IOException($"write uinput_user_dev: {LastError()}");

            if (ioctl(fd, UiDevCreate, 0) < 0)
                throw new IOException($"UI_DEV_CREATE: {LastError()}");

            backend = new LinuxUinputKeyboardBackend(fd, deviceName, tapHoldMs);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            close(fd);
            return false;
        }
    }

    public void SendShortcut(string shortcut)
    {
        var (modifiers, keys) = KeyMap.Parse(shortcut);
        if (keys.Count == 0)
            return;

        lock (_writeLock)
        {
            if (_disposed)
                return;

            var down = new List<(ushort Code, int Value)>(modifiers.Count + keys.Count);
            foreach (ushort modifier in modifiers)
                down.Add((modifier, 1));
            foreach (ushort key in keys)
                down.Add((key, 1));

            // Latency-critical: the press leaves now.
            WritePacket(down);
        }

        // The release is not: hand it to the timer thread so the read loop stays free.
        var up = new List<(ushort Code, int Value)>(keys.Count + modifiers.Count);
        foreach (ushort key in keys)
            up.Add((key, 0));
        for (int i = modifiers.Count - 1; i >= 0; i--)
            up.Add((modifiers[i], 0));

        ScheduleRelease(up);
    }

    public void ShortcutDown(string shortcut)
    {
        var (modifiers, keys) = KeyMap.Parse(shortcut);
        if (keys.Count == 0)
            return;

        var events = new List<(ushort Code, int Value)>(modifiers.Count + keys.Count);
        foreach (ushort modifier in modifiers)
            events.Add((modifier, 1));
        foreach (ushort key in keys)
            events.Add((key, 1));

        // Lock order is always _writeLock -> _heldLock (same as Dispose).
        lock (_writeLock)
        {
            if (_disposed)
                return;

            WritePacket(events);

            lock (_heldLock)
            {
                foreach (ushort key in keys)
                    _held.Add(key);
            }
        }
    }

    public void ShortcutUp(string shortcut)
    {
        var (modifiers, keys) = KeyMap.Parse(shortcut);
        if (keys.Count == 0)
            return;

        var events = new List<(ushort Code, int Value)>(keys.Count + modifiers.Count);
        foreach (ushort key in keys)
            events.Add((key, 0));
        for (int i = modifiers.Count - 1; i >= 0; i--)
            events.Add((modifiers[i], 0));

        lock (_writeLock)
        {
            if (_disposed)
                return;

            WritePacket(events);

            lock (_heldLock)
            {
                foreach (ushort key in keys)
                    _held.Remove(key);
            }
        }
    }

    public void ReleaseAll()
    {
        lock (_writeLock)
        {
            if (_disposed)
                return;

            lock (_heldLock)
            {
                if (_held.Count == 0)
                    return;

                WritePacket(_held.Select(code => (code, 0)).ToList());
                _held.Clear();
            }
        }
    }

    public void Dispose()
    {
        // Stop accepting new releases and let the timer thread flush what it still owes.
        // The disposed flag stays clear until then so those ups actually reach the kernel.
        _releases.CompleteAdding();
        _releaseThread.Join(1000);

        lock (_writeLock)
        {
            if (_disposed)
                return;

            lock (_heldLock)
            {
                if (_held.Count > 0)
                {
                    WritePacket(_held.Select(code => (code, 0)).ToList());
                    _held.Clear();
                }
            }

            _disposed = true;
        }

        ioctl(_fd, UiDevDestroy, 0);
        close(_fd);
        _releases.Dispose();
    }

    private void ScheduleRelease(List<(ushort Code, int Value)> events)
    {
        if (_disposed || _releases.IsAddingCompleted)
            return;

        var codes = new ushort[events.Count];
        for (int i = 0; i < events.Count; i++)
            codes[i] = events[i].Code;

        long due = Environment.TickCount64 + TapHoldMs;
        try
        {
            _releases.Add(new ReleaseRequest(codes, due));
        }
        catch (InvalidOperationException)
        {
            // Shutting down: release immediately rather than leave a key stuck.
            WriteUp(codes);
        }
    }

    private void ReleaseLoop()
    {
        foreach (ReleaseRequest request in _releases.GetConsumingEnumerable())
        {
            long remaining = request.DueTimestamp - Environment.TickCount64;
            if (remaining > 0)
                Thread.Sleep((int)remaining);

            WriteUp(request.Codes);
        }
    }

    private void WriteUp(ushort[] codes)
    {
        lock (_writeLock)
        {
            if (_disposed)
                return;

            var events = new List<(ushort Code, int Value)>(codes.Length);
            foreach (ushort code in codes)
                events.Add((code, 0));

            WritePacket(events);
        }
    }

    private void WritePacket(IReadOnlyList<(ushort Code, int Value)> events)
    {
        if (events.Count == 0)
            return;

        int total = (events.Count + 1) * InputEventSize;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            int offset = 0;
            foreach ((ushort code, int value) in events)
            {
                WriteEvent(buffer.AsSpan(offset), EvKey, code, value);
                offset += InputEventSize;
            }

            WriteEvent(buffer.AsSpan(offset), EvSyn, SynReport, 0);

            nint written = write(_fd, buffer, (nint)total);
            if (written < 0)
                throw new IOException($"uinput write: {LastError()}");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void WriteEvent(Span<byte> buffer, ushort type, ushort code, int value)
    {
        // timeval is left zero: the kernel stamps uinput events itself.
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[16..], type);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[18..], code);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[20..], value);
    }

    private static byte[] BuildUserDev(string name)
    {
        byte[] buffer = new byte[UserDevSize];

        byte[] nameBytes = System.Text.Encoding.UTF8.GetBytes(name);
        Array.Copy(nameBytes, 0, buffer, 0, Math.Min(nameBytes.Length, 79));

        int offset = 80; // struct input_id
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), 0x03); offset += 2; // BUS_USB
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), 0x1234); offset += 2; // vendor
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), 0x5678); offset += 2; // product
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), 0x0001); offset += 2; // version
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset), 0); // ff_effects_max

        // absmax/absmin/absfuzz/absflat stay zero: this device has no EV_ABS.
        return buffer;
    }

    private static string LastError()
    {
        int errno = Marshal.GetLastPInvokeError();
        return Marshal.GetPInvokeErrorMessage(errno);
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int open(string pathname, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int ioctl(int fd, nuint request, int arg);

    [DllImport("libc", SetLastError = true)]
    private static extern nint write(int fd, byte[] buffer, nint count);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);
}
