using System.Windows;
using System.Windows.Controls;
using Screeny.Models;

namespace Screeny.Views;

public partial class RecordView : UserControl
{
    public event EventHandler? StartRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? StopRequested;

    public RecordView()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshSummary();
        App.SettingsChanged += (_, _) => RefreshSummary();
    }

    public void RefreshSummary()
    {
        if (!IsInitialized) return;
        var s = App.Settings;
        SumFps.Text = $"{s.Fps} FPS";
        SumQuality.Text = Presets.Quality(s.Quality).Name;
        SumLimit.Text = s.MaxFileSizeMb > 0 ? $"до {s.MaxFileSizeMb} МБ" : "Без лимита";
        SumCursor.Text = s.ShowCursor ? "В кадре" : "Скрыт";
        SumCountdown.Text = s.CountdownSeconds switch
        {
            0 => "Выключен",
            3 => "3 секунды",
            5 => "5 секунд",
            _ => $"{s.CountdownSeconds} с",
        };
        StartButton.IsEnabled = App.Ffmpeg.IsAvailable;
        StartButton.ToolTip = App.Ffmpeg.IsAvailable
            ? "Выделить область на экране и начать запись в GIF"
            : "ffmpeg.exe не найден рядом с Screeny.exe";
    }

    public void ShowIdle()
    {
        IdlePanel.Visibility = Visibility.Visible;
        ActivePanel.Visibility = Visibility.Collapsed;
        ProcessingPanel.Visibility = Visibility.Collapsed;
        RefreshSummary();
    }

    public void ShowRecording(CaptureRegion region)
    {
        IdlePanel.Visibility = Visibility.Collapsed;
        ActivePanel.Visibility = Visibility.Visible;
        ProcessingPanel.Visibility = Visibility.Collapsed;
        RecTimer.Text = "00:00";
        RecDetails.Text = $"Область {region.Width} × {region.Height} · {App.Settings.Fps} FPS · GIF";
        StopButton.IsEnabled = true;
    }

    public void UpdateRecording(TimeSpan elapsed)
    {
        RecTimer.Text = elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    public void ShowProcessing()
    {
        IdlePanel.Visibility = Visibility.Collapsed;
        ActivePanel.Visibility = Visibility.Collapsed;
        ProcessingPanel.Visibility = Visibility.Visible;
        ProcTitle.Text = "Собираем GIF";
        ProcMessage.Text = "Кодируем кадры и подбираем палитру…";
        ProcStage.Text = "Обычно это занимает несколько секунд";
        ProcBar.Value = 0;
        ProcPercent.Text = "0%";
    }

    public void UpdateProcessing(GifEncodeProgress p)
    {
        ProcMessage.Text = p.Message;
        ProcStage.Text = p.Trimming
            ? "Сокращаем длительность, чтобы уложиться в лимит"
            : p.Adaptive
                ? "Оптимизируем GIF под лимит размера"
                : "Кодируем кадры и подбираем палитру";
        ProcTitle.Text = p.Adaptive || p.Trimming ? "Оптимизируем GIF" : "Собираем GIF";
        if (p.Fraction is double f)
        {
            double pct = Math.Clamp(f * 100, 0, 100);
            ProcBar.Value = pct;
            ProcPercent.Text = $"{Math.Round(pct):0}%";
        }
    }

    private void StartButton_Click(object sender, RoutedEventArgs e) => StartRequested?.Invoke(this, EventArgs.Empty);

    private void OpenSettingsButton_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        StopButton.IsEnabled = false;
        StopRequested?.Invoke(this, EventArgs.Empty);
    }
}
