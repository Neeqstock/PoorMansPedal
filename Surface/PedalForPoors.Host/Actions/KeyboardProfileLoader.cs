using System.IO;
using System.Text.Json;

namespace PedalForPoors.Host;

/// <summary>
/// Loads a keyboard profile from JSON, or returns the built-in drum-pad profile.
/// </summary>
public static class KeyboardProfileLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Built-in profile for the Phase 0 2x2 screen: kick/snare/hat/clap -> J/K/L/P.
    /// </summary>
    public static KeyboardProfile Default() => new()
    {
        Name = "drums",
        Regions =
        {
            ["kick"] = new ActionBinding { Shortcut = "J" },
            ["snare"] = new ActionBinding { Shortcut = "K" },
            ["hat"] = new ActionBinding { Shortcut = "L" },
            ["clap"] = new ActionBinding { Shortcut = "P" },
        },
    };

    /// <summary>
    /// Profile used when nothing is configured: keyboard-profile.json next to settings.json.
    /// </summary>
    public static string DefaultPath => Path.Combine(SettingsManager.SettingsFolder, "keyboard-profile.json");

    /// <summary>
    /// Resolves the profile: explicit path, then the configured path, then <see cref="DefaultPath"/>,
    /// then the built-in profile.
    /// </summary>
    public static KeyboardProfile Resolve(string? explicitPath, AppSettings settings)
    {
        string? path = ResolveExistingPath(explicitPath, settings);
        return path is null ? Default() : Load(path);
    }

    public static string? ResolveExistingPath(string? explicitPath, AppSettings settings) =>
        new[] { explicitPath, settings.KeyboardProfilePath, DefaultPath }
            .FirstOrDefault(candidate => !string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate));

    public static void Save(KeyboardProfile profile, string? path = null)
    {
        path = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        string temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public static KeyboardProfile Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return Default();

        try
        {
            string json = File.ReadAllText(path);
            KeyboardProfile? profile = JsonSerializer.Deserialize<KeyboardProfile>(json, Options);
            return profile is null || profile.Regions.Count == 0 ? Default() : profile;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading keyboard profile '{path}': {ex.Message}");
            return Default();
        }
    }
}
