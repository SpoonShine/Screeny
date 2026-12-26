using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Screeny.Controls;
using Screeny.Models;
using Screeny.Services;

namespace Screeny;

public partial class MainWindow : Window
{
    private enum Page { Record, Convert, Text, Settings }
    private enum ShellState { Idle, Recording, Processing }

    private const int HotkeyId = 1;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint VK_F9 = 0x78;
    private const int WM_HOTKEY = 0x0312;
    private const int WM_GETMINMAXINFO = 0x0024;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public NativePoint ptReserved;
        public NativePoint ptMaxSize;
        public NativePoint ptMaxPosition;
        public NativePoint ptMinTrackSize;
        public NativePoint ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    private Page _page = Page.Record;
    private ShellState _state = ShellState.Idle;
    private bool _navSuppress;
    private bool _hotkeyRegistered;
    private HwndSource? _hwndSource;
    private bool _allowClose;
    private bool _exitWhenDone;
    private bool _selectionOpen;
    private bool _stopInProgress;
    private bool _trayHintShown;
    private bool _resultOpen;
    private readonly long _appStartUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private long _recordingStartUnix;
    private long _processingStartUnix;

    public long AppStartUnix => _appStartUnix;

    public DiscordPresenceContext DiscordContext => new(
        Page: _page switch
        {
            Page.Convert => DiscordAppPage.Convert,
            Page.Text => DiscordAppPage.Text,
            Page.Settings => DiscordAppPage.Settings,
            _ => DiscordAppPage.Record,
        },
        IsSelecting: _selectionOpen,
        IsRecording: _state == ShellState.Recording,
        IsProcessing: _state == ShellState.Processing,
        IsResultOpen: _resultOpen,
        RecordingStartUnix: _recordingStartUnix,
        ProcessingStartUnix: _processingStartUnix,
        AppStartUnix: _appStartUnix);

    private RecordingSession? _session;
    private RecordingHud? _hud;
    private CaptureRegion _region;
    private readonly Stopwatch _recordClock = new();
    private DispatcherTimer? _recordTimer;
    private DispatcherTimer? _toastTimer;

    public MainWindow()
    {
        InitializeComponent();
        RecordPage.StartRequested += async (_, _) => await BeginRecordFlowAsync();
        RecordPage.SettingsRequested += (_, _) => Navigate(Page.Settings);
        RecordPage.StopRequested += async (_, _) => await StopRecordingAsync();
        ConvertPage.SettingsRequested += (_, _) => Navigate(Page.Settings);
        TextPage.SettingsRequested += (_, _) => Navigate(Page.Settings);
        ResultLayer.Closed += OnResultClosed;

        App.SettingsChanged += (_, _) => RefreshSidebar();
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        SizeChanged += (_, _) => UpdateWindowClip();
        StateChanged += OnWindowStateChanged;
        Closing += OnClosing;
        Closed += OnClosed;
        PreviewKeyDown += OnShellPreviewKeyDown;

        RefreshSidebar();
        SelectNav(Page.Record);
    }

    // ══════════════════════════ Старт / окно ══════════════════════════

    public void PrepareTrayOnly()
    {
        ShowInTaskbar = false;
        // Окно не показываем: Screeny живёт в трее до первого открытия.
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateWindowClip();
        RefreshSidebar();
        if (!App.Ffmpeg.IsAvailable) App.Ffmpeg.Locate();
        if (App.Ffmpeg.IsAvailable) RefreshSidebar();
        if (!string.IsNullOrEmpty(App.OpenOnStartupPath) && File.Exists(App.OpenOnStartupPath))
        {
            string path = App.OpenOnStartupPath;
            _ = OpenExternalFileAsync(path);
        }
        RefreshDiscordPresence();
    }

    private void RefreshDiscordPresence()
    {
        App.SyncDiscord();
    }

    private async Task OpenExternalFileAsync(string path)
    {
        try
        {
            if (path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
            {
                Navigate(Page.Text);
                await TextPage.LoadGifAsync(path);
            }
            else
            {
                Navigate(Page.Convert);
                await ConvertPage.LoadFileAsync(path);
            }
        }
        catch (Exception ex)
        {
            ShowToast("Не удалось открыть файл: " + ex.Message, true);
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
        }
        catch { }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            _ = StopRecordingAsync();
        }
        else if (msg == WM_GETMINMAXINFO)
        {
            // Разворачиваем окно в рабочую область монитора, не залезая под панель задач.
            try
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(monitor, ref info))
                {
                    mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
                    mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
                    mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
                    mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
                    Marshal.StructureToPtr(mmi, lParam, true);
                }
            }
            catch { }
            handled = true;
            return IntPtr.Zero;
        }
        return IntPtr.Zero;
    }

    private void UpdateWindowClip()
    {
        if (WindowRoot == null) return;
        double radius = WindowState == WindowState.Maximized ? 0 : 20;
        WindowRoot.CornerRadius = new CornerRadius(radius);
        WindowRoot.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, WindowRoot.ActualWidth), Math.Max(0, WindowRoot.ActualHeight)), radius, radius);
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        UpdateWindowClip();
        bool max = WindowState == WindowState.Maximized;
        if (MaximizeIcon != null)
        {
            MaximizeIcon.Data = Geometry.Parse(max ? "M7,4 H19 V16 M4,8 H16 V20 H4 Z" : "M5,4 H19 V18 H5 Z");
            MaximizeButton.ToolTip = max ? "Восстановить" : "Развернуть";
        }
        if (WindowState == WindowState.Minimized && App.Settings.TrayOnClose && !_selectionOpen)
            HideToTray();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (WindowState == WindowState.Maximized)
        {
            // Перетаскивание из развёрнутого состояния: восстанавливаем окно.
            var pos = e.GetPosition(this);
            WindowState = WindowState.Normal;
            Left = Math.Max(0, Left + pos.X - Width / 2);
            Top = Math.Max(0, Top + pos.Y - 16);
        }
        try { DragMove(); } catch { }
        e.Handled = true;
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Settings.TrayOnClose) HideToTray();
        else WindowState = WindowState.Minimized;
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void HideToTrayButton_Click(object sender, RoutedEventArgs e) => HideToTray();

    public void HideToTray()
    {
        if (_selectionOpen) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Hide();
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            App.Tray?.ShowBalloon("Screeny свёрнут в трей", "Нажмите на иконку в трее, чтобы открыть окно. Запись продолжится в фоне.");
        }
    }

    public void ShowFromTray()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ShowFromTray);
            return;
        }
        if (_selectionOpen) return;
        if (!IsVisible)
        {
            ShowInTaskbar = true;
            Show();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ShowInTaskbar = true;
        Activate();
        try
        {
            Topmost = true;
            Topmost = false;
        }
        catch { }
        Focus();
        if (_state == ShellState.Recording) Navigate(Page.Record);
        RefreshSidebar();
    }

    public void OpenSettingsFromTray()
    {
        ShowFromTray();
        Navigate(Page.Settings);
    }

    public void StartRecordFromTray()
    {
        if (_state != ShellState.Idle || _selectionOpen)
        {
            ShowFromTray();
            return;
        }
        _ = BeginRecordFlowAsync();
    }

    public void StopRecordingFromTray()
    {
        _ = StopRecordingAsync();
    }

    public void ExitFromTray()
    {
        if (_selectionOpen)
        {
            _exitWhenDone = true;
            return;
        }
        if (_state != ShellState.Idle)
        {
            _exitWhenDone = true;
            if (_state == ShellState.Recording) _ = StopRecordingAsync();
            return;
        }
        ExitNow();
    }

    private void ExitNow()
    {
        _allowClose = true;
        _exitWhenDone = false;
        try { if (ResultLayer.Visibility == Visibility.Visible) ResultLayer.CloseOverlay(); } catch { }
        try { Close(); } catch { }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;

        if (_selectionOpen)
        {
            e.Cancel = true;
            return;
        }

        if (_state != ShellState.Idle)
        {
            e.Cancel = true;
            if (App.Settings.TrayOnClose && _state == ShellState.Recording)
            {
                HideToTray();
                return;
            }
            if (App.Settings.TrayOnClose && _state == ShellState.Processing)
            {
                HideToTray();
                return;
            }
            // Трей выключен: аккуратно завершаем запись/кодирование и выходим.
            _exitWhenDone = true;
            if (_state == ShellState.Recording) _ = StopRecordingAsync();
            return;
        }

        if (App.Settings.TrayOnClose && !_exitWhenDone)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        _allowClose = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try
        {
            UnregisterStopHotkey();
            _recordTimer?.Stop();
            CloseHud();
            if (_session != null)
            {
                _session.UnexpectedExit -= OnUnexpectedRecordingExit;
                _session.Dispose();
                _session = null;
            }
            _hwndSource?.RemoveHook(WndProc);
        }
        catch { }
        App.SaveSettingsNow();
        Application.Current?.Shutdown();
    }

    private void OnShellPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ResultLayer.Visibility == Visibility.Visible)
        {
            ResultLayer.CloseOverlay();
            e.Handled = true;
        }
    }

    // ══════════════════════════ Навигация ══════════════════════════

    private void SelectNav(Page page)
    {
        _navSuppress = true;
        NavRecord.IsChecked = page == Page.Record;
        NavConvert.IsChecked = page == Page.Convert;
        NavText.IsChecked = page == Page.Text;
        NavSettings.IsChecked = page == Page.Settings;
        _navSuppress = false;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_navSuppress || !IsInitialized) return;
        if (sender is RadioButton rb && rb.Tag is string tag && Enum.TryParse<Page>(tag, out var page))
            Navigate(page);
    }

    private void TopSettingsButton_Click(object sender, RoutedEventArgs e) => Navigate(Page.Settings);

    private void Navigate(Page page)
    {
        if (page == _page && PageTitle.Text.Length > 0)
        {
            SelectNav(page);
            return;
        }
        _page = page;
        SelectNav(page);
        if (ResultLayer.Visibility == Visibility.Visible) ResultLayer.CloseOverlay();

        RecordPage.Visibility = page == Page.Record ? Visibility.Visible : Visibility.Collapsed;
        ConvertPage.Visibility = page == Page.Convert ? Visibility.Visible : Visibility.Collapsed;
        TextPage.Visibility = page == Page.Text ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == Page.Settings ? Visibility.Visible : Visibility.Collapsed;

        switch (page)
        {
            case Page.Record:
                PageTitle.Text = "Запись области";
                PageSubtitle.Text = "Выделите любой участок экрана — Screeny сохранит его как анимированный GIF.";
                RecordPage.RefreshSummary();
                break;
            case Page.Convert:
                PageTitle.Text = "Картинка → GIF";
                PageSubtitle.Text = "Превратите PNG, JPG, WebP, AVIF и десятки других форматов в аккуратный статичный GIF.";
                ConvertPage.OnActivated();
                break;
            case Page.Text:
                PageTitle.Text = "Текст на GIF";
                PageSubtitle.Text = "Добавьте подпись на каждый кадр и выберите её положение визуальными пресетами.";
                TextPage.OnActivated();
                break;
            case Page.Settings:
                PageTitle.Text = "Настройки";
                PageSubtitle.Text = "Фон, качество записи, Discord Rich Presence и поведение Screeny — всё в одном месте.";
                SettingsPage.OnActivated();
                break;
        }
        RefreshDiscordPresence();
    }

    // ══════════════════════════ Сайдбар / тосты ══════════════════════════

    public void RefreshSidebar()
    {
        if (!IsInitialized) return;
        var s = App.Settings;
        bool ok = App.Ffmpeg.IsAvailable;
        FfmpegText.Text = ok ? "FFmpeg готов" : "FFmpeg не найден";
        FfmpegDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ok ? "SuccessBrush" : "DangerBrush");
        SidebarSummary.Text = $"{s.Fps} FPS · {Presets.Quality(s.Quality).Name} · {(s.MaxFileSizeMb > 0 ? $"до {s.MaxFileSizeMb} МБ" : "без лимита")}";
        FfmpegBanner.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        HideToTrayButton.IsEnabled = _state != ShellState.Recording;
    }

    public void ShowToast(string message, bool error = false)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ShowToast(message, error));
            return;
        }
        ToastText.Text = message;
        ToastDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, error ? "DangerBrush" : "SuccessBrush");
        Toast.Visibility = Visibility.Visible;
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(error ? 5 : 3) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            Toast.Visibility = Visibility.Collapsed;
        };
        _toastTimer.Start();
    }

    private void RetryFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        App.Ffmpeg.Locate();
        RefreshSidebar();
        App.NotifySettingsChanged(false);
        ShowToast(App.Ffmpeg.IsAvailable ? "FFmpeg найден — можно записывать и конвертировать" : "ffmpeg.exe всё ещё не найден рядом с приложением", error: !App.Ffmpeg.IsAvailable);
    }

    // ══════════════════════════ Запись области ══════════════════════════

    private async Task BeginRecordFlowAsync()
    {
        if (_state != ShellState.Idle || _selectionOpen) return;
        if (!App.Ffmpeg.IsAvailable)
        {
            ShowFromTray();
            MessageWindow.Show(IsVisible ? this : null, "FFmpeg не найден",
                "Для записи и сборки GIF нужен ffmpeg.exe. Положите его в папку рядом с Screeny.exe и нажмите «Проверить снова».");
            return;
        }

        var s = App.Settings;
        _selectionOpen = true;
        RefreshDiscordPresence();
        if (IsVisible) Hide();
        await Task.Delay(150);

        CaptureRegion? region = null;
        try
        {
            using var form = new SelectionForm(s.CountdownSeconds, ThemeManager.Accent);
            form.ShowDialog();
            region = form.Result;
        }
        catch (Exception ex)
        {
            _selectionOpen = false;
            RefreshDiscordPresence();
            ShowFromTray();
            MessageWindow.Show(IsVisible ? this : null, "Не удалось открыть выбор области", ex.Message);
            return;
        }
        _selectionOpen = false;
        RefreshDiscordPresence();

        if (region == null)
        {
            if (_exitWhenDone) { ExitNow(); return; }
            ShowFromTray();
            return;
        }

        if (_exitWhenDone) { ExitNow(); return; }
        await Task.Delay(140);

        var session = RecordingSession.Start(region.Value, App.Settings, App.Ffmpeg, out var error);
        if (session == null)
        {
            ShowFromTray();
            Navigate(Page.Record);
            RecordPage.ShowIdle();
            RefreshDiscordPresence();
            MessageWindow.Show(this, "Не удалось начать запись", error ?? "Проверьте, что область не перекрыта защищённым окном, и попробуйте снова.", AppPaths.FfmpegLogFile);
            return;
        }

        _session = session;
        _region = session.Region;
        _state = ShellState.Recording;
        _stopInProgress = false;
        _recordingStartUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _recordClock.Restart();
        RefreshDiscordPresence();
        session.UnexpectedExit += OnUnexpectedRecordingExit;

        RecordPage.ShowRecording(_region);
        RecordPage.UpdateRecording(TimeSpan.Zero);
        RegisterStopHotkey();

        App.Tray?.SetRecording(true, _region);
        App.Tray?.ShowBalloon("Запись началась",
            $"Область {_region.Width} × {_region.Height} · {App.Settings.Fps} FPS. Остановить: Ctrl + Shift + F9, кнопка на панели или в трее.");

        _recordTimer?.Stop();
        _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _recordTimer.Tick += (_, _) =>
        {
            var elapsed = _recordClock.Elapsed;
            RecordPage.UpdateRecording(elapsed);
            _hud?.SetElapsed(elapsed);
        };
        _recordTimer.Start();

        // Плавающая панель — только если для неё есть место вне записываемой области.
        try
        {
            var hud = new RecordingHud(_region);
            hud.StopRequested += async (_, _) => await StopRecordingAsync();
            if (hud.ShowAndPlace(_region))
                _hud = hud;
            else
                hud.Close();
        }
        catch
        {
            _hud = null;
        }

        if (IsVisible) Hide();
        RefreshSidebar();
    }

    private void CloseHud()
    {
        try { _hud?.CloseHud(); } catch { }
        _hud = null;
    }

    private void StopRecordTimer()
    {
        _recordTimer?.Stop();
        _recordTimer = null;
        _recordClock.Stop();
    }

    private void OnUnexpectedRecordingExit(object? sender, RecordingEndedEventArgs e)
    {
        Dispatcher.BeginInvoke(async () => await HandleUnexpectedRecordingExitAsync(e));
    }

    private async Task HandleUnexpectedRecordingExitAsync(RecordingEndedEventArgs e)
    {
        if (_state != ShellState.Recording || _session == null) return;
        if (_session.StopRequested) return;
        StopRecordTimer();
        CloseHud();
        UnregisterStopHotkey();
        App.Tray?.SetRecording(false);

        var session = _session;
        _session = null;
        session.UnexpectedExit -= OnUnexpectedRecordingExit;
        session.Dispose();
        AppPaths.TryDelete(e.IntermediatePath);
        _state = ShellState.Idle;
        _stopInProgress = false;
        _recordingStartUnix = 0;
        _processingStartUnix = 0;
        RefreshDiscordPresence();
        RefreshSidebar();

        if (_exitWhenDone) { ExitNow(); return; }
        ShowFromTray();
        Navigate(Page.Record);
        RecordPage.ShowIdle();
        string detail = string.IsNullOrWhiteSpace(e.StdErr) ? "FFmpeg завершился неожиданно." : FirstLine(e.StdErr);
        MessageWindow.Show(this, "Запись прервалась", "Не удалось сохранить запись: " + detail + " Попробуйте выбрать область поменьше или проверьте лог FFmpeg.", e.LogPath);
        await Task.CompletedTask;
    }

    private async Task StopRecordingAsync()
    {
        if (_state != ShellState.Recording || _session == null || _stopInProgress) return;
        _stopInProgress = true;
        StopRecordTimer();
        CloseHud();
        UnregisterStopHotkey();
        App.Tray?.SetRecording(false);
        RecordPage.UpdateRecording(_recordClock.Elapsed);

        var session = _session;
        session.UnexpectedExit -= OnUnexpectedRecordingExit;
        RecordingStopResult stop;
        try
        {
            stop = await session.StopAsync();
        }
        catch (Exception ex)
        {
            stop = new RecordingStopResult { Success = false, Error = "Не удалось остановить запись: " + ex.Message, LogPath = AppPaths.FfmpegLogFile };
        }
        session.Dispose();
        _session = null;

        if (!stop.Success)
        {
            _state = ShellState.Idle;
            _stopInProgress = false;
            _recordingStartUnix = 0;
            AppPaths.TryDelete(stop.IntermediatePath);
            RefreshDiscordPresence();
            RefreshSidebar();
            if (_exitWhenDone) { ExitNow(); return; }
            ShowFromTray();
            Navigate(Page.Record);
            RecordPage.ShowIdle();
            MessageWindow.Show(this, "Не удалось сохранить запись", stop.Error ?? "FFmpeg не смог корректно завершить захват. Попробуйте ещё раз.", stop.LogPath);
            return;
        }

        _state = ShellState.Processing;
        _processingStartUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        RefreshDiscordPresence();
        if (!_exitWhenDone)
        {
            ShowFromTrayQuietly();
            Navigate(Page.Record);
            RecordPage.ShowProcessing();
            RefreshSidebar();
        }

        double duration = Math.Max(0.05, _recordClock.Elapsed.TotalSeconds);
        string outPath = FileActions.BuildRecordPath(App.Settings.SaveFolder);
        var request = new GifEncodeRequest
        {
            Kind = GifEncodeKind.Recording,
            SourcePath = stop.IntermediatePath,
            OutputPath = outPath,
            SourceWidth = _region.Width,
            SourceHeight = _region.Height,
            DurationSeconds = duration,
            Fps = App.Settings.Fps,
            Quality = App.Settings.Quality,
            MaxFileSizeMb = App.Settings.MaxFileSizeMb,
        };

        GifEncodeResult result;
        try
        {
            var progress = new Progress<GifEncodeProgress>(p =>
            {
                if (_state == ShellState.Processing) RecordPage.UpdateProcessing(p);
            });
            result = await App.Encoder.EncodeAsync(request, progress);
        }
        catch (Exception ex)
        {
            result = new GifEncodeResult { Success = false, OutputPath = outPath, Error = "Ошибка при сборке GIF: " + ex.Message, LogPath = AppPaths.FfmpegLogFile };
        }
        AppPaths.TryDelete(stop.IntermediatePath);
        _state = ShellState.Idle;
        _stopInProgress = false;
        _recordingStartUnix = 0;
        RefreshDiscordPresence();
        RefreshSidebar();

        if (!result.Success)
        {
            if (_exitWhenDone) { ExitNow(); return; }
            ShowFromTrayQuietly();
            Navigate(Page.Record);
            RecordPage.ShowIdle();
            MessageWindow.Show(this, "Не удалось собрать GIF", result.Error ?? "Проверьте лог FFmpeg и попробуйте ещё раз.", result.LogPath);
            return;
        }

        if (_exitWhenDone) { ExitNow(); return; }

        if (!IsVisible) ShowFromTrayQuietly();
        Navigate(Page.Record);
        RecordPage.ShowIdle();
        PresentResult(result, "Запись сохранена", "GIF из выбранной области готов. Можно открыть его или показать в папке.");
    }

    /// <summary>Показывает окно для обработки/результата, не активируя лишний раз панель задач, если оно уже видно.</summary>
    private void ShowFromTrayQuietly()
    {
        if (!IsVisible)
        {
            ShowInTaskbar = true;
            Show();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void RegisterStopHotkey()
    {
        UnregisterStopHotkey();
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                _hotkeyRegistered = RegisterHotKey(hwnd, HotkeyId, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_F9);
        }
        catch { _hotkeyRegistered = false; }
    }

    private void UnregisterStopHotkey()
    {
        if (!_hotkeyRegistered) return;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) UnregisterHotKey(hwnd, HotkeyId);
        }
        catch { }
        _hotkeyRegistered = false;
    }

    private static string FirstLine(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > 0) return line.Length > 220 ? line[..220] : line;
        }
        return "";
    }

    // ══════════════════════════ Результат ══════════════════════════

    public void PresentResult(GifEncodeResult result, string title, string? subtitle = null)
    {
        if (!result.Success) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => PresentResult(result, title, subtitle));
            return;
        }
        if (_exitWhenDone) { ExitNow(); return; }
        _ = PresentResultAsync(result, title, subtitle);
    }

    private async Task PresentResultAsync(GifEncodeResult result, string title, string? subtitle)
    {
        try
        {
            _resultOpen = true;
            RefreshDiscordPresence();
            if (App.Settings.AutoOpenResult) FileActions.OpenFile(result.OutputPath);
            if (!IsVisible)
            {
                App.Tray?.ShowBalloon("GIF готов", Path.GetFileName(result.OutputPath) + " — " + FileActions.FormatSize(result.SizeBytes), false);
            }
            await ResultLayer.ShowResultAsync(result, App.Ffmpeg, title, subtitle ?? "Файл готов и лежит в папке сохранения.");
            if (IsVisible) Activate();
        }
        catch (Exception ex)
        {
            _resultOpen = false;
            RefreshDiscordPresence();
            ShowToast("GIF сохранён, но не удалось показать предпросмотр: " + ex.Message, true);
        }
    }

    private void OnResultClosed(object? sender, EventArgs e)
    {
        _resultOpen = false;
        _processingStartUnix = 0;
        RefreshDiscordPresence();
        if (_exitWhenDone) ExitNow();
        RefreshSidebar();
    }
}
