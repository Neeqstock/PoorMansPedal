using System.ComponentModel;
using System.Runtime.InteropServices;
using PoorMansPedal.Host;

namespace PoorMansPedal.Desktop;

internal sealed class WindowsKeyboardBackend : IKeyboardBackend
{
    private readonly Action<ushort, bool> _send;
    private readonly object _lock = new();
    private readonly HashSet<ushort> _held = new();
    private bool _disposed;

    public WindowsKeyboardBackend() : this(SendKey) { }

    internal WindowsKeyboardBackend(Action<ushort, bool> send) => _send = send;

    public string Description => "Windows SendInput";
    public bool IsAvailable => true;

    public static bool SupportsShortcut(string shortcut) =>
        !string.IsNullOrWhiteSpace(shortcut) &&
        shortcut.Split('+').All(part => TryGetKey(part.Trim(), out _, out _));

    public void SendShortcut(string shortcut)
    {
        var (modifiers, keys) = Parse(shortcut);
        if (keys.Count == 0)
        {
            Console.WriteLine($"Windows keyboard: no supported key in '{shortcut}'.");
            return;
        }

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            foreach (ushort key in keys)
                Press(modifiers.Append(key), release: true);
        }
    }

    public void ShortcutDown(string shortcut)
    {
        var (modifiers, keys) = Parse(shortcut);
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Press(modifiers.Concat(keys), release: false);
        }
    }

    public void ShortcutUp(string shortcut)
    {
        var (modifiers, keys) = Parse(shortcut);
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ReleaseKeys(keys.AsEnumerable().Reverse().Concat(modifiers.AsEnumerable().Reverse()));
        }
    }

    public void ReleaseAll()
    {
        lock (_lock)
        {
            ReleaseKeys(_held.OrderBy(IsModifier).ToArray());
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            ReleaseAll();
            _disposed = true;
        }
    }

    private void Down(ushort key)
    {
        _send(key, false);
        _held.Add(key);
    }

    private void Press(IEnumerable<ushort> keys, bool release)
    {
        var pressed = new List<ushort>();
        try
        {
            foreach (ushort key in keys)
            {
                Down(key);
                pressed.Add(key);
            }
        }
        catch (Win32Exception error)
        {
            try { ReleaseKeys(pressed.AsEnumerable().Reverse()); }
            catch (AggregateException cleanup)
            {
                throw new AggregateException("Windows keyboard press and cleanup failed.",
                    new Exception[] { error }.Concat(cleanup.InnerExceptions));
            }
            throw;
        }

        if (release)
            ReleaseKeys(pressed.AsEnumerable().Reverse());
    }

    private void ReleaseKeys(IEnumerable<ushort> keys)
    {
        List<Exception>? failures = null;
        foreach (ushort key in keys)
        {
            try { Up(key); }
            catch (Win32Exception ex) { (failures ??= []).Add(ex); }
        }
        if (failures is not null)
            throw new AggregateException("Could not release all Windows keyboard keys.", failures);
    }

    private void Up(ushort key)
    {
        _send(key, true);
        _held.Remove(key);
    }

    private static (List<ushort> Modifiers, List<ushort> Keys) Parse(string shortcut)
    {
        var modifiers = new List<ushort>();
        var keys = new List<ushort>();
        foreach (string part in shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryGetKey(part.Trim(), out ushort code, out bool modifier))
            {
                Console.WriteLine($"Windows keyboard: unknown key '{part.Trim()}' in '{shortcut}'.");
                continue;
            }
            (modifier ? modifiers : keys).Add(code);
        }
        return (modifiers, keys);
    }

    private static bool IsModifier(ushort key) => key is 0x10 or 0x11 or 0x12 or 0x5B;

    private static bool TryGetKey(string name, out ushort code, out bool modifier)
    {
        string key = name.ToUpperInvariant();
        code = key switch
        {
            "CTRL" or "CONTROL" => 0x11, "SHIFT" => 0x10, "ALT" => 0x12,
            "WIN" or "WINDOWS" => 0x5B, "ENTER" or "RETURN" => 0x0D,
            "TAB" => 0x09, "ESC" or "ESCAPE" => 0x1B, "SPACE" => 0x20,
            "BACKSPACE" or "BACK" => 0x08, "DELETE" or "DEL" => 0x2E,
            "INSERT" or "INS" => 0x2D, "HOME" => 0x24, "END" => 0x23,
            "PAGEUP" or "PGUP" => 0x21, "PAGEDOWN" or "PGDN" => 0x22,
            "LEFT" => 0x25, "UP" => 0x26, "RIGHT" => 0x27, "DOWN" => 0x28,
            _ => 0,
        };
        if (code == 0 && key.Length == 1 && (key[0] is >= 'A' and <= 'Z' or >= '0' and <= '9'))
            code = key[0];
        if (code == 0 && key.Length >= 2 && key[0] == 'F' &&
            int.TryParse(key.AsSpan(1), out int number) && number is >= 1 and <= 12)
            code = (ushort)(0x70 + number - 1);
        modifier = IsModifier(code);
        return code != 0;
    }

    private static void SendKey(ushort key, bool up)
    {
        Input input = CreateInput(key, up);
        if (SendInput(1, ref input, Marshal.SizeOf<Input>()) != 1)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SendInput failed; Windows may block injection into an elevated application.");
    }

    internal static Input CreateInput(ushort key, bool up) =>
        new()
        {
            Type = 1,
            Data = new InputData
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = key,
                    Flags = (up ? 0x0002u : 0u) |
                        (key is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E or 0x5B ? 0x0001u : 0u),
                },
            },
        };

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, ref Input inputs, int size);
}
