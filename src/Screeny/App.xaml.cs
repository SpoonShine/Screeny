using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Screeny.Models;
using Screeny.Services;

namespace Screeny;

public partial class App : Application
{
    private const string MutexName = @"Local\ScreenyGifStudio";
    private const string ShowEventName = @"Local\ScreenyGifStudio_Show";

    private Mutex? _mutex;
    private bool _ownsMutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _listenerCts;
    private DispatcherTimer? _saveTimer;

    public static AppSettings Settings { get; private set; } = AppSettings.CreateDefault();
    public static SettingsService SettingsStore { get; private set; } = new();
    public static FfmpegService Ffmpeg { get; private set; } = new();
    public static GifEncoderService Encoder { get; private set; } = null!;
    public static StartupService StartupManager { get; private set; } = new();
    public static DiscordPresenceService Discord { get; private set; } = null!;
    public static TrayService? Tray { get; private set; }
    public static MainWindow? Shell { get; private set; }
    public static string? OpenOnStartupPath { get; private set; }

    public static event EventHandler? SettingsChanged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out bool isNew);
        _ownsMutex = isNew;
        if (!isNew)
        {
            try
            {
                using var show = EventWaitHandle.OpenExisting(ShowEventName);
                show.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        SettingsStore = new SettingsService();
        Settings = SettingsStore.Load();
        ThemeManager.Apply(Settings);

        Ffmpeg = new FfmpegService();
        Encoder = new GifEncoderService(Ffmpeg);
        StartupManager = new StartupService();
        // Держим автозапуск актуальным, если exe перенесли.
        StartupManager.Sync(Settings.RunAtStartup);

        Discord = new DiscordPresenceService();
        Discord.Update(Settings, new DiscordPresenceContext(
            Page: DiscordAppPage.Record,
            AppStartUnix: DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        Discord.Start();

        Tray = new TrayService();
        Shell = new MainWindow();
        Tray.OpenRequested += (_, _) => Shell?.ShowFromTray();
        Tray.SettingsRequested += (_, _) => Shell?.OpenSettingsFromTray();
        Tray.RecordRequested += (_, _) => Shell?.StartRecordFromTray();
        Tray.StopRequested += (_, _) => Shell?.StopRecordingFromTray();
        Tray.ExitRequested += (_, _) => Shell?.ExitFromTray();

        // Поддержка открытия файла из проводника / командной строки: Screeny.exe --open file.gif
        string? openPath = null;
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i].Equals("--open", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                openPath = e.Args[++i];
                break;
            }
        }
        if (openPath == null)
        {
            foreach (var arg in e.Args)
            {
                if (arg.StartsWith("--", StringComparison.Ordinal)) continue;
                if (File.Exists(arg)) { openPath = arg; break; }
            }
        }
        if (!string.IsNullOrWhiteSpace(openPath) && File.Exists(openPath))
            OpenOnStartupPath = Path.GetFullPath(openPath);

        bool startHidden = OpenOnStartupPath == null &&
                           e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase) ||
                                           a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (startHidden)
        {
            Shell.PrepareTrayOnly();
        }
        else
        {
            Shell.Show();
        }

        StartSingleInstanceListener();
    }

    private void StartSingleInstanceListener()
    {
        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            _listenerCts = new CancellationTokenSource();
            var token = _listenerCts.Token;
            var thread = new Thread(() =>
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        if (_showEvent.WaitOne(400))
                            Dispatcher.BeginInvoke(() => Shell?.ShowFromTray());
                    }
                    catch
                    {
                        break;
                    }
                }
            })
            {
                IsBackground = true,
                Name = "Screeny single-instance listener",
            };
            thread.Start();
        }
        catch { }
    }

    /// <summary>Помечает настройки изменёнными: тема применяется сразу, запись — с небольшой задержкой.</summary>
    public static void NotifySettingsChanged(bool applyTheme)
    {
        if (applyTheme) ThemeManager.Apply(Settings);
        SyncDiscord();
        SettingsChanged?.Invoke(null, EventArgs.Empty);
        ScheduleSave();
    }

    /// <summary>Передаёт Discord-сервису актуальные настройки и контекст текущего экрана.</summary>
    public static void SyncDiscord()
    {
        try
        {
            if (Discord == null) return;
            Discord.Update(Settings, Shell?.DiscordContext ?? new DiscordPresenceContext(
                AppStartUnix: Shell?.AppStartUnix ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        }
        catch { }
    }

    public static void ScheduleSave()
    {
        var app = Current as App;
        if (app == null) return;
        if (app._saveTimer == null)
        {
            app._saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            app._saveTimer.Tick += (_, _) =>
            {
                app._saveTimer?.Stop();
                SaveSettingsNow();
            };
        }
        app._saveTimer.Stop();
        app._saveTimer.Start();
    }

    public static void SaveSettingsNow()
    {
        try
        {
            (Current as App)?._saveTimer?.Stop();
            SettingsStore.Save(Settings);
        }
        catch { }
    }

    public static void ResetSettings()
    {
        Settings = AppSettings.CreateDefault();
        Settings.Sanitize();
        StartupManager.Sync(false);
        NotifySettingsChanged(true);
    }

    public void ShowShellFromOtherInstance()
    {
        Shell?.ShowFromTray();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            SaveSettingsNow();
            try { Discord?.Stop(); } catch { }
            try { Tray?.Dispose(); } catch { }
            Tray = null;
            _listenerCts?.Cancel();
            _showEvent?.Dispose();
            _showEvent = null;
            if (_ownsMutex)
            {
                try { _mutex?.ReleaseMutex(); } catch { }
            }
            _mutex?.Dispose();
            _mutex = null;
        }
        catch { }
        base.OnExit(e);
    }
}
