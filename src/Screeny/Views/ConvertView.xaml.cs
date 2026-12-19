using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Screeny.Models;
using Screeny.Services;

namespace Screeny.Views;

public partial class ConvertView : UserControl
{
    private const string ImageFilter =
        "Изображения|*.png;*.apng;*.jpg;*.jpeg;*.jfif;*.webp;*.avif;*.gif;*.bmp;*.tif;*.tiff;*.ico;*.tga;*.ppm;*.pgm;*.pbm;*.pnm;*.qoi;*.jxl;*.exr;*.hdr;*.pcx;*.sgi;*.jp2;*.j2k;*.psd|Все файлы|*.*";

    private string? _inputPath;
    private ImageProbe? _probe;
    private BitmapSource? _preview;
    private bool _busy;
    private string? _lastLogPath;
    private string? _lastInputDir;

    public event EventHandler? SettingsRequested;

    public ConvertView()
    {
        InitializeComponent();
        BuildFormatChips();
        Loaded += (_, _) => RefreshSummary();
        App.SettingsChanged += (_, _) => RefreshSummary();
    }

    private void BuildFormatChips()
    {
        string[] formats = ["PNG", "APNG", "JPG", "WebP", "AVIF", "GIF", "BMP", "TIFF", "TGA", "ICO", "JXL", "QOI", "EXR", "HDR", "PCX", "SGI", "JP2", "PSD"];
        foreach (var name in formats)
        {
            var text = new TextBlock
            {
                Text = name,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            var chip = new Border
            {
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 4, 7, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Child = text,
            };
            chip.SetResourceReference(Border.BackgroundProperty, "InputBrush");
            chip.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            FormatChipsPanel.Children.Add(chip);
        }
    }

    public void OnActivated()
    {
        RefreshSummary();
        UpdateButtons();
    }

    public void RefreshSummary()
    {
        if (!IsInitialized) return;
        var s = App.Settings;
        SumQuality.Text = Presets.Quality(s.Quality).Name;
        SumLimit.Text = s.MaxFileSizeMb > 0 ? $"до {s.MaxFileSizeMb} МБ" : "Без лимита";
    }

    private void UpdateButtons()
    {
        bool hasInput = _inputPath != null && _probe != null;
        ConvertButton.IsEnabled = !_busy && hasInput;
        ReplaceButton.IsEnabled = !_busy;
        RemoveButton.IsEnabled = !_busy && hasInput;
        DropZone.IsHitTestVisible = !_busy;
    }

    private void SetBusyUi(bool busy, string? message = null)
    {
        _busy = busy;
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            ProgressText.Text = message ?? "Готовим GIF…";
            ProgressBar.Value = 0;
            ConvertButtonText.Text = "Готовим GIF…";
        }
        else
        {
            ConvertButtonText.Text = "Превратить в GIF";
        }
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
        _inputPath = null;
        _probe = null;
        _preview = null;
        PreviewImage.Source = null;
        PreviewPanel.Visibility = Visibility.Collapsed;
        DropZone.Visibility = Visibility.Visible;
        ConvertButtonText.Text = "Превратить в GIF";
        ClearError();
        UpdateButtons();
    }

    private async Task BrowseAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Выберите изображение",
            Filter = ImageFilter,
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = _lastInputDir ?? SafePicturesDir(),
        };
        var owner = Window.GetWindow(this);
        bool? ok = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
        if (ok == true) await LoadFileAsync(dlg.FileName);
    }

    private static string SafePicturesDir()
    {
        try
        {
            var p = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) return p;
        }
        catch { }
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public async Task LoadFileAsync(string path)
    {
        if (_busy) return;
        if (!File.Exists(path))
        {
            ShowError("Файл не найден. Возможно, он был перемещён или удалён.");
            return;
        }
        _lastInputDir = Path.GetDirectoryName(path);
        ClearError();
        SetBusyUi(true, "Читаю изображение и готовлю превью…");
        try
        {
            var probeTask = App.Ffmpeg.ProbeAsync(path);
            var previewTask = App.Ffmpeg.ExtractPreviewAsync(path);
            await Task.WhenAll(probeTask, previewTask);
            var probe = await probeTask;
            var preview = await previewTask;
            if (probe == null || preview == null)
            {
                SetBusyUi(false);
                ShowError("Не удалось прочитать изображение. Поддерживаются PNG, APNG, JPG, WebP, AVIF, GIF, BMP, TIFF, TGA, ICO, JXL, QOI, EXR, HDR, PCX, SGI, JP2 и другие форматы FFmpeg. SVG и HEIC не поддерживаются.");
                return;
            }

            _inputPath = path;
            _probe = probe;
            _preview = preview;
            PreviewImage.Source = preview;
            string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            string label = FormatLabel(path);
            FormatBadge.Text = label;
            StageInfoText.Text = $"{probe.Width} × {probe.Height} px";
            FileNameText.Text = Path.GetFileName(path);
            FileNameText.ToolTip = path;
            long size = 0;
            try { size = new FileInfo(path).Length; } catch { }
            FileMetaText.Text = $"{label} · {FileActions.FormatSize(size)}";
            PreviewPanel.Visibility = Visibility.Visible;
            DropZone.Visibility = Visibility.Collapsed;
            ConvertButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            SetBusyUi(false);
            ShowError("Не удалось открыть изображение: " + ex.Message);
            return;
        }
        finally
        {
            SetBusyUi(false);
            UpdateButtons();
        }
    }

    private async void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _inputPath == null || _probe == null) return;
        ClearError();
        SetBusyUi(true, "Готовим GIF…");
        _lastLogPath = null;
        try
        {
            var s = App.Settings;
            string outPath = FileActions.BuildOutputPath(s.SaveFolder, Path.GetFileNameWithoutExtension(_inputPath), "_gif");
            var request = new GifEncodeRequest
            {
                Kind = GifEncodeKind.Image,
                SourcePath = _inputPath,
                OutputPath = outPath,
                SourceWidth = _probe.Width,
                SourceHeight = _probe.Height,
                DurationSeconds = 0.2,
                Fps = 10,
                Quality = s.Quality,
                MaxFileSizeMb = s.MaxFileSizeMb,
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
                ShowError(result.Error ?? "Не удалось создать GIF.", result.LogPath);
                return;
            }
            App.Shell?.PresentResult(result, "GIF готов", "Изображение превращено в статичный GIF — без анимации и визуальных изменений.");
        }
        catch (Exception ex)
        {
            SetBusyUi(false);
            ShowError("Ошибка при создании GIF: " + ex.Message);
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void ErrorLogButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastLogPath)) FileActions.OpenFile(_lastLogPath);
    }

    private void OnDragEnter(object sender, DragEventArgs e) => HandleDrag(e, true);

    private void OnDragOver(object sender, DragEventArgs e) => HandleDrag(e, true);

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        SetDragHighlight(false);
    }

    private void HandleDrag(DragEventArgs e, bool over)
    {
        if (_busy || !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        SetDragHighlight(over);
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        SetDragHighlight(false);
        e.Handled = true;
        if (_busy) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
            await LoadFileAsync(files[0]);
    }

    private static string FormatLabel(string path)
    {
        string ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "jpg" or "jpeg" or "jfif" => "JPG",
            "png" or "apng" => "PNG",
            "webp" => "WEBP",
            "avif" => "AVIF",
            "bmp" or "dib" => "BMP",
            "tif" or "tiff" => "TIFF",
            "tga" => "TGA",
            "ico" => "ICO",
            "jxl" => "JXL",
            "psd" => "PSD",
            "qoi" => "QOI",
            "gif" => "GIF",
            "exr" => "EXR",
            "hdr" => "HDR",
            "pcx" => "PCX",
            "ppm" or "pgm" or "pbm" or "pnm" => "PNM",
            "jp2" or "j2k" => "JP2",
            "sgi" => "SGI",
            _ => ext.Length > 0 ? ext.ToUpperInvariant() : "IMG",
        };
    }
}
