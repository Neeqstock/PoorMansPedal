using System.Text.Json.Serialization;

namespace PedalForPoors.Host;

/// <summary>
/// A named set of region-to-key mappings. One profile can describe a drum pad, a mixer, etc.
/// </summary>
public sealed class KeyboardProfile
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "default";

    [JsonPropertyName("regions")]
    public Dictionary<string, ActionBinding> Regions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("surfaceLayout")]
    public string SurfaceLayout { get; set; } = "four";

    [JsonPropertyName("surfaceRevision")]
    public int SurfaceRevision { get; set; } = 1;
}
