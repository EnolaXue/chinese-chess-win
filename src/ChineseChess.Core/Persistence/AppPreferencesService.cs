using System.Text;
using System.Text.Json;

namespace ChineseChess.Core.Persistence;

public sealed class AppPreferences
{
    public bool SoundEnabled { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public string? LastRunVersion { get; set; }
}

/// <summary>
/// Persists lightweight UI preferences separately from game saves (%APPDATA%\ChineseChess\settings.json)
/// so the game save format and existing Saves directory remain completely untouched.
/// </summary>
public sealed class AppPreferencesService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string SettingsPath { get; }

    public AppPreferencesService(string? customSettingsPath = null)
    {
        SettingsPath = string.IsNullOrWhiteSpace(customSettingsPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ChineseChess",
                "settings.json")
            : customSettingsPath;
    }

    public AppPreferences Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppPreferences();

            string json = File.ReadAllText(SettingsPath, Encoding.UTF8);
            AppPreferences? parsed = JsonSerializer.Deserialize<AppPreferences>(json, JsonOptions);
            return parsed ?? new AppPreferences();
        }
        catch
        {
            return new AppPreferences();
        }
    }

    public void Save(AppPreferences preferences)
    {
        string? dir = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tempPath = SettingsPath + ".tmp";
        string json = JsonSerializer.Serialize(preferences, JsonOptions);

        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
        {
            writer.Write(json);
            writer.Flush();
            fs.Flush(flushToDisk: true);
        }

        File.Move(tempPath, SettingsPath, overwrite: true);
    }
}
