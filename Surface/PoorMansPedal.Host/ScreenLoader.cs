using System.IO;
using System.Text.Json;
using PoorMansPedal.Surface.Core.Screens;

namespace PoorMansPedal.Host;

/// <summary>
/// Loads a screen definition (regions, colors, and optional per-region actions) from JSON.
/// </summary>
public static class ScreenLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Returns null when the path is empty, missing, or the file is not a valid screen.
    /// </summary>
    public static ScreenDefinition? Load(string? path, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            ScreenDefinition? screen = JsonSerializer.Deserialize<ScreenDefinition>(File.ReadAllText(path), Options);

            if (screen is null || string.IsNullOrWhiteSpace(screen.Id) || screen.Regions.Count == 0)
            {
                log($"Screen '{path}' needs an id and at least one region; using the default screen.");
                return null;
            }

            return screen;
        }
        catch (Exception ex)
        {
            log($"Could not load screen '{path}': {ex.Message}; using the default screen.");
            return null;
        }
    }
}
