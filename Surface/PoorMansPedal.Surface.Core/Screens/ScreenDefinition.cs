using System.Text.Json.Serialization;

namespace PoorMansPedal.Surface.Core.Screens;

/// <summary>
/// A screen is a background plus a list of hit-testable regions. Coordinates are normalized 0..1.
/// </summary>
public sealed class ScreenDefinition
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("rev")] public int Revision { get; set; }
    [JsonPropertyName("background")] public string Background { get; set; } = "#101014";
    [JsonPropertyName("backgroundTexture")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BackgroundTexture { get; set; }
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

    /// <summary>
    /// Optional PC-side action fired when the region is touched. Phones ignore this field.
    /// </summary>
    [JsonPropertyName("action")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ActionDefinition? Action { get; set; }
}

/// <summary>
/// What happens on the PC when a region is touched. <see cref="Type"/> is "keyboard" (uses
/// <see cref="Shortcut"/> and <see cref="Mode"/>, "tap" or "hold") or "midi" (note on at touch-down,
/// note off at release, using <see cref="Note"/>, <see cref="Channel"/> 1-16 and <see cref="Velocity"/>),
/// or "midiCc" (configurable Control Change values at press and/or release).
/// </summary>
public sealed class ActionDefinition
{
    [JsonPropertyName("type")] public string Type { get; set; } = "keyboard";
    [JsonPropertyName("shortcut")] public string Shortcut { get; set; } = string.Empty;
    [JsonPropertyName("mode")] public string Mode { get; set; } = "tap";
    [JsonPropertyName("when")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? When { get; set; }
    [JsonPropertyName("note")] public int Note { get; set; } = 60;
    [JsonPropertyName("channel")] public int Channel { get; set; } = 1;
    [JsonPropertyName("velocity")] public int Velocity { get; set; } = 100;
    [JsonPropertyName("controller")] public int Controller { get; set; }
    [JsonPropertyName("pressValue")] public int? PressValue { get; set; }
    [JsonPropertyName("releaseValue")] public int? ReleaseValue { get; set; }
}
