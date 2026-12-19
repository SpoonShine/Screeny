using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Screeny.Models;
using Screeny.Services;

namespace Screeny.Views;

public partial class TextView : UserControl
{
    private const string GifFilter = "GIF-анимация|*.gif|Все файлы|*.*";

    private GifAnimation? _animation;
    private string? _inputPath;
    private bool _busy;
    private bool _suppress;
    private TextPosition _position = TextPosition.Center;
    private double _sizePercent = 8;
    private string? _lastLogPath;
    private string? _lastInputDir;

    public event EventHandler? SettingsRequested;

    public TextView()
    {
        _position = App.Settings.TextPosition;
        _sizePercent = Math.Clamp(App.Settings.TextSizePercent, 4, 16);
        InitializeComponent();
        _suppress = true;
        PositionPicker.SelectedPosition = _position;
        SizeSlider.Value = _sizePercent;
        _suppress = false;
        PositionPicker.PositionChanged += PositionPicker_PositionChanged;
        Loaded += (_, _) =>
        {
            RefreshSummary();
            UpdateOverlayPreview();
        };
        App.SettingsChanged += (_, _) => RefreshSummary();
    }

    public void OnActivated()
    {
        RefreshSummary();
        UpdateOverlayPreview();
    }

    public void RefreshSummary()
    {
        if (!IsInitialized) return;
        ConvertButton.ToolTip = App.Ffmpeg.IsAvailable
            ? "Добавить текст на каждый кадр GIF"
            : "ffmpeg.exe не найден рядом с Screeny.exe";
    }

    private void UpdateOverlayPreview()
    {
        if (!IsInitialized) return;
        PositionLabel.Text = Presets.TextPos(_position).Name;
        SizeValue.Text = $"{_sizePercent:0.#}% высоты";
        if (_animation == null)
        {
            Viewer.OverlayLayout = null;
            return;
        }
        var layout = TextLayoutEngine.Build(GifTextBox.Text, _animation.Width, _animation.Height, _position, _sizePercent);
        Viewer.OverlayLayout = layout.IsEmpty ? null : layout;
    }

    private void UpdateButtons()
    {
        bool hasGif = _animation != null && _inputPath != null;
        ConvertButton.IsEnabled = !_busy && hasGif && !string.IsNullOrWhiteSpace(GifTextBox.Text);
        ReplaceButton.IsEnabled = !_busy;
        RemoveButton.IsEnabled = !_busy && hasGif;
        DropZone.IsHitTestVisible = !_busy;
    }

    private void SetBusyUi(bool busy, string? message = null)
    {
        _busy = busy;
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            ProgressText.Text = message ?? "Добавляем текст и собираем GIF…";
            ProgressBar.Value = 0;
            ConvertButtonText.Text = "Собираем GIF…";
        }
        else
        {
            ConvertButtonText.Text = "Добавить текст на GIF";
        }
        GifTextBox.IsEnabled = !busy;
        PositionPicker.IsEnabled = !busy;
        SizeSlider.IsEnabled = !busy;
        UpdateButtons();
    }

    private void ShowError(string message, string? logPath = null)
    {
        _lastLogPath = logPath;
        ErrorText.Text = message;
        ErrorLogButton.Visibility = !string.IsNullOrEmpty(logPath) && File.Exists(logPath) ? Visibility.Visible : Visibility.Collapsed;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void ClearError()
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        _lastLogPath = null;
    }

    private void SetDragHighlight(bool on)
    {
        if (DropZone.Visibility != Visibility.Visible) return;
        DropRect.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, on ? "AccentBrush" : "BorderStrongBrush");
        DropRect.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, on ? "AccentSoftBrush" : "InputBrush");
    }

    private async void DropZone_Click(object sender, MouseButtonEventArgs e)
    {
        if (_busy) return;
        await BrowseAsync();
    }

    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        await BrowseAsync();
    }

    private async void ReplaceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        await BrowseAsync();
    }

    private void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _animation = null;
        _inputPath = null;
        Viewer.Clear();
        Viewer.OverlayLayout = null;
        GifPreviewPanel.Visibility = Visibility.Collapsed;
        DropZone.Visibility = Visibility.Visible;
        ClearError();
        UpdateButtons();
    }

    private async Task BrowseAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Выберите GIF",
            Filter = GifFilter,
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = _lastInputDir ?? SafeInitialDir(),
        };
        var owner = Window.GetWindow(this);
        bool? ok = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
        if (ok == true) await LoadGifAsync(dlg.FileName);
    }

    private static string SafeInitialDir()
    {
        try
        {
            var p = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) return p;
        }
        catch { }
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public async Task LoadGifAsync(string path)
    {
        if (_busy) return;
        if (!File.Exists(path))
        {
            ShowError("Файл не найден. Возможно, он был перемещён или удалён.");
            return;
        }
        if (!string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase))
        {
            ShowError("Для этого режима нужен GIF-файл. Изображения других форматов можно превратить в GIF во втором режиме.");
            return;
        }
        _lastInputDir = Path.GetDirectoryName(path);
        ClearError();
        SetBusyUi(true, "Открываю GIF и готовлю превью…");
        try
        {
            await Task.Yield();
            var anim = GifAnimation.TryLoad(path);
            if (anim == null || anim.FrameCount == 0)
            {
                SetBusyUi(false);
                ShowError("Не удалось открыть GIF. Файл повреждён или использует неподдерживаемый вариант кодирования.");
                return;
            }
            _animation = anim;
            _inputPath = path;
            Viewer.SetAnimation(anim);
            FileNameText.Text = Path.GetFileName(path);
            FileNameText.ToolTip = path;
            string frames = anim.FrameCount switch
            {
                1 => "1 кадр",
                >= 2 and <= 4 => $"{anim.FrameCount} кадра",
                _ => $"{anim.FrameCount} кадров",
            };
            FileMetaText.Text = $"GIF · {anim.Width} × {anim.Height} · {frames} · {FileActions.FormatDuration(anim.Duration.TotalSeconds)}";
            GifPreviewPanel.Visibility = Visibility.Visible;
            DropZone.Visibility = Visibility.Collapsed;
            UpdateOverlayPreview();
        }
        catch (Exception ex)
        {
            SetBusyUi(false);
            ShowError("Не удалось открыть GIF: " + ex.Message);
            return;
        }
        finally
        {
            SetBusyUi(false);
            UpdateButtons();
        }
    }

    private void GifTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized) return;
        CharCount.Text = $"{GifTextBox.Text.Length} / 200";
        if (ErrorBanner.Visibility == Visibility.Visible && _lastLogPath == null) ClearError();
        UpdateOverlayPreview();
        UpdateButtons();
    }

    private void PositionPicker_PositionChanged(object? sender, TextPosition e)
    {
        if (_suppress) return;
        _position = e;
        App.Settings.TextPosition = _position;
        App.ScheduleSave();
        UpdateOverlayPreview();
    }

    private void SizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppress || !IsInitialized) return;
        _sizePercent = Math.Round(e.NewValue);
        App.Settings.TextSizePercent = _sizePercent;
        App.ScheduleSave();
        UpdateOverlayPreview();
    }

    private async void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _animation == null || _inputPath == null) return;
        string text = (GifTextBox.Text ?? "").Trim();
        if (text.Length == 0)
        {
            ShowError("Введите текст, который нужно добавить на GIF.");
            return;
        }
        ClearError();
        var layout = TextLayoutEngine.Build(text, _animation.Width, _animation.Height, _position, _sizePercent);
        if (layout.IsEmpty)
        {
            ShowError("Введите текст, который нужно добавить на GIF.");
            return;
        }

        SetBusyUi(true, "Добавляем текст и собираем GIF…");
        _lastLogPath = null;
        try
        {
            var s = App.Settings;
            string outPath = FileActions.BuildOutputPath(s.SaveFolder, Path.GetFileNameWithoutExtension(_inputPath), "_text");
            var request = new GifEncodeRequest
            {
                Kind = GifEncodeKind.Text,
                SourcePath = _inputPath,
                OutputPath = outPath,
                SourceWidth = _animation.Width,
                SourceHeight = _animation.Height,
                DurationSeconds = Math.Max(0.05, _animation.Duration.TotalSeconds),
                Fps = Math.Clamp((int)Math.Round(_animation.AverageFps), 2, 60),
                Quality = s.Quality,
                MaxFileSizeMb = s.MaxFileSizeMb,
                TextLayout = layout,
                PreserveTiming = true,
                HasLoop = _animation.HasLoop,
                LoopCount = _animation.LoopCount,
            };
            var progress = new Progress<GifEncodeProgress>(p =>
            {
                ProgressText.Text = p.Message;
                if (p.Fraction is double f) ProgressBar.Value = Math.Clamp(f * 100, 0, 100);
            });
            var result = await App.Encoder.EncodeAsync(request, progress);
            _lastLogPath = result.LogPath;
            SetBusyUi(false);
            if (!result.Success)
            {
                ShowError(result.Error ?? "Не удалось добавить текст на GIF.", result.LogPath);
                return;
            }
            App.Shell?.PresentResult(result, "Текст добавлен", "Текст вшит в каждый кадр GIF. Анимация и зацикливание сохранены.");
        }
        catch (Exception ex)
        {
            SetBusyUi(false);
            ShowError("Ошибка при добавлении текста: " + ex.Message);
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void ErrorLogButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastLogPath)) FileActions.OpenFile(_lastLogPath);
    }

    private void OnDragEnter(object sender, DragEventArgs e) => HandleDrag(e);

    private void OnDragOver(object sender, DragEventArgs e) => HandleDrag(e);

    private void OnDragLeave(object sender, DragEventArgs e) => SetDragHighlight(false);

    private void HandleDrag(DragEventArgs e)
    {
        if (_busy || !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        SetDragHighlight(true);
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        SetDragHighlight(false);
        e.Handled = true;
        if (_busy) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
            await LoadGifAsync(files[0]);
    }
}
