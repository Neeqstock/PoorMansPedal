namespace PoorMansPedal.Host;

/// <summary>
/// Platform-agnostic keyboard backend. Implementations provide the actual key injection.
/// </summary>
public interface IKeyboardBackend : IDisposable
{
    /// <summary>Human-readable description for logs.</summary>
    string Description { get; }

    /// <summary>True when the backend can actually inject keys.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Sends a complete keystroke (down + up) for a shortcut such as "Ctrl+C" or "J".
    /// The key-down goes out immediately; the key-up is scheduled off the caller's thread.
    /// </summary>
    void SendShortcut(string shortcut);

    /// <summary>
    /// Presses a shortcut and leaves it held until <see cref="ShortcutUp"/> is called.
    /// Used by "hold" bindings.
    /// </summary>
    void ShortcutDown(string shortcut);

    /// <summary>Releases a shortcut previously pressed with <see cref="ShortcutDown"/>.</summary>
    void ShortcutUp(string shortcut);

    /// <summary>
    /// Releases every key this backend still holds. Called on shutdown so no note gets stuck.
    /// </summary>
    void ReleaseAll();
}
