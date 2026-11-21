using System.IO;
using System.Text.Json;

namespace PedalForPoors.Services
{
    /// <summary>
    /// Manages persistence of application settings using JSON serialization.
    /// </summary>
    public class SettingsManager
    {
        private static readonly string SettingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PedalForPoors");

        private static readonly string SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");

        /// <summary>
        /// Loads settings from the JSON file. If the file doesn't exist, returns default settings.
        /// </summary>
        public static Models.AppSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsFilePath))
                {
                    return new Models.AppSettings();
                }

                string json = File.ReadAllText(SettingsFilePath);
                var settings = JsonSerializer.Deserialize<Models.AppSettings>(json);
                return settings ?? new Models.AppSettings();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading settings: {ex.Message}");
                return new Models.AppSettings();
            }
        }

        /// <summary>
        /// Saves settings to the JSON file.
        /// </summary>
        public static void Save(Models.AppSettings settings)
        {
            try
            {
                // Ensure directory exists
                Directory.CreateDirectory(SettingsDirectory);

                var options = new JsonSerializerOptions
                {
                    WriteIndented = true
                };

                string json = JsonSerializer.Serialize(settings, options);
                File.WriteAllText(SettingsFilePath, json);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error saving settings: {ex.Message}");
            }
        }
    }
}
