namespace PedalForPoors.Host;

/// <summary>
/// No-op keyboard backend for headless environments and tests.
/// </summary>
public sealed class NullKeyboardBackend : IKeyboardBackend
{
    public string Description => "Null (no key injection)";
    public bool IsAvailable => false;

    public void SendShortcut(string shortcut) { }
    public void ShortcutDown(string shortcut) { }
    public void ShortcutUp(string shortcut) { }
    public void ReleaseAll() { }
    public void Dispose() { }
}
