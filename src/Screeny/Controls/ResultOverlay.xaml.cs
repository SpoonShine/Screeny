using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Screeny.Models;
using Screeny.Services;

namespace Screeny.Controls;

/// <summary>Модальная карточка результата: анимированный предпросмотр готового GIF, статистика и действия.</summary>
public partial class ResultOverlay : UserControl
{
    private GifEncodeResult? _result;

    public event EventHandler? Closed;

    public ResultOverlay()
    {
        InitializeComponent();
    }

    public async Task ShowResultAsync(GifEncodeResult result, FfmpegService ffmpeg, string title, string subtitle)
    {
        _result = result;
        var info = new FileInfo(result.OutputPath);
        TitleText.Text = title;
        SubtitleText.Text = subtitle;
        FileText.Text = info.Name;
        FolderText.Text = Path.GetDirectoryName(result.OutputPath) ?? "";
        SizeValue.Text = FileActions.FormatSize(result.SizeBytes);
        DimsValue.Text = result.Width > 0 && result.Height > 0 ? $"{result.Width} × {result.Height}" : "—";
        FramesValue.Text = result.Frames > 0 ? result.Frames.ToString() : "—";
        DurationValue.Text = FileActions.FormatDuration(result.DurationSeconds);
        if (!string.IsNullOrWhiteSpace(result.Note))
        {
            NoteText.Text = result.Note;
            NotePanel.Visibility = Visibility.Visible;
        }
        else
        {
            NotePanel.Visibility = Visibility.Collapsed;
        }

        Viewer.Clear();
        Visibility = Visibility.Visible;
        _ = Dispatcher.BeginInvoke(() => Focus());

        try
        {
            await Task.Yield();
            var anim = GifAnimation.TryLoad(result.OutputPath);
            if (anim != null && anim.FrameCount > 0)
            {
                Viewer.SetAnimation(anim);
            }
            else
            {
                var bmp = await ffmpeg.ExtractPreviewAsync(result.OutputPath);
                Viewer.SetStatic(bmp);
            }
        }
        catch
        {
            // Предпросмотр не критичен: файл уже сохранён.
        }
    }

    public void CloseOverlay()
    {
        if (Visibility != Visibility.Visible) return;
        Viewer.Clear();
        Visibility = Visibility.Collapsed;
        _result = null;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        if (_result != null) FileActions.OpenFile(_result.OutputPath);
    }

    private void FolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_result != null) FileActions.RevealInExplorer(_result.OutputPath);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => CloseOverlay();

    private void Scrim_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        CloseOverlay();
        e.Handled = true;
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseOverlay();
            e.Handled = true;
        }
    }
}
