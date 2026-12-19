using System.IO;
using Microsoft.Win32;

namespace Screeny.Services;

/// <summary>Автозапуск через HKCU\Software\Microsoft\Windows\CurrentVersion\Run.</summary>
public sealed class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Screeny";

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(ValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch
        {
            return false;
        }
    }

    public bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (key == null) return false;
            if (!enabled)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return true;
            }
            var command = BuildCommand();
            if (command == null) return false;
            key.SetValue(ValueName, command, RegistryValueKind.String);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Синхронизирует запись реестра с настройкой (например, если exe перенесли).</summary>
    public void Sync(bool enabled)
    {
        try { SetEnabled(enabled); } catch { }
    }

    public static string? BuildCommand()
    {
        var exe = AppPaths.AppExePath;
        if (string.IsNullOrEmpty(exe)) return null;
        if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return $"\"{exe}\" --tray";
        if (File.Exists(exe))
            return $"\"dotnet\" \"{exe}\" --tray";
        return $"\"{exe}\" --tray";
    }
}
