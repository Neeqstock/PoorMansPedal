using System.IO;
using System.Text.Json;

namespace PoorMansPedal.Host;

/// <summary>
/// Manages persistence of application settings using JSON serialization.
/// Uses <see cref="Environment.SpecialFolder.ApplicationData"/> so it works on Windows and Linux
/// (%APPDATA% and $XDG_CONFIG_HOME/~/.config respectively).
/// </summary>
public class SettingsManager
{
    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PoorMansPedal");

    /// <summary>
    /// Gets the folder that holds settings.json and the default keyboard profile.
    /// </summary>
    public static string SettingsFolder => SettingsDirectory;

    private static readonly string SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");

    /// <summary>
    /// Loads settings from the JSON file. If the file doesn't exist, returns default settings.
    /// </summary>
    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(SettingsFilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json);
            return settings ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading settings: {ex.Message}");
            return new AppSettings();
        }
    }

    /// <summary>
    /// Saves settings to the JSON file.
    /// </summary>
    public static void Save(AppSettings settings)
    {
        try
        {
            SaveOrThrow(settings);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error saving settings: {ex.Message}");
        }
    }

    public static void SaveOrThrow(AppSettings settings)
    {
        Directory.CreateDirectory(SettingsDirectory);
        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(settings, options));
    }
}
