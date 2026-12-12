namespace PoorMansPedal.Host;

/// <summary>
/// Persisted application settings. Shared by the WPF host and the cross-platform daemon.
/// </summary>
public class AppSettings
{
    /// <summary>
    /// Gets or sets the UDP port for receiving legacy NITH sensor data.
    /// </summary>
    public int Port { get; set; } = 20103;

    /// <summary>
    /// Gets or sets the keyboard shortcut for Button 1 (e.g., "Ctrl+C").
    /// </summary>
    public string Button1Shortcut { get; set; } = "Ctrl+C";

    /// <summary>
    /// Gets or sets the keyboard shortcut for Button 2 (e.g., "Ctrl+V").
    /// </summary>
    public string Button2Shortcut { get; set; } = "Ctrl+V";

    /// <summary>
    /// Gets or sets the TCP port for the surface server.
    /// </summary>
    public int SurfacePort { get; set; } = 27300;

    /// <summary>
    /// Gets or sets the access code phones must present during the surface handshake.
    /// </summary>
    public string SurfaceAccessCode { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the path of the keyboard profile JSON. Empty uses keyboard-profile.json in the
    /// settings folder when present, otherwise the built-in drum-pad profile.
    /// </summary>
    public string KeyboardProfilePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the path of a screen definition JSON. Empty uses the built-in 2x2 pad.
    /// </summary>
    public string ScreenPath { get; set; } = string.Empty;
}
