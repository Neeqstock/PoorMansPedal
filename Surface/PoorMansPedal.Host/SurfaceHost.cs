using PoorMansPedal.Surface.Core.Screens;
using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Server;

namespace PoorMansPedal.Host;

/// <summary>
/// Owns the surface server and provides the default screen.
/// This type is UI-free and cross-platform so the WPF app and the console daemon can share it.
/// </summary>
public sealed class SurfaceHost : IAsyncDisposable
{
    private readonly SurfaceServer _server;

    /// <summary>
    /// Convenience constructor used by the WPF host: fixed discovery port, discovery and adb enabled.
    /// </summary>
    public SurfaceHost(int port, string? accessCode, Action<string> log)
        : this(new SurfaceServerOptions
        {
            Port = port,
            DiscoveryPort = 27301,
            ServerName = Environment.MachineName,
            AccessCode = string.IsNullOrWhiteSpace(accessCode) ? null : accessCode,
            EnableDiscovery = true,
            EnableAdbTunnel = true,
        }, log)
    {
    }

    /// <summary>
    /// Full constructor, for callers that want to control discovery, adb, and timeouts.
    /// </summary>
    public SurfaceHost(SurfaceServerOptions options, Action<string> log)
    {
        _server = new SurfaceServer(options, log);

        _server.SessionConnected += (_, session) => SessionConnected?.Invoke(session);
        _server.SessionDisconnected += (_, session) => SessionDisconnected?.Invoke(session);
        _server.SessionResized += (_, session) => SessionResized?.Invoke(session);
        _server.RegionTouched += (_, args) => RegionTouched?.Invoke(args);
        _server.TouchSampleReceived += (session, screen, sample) => TouchSampleReceived?.Invoke(session, screen, sample);
    }

    public event Action<SurfaceSession>? SessionConnected;
    public event Action<SurfaceSession>? SessionDisconnected;
    public event Action<SurfaceSession>? SessionResized;
    public event Action<SurfaceRegionEventArgs>? RegionTouched;
    public event Action<SurfaceSession, ScreenDefinition, TouchSample>? TouchSampleReceived;

    public IReadOnlyCollection<SurfaceSession> Sessions => _server.Sessions;

    public string? AccessCode => _server.AccessCode;

    /// <summary>
    /// Screen shown to phones. Set before <see cref="Start"/>; null uses <see cref="CreateDefaultScreen"/>.
    /// </summary>
    public ScreenDefinition? Screen { get; set; }

    public void Start()
    {
        _server.SetDefaultScreen(Screen ?? CreateDefaultScreen());
        _server.Start();
    }

    public Task UpdateDefaultScreenAsync(ScreenDefinition screen) =>
        _server.SetDefaultScreenAndBroadcastAsync(screen);

    public Task SetVibrationAsync(bool enabled) => _server.SetVibrationAsync(enabled);

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    /// <summary>
    /// The Phase 0 default screen, kept here so every host renders the same thing.
    /// </summary>
    public static ScreenDefinition CreateDefaultScreen() => new()
    {
        Id = "classic",
        Revision = 1,
        Background = "#B88D53",
        BackgroundTexture = "wood",
        Regions =
        [
            new RegionDefinition
            {
                Id = "kick",
                Rect = new NormalizedRect(0.03, 0.03, 0.455, 0.455),
                Shape = "rect",
                Color = "#0A0A0A",
                PressedColor = "#684728",
                Label = "1",
                LabelSize = 0.14,
            },
            new RegionDefinition
            {
                Id = "snare",
                Rect = new NormalizedRect(0.515, 0.03, 0.455, 0.455),
                Shape = "rect",
                Color = "#0A0A0A",
                PressedColor = "#684728",
                Label = "2",
                LabelSize = 0.14,
            },
            new RegionDefinition
            {
                Id = "hat",
                Rect = new NormalizedRect(0.03, 0.515, 0.455, 0.455),
                Shape = "rect",
                Color = "#0A0A0A",
                PressedColor = "#684728",
                Label = "3",
                LabelSize = 0.14,
            },
            new RegionDefinition
            {
                Id = "clap",
                Rect = new NormalizedRect(0.515, 0.515, 0.455, 0.455),
                Shape = "rect",
                Color = "#0A0A0A",
                PressedColor = "#684728",
                Label = "4",
                LabelSize = 0.14,
            },
        ],
    };
}
