using System.Text.Json.Serialization;
using PoorMansPedal.Surface.Core.Screens;

namespace PoorMansPedal.Surface.Core.Protocol;

public sealed class HelloMessage
{
    [JsonPropertyName("protocol")] public int Protocol { get; set; } = 1;
    [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = string.Empty;
    [JsonPropertyName("deviceName")] public string DeviceName { get; set; } = string.Empty;
    [JsonPropertyName("screenW")] public int ScreenWidth { get; set; }
    [JsonPropertyName("screenH")] public int ScreenHeight { get; set; }
    [JsonPropertyName("densityDpi")] public int DensityDpi { get; set; }
    [JsonPropertyName("transport")] public string Transport { get; set; } = "wifi";
    [JsonPropertyName("accessCode")] public string? AccessCode { get; set; }
    [JsonPropertyName("knownScreens")] public List<ScreenRevision>? KnownScreens { get; set; }
    [JsonPropertyName("appVersion")] public string AppVersion { get; set; } = string.Empty;
}

public sealed class ScreenRevision
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("rev")] public int Revision { get; set; }
}

public sealed class WelcomeMessage
{
    [JsonPropertyName("sessionId")] public string SessionId { get; set; } = string.Empty;
    [JsonPropertyName("serverName")] public string ServerName { get; set; } = string.Empty;
    [JsonPropertyName("protocol")] public int Protocol { get; set; } = 1;
    [JsonPropertyName("heartbeatMs")] public int HeartbeatMs { get; set; } = 1000;
    [JsonPropertyName("vibrateWhilePressed")] public bool VibrateWhilePressed { get; set; }
}

public sealed class ClientSettingsMessage
{
    [JsonPropertyName("vibrateWhilePressed")] public bool VibrateWhilePressed { get; set; }
}

public sealed class ScreenSetMessage
{
    [JsonPropertyName("screenId")] public string ScreenId { get; set; } = string.Empty;
    [JsonPropertyName("rev")] public int Revision { get; set; }
    [JsonPropertyName("definition")] public ScreenDefinition Definition { get; set; } = new();
}

public sealed class ScreenAckMessage
{
    [JsonPropertyName("screenId")] public string ScreenId { get; set; } = string.Empty;
    [JsonPropertyName("rev")] public int Revision { get; set; }
}

public sealed class ResizeMessage
{
    [JsonPropertyName("w")] public int Width { get; set; }
    [JsonPropertyName("h")] public int Height { get; set; }
    [JsonPropertyName("densityDpi")] public int DensityDpi { get; set; }
}

public sealed class ErrorMessage
{
    [JsonPropertyName("code")] public string Code { get; set; } = string.Empty;
    [JsonPropertyName("message")] public string Message { get; set; } = string.Empty;
}

public sealed class DiscoveryReply
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("ip")] public string Ip { get; set; } = string.Empty;
    [JsonPropertyName("port")] public int Port { get; set; }
    [JsonPropertyName("protocol")] public int Protocol { get; set; } = 1;
}
