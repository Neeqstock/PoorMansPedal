using System;
using System.Collections.Generic;
using System.Linq;
using PoorMansPedal.Host;
using WindowsInput;
using WindowsInput.Native;

namespace PoorMansPedal.Services
{
    /// <summary>
    /// Emulates keyboard input using InputSimulatorPlus library.
    /// This provides reliable keyboard simulation across different Windows versions.
    /// </summary>
    public class KeyboardEmulator : IKeyboardBackend
    {
        private readonly InputSimulator _inputSimulator;
        private readonly HashSet<VirtualKeyCode> _held = new();
        private readonly object _heldLock = new();

        /// <summary>
        /// Initializes a new instance of the KeyboardEmulator.
        /// </summary>
        public KeyboardEmulator()
        {
            _inputSimulator = new InputSimulator();
        }

        public string Description => "Windows (InputSimulatorPlus/SendInput)";

        public bool IsAvailable => true;

        /// <summary>
        /// Interface entry point: same behaviour as <see cref="SimulateKeystroke"/>.
        /// </summary>
        public void SendShortcut(string shortcut) => SimulateKeystroke(shortcut);

        /// <summary>
        /// Presses every key of the shortcut and leaves them down. Modifiers go down first.
        /// </summary>
        public void ShortcutDown(string shortcut)
        {
            var keys = ParseShortcut(shortcut);
            if (keys.Count == 0)
                return;

            lock (_heldLock)
            {
                foreach (var key in keys.Where(IsModifierKey))
                {
                    _inputSimulator.Keyboard.KeyDown(key);
                    _held.Add(key);
                }

                foreach (var key in keys.Where(k => !IsModifierKey(k)))
                {
                    _inputSimulator.Keyboard.KeyDown(key);
                    _held.Add(key);
                }
            }
        }

        /// <summary>
        /// Releases every key of the shortcut. Regular keys go up before the modifiers.
        /// </summary>
        public void ShortcutUp(string shortcut)
        {
            var keys = ParseShortcut(shortcut);
            if (keys.Count == 0)
                return;

            lock (_heldLock)
            {
                for (int i = keys.Count - 1; i >= 0; i--)
                {
                    if (IsModifierKey(keys[i]))
                        continue;

                    _inputSimulator.Keyboard.KeyUp(keys[i]);
                    _held.Remove(keys[i]);
                }

                for (int i = keys.Count - 1; i >= 0; i--)
                {
                    if (!IsModifierKey(keys[i]))
                        continue;

                    _inputSimulator.Keyboard.KeyUp(keys[i]);
                    _held.Remove(keys[i]);
                }
            }
        }

        /// <summary>
        /// Releases anything still held so no key gets stuck on shutdown.
        /// </summary>
        public void ReleaseAll()
        {
            lock (_heldLock)
            {
                foreach (var key in _held.ToArray())
                {
                    try
                    {
                        _inputSimulator.Keyboard.KeyUp(key);
                    }
                    catch
                    {
                    }
                }

                _held.Clear();
            }
        }

        public void Dispose()
        {
            ReleaseAll();
        }

        /// <summary>
        /// Simulates a complete keystroke (press and release) for a shortcut.
        /// </summary>
        /// <param name="shortcut">The shortcut string (e.g., "Ctrl+C", "S", "1").</param>
        public void SimulateKeystroke(string shortcut)
        {
            if (string.IsNullOrWhiteSpace(shortcut))
            {
                Console.WriteLine("KeyboardEmulator: Empty shortcut provided");
                return;
            }

            try
            {
                var keys = ParseShortcut(shortcut);
                if (keys.Count == 0)
                {
                    Console.WriteLine($"KeyboardEmulator: Could not parse shortcut '{shortcut}'");
                    return;
                }

                // Separate modifiers from regular keys
                var modifiers = keys.Where(k => IsModifierKey(k)).ToList();
                var regularKeys = keys.Where(k => !IsModifierKey(k)).ToList();

                Console.WriteLine($"KeyboardEmulator: Simulating '{shortcut}' - Modifiers: {modifiers.Count}, Keys: {regularKeys.Count}");

                if (modifiers.Count > 0 && regularKeys.Count > 0)
                {
                    // Handle modified key combinations (e.g., Ctrl+C)
                    SimulateModifiedKeyStroke(modifiers, regularKeys);
                }
                else if (regularKeys.Count > 0)
                {
                    // Handle simple key press (e.g., "S", "1", "F5")
                    foreach (var key in regularKeys)
                    {
                        _inputSimulator.Keyboard.KeyPress(key);
                        Console.WriteLine($"KeyboardEmulator: Pressed key {key}");
                    }
                }
                else
                {
                    Console.WriteLine($"KeyboardEmulator: Only modifiers found in '{shortcut}', no action taken");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"KeyboardEmulator ERROR: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
            }
        }

        /// <summary>
        /// Simulates a modified keystroke (e.g., Ctrl+C, Alt+Tab).
        /// </summary>
        private void SimulateModifiedKeyStroke(List<VirtualKeyCode> modifiers, List<VirtualKeyCode> keys)
        {
            // Build the modified key stroke
            var keyboard = _inputSimulator.Keyboard;

            // Handle different modifier combinations
            if (modifiers.Count == 1)
            {
                var modifier = modifiers[0];
                foreach (var key in keys)
                {
                    keyboard.ModifiedKeyStroke(modifier, key);
                    Console.WriteLine($"KeyboardEmulator: Executed {modifier}+{key}");
                }
            }
            else if (modifiers.Count == 2)
            {
                var mod1 = modifiers[0];
                var mod2 = modifiers[1];
                foreach (var key in keys)
                {
                    keyboard.ModifiedKeyStroke(new[] { mod1, mod2 }, key);
                    Console.WriteLine($"KeyboardEmulator: Executed {mod1}+{mod2}+{key}");
                }
            }
            else if (modifiers.Count == 3)
            {
                var mod1 = modifiers[0];
                var mod2 = modifiers[1];
                var mod3 = modifiers[2];
                foreach (var key in keys)
                {
                    keyboard.ModifiedKeyStroke(new[] { mod1, mod2, mod3 }, key);
                    Console.WriteLine($"KeyboardEmulator: Executed {mod1}+{mod2}+{mod3}+{key}");
                }
            }
            else
            {
                // Fallback for more than 3 modifiers (rare)
                foreach (var key in keys)
                {
                    keyboard.ModifiedKeyStroke(modifiers.ToArray(), key);
                }
            }
        }

        /// <summary>
        /// Checks if a virtual key code is a modifier key.
        /// </summary>
        private bool IsModifierKey(VirtualKeyCode keyCode)
        {
            return keyCode == VirtualKeyCode.CONTROL ||
                   keyCode == VirtualKeyCode.LCONTROL ||
                   keyCode == VirtualKeyCode.RCONTROL ||
                   keyCode == VirtualKeyCode.SHIFT ||
                   keyCode == VirtualKeyCode.LSHIFT ||
                   keyCode == VirtualKeyCode.RSHIFT ||
                   keyCode == VirtualKeyCode.MENU ||
                   keyCode == VirtualKeyCode.LMENU ||
                   keyCode == VirtualKeyCode.RMENU ||
                   keyCode == VirtualKeyCode.LWIN ||
                   keyCode == VirtualKeyCode.RWIN;
        }

        /// <summary>
        /// Parses a shortcut string into a list of virtual key codes.
        /// </summary>
        private List<VirtualKeyCode> ParseShortcut(string shortcut)
        {
            var keys = new List<VirtualKeyCode>();
            var parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries);

            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (TryGetVirtualKeyCode(trimmed, out var keyCode))
                {
                    keys.Add(keyCode);
                }
                else
                {
                    Console.WriteLine($"KeyboardEmulator: Unknown key '{trimmed}' in shortcut '{shortcut}'");
                }
            }

            return keys;
        }

        /// <summary>
        /// Tries to get the virtual key code for a key name.
        /// </summary>
        public static bool SupportsShortcut(string shortcut)
        {
            var parts = shortcut.Split('+');
            return parts.Length > 0 && parts.All(part =>
                !string.IsNullOrWhiteSpace(part) && TryGetVirtualKeyCode(part.Trim(), out _));
        }

        private static bool TryGetVirtualKeyCode(string keyName, out VirtualKeyCode keyCode)
        {
            keyCode = VirtualKeyCode.NONAME;

            // Handle modifiers
            switch (keyName.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    keyCode = VirtualKeyCode.CONTROL;
                    return true;
                case "SHIFT":
                    keyCode = VirtualKeyCode.SHIFT;
                    return true;
                case "ALT":
                    keyCode = VirtualKeyCode.MENU;
                    return true;
                case "WIN":
                case "WINDOWS":
                    keyCode = VirtualKeyCode.LWIN;
                    return true;
            }

            // Handle special keys
            switch (keyName.ToUpperInvariant())
            {
                case "ENTER":
                case "RETURN":
                    keyCode = VirtualKeyCode.RETURN;
                    return true;
                case "TAB":
                    keyCode = VirtualKeyCode.TAB;
                    return true;
                case "ESC":
                case "ESCAPE":
                    keyCode = VirtualKeyCode.ESCAPE;
                    return true;
                case "SPACE":
                    keyCode = VirtualKeyCode.SPACE;
                    return true;
                case "BACKSPACE":
                case "BACK":
                    keyCode = VirtualKeyCode.BACK;
                    return true;
                case "DELETE":
                case "DEL":
                    keyCode = VirtualKeyCode.DELETE;
                    return true;
                case "INSERT":
                case "INS":
                    keyCode = VirtualKeyCode.INSERT;
                    return true;
                case "HOME":
                    keyCode = VirtualKeyCode.HOME;
                    return true;
                case "END":
                    keyCode = VirtualKeyCode.END;
                    return true;
                case "PAGEUP":
                case "PGUP":
                    keyCode = VirtualKeyCode.PRIOR;
                    return true;
                case "PAGEDOWN":
                case "PGDN":
                    keyCode = VirtualKeyCode.NEXT;
                    return true;
                case "LEFT":
                    keyCode = VirtualKeyCode.LEFT;
                    return true;
                case "UP":
                    keyCode = VirtualKeyCode.UP;
                    return true;
                case "RIGHT":
                    keyCode = VirtualKeyCode.RIGHT;
                    return true;
                case "DOWN":
                    keyCode = VirtualKeyCode.DOWN;
                    return true;
            }

            // Handle function keys (F1-F12)
            if (keyName.Length >= 2 && keyName[0] == 'F' && int.TryParse(keyName.Substring(1), out int fKeyNum))
            {
                if (fKeyNum >= 1 && fKeyNum <= 12)
                {
                    keyCode = VirtualKeyCode.F1 + (fKeyNum - 1);
                    return true;
                }
            }

            // Handle single characters (letters, numbers, symbols)
            if (keyName.Length == 1)
            {
                char c = keyName.ToUpperInvariant()[0];
                
                // Letters A-Z
                if (c >= 'A' && c <= 'Z')
                {
                    keyCode = VirtualKeyCode.VK_A + (c - 'A');
                    return true;
                }
                
                // Numbers 0-9
                if (c >= '0' && c <= '9')
                {
                    keyCode = VirtualKeyCode.VK_0 + (c - '0');
                    return true;
                }
            }

            return false;
        }
    }
}
