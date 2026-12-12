namespace PoorMansPedal.Host;

/// <summary>
/// Logs the key events it would send without injecting anything.
/// Useful for testing and for machines where /dev/uinput is not accessible.
/// </summary>
public sealed class DryRunKeyboardBackend : IKeyboardBackend
{
    private readonly Action<string> _log;

    public DryRunKeyboardBackend(Action<string> log)
    {
        _log = log;
    }

    public string Description => "Dry run (logs key events, no injection)";
    public bool IsAvailable => true;

    public void SendShortcut(string shortcut)
    {
        var (modifiers, keys) = KeyMap.Parse(shortcut);
        if (keys.Count == 0)
        {
            _log($"[keyboard] no key parsed from '{shortcut}'");
            return;
        }

        ShortcutDown(shortcut);
        ShortcutUp(shortcut);
    }

    public void ShortcutDown(string shortcut)
    {
        var (modifiers, keys) = KeyMap.Parse(shortcut);
        foreach (ushort modifier in modifiers)
            _log($"[keyboard] {KeyMap.Describe(modifier)} down");
        foreach (ushort key in keys)
            _log($"[keyboard] {KeyMap.Describe(key)} down");
    }

    public void ShortcutUp(string shortcut)
    {
        var (modifiers, keys) = KeyMap.Parse(shortcut);
        for (int i = keys.Count - 1; i >= 0; i--)
            _log($"[keyboard] {KeyMap.Describe(keys[i])} up");
        for (int i = modifiers.Count - 1; i >= 0; i--)
            _log($"[keyboard] {KeyMap.Describe(modifiers[i])} up");
    }

    public void ReleaseAll() { }

    public void Dispose() { }
}
