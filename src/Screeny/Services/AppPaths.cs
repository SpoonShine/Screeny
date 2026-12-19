using System.IO;

namespace Screeny.Services;

/// <summary>Единые пути данных приложения.</summary>
public static class AppPaths
{
    public static string DataDir { get; } = EnsureDir(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Screeny"));

    public static string TempDir { get; } = EnsureDir(Path.Combine(DataDir, "temp"));
    public static string LogsDir { get; } = EnsureDir(Path.Combine(DataDir, "logs"));
    public static string SettingsFile { get; } = Path.Combine(DataDir, "settings.json");
    public static string FfmpegLogFile { get; } = Path.Combine(LogsDir, "ffmpeg.log");
    public static string AppExePath { get; } = ResolveExePath();

    private static string EnsureDir(string dir)
    {
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }

    private static string ResolveExePath()
    {
        var path = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return path;
        var asm = System.Reflection.Assembly.GetEntryAssembly()?.Location;
        if (!string.IsNullOrEmpty(asm)) return asm;
        return "Screeny.exe";
    }

    public static string NewTempFile(string extension)
    {
        EnsureDir(TempDir);
        return Path.Combine(TempDir, $"scr_{Guid.NewGuid():N}{extension}");
    }

    public static void TryDelete(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
