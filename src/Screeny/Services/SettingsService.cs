using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Screeny.Models;

namespace Screeny.Services;

/// <summary>Чтение и атомарная запись settings.json.</summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string FilePath { get; }

    public SettingsService(string? filePath = null)
    {
        FilePath = filePath ?? AppPaths.SettingsFile;
    }

    public AppSettings Load()
    {
        AppSettings settings;
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath, Encoding.UTF8);
                settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? AppSettings.CreateDefault();
            }
            else
            {
                settings = AppSettings.CreateDefault();
            }
        }
        catch
        {
            settings = AppSettings.CreateDefault();
        }
        settings.BackgroundColors ??= [];
        settings.RecentColors ??= [];
        settings.Sanitize();
        return settings;
    }

    public void Save(AppSettings settings)
    {
        try
        {
            settings.Sanitize();
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // Настройки не критичны для работы: не роняем приложение из-за ошибки записи.
        }
    }
}
