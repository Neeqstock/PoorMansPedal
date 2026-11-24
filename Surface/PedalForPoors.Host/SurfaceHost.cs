using PedalForPoors.Surface.Core.Screens;
using PedalForPoors.Surface.Server;

namespace PedalForPoors.Services;

/// <summary>
/// Owns the surface server for the WPF host and provides the Phase 0 default screen.
/// </summary>
public sealed class SurfaceHost : IAsyncDisposable
{
    private readonly SurfaceServer _server;

    public SurfaceHost(int port, string? accessCode, Action<string> log)
    {
        _server = new SurfaceServer(new SurfaceServerOptions
        {
            Port = port,
            DiscoveryPort = 27301,
            ServerName = Environment.MachineName,
            AccessCode = string.IsNullOrWhiteSpace(accessCode) ? null : accessCode,
            EnableDiscovery = true,
            EnableAdbTunnel = true,
        }, log);

        _server.SessionConnected += (_, session) => SessionConnected?.Invoke(session);
        _server.SessionDisconnected += (_, session) => SessionDisconnected?.Invoke(session);
        _server.SessionResized += (_, session) => SessionResized?.Invoke(session);
        _server.RegionTouched += (_, args) => RegionTouched?.Invoke(args);
    }

    public event Action<SurfaceSession>? SessionConnected;
    public event Action<SurfaceSession>? SessionDisconnected;
    public event Action<SurfaceSession>? SessionResized;
    public event Action<SurfaceRegionEventArgs>? RegionTouched;

    public IReadOnlyCollection<SurfaceSession> Sessions => _server.Sessions;

    public void Start()
    {
        _server.SetDefaultScreen(CreateDefaultScreen());
        _server.Start();
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    private static ScreenDefinition CreateDefaultScreen() => new()
    {
        Id = "phase0",
        Revision = 1,
        Background = "#101014",
        Regions =
        [
            new RegionDefinition
            {
                Id = "kick",
                Rect = new NormalizedRect(0.03, 0.03, 0.455, 0.455),
                Shape = "rounded",
                Radius = 0.05,
                Color = "#2A2A35",
                PressedColor = "#E05A2B",
                Label = "KICK",
                LabelSize = 0.14,
            },
            new RegionDefinition
            {
                Id = "snare",
                Rect = new NormalizedRect(0.515, 0.03, 0.455, 0.455),
                Shape = "rounded",
                Radius = 0.05,
                Color = "#2A2A35",
                PressedColor = "#3BA7E0",
                Label = "SNARE",
                LabelSize = 0.14,
            },
            new RegionDefinition
            {
                Id = "hat",
                Rect = new NormalizedRect(0.03, 0.515, 0.455, 0.455),
                Shape = "rounded",
                Radius = 0.05,
                Color = "#2A2A35",
                PressedColor = "#E0C23B",
                Label = "HAT",
                LabelSize = 0.14,
            },
            new RegionDefinition
            {
                Id = "clap",
                Rect = new NormalizedRect(0.515, 0.515, 0.455, 0.455),
                Shape = "rounded",
                Radius = 0.05,
                Color = "#2A2A35",
                PressedColor = "#8E5AE0",
                Label = "CLAP",
                LabelSize = 0.14,
            },
        ],
    };
}
