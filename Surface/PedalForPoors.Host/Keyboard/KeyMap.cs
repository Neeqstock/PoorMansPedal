using System.Collections.Generic;
using System.Linq;

namespace PedalForPoors.Host;

/// <summary>
/// Maps human key names ("A", "Ctrl", "F5", "Enter", ...) to Linux evdev key codes.
/// The same names are accepted on every platform; only the code table is Linux-specific.
/// </summary>
public static class KeyMap
{
    private static readonly Dictionary<string, ushort> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        // Letters
        ["A"] = 30, ["B"] = 48, ["C"] = 46, ["D"] = 32, ["E"] = 18, ["F"] = 33,
        ["G"] = 34, ["H"] = 35, ["I"] = 23, ["J"] = 36, ["K"] = 37, ["L"] = 38,
        ["M"] = 50, ["N"] = 49, ["O"] = 24, ["P"] = 25, ["Q"] = 16, ["R"] = 19,
        ["S"] = 31, ["T"] = 20, ["U"] = 22, ["V"] = 47, ["W"] = 17, ["X"] = 45,
        ["Y"] = 21, ["Z"] = 44,

        // Digits
        ["0"] = 11, ["1"] = 2, ["2"] = 3, ["3"] = 4, ["4"] = 5,
        ["5"] = 6, ["6"] = 7, ["7"] = 8, ["8"] = 9, ["9"] = 10,

        // Function keys
        ["F1"] = 59, ["F2"] = 60, ["F3"] = 61, ["F4"] = 62, ["F5"] = 63, ["F6"] = 64,
        ["F7"] = 65, ["F8"] = 66, ["F9"] = 67, ["F10"] = 68, ["F11"] = 87, ["F12"] = 88,

        // Modifiers
        ["CTRL"] = 29, ["CONTROL"] = 29, ["LEFTCTRL"] = 29, ["RIGHTCTRL"] = 97,
        ["SHIFT"] = 42, ["LEFTSHIFT"] = 42, ["RIGHTSHIFT"] = 54,
        ["ALT"] = 56, ["LEFTALT"] = 56, ["RIGHTALT"] = 100, ["ALTGR"] = 100,
        ["WIN"] = 125, ["META"] = 125, ["SUPER"] = 125, ["LEFTMETA"] = 125, ["RIGHTMETA"] = 126,

        // Special keys
        ["ESC"] = 1, ["ESCAPE"] = 1, ["TAB"] = 15, ["ENTER"] = 28, ["RETURN"] = 28,
        ["SPACE"] = 57, ["BACKSPACE"] = 14, ["BACK"] = 14, ["DELETE"] = 111, ["DEL"] = 111,
        ["INSERT"] = 110, ["INS"] = 110, ["HOME"] = 102, ["END"] = 107,
        ["PAGEUP"] = 104, ["PGUP"] = 104, ["PAGEDOWN"] = 109, ["PGDN"] = 109,
        ["LEFT"] = 105, ["UP"] = 103, ["RIGHT"] = 106, ["DOWN"] = 108,
        ["CAPSLOCK"] = 58, ["NUMLOCK"] = 69, ["SCROLLLOCK"] = 70,
        ["PRINTSCREEN"] = 99, ["PAUSE"] = 119, ["MENU"] = 139,

        // Symbols
        ["MINUS"] = 12, ["-"] = 12,
        ["EQUAL"] = 13, ["="] = 13,
        ["LEFTBRACE"] = 26, ["["] = 26,
        ["RIGHTBRACE"] = 27, ["]"] = 27,
        ["SEMICOLON"] = 39, [";"] = 39,
        ["APOSTROPHE"] = 40, ["'"] = 40,
        ["GRAVE"] = 41, ["`"] = 41,
        ["BACKSLASH"] = 43, ["\\"] = 43,
        ["COMMA"] = 51, [","] = 51,
        ["DOT"] = 52, ["."] = 52,
        ["SLASH"] = 53, ["/"] = 53,
        ["PLUS"] = 78, ["KPPLUS"] = 78,
        ["KPASTERISK"] = 55, ["KPMINUS"] = 74, ["KPDOT"] = 83, ["KPENTER"] = 96, ["KPSLASH"] = 98,
    };

    private static readonly HashSet<string> ModifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CTRL", "CONTROL", "LEFTCTRL", "RIGHTCTRL",
        "SHIFT", "LEFTSHIFT", "RIGHTSHIFT",
        "ALT", "LEFTALT", "RIGHTALT", "ALTGR",
        "WIN", "META", "SUPER", "LEFTMETA", "RIGHTMETA",
    };

    private static readonly Dictionary<ushort, string> Names = BuildNames();

    private static Dictionary<ushort, string> BuildNames()
    {
        var names = new Dictionary<ushort, string>();
        foreach ((string name, ushort code) in Codes)
            names.TryAdd(code, name);
        return names;
    }

    public static bool TryGetCode(string name, out ushort code) =>
        Codes.TryGetValue(name.Trim(), out code);

    /// <summary>Canonical name for a code, for logs.</summary>
    public static string Describe(ushort code) =>
        Names.TryGetValue(code, out string? name) ? $"{name} ({code})" : $"keycode {code}";

    public static bool IsModifier(string name) => ModifierNames.Contains(name.Trim());

    public static IReadOnlyCollection<ushort> AllCodes =>
        Codes.Values.Distinct().ToArray();

    /// <summary>
    /// Splits "Ctrl+Shift+A" into modifiers [LEFTCTRL, LEFTSHIFT] and keys [KEY_A].
    /// Unknown names are skipped.
    /// </summary>
    public static (List<ushort> Modifiers, List<ushort> Keys) Parse(string shortcut)
    {
        var modifiers = new List<ushort>();
        var keys = new List<ushort>();

        if (string.IsNullOrWhiteSpace(shortcut))
            return (modifiers, keys);

        foreach (string raw in shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            string part = raw.Trim();
            if (part.Length == 0 || !TryGetCode(part, out ushort code))
                continue;

            if (IsModifier(part))
                modifiers.Add(code);
            else
                keys.Add(code);
        }

        return (modifiers, keys);
    }
}
