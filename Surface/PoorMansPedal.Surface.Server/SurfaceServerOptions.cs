namespace PoorMansPedal.Surface.Server;

public sealed class SurfaceServerOptions
{
    public bool VibrateWhilePressed { get; set; }
    public int Port { get; set; } = 27300;
    public int DiscoveryPort { get; set; } = 27301;
    public string ServerName { get; set; } = Environment.MachineName;
    public string? AccessCode { get; set; }
    public bool EnableDiscovery { get; set; } = true;
    public bool EnableAdbTunnel { get; set; } = true;
    public string AdbPath { get; set; } = "adb";
    public int AdbPollIntervalMs { get; set; } = 2000;
    public int HandshakeTimeoutMs { get; set; } = 5000;
    public int LivenessTimeoutMs { get; set; } = 5000;
}
