using System.Text.Json.Serialization;

namespace PedalForPoors.Host;

/// <summary>
/// One region-to-action mapping. <see cref="Mode"/> is "tap" (default) or "hold".
/// </summary>
public sealed class ActionBinding
{
    [JsonPropertyName("shortcut")]
    public string Shortcut { get; set; } = string.Empty;

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "tap";

    [JsonIgnore]
    public bool IsHold => string.Equals(Mode, "hold", StringComparison.OrdinalIgnoreCase);
}
