using System.Text.Json.Serialization;

namespace PedalForPoors.Surface.Core.Screens;

/// <summary>
/// A screen is a background plus a list of hit-testable regions. Coordinates are normalized 0..1.
/// </summary>
public sealed class ScreenDefinition
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("rev")] public int Revision { get; set; }
    [JsonPropertyName("background")] public string Background { get; set; } = "#101014";
    [JsonPropertyName("regions")] public List<RegionDefinition> Regions { get; set; } = [];

    /// <summary>
    /// Returns the topmost region containing the point, or null. Later regions win.
    /// </summary>
    public RegionDefinition? HitTest(double x, double y)
    {
        for (int i = Regions.Count - 1; i >= 0; i--)
        {
            if (Regions[i].Rect.Contains(x, y))
                return Regions[i];
        }

        return null;
    }
}

public sealed class RegionDefinition
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("rect")] public NormalizedRect Rect { get; set; }
    [JsonPropertyName("shape")] public string Shape { get; set; } = "rect";
    [JsonPropertyName("radius")] public double Radius { get; set; }
    [JsonPropertyName("color")] public string Color { get; set; } = "#2A2A35";
    [JsonPropertyName("pressedColor")] public string PressedColor { get; set; } = "#E05A2B";
    [JsonPropertyName("label")] public string? Label { get; set; }
    [JsonPropertyName("labelColor")] public string LabelColor { get; set; } = "#FFFFFF";
    [JsonPropertyName("labelSize")] public double LabelSize { get; set; } = 0.12;
}
