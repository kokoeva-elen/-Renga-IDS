using System.Text.Json;

namespace RengaIdsChecker.Plugin;

/// <summary>Настройки пользователя: %APPDATA%\RengaIdsChecker\settings.json.</summary>
public sealed class Settings
{
    public string IdsPath { get; set; } = string.Empty;

    public string AttributeMappingPath { get; set; } = string.Empty;

    public string TypeMappingPath { get; set; } = string.Empty;

    public int Scope { get; set; }

    public bool StrictDataTypes { get; set; }

    public bool IgnoreCase { get; set; }

    public bool AutoShow { get; set; }

    public string ReportFolder { get; set; } = string.Empty;

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RengaIdsChecker", "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write("Settings.Load: " + ex.Message);
        }

        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Settings.Save: " + ex.Message);
        }
    }

    /// <summary>Папка IFCMap установленной Renga (рядом с Renga.exe).</summary>
    public static string DefaultIfcMapFolder()
    {
        var exe = Environment.ProcessPath;
        return exe is null ? string.Empty : Path.Combine(Path.GetDirectoryName(exe) ?? string.Empty, "IFCMap");
    }
}
