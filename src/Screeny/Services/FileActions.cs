using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Screeny.Services;

/// <summary>Открытие файлов/папок, форматирование размеров и безопасные имена результатов.</summary>
public static class FileActions
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static void OpenFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { }
    }

    public static void OpenUrl(string url)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    public static void RevealInExplorer(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe")
                {
                    UseShellExecute = true,
                    ArgumentList = { "/select,", path },
                });
            }
            else
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) OpenFolder(dir);
            }
        }
        catch { }
    }

    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = true,
                ArgumentList = { folder },
            });
        }
        catch { }
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} Б";
        if (bytes < 1024 * 1024) return $"{(bytes / 1024.0).ToString("0.#", Ru)} КБ";
        return $"{(bytes / (1024.0 * 1024.0)).ToString("0.##", Ru)} МБ";
    }

    public static string FormatDuration(double seconds)
    {
        if (seconds < 0.01) return "0 с";
        if (seconds < 60) return seconds.ToString(seconds < 10 ? "0.##" : "0.#", Ru) + " с";
        int total = (int)Math.Round(seconds);
        return $"{total / 60}:{total % 60:00}";
    }

    public static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "file";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) || c == '.' ? '_' : c).ToArray();
        var result = new string(chars).Trim('_', ' ');
        if (result.Length > 48) result = result[..48].TrimEnd('_', ' ');
        return result.Length == 0 ? "file" : result;
    }

    public static string BuildOutputPath(string folder, string baseName, string suffix = "")
    {
        try { Directory.CreateDirectory(folder); } catch { }
        string name = SanitizeFileName(baseName);
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        string candidate = Path.Combine(folder, $"{name}_{stamp}{suffix}.gif");
        int n = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(folder, $"{name}_{stamp}_{n}{suffix}.gif");
            n++;
        }
        return candidate;
    }

    public static string BuildRecordPath(string folder)
    {
        return BuildOutputPath(folder, "Screeny");
    }
}
