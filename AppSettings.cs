using System;
using System.IO;
using System.Text.Json;

namespace DCSInputSanitizerGUI;

/// <summary>
/// User settings, stored in %AppData%\DCSInputSanitizer\settings.json
/// (not next to the .exe, so they survive updates and work from any folder).
/// </summary>
public class AppSettings
{
    /// <summary>Folder for backups; null = next to the DCS Input folder.</summary>
    public string? BackupFolder { get; set; }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DCSInputSanitizer", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception)
        {
            // unreadable settings: start with defaults
        }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
