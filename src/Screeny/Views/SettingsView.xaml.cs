using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Screeny.Controls;
using Screeny.Models;
using Screeny.Services;

namespace Screeny.Views;

public partial class SettingsView : UserControl
{
    private sealed record SlotUi(RadioButton Root, Border Swatch, TextBlock HexText);

    private bool _loading = true;
    private bool _suppressSlots;
    private bool _suppressHex;
    private bool _suppressSize;
    private bool _suppressAngle;

    private int _selectedSlot;
    private double _hue = 250, _sat = 0.72, _val = 0.92;

    private readonly List<SlotUi> _slotUis = [];
    private readonly List<(GifQuality Quality, RadioButton Button)> _qualityButtons = [];
    private readonly List<(int Mb, RadioButton Button)> _sizeButtons = [];
    private readonly List<(int Seconds, RadioButton Button)> _countdownButtons = [];

    private DispatcherTimer? _resetTimer;
    private bool _resetArmed;

    // Discord Rich Presence
    private readonly List<(DiscordPreset Preset, RadioButton Root)> _discordPresetButtons = [];
    private bool _discordLoading;
    private long? _discordPreviewStartUnix;
    private DispatcherTimer? _discordPreviewTimer;
    private static readonly (string A, string B)[] DiscordPresetTones =
    [
        ("#7C5CFF", "#22D3EE"),
        ("#64748B", "#94A3B8"),
        ("#EC4899", "#FB923C"),
        ("#10B981", "#84CC16"),
        ("#F43F5E", "#A855F7"),
        ("#F59E0B", "#FDE68A"),
    ];

    public SettingsView()
    {
        InitializeComponent();
        BuildQualityCards();
        BuildSizeChips();
        BuildCountdownChips();
        BuildQuickColors();
        BuildPalettePresets();
        BuildDiscordPresets();
        LoadFromSettings();

        if (App.Discord != null)
            App.Discord.StatusChanged += OnDiscordStatusChanged;
        _discordPreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _discordPreviewTimer.Tick += (_, _) =>
        {
            if (IsInitialized && DiscordPanel.Visibility == Visibility.Visible)
                UpdateDiscordPreviewTimer();
        };
        _discordPreviewTimer.Start();
    }

    public void OnActivated()
    {
        UpdateFfmpegStatus();
        RefreshSummary();
        UpdateDiscordUi();
    }

    // ══════════════════════════ Загрузка / сброс ══════════════════════════

    private void LoadFromSettings()
    {
        _loading = true;
        _suppressSlots = true;
        _suppressHex = true;
        _suppressSize = true;
        _suppressAngle = true;
        var s = App.Settings;
        if (s.BackgroundMode == BackgroundMode.Mono) _selectedSlot = 0;
        _selectedSlot = Math.Clamp(_selectedSlot, 0, s.VisibleColorCount - 1);

        ModeGradient.IsChecked = s.BackgroundMode == BackgroundMode.Gradient;
        ModeMono.IsChecked = s.BackgroundMode == BackgroundMode.Mono;
        ModeAurora.IsChecked = s.BackgroundMode == BackgroundMode.Aurora;
        ModeWaves.IsChecked = s.BackgroundMode == BackgroundMode.Waves;
        ModeSunset.IsChecked = s.BackgroundMode == BackgroundMode.Sunset;

        AngleSlider.Value = Math.Clamp(s.GradientAngle, 0, 360);
        AngleValue.Text = $"{Math.Round(s.GradientAngle):0}°";

        FpsControl.SetValue(s.Fps);
        foreach (var (quality, rb) in _qualityButtons) rb.IsChecked = quality == s.Quality;

        _suppressSize = true;
        MaxSizeBox.Text = s.MaxFileSizeMb.ToString();
        ClearMaxSizeError();
        SetSizeChipChecks(s.MaxFileSizeMb);
        _suppressSize = false;

        foreach (var (sec, rb) in _countdownButtons) rb.IsChecked = sec == s.CountdownSeconds;

        ShowCursorToggle.IsChecked = s.ShowCursor;
        TrayToggle.IsChecked = s.TrayOnClose;
        StartupToggle.IsChecked = s.RunAtStartup;
        AutoOpenToggle.IsChecked = s.AutoOpenResult;
        FolderPathText.Text = s.SaveFolder;
        FolderPathText.ToolTip = s.SaveFolder;

        UpdateModeUi();
        RebuildSlots();
        SelectSlot(_selectedSlot, addRecent: false);
        BuildRecent();
        UpdateFfmpegStatus();
        RefreshSummary();
        LoadDiscordFromSettings();

        _suppressAngle = false;
        _suppressSize = false;
        _suppressHex = false;
        _suppressSlots = false;
        _loading = false;
    }

    private void UpdateModeUi()
    {
        var s = App.Settings;
        var mode = s.BackgroundMode;
        bool mono = mode == BackgroundMode.Mono;
        ModeDescription.Text = Presets.Background(mode).Description;
        ColorCountText.Text = mono ? "N = 1" : $"N = {s.BackgroundColors.Count}";
        ColorsHint.Text = mono
            ? "Один цвет задаёт тон, а свет и тень Screeny подберёт автоматически."
            : "Выберите N от 2 до 6 — каждый цвет настраивается отдельно.";
        MinusColorButton.IsEnabled = !mono && s.BackgroundColors.Count > 2;
        PlusColorButton.IsEnabled = !mono && s.BackgroundColors.Count < AppSettings.MaxColors;
        AnglePanel.Visibility = mode == BackgroundMode.Gradient ? Visibility.Visible : Visibility.Collapsed;
        HarmonyPanel.Visibility = mono ? Visibility.Collapsed : Visibility.Visible;
        HarmonyHint.Visibility = mono ? Visibility.Visible : Visibility.Collapsed;
        ColorSlotsPanel.Columns = mono ? 1 : 2;
    }

    private void RefreshSummary()
    {
        if (!IsInitialized) return;
        var s = App.Settings;
        SummaryFps.Text = s.Fps.ToString();
        SummaryQuality.Text = s.Quality switch
        {
            GifQuality.Compact => "Компакт",
            GifQuality.Balanced => "Баланс",
            GifQuality.High => "Высокое",
            _ => "Максимум",
        };
        SummaryLimit.Text = s.MaxFileSizeMb <= 0 ? "Без лимита" : $"{s.MaxFileSizeMb} МБ";
        SummaryExtra.Text = $"Курсор {(s.ShowCursor ? "в кадре" : "скрыт")} · отсчёт {(s.CountdownSeconds > 0 ? $"{s.CountdownSeconds} с" : "выключен")} · {Presets.Quality(s.Quality).MaxColors} цветов";
    }

    private void UpdateFfmpegStatus()
    {
        bool ok = App.Ffmpeg.IsAvailable;
        FfmpegStatusText.Text = ok ? "FFmpeg готов" : "FFmpeg не найден";
        FfmpegStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ok ? "SuccessBrush" : "DangerBrush");
        FfmpegPathText.Text = ok
            ? App.Ffmpeg.ExePath ?? ""
            : "Положите ffmpeg.exe рядом с Screeny.exe и нажмите «Проверить».";
        FfmpegPathText.ToolTip = FfmpegPathText.Text;
    }

    // ══════════════════════════ Вкладки ══════════════════════════

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        string? tag = (sender as RadioButton)?.Tag?.ToString();
        AppearancePanel.Visibility = tag == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
        RecordSettingsPanel.Visibility = tag == "Record" ? Visibility.Visible : Visibility.Collapsed;
        DiscordPanel.Visibility = tag == "Discord" ? Visibility.Visible : Visibility.Collapsed;
        SystemPanel.Visibility = tag == "System" ? Visibility.Visible : Visibility.Collapsed;
        if (tag == "Discord") UpdateDiscordUi();
        SettingsScroll.ScrollToTop();
    }

    // ══════════════════════════ Фон и палитра ══════════════════════════

    private void BgMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        if (sender is not RadioButton rb || !Enum.TryParse<BackgroundMode>(rb.Tag?.ToString(), out var mode)) return;
        var s = App.Settings;
        if (s.BackgroundMode == mode) return;
        s.BackgroundMode = mode;
        if (mode != BackgroundMode.Mono && s.BackgroundColors.Count < 2)
        {
            while (s.BackgroundColors.Count < 2)
                s.BackgroundColors.Add(ColorUtils.ToHex(ColorUtils.RotateHue(ColorUtils.Parse(s.BackgroundColors[^1], Color.FromRgb(124, 92, 255)), 42)));
        }
        _selectedSlot = Math.Clamp(_selectedSlot, 0, s.VisibleColorCount - 1);
        App.NotifySettingsChanged(true);
        UpdateModeUi();
        RebuildSlots();
        SelectSlot(_selectedSlot, addRecent: false);
        RefreshSummary();
    }

    private void RebuildSlots()
    {
        if (!IsInitialized) return;
        _suppressSlots = true;
        ColorSlotsPanel.Children.Clear();
        _slotUis.Clear();
        var s = App.Settings;
        int visible = s.VisibleColorCount;
        for (int i = 0; i < visible; i++)
        {
            var c = ColorUtils.Parse(s.BackgroundColors[i], Color.FromRgb(124, 92, 255));
            var rb = new RadioButton
            {
                Style = TryFindResource("ColorSlotStyle") as Style,
                GroupName = "ColorSlotGroup",
                Tag = i,
                IsChecked = i == _selectedSlot,
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null,
                ToolTip = $"Цвет {i + 1}: {ColorUtils.ToHex(c)}",
            };
            rb.SetValue(AutomationProperties.NameProperty, $"Цвет {i + 1}");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var swatch = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(8),
                Background = Freeze(new SolidColorBrush(c)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            swatch.SetResourceReference(Border.BorderBrushProperty, "BorderStrongBrush");
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = $"Цвет {i + 1}", FontSize = 12, FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            var hex = new TextBlock { Text = ColorUtils.ToHex(c), FontSize = 10.5, Margin = new Thickness(0, 1, 0, 0) };
            hex.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            sp.Children.Add(name);
            sp.Children.Add(hex);
            Grid.SetColumn(swatch, 0);
            Grid.SetColumn(sp, 1);
            grid.Children.Add(swatch);
            grid.Children.Add(sp);
            rb.Content = grid;
            rb.Checked += ColorSlot_Checked;
            _slotUis.Add(new SlotUi(rb, swatch, hex));
            ColorSlotsPanel.Children.Add(rb);
        }

        if (s.BackgroundMode != BackgroundMode.Mono && s.BackgroundColors.Count < AppSettings.MaxColors)
        {
            var add = new Button
            {
                Style = TryFindResource("AddColorSlotStyle") as Style,
                Content = "+ Добавить цвет",
                Margin = new Thickness(0, 0, 8, 8),
                Height = 43,
                FocusVisualStyle = null,
                ToolTip = "Добавить ещё один цвет в палитру",
            };
            add.Click += AddColorButton_Click;
            ColorSlotsPanel.Children.Add(add);
        }
        _suppressSlots = false;
    }

    private void ColorSlot_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || _suppressSlots) return;
        if (sender is RadioButton rb && rb.Tag is int idx) SelectSlot(idx, addRecent: true);
    }

    private void SelectSlot(int index, bool addRecent)
    {
        if (!IsInitialized) return;
        var s = App.Settings;
        int visible = s.VisibleColorCount;
        index = Math.Clamp(index, 0, visible - 1);
        if (addRecent && index != _selectedSlot)
        {
            var prev = ColorUtils.Parse(s.BackgroundColors[Math.Clamp(_selectedSlot, 0, s.BackgroundColors.Count - 1)], Color.FromRgb(124, 92, 255));
            AddRecent(prev);
        }
        _selectedSlot = index;
        _suppressSlots = true;
        for (int i = 0; i < _slotUis.Count; i++)
            _slotUis[i].Root.IsChecked = i == index;
        _suppressSlots = false;
        EditorSlotLabel.Text = $"Цвет {index + 1}";
        var c = ColorUtils.Parse(s.BackgroundColors[index], Color.FromRgb(124, 92, 255));
        SetPickerFromColor(c);
    }

    private void SetPickerFromColor(Color c)
    {
        var (h, sat, val) = ColorUtils.RgbToHsv(c);
        _sat = sat;
        _val = val;
        if (sat > 0.01) _hue = h;
        SvField.SetHsv(_hue, _sat, _val);
        HueBar.SetValue(_hue);
        _suppressHex = true;
        HexBox.Text = ColorUtils.ToHex(c);
        _suppressHex = false;
        ClearHexError();
        UpdateEditorColorDisplay(c);
    }

    private void UpdateEditorColorDisplay(Color c)
    {
        RgbText.Text = $"RGB {c.R} · {c.G} · {c.B}";
        CurrentColorSwatch.Background = Freeze(new SolidColorBrush(c));
    }

    private void UpdateSlotVisual(int index, Color c)
    {
        if (index < 0 || index >= _slotUis.Count) return;
        var ui = _slotUis[index];
        ui.Swatch.Background = Freeze(new SolidColorBrush(c));
        ui.HexText.Text = ColorUtils.ToHex(c);
        ui.Root.ToolTip = $"Цвет {index + 1}: {ColorUtils.ToHex(c)}";
    }

    private void SvField_HsvChanged(object? sender, HsvChangedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        _hue = e.Hue;
        _sat = e.Saturation;
        _val = e.Value;
        ApplySelectedColor(e.Color);
    }

    private void HueBar_HueChanged(object? sender, EventArgs e)
    {
        if (_loading || !IsInitialized) return;
        _hue = HueBar.Value;
        _sat = SvField.Saturation;
        _val = SvField.Value;
        SvField.SetHsv(_hue, _sat, _val);
        ApplySelectedColor(ColorUtils.HsvToRgb(_hue, _sat, _val));
    }

    private void ApplySelectedColor(Color c)
    {
        var s = App.Settings;
        if (_selectedSlot < 0 || _selectedSlot >= s.BackgroundColors.Count) return;
        s.BackgroundColors[_selectedSlot] = ColorUtils.ToHex(c);
        UpdateSlotVisual(_selectedSlot, c);
        UpdateEditorColorDisplay(c);
        _suppressHex = true;
        HexBox.Text = ColorUtils.ToHex(c);
        _suppressHex = false;
        ClearHexError();
        App.NotifySettingsChanged(true);
    }

    private void ApplyExternalColor(Color c)
    {
        var s = App.Settings;
        if (_selectedSlot < 0 || _selectedSlot >= s.BackgroundColors.Count) return;
        s.BackgroundColors[_selectedSlot] = ColorUtils.ToHex(c);
        SetPickerFromColor(c);
        UpdateSlotVisual(_selectedSlot, c);
        AddRecent(c);
        App.NotifySettingsChanged(true);
    }

    private void Picker_DragCompleted(object? sender, EventArgs e)
    {
        if (_loading) return;
        var s = App.Settings;
        if (_selectedSlot >= 0 && _selectedSlot < s.BackgroundColors.Count)
            AddRecent(ColorUtils.Parse(s.BackgroundColors[_selectedSlot], Color.FromRgb(124, 92, 255)));
    }

    private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressHex || _loading || !IsInitialized) return;
        string text = HexBox.Text.Trim();
        bool candidate = text.StartsWith('#') ? text.Length == 7 : text.Length == 6;
        if (!candidate)
        {
            if (text.Length > 2) ShowHexError();
            else ClearHexError();
            return;
        }
        if (AppSettings.TryNormalizeHex(text, out var hex))
        {
            ClearHexError();
            ApplyHexColor(ColorUtils.Parse(hex, Color.FromRgb(124, 92, 255)));
        }
        else
        {
            ShowHexError();
        }
    }

    private void ApplyHexColor(Color c)
    {
        var (h, sat, val) = ColorUtils.RgbToHsv(c);
        _sat = sat;
        _val = val;
        if (sat > 0.01) _hue = h;
        SvField.SetHsv(_hue, _sat, _val);
        HueBar.SetValue(_hue);
        var s = App.Settings;
        if (_selectedSlot < 0 || _selectedSlot >= s.BackgroundColors.Count) return;
        s.BackgroundColors[_selectedSlot] = ColorUtils.ToHex(c);
        UpdateSlotVisual(_selectedSlot, c);
        UpdateEditorColorDisplay(c);
        App.NotifySettingsChanged(true);
    }

    private void HexBox_LostFocus(object sender, RoutedEventArgs e) => CommitHexBox();

    private void HexBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitHexBox();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ResetHexBox();
            e.Handled = true;
        }
    }

    private void CommitHexBox()
    {
        if (!IsInitialized) return;
        if (AppSettings.TryNormalizeHex(HexBox.Text, out var hex))
        {
            var c = ColorUtils.Parse(hex, Color.FromRgb(124, 92, 255));
            _suppressHex = true;
            HexBox.Text = hex;
            HexBox.CaretIndex = HexBox.Text.Length;
            _suppressHex = false;
            ClearHexError();
            ApplyHexColor(c);
            AddRecent(c);
        }
        else
        {
            ResetHexBox();
        }
    }

    private void ResetHexBox()
    {
        var s = App.Settings;
        var c = ColorUtils.Parse(s.BackgroundColors[Math.Clamp(_selectedSlot, 0, s.BackgroundColors.Count - 1)], Color.FromRgb(124, 92, 255));
        _suppressHex = true;
        HexBox.Text = ColorUtils.ToHex(c);
        _suppressHex = false;
        ClearHexError();
    }

    private void ShowHexError()
    {
        HexErrorText.Visibility = Visibility.Visible;
        HexBox.SetResourceReference(TextBox.BorderBrushProperty, "DangerBrush");
    }

    private void ClearHexError()
    {
        HexErrorText.Visibility = Visibility.Collapsed;
        HexBox.ClearValue(TextBox.BorderBrushProperty);
    }

    // ── Количество цветов ──────────────────────────────────────────────────
    private void MinusColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = App.Settings;
        if (s.BackgroundMode == BackgroundMode.Mono || s.BackgroundColors.Count <= 2) return;
        s.BackgroundColors.RemoveAt(s.BackgroundColors.Count - 1);
        _selectedSlot = Math.Clamp(_selectedSlot, 0, s.VisibleColorCount - 1);
        App.NotifySettingsChanged(true);
        UpdateModeUi();
        RebuildSlots();
        SelectSlot(_selectedSlot, addRecent: false);
    }

    private void PlusColorButton_Click(object sender, RoutedEventArgs e) => AddOneColor();

    private void AddColorButton_Click(object sender, RoutedEventArgs e) => AddOneColor();

    private void AddOneColor()
    {
        if (_loading) return;
        var s = App.Settings;
        if (s.BackgroundMode == BackgroundMode.Mono || s.BackgroundColors.Count >= AppSettings.MaxColors) return;
        var last = ColorUtils.Parse(s.BackgroundColors[^1], Color.FromRgb(124, 92, 255));
        Color next = ColorUtils.RotateHue(last, 34);
        for (int tries = 0; tries < 8; tries++)
        {
            string hex = ColorUtils.ToHex(next);
            if (!s.BackgroundColors.Contains(hex, StringComparer.OrdinalIgnoreCase)) break;
            next = ColorUtils.RotateHue(next, 41);
        }
        s.BackgroundColors.Add(ColorUtils.ToHex(next));
        _selectedSlot = s.BackgroundColors.Count - 1;
        App.NotifySettingsChanged(true);
        UpdateModeUi();
        RebuildSlots();
        SelectSlot(_selectedSlot, addRecent: false);
    }

    // ── Угол градиента ─────────────────────────────────────────────────────
    private void AngleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressAngle || _loading || !IsInitialized) return;
        App.Settings.GradientAngle = Math.Round(e.NewValue);
        AngleValue.Text = $"{Math.Round(e.NewValue):0}°";
        App.NotifySettingsChanged(true);
    }

    // ── Пресеты палитр ─────────────────────────────────────────────────────
    private void BuildPalettePresets()
    {
        PalettePresetsPanel.Children.Clear();
        foreach (var preset in Presets.Palettes)
        {
            var btn = new Button
            {
                Style = TryFindResource("PaletteCardStyle") as Style,
                Tag = preset.Name,
                ToolTip = "Применить палитру «" + preset.Name + "»",
                Margin = new Thickness(0, 0, 7, 8),
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null,
            };
            var sp = new StackPanel();
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var hex in preset.Colors)
            {
                var dot = new Border
                {
                    Width = 11,
                    Height = 11,
                    CornerRadius = new CornerRadius(5.5),
                    Background = Freeze(new SolidColorBrush(ColorUtils.Parse(hex, Color.FromRgb(124, 92, 255)))),
                    Margin = new Thickness(0, 0, 3, 0),
                    BorderThickness = new Thickness(1),
                };
                dot.SetResourceReference(Border.BorderBrushProperty, "BorderStrongBrush");
                dots.Children.Add(dot);
            }
            var name = new TextBlock { Text = preset.Name, FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            sp.Children.Add(dots);
            sp.Children.Add(name);
            btn.Content = sp;
            AutomationProperties.SetName(btn, "Палитра " + preset.Name);
            btn.Click += PalettePreset_Click;
            PalettePresetsPanel.Children.Add(btn);
        }
    }

    private void PalettePreset_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not Button btn) return;
        var preset = Presets.Palettes.FirstOrDefault(p => p.Name == btn.Tag?.ToString());
        if (preset != null) ApplyPalette(preset);
    }

    private void ApplyPalette(PalettePreset preset)
    {
        var s = App.Settings;
        s.BackgroundColors = preset.Colors.ToList();
        _selectedSlot = 0;
        App.NotifySettingsChanged(true);
        UpdateModeUi();
        RebuildSlots();
        SelectSlot(0, addRecent: false);
        BuildRecent();
    }

    private void RandomPalette_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var current = App.Settings.BackgroundColors;
        var candidates = Presets.Palettes
            .Where(p => !p.Colors.SequenceEqual(current, StringComparer.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 0) candidates = Presets.Palettes.ToList();
        var pick = candidates[Random.Shared.Next(candidates.Count)];
        ApplyPalette(pick);
        App.Shell?.ShowToast($"Палитра «{pick.Name}» применена");
    }

    // ── Гармония ───────────────────────────────────────────────────────────
    private void Harmony_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not Button btn) return;
        var s = App.Settings;
        if (s.BackgroundMode == BackgroundMode.Mono) return;
        int n = s.BackgroundColors.Count;
        if (n < 2) return;
        _selectedSlot = Math.Clamp(_selectedSlot, 0, n - 1);
        var baseColor = ColorUtils.Parse(s.BackgroundColors[_selectedSlot], Color.FromRgb(124, 92, 255));
        var (h, sat, val) = ColorUtils.RgbToHsv(baseColor);
        string mode = btn.Tag?.ToString() ?? "analog";
        double[] offsets = mode switch
        {
            "complement" => [180, 180, 180, 180, 180, 180],
            "triad" => [120, 240, 120, 240, 120, 240],
            _ => [-28, 28, -56, 56, -84, 84],
        };
        double ns = Math.Clamp(sat, 0.58, 0.95);
        double nv = Math.Clamp(val, 0.58, 0.92);
        var result = new List<string>();
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            if (i == _selectedSlot)
            {
                result.Add(ColorUtils.ToHex(baseColor));
                continue;
            }
            double off = offsets[k % offsets.Length];
            double v2 = Math.Clamp(nv * (0.82 + 0.08 * (k % 3)), 0.32, 0.96);
            double s2 = Math.Clamp(ns * (0.88 + 0.06 * (k % 2)), 0.35, 0.98);
            result.Add(ColorUtils.ToHex(ColorUtils.HsvToRgb(h + off, s2, v2)));
            k++;
        }
        s.BackgroundColors = result;
        App.NotifySettingsChanged(true);
        RebuildSlots();
        SelectSlot(_selectedSlot, addRecent: false);
        AddRecent(baseColor);
        App.Shell?.ShowToast("Палитра собрана по гармонии");
    }

    // ── Быстрые и недавние цвета ───────────────────────────────────────────
    private void BuildQuickColors()
    {
        QuickPanel.Children.Clear();
        foreach (var hex in Presets.QuickColors)
        {
            var c = ColorUtils.Parse(hex, Color.FromRgb(124, 92, 255));
            var btn = new Button
            {
                Style = TryFindResource("ColorDotButtonStyle") as Style,
                Background = Freeze(new SolidColorBrush(c)),
                ToolTip = hex,
                Tag = hex,
                FocusVisualStyle = null,
            };
            AutomationProperties.SetName(btn, "Быстрый цвет " + hex);
            btn.Click += QuickColor_Click;
            QuickPanel.Children.Add(btn);
        }
    }

    private void BuildRecent()
    {
        if (!IsInitialized) return;
        RecentPanel.Children.Clear();
        var recent = App.Settings.RecentColors;
        RecentEmpty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var hex in recent)
        {
            var c = ColorUtils.Parse(hex, Color.FromRgb(124, 92, 255));
            var btn = new Button
            {
                Style = TryFindResource("ColorDotButtonStyle") as Style,
                Background = Freeze(new SolidColorBrush(c)),
                ToolTip = hex,
                Tag = hex,
                FocusVisualStyle = null,
            };
            AutomationProperties.SetName(btn, "Недавний цвет " + hex);
            btn.Click += RecentColor_Click;
            RecentPanel.Children.Add(btn);
        }
    }

    private void QuickColor_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not Button btn) return;
        var c = ColorUtils.Parse(btn.Tag?.ToString(), Color.FromRgb(124, 92, 255));
        ApplyExternalColor(c);
    }

    private void RecentColor_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not Button btn) return;
        var c = ColorUtils.Parse(btn.Tag?.ToString(), Color.FromRgb(124, 92, 255));
        ApplyExternalColor(c);
    }

    private void AddRecent(Color c)
    {
        string hex = ColorUtils.ToHex(c);
        var list = App.Settings.RecentColors;
        list.RemoveAll(x => string.Equals(x, hex, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, hex);
        if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
        BuildRecent();
        App.ScheduleSave();
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        if (freezable.CanFreeze) freezable.Freeze();
        return freezable;
    }

    // ══════════════════════════ Запись ══════════════════════════

    private void BuildQualityCards()
    {
        QualityGrid.Children.Clear();
        _qualityButtons.Clear();
        foreach (var q in Presets.Qualities)
        {
            var root = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            var bars = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            foreach (var col in new[] { Color.FromRgb(124, 92, 255), Color.FromRgb(34, 211, 238), Color.FromRgb(244, 114, 182), Color.FromRgb(148, 163, 184) })
            {
                bars.Children.Add(new Border
                {
                    Width = 6,
                    Height = 14,
                    CornerRadius = new CornerRadius(2),
                    Background = Freeze(new SolidColorBrush(col)),
                    Margin = new Thickness(0, 0, 2, 0),
                });
            }
            var name = new TextBlock { Text = q.Name, FontSize = 13, FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            top.Children.Add(bars);
            top.Children.Add(name);
            var summary = new TextBlock { Text = q.Summary, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 0) };
            summary.SetResourceReference(TextBlock.ForegroundProperty, "TextAccentBrush");
            var desc = new TextBlock { Text = q.Description, FontSize = 11, TextWrapping = TextWrapping.Wrap, LineHeight = 16, Margin = new Thickness(0, 3, 0, 0) };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            root.Children.Add(top);
            root.Children.Add(summary);
            root.Children.Add(desc);

            var rb = new RadioButton
            {
                Style = TryFindResource("QualityCardStyle") as Style,
                GroupName = "QualityGroup",
                Tag = q.Value,
                Content = root,
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ToolTip = q.Description,
            };
            rb.SetValue(AutomationProperties.NameProperty, q.Name);
            rb.Checked += QualityCard_Checked;
            _qualityButtons.Add((q.Value, rb));
            QualityGrid.Children.Add(rb);
        }
    }

    private void QualityCard_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        if (sender is RadioButton rb && rb.Tag is GifQuality q)
        {
            App.Settings.Quality = q;
            App.NotifySettingsChanged(false);
            RefreshSummary();
        }
    }

    private void FpsControl_ValueChanged(object? sender, int fps)
    {
        if (_loading || !IsInitialized) return;
        App.Settings.Fps = Math.Clamp(fps, AppSettings.MinFps, AppSettings.MaxFps);
        App.NotifySettingsChanged(false);
        RefreshSummary();
    }

    private void BuildSizeChips()
    {
        SizeChipsPanel.Children.Clear();
        _sizeButtons.Clear();
        var options = new (int Mb, string Label)[]
        {
            (0, "Без лимита"), (5, "5 МБ"), (10, "10 МБ"), (20, "20 МБ"), (50, "50 МБ"), (100, "100 МБ"),
        };
        foreach (var (mb, label) in options)
        {
            var rb = new RadioButton
            {
                Style = TryFindResource("ChipRadioStyle") as Style,
                GroupName = "MaxSizeChoice",
                Content = label,
                Tag = mb,
                Margin = new Thickness(0, 0, 7, 7),
                Padding = new Thickness(12, 7, 12, 7),
                FontSize = 11.5,
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null,
            };
            AutomationProperties.SetName(rb, "Лимит " + label);
            rb.Checked += SizeChip_Checked;
            _sizeButtons.Add((mb, rb));
            SizeChipsPanel.Children.Add(rb);
        }
    }

    private void SizeChip_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || _suppressSize || !IsInitialized) return;
        if (sender is RadioButton rb && rb.Tag is int mb && mb != App.Settings.MaxFileSizeMb)
            SetMaxSize(mb, updateText: true);
    }

    private void SetSizeChipChecks(int mb)
    {
        _suppressSize = true;
        foreach (var (value, rb) in _sizeButtons)
            rb.IsChecked = value == mb;
        _suppressSize = false;
    }

    private void SetMaxSize(int mb, bool updateText)
    {
        mb = Math.Clamp(mb, 0, AppSettings.MaxFileSizeLimitMb);
        App.Settings.MaxFileSizeMb = mb;
        if (updateText)
        {
            _suppressSize = true;
            MaxSizeBox.Text = mb.ToString();
            _suppressSize = false;
        }
        ClearMaxSizeError();
        SetSizeChipChecks(mb);
        App.NotifySettingsChanged(false);
        RefreshSummary();
    }

    private void MaxSizeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSize || _loading || !IsInitialized) return;
        string text = MaxSizeBox.Text.Trim();
        if (text.Length == 0)
        {
            MaxSizeError.Visibility = Visibility.Collapsed;
            MaxSizeBox.ClearValue(TextBox.BorderBrushProperty);
            return;
        }
        if (int.TryParse(text, out int v) && v >= 0 && v <= AppSettings.MaxFileSizeLimitMb)
        {
            ClearMaxSizeError();
            App.Settings.MaxFileSizeMb = v;
            SetSizeChipChecks(v);
            App.NotifySettingsChanged(false);
            RefreshSummary();
        }
        else
        {
            ShowMaxSizeError();
        }
    }

    private void MaxSizeBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        string text = MaxSizeBox.Text.Trim();
        if (int.TryParse(text, out int v) && v >= 0 && v <= AppSettings.MaxFileSizeLimitMb)
        {
            _suppressSize = true;
            MaxSizeBox.Text = v.ToString();
            _suppressSize = false;
            ClearMaxSizeError();
            if (v != App.Settings.MaxFileSizeMb) SetMaxSize(v, updateText: false);
        }
        else
        {
            _suppressSize = true;
            MaxSizeBox.Text = App.Settings.MaxFileSizeMb.ToString();
            _suppressSize = false;
            ClearMaxSizeError();
        }
    }

    private void MaxSizeBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => c < '0' || c > '9');
    }

    private void MaxSizeBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (int.TryParse(MaxSizeBox.Text.Trim(), out int v) && v >= 0 && v <= AppSettings.MaxFileSizeLimitMb)
                SetMaxSize(v, updateText: true);
            else
                MaxSizeBox_LostFocus(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _suppressSize = true;
            MaxSizeBox.Text = App.Settings.MaxFileSizeMb.ToString();
            _suppressSize = false;
            ClearMaxSizeError();
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            SetMaxSize(App.Settings.MaxFileSizeMb + 5, updateText: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            SetMaxSize(Math.Max(0, App.Settings.MaxFileSizeMb - 5), updateText: true);
            e.Handled = true;
        }
    }

    private void ShowMaxSizeError()
    {
        MaxSizeError.Visibility = Visibility.Visible;
        MaxSizeBox.SetResourceReference(TextBox.BorderBrushProperty, "DangerBrush");
    }

    private void ClearMaxSizeError()
    {
        MaxSizeError.Visibility = Visibility.Collapsed;
        MaxSizeBox.ClearValue(TextBox.BorderBrushProperty);
    }

    private void BuildCountdownChips()
    {
        CountdownPanel.Children.Clear();
        _countdownButtons.Clear();
        var options = new (int Seconds, string Label)[] { (0, "Без отсчёта"), (3, "3 секунды"), (5, "5 секунд") };
        foreach (var (sec, label) in options)
        {
            var rb = new RadioButton
            {
                Style = TryFindResource("ChipRadioStyle") as Style,
                GroupName = "CountdownChoice",
                Content = label,
                Tag = sec,
                Margin = new Thickness(0, 0, 7, 7),
                Padding = new Thickness(12, 7, 12, 7),
                FontSize = 11.5,
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null,
            };
            AutomationProperties.SetName(rb, "Отсчёт " + label);
            rb.Checked += CountdownChip_Checked;
            _countdownButtons.Add((sec, rb));
            CountdownPanel.Children.Add(rb);
        }
    }

    private void CountdownChip_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        if (sender is RadioButton rb && rb.Tag is int sec)
        {
            App.Settings.CountdownSeconds = sec;
            App.NotifySettingsChanged(false);
            RefreshSummary();
        }
    }

    private void ShowCursorToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        App.Settings.ShowCursor = ShowCursorToggle.IsChecked == true;
        App.NotifySettingsChanged(false);
        RefreshSummary();
    }

    // ══════════════════════════ Система ══════════════════════════

    private void TrayToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        App.Settings.TrayOnClose = TrayToggle.IsChecked == true;
        App.NotifySettingsChanged(false);
    }

    private void AutoOpenToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        App.Settings.AutoOpenResult = AutoOpenToggle.IsChecked == true;
        App.NotifySettingsChanged(false);
    }

    private void StartupToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        bool want = StartupToggle.IsChecked == true;
        if (!App.StartupManager.SetEnabled(want))
        {
            _loading = true;
            StartupToggle.IsChecked = App.Settings.RunAtStartup;
            _loading = false;
            App.Shell?.ShowToast("Не удалось изменить автозапуск. Проверьте доступ к реестру.", error: true);
            return;
        }
        App.Settings.RunAtStartup = want;
        App.NotifySettingsChanged(false);
        App.Shell?.ShowToast(want ? "Автозапуск включён" : "Автозапуск выключен");
    }

    private void ChooseFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var dlg = new OpenFolderDialog
        {
            Title = "Выберите папку для сохранения GIF",
            InitialDirectory = Directory.Exists(App.Settings.SaveFolder) ? App.Settings.SaveFolder : AppPaths.DataDir,
            Multiselect = false,
        };
        var owner = Window.GetWindow(this);
        bool? ok = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
        if (ok != true) return;
        string folder = dlg.FolderName;
        if (string.IsNullOrWhiteSpace(folder)) return;
        try
        {
            Directory.CreateDirectory(folder);
            App.Settings.SaveFolder = folder;
            FolderPathText.Text = folder;
            FolderPathText.ToolTip = folder;
            App.NotifySettingsChanged(false);
            App.Shell?.ShowToast("Папка сохранения изменена");
        }
        catch (Exception ex)
        {
            App.Shell?.ShowToast("Не удалось использовать папку: " + ex.Message, error: true);
        }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e) => FileActions.OpenFolder(App.Settings.SaveFolder);

    private void FfmpegCheckButton_Click(object sender, RoutedEventArgs e)
    {
        App.Ffmpeg.Locate();
        UpdateFfmpegStatus();
        App.NotifySettingsChanged(false);
        App.Shell?.RefreshSidebar();
        App.Shell?.ShowToast(App.Ffmpeg.IsAvailable ? "FFmpeg найден — всё готово" : "ffmpeg.exe не найден рядом с приложением", error: !App.Ffmpeg.IsAvailable);
    }

    private void OpenLogsButton_Click(object sender, RoutedEventArgs e) => FileActions.OpenFolder(AppPaths.LogsDir);

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_resetArmed)
        {
            _resetArmed = true;
            ResetButton.Content = "Точно сбросить?";
            ResetHint.Visibility = Visibility.Visible;
            _resetTimer?.Stop();
            _resetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _resetTimer.Tick += (_, _) =>
            {
                _resetTimer?.Stop();
                DisarmReset();
            };
            _resetTimer.Start();
            return;
        }
        _resetTimer?.Stop();
        DisarmReset();
        App.ResetSettings();
        _selectedSlot = 0;
        LoadFromSettings();
        App.Shell?.RefreshSidebar();
        App.Shell?.ShowToast("Настройки сброшены к значениям по умолчанию");
    }

    private void DisarmReset()
    {
        _resetArmed = false;
        ResetButton.Content = "Сбросить настройки";
        ResetHint.Visibility = Visibility.Collapsed;
    }

    // ══════════════════════════ Discord Rich Presence ══════════════════════════

    private void BuildDiscordPresets()
    {
        _discordPresetButtons.Clear();
        DiscordPresetsPanel.Children.Clear();
        for (int i = 0; i < Presets.DiscordPresets.Count; i++)
        {
            var preset = Presets.DiscordPresets[i];
            var (a, b) = DiscordPresetTones[i % DiscordPresetTones.Length];

            var name = new TextBlock
            {
                Text = preset.Name,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 7, 0, 0),
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            var desc = new TextBlock
            {
                Text = preset.Description,
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 14,
                Margin = new Thickness(0, 3, 0, 0),
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

            var stack = new StackPanel();
            stack.Children.Add(new Border
            {
                Height = 4,
                Width = 38,
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = MakeDiscordGradient(a, b),
            });
            stack.Children.Add(name);
            stack.Children.Add(desc);

            var card = new RadioButton
            {
                Style = (Style)FindResource("ModeCardStyle"),
                GroupName = "DiscordPreset",
                Tag = preset.Name,
                Padding = new Thickness(10, 10, 10, 10),
                Margin = new Thickness(0, 0, 8, 8),
                Content = stack,
                ToolTip = preset.Description,
            };
            AutomationProperties.SetName(card, "Пресет: " + preset.Name);
            card.Checked += DiscordPreset_Checked;
            DiscordPresetsPanel.Children.Add(card);
            _discordPresetButtons.Add((preset, card));
        }
    }

    private static Brush MakeDiscordGradient(string a, string b)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(a), 0));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(b), 1));
        return brush;
    }

    private void LoadDiscordFromSettings()
    {
        _discordLoading = true;
        try
        {
            var s = App.Settings;
            DiscordEnabledToggle.IsChecked = s.DiscordEnabled;
            DiscordApplicationIdBox.Text = s.DiscordApplicationId;
            DiscordDetailsBox.Text = s.DiscordDetails;
            DiscordStateBox.Text = s.DiscordState;
            DiscordLargeImageBox.Text = s.DiscordLargeImage;
            DiscordLargeTextBox.Text = s.DiscordLargeText;
            DiscordSmallImageBox.Text = s.DiscordSmallImage;
            DiscordSmallTextBox.Text = s.DiscordSmallText;
            DiscordButton1LabelBox.Text = s.DiscordButton1Label;
            DiscordButton1UrlBox.Text = s.DiscordButton1Url;
            DiscordButton2LabelBox.Text = s.DiscordButton2Label;
            DiscordButton2UrlBox.Text = s.DiscordButton2Url;
            DiscordTimerToggle.IsChecked = s.DiscordShowTimer;
            SetDiscordModeChecks(s.DiscordMode);
            UpdateDiscordPresetSelection();
            UpdateDiscordModeUi();
            RefreshDiscordPreview();
            ApplyDiscordStatus(App.Discord?.Status);
        }
        finally
        {
            _discordLoading = false;
        }
    }

    private void UpdateDiscordUi()
    {
        if (!IsInitialized) return;
        ApplyDiscordStatus(App.Discord?.Status);
        RefreshDiscordPreview();
    }

    private void SetDiscordModeChecks(DiscordPresenceMode mode)
    {
        DiscordModeAuto.IsChecked = mode == DiscordPresenceMode.Auto;
        DiscordModeRecording.IsChecked = mode == DiscordPresenceMode.Recording;
        DiscordModeCreative.IsChecked = mode == DiscordPresenceMode.Creative;
        DiscordModeCustom.IsChecked = mode == DiscordPresenceMode.Custom;
        DiscordModeHidden.IsChecked = mode == DiscordPresenceMode.Hidden;
    }

    private void UpdateDiscordModeUi()
    {
        var mode = App.Settings.DiscordMode;
        DiscordModeDescription.Text = mode switch
        {
            DiscordPresenceMode.Auto => "Строки меняются сами: запись, сборка GIF, конвертация, текст и настройки. Картинки, кнопки и таймер берутся из полей ниже.",
            DiscordPresenceMode.Recording => "Всегда показывает запись области. Если сейчас идёт запись, таймер стартует вместе с ней; свои строки можно задать ниже.",
            DiscordPresenceMode.Creative => "Всегда показывает творческий процесс «Создаю GIF». Свои строки можно задать ниже.",
            DiscordPresenceMode.Custom => "Полностью ваши строки, картинки, кнопки и таймер. Если строки пустые, используются значения по умолчанию.",
            _ => "Активность не отправляется. Подключение к Discord не требуется; поля ниже сохраняются на случай возврата.",
        };

        bool auto = mode == DiscordPresenceMode.Auto;
        bool hidden = mode == DiscordPresenceMode.Hidden;
        DiscordCustomFields.IsEnabled = !hidden;
        DiscordDetailsBox.IsEnabled = !auto && !hidden;
        DiscordStateBox.IsEnabled = !auto && !hidden;
        DiscordCustomHint.Visibility = auto || hidden ? Visibility.Visible : Visibility.Collapsed;
        DiscordCustomHintText.Text = auto
            ? "В режиме «Авто» строки 1 и 2 определяются автоматически. Картинки, подписи, кнопки и таймер продолжают работать."
            : hidden
                ? "Режим «Скрыто»: активность не отправляется в Discord. Значения ниже сохранятся, когда вы вернёте другой режим."
                : "";
    }

    private void UpdateDiscordPresetSelection()
    {
        var s = App.Settings;
        bool previous = _discordLoading;
        _discordLoading = true;
        try
        {
            foreach (var (preset, root) in _discordPresetButtons)
                root.IsChecked = preset.Name == s.DiscordPreset;
            DiscordPresetLabel.Text = "Пресет: " + DiscordPresenceBuilder.PresetLabelFor(s.DiscordMode, s.DiscordPreset);
        }
        finally
        {
            _discordLoading = previous;
        }
    }

    private static bool DiscordStylingMatchesAutoPreset(AppSettings s)
    {
        var p = Presets.DiscordPresetByName("Авто");
        if (p == null) return false;
        return s.DiscordLargeImage == p.LargeImage
               && s.DiscordLargeText == p.LargeText
               && s.DiscordSmallImage == p.SmallImage
               && s.DiscordSmallText == p.SmallText
               && s.DiscordShowTimer == p.ShowTimer
               && s.DiscordButton1Label == p.Button1Label
               && s.DiscordButton1Url == p.Button1Url
               && s.DiscordButton2Label == p.Button2Label
               && s.DiscordButton2Url == p.Button2Url;
    }

    private void MarkDiscordCustom()
    {
        if (_discordLoading) return;
        var s = App.Settings;
        if (s.DiscordPreset == "Своё") return;
        s.DiscordPreset = "Своё";
        UpdateDiscordPresetSelection();
    }

    private void DiscordEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _discordLoading || !IsInitialized) return;
        App.Settings.DiscordEnabled = DiscordEnabledToggle.IsChecked == true;
        DiscordReconnectButton.IsEnabled = App.Settings.DiscordEnabled;
        App.NotifySettingsChanged(false);
    }

    private void DiscordMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || _discordLoading || !IsInitialized) return;
        if (sender is not RadioButton rb || !Enum.TryParse<DiscordPresenceMode>(rb.Tag?.ToString(), out var mode)) return;
        var s = App.Settings;
        if (s.DiscordMode == mode) return;

        // Если пользователь переключает режим с готового пресета, «Запись» и «Творчество»
        // показывают свои встроенные строки, а не текст прошлого пресета. Свои правки
        // (пресет «Своё») не затираем.
        bool wasPreset = s.DiscordPreset != "Своё";
        s.DiscordMode = mode;
        s.DiscordPreset = mode == DiscordPresenceMode.Auto && DiscordStylingMatchesAutoPreset(s)
            ? "Авто"
            : "Своё";
        if (wasPreset && mode is DiscordPresenceMode.Recording or DiscordPresenceMode.Creative)
        {
            s.DiscordDetails = "";
            s.DiscordState = "";
            DiscordDetailsBox.Text = "";
            DiscordStateBox.Text = "";
        }
        UpdateDiscordPresetSelection();
        UpdateDiscordModeUi();
        App.NotifySettingsChanged(false);
        RefreshDiscordPreview();
    }

    private void DiscordPreset_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || _discordLoading || !IsInitialized) return;
        if (sender is not RadioButton rb) return;
        var preset = Presets.DiscordPresetByName(rb.Tag?.ToString());
        if (preset != null) ApplyDiscordPreset(preset);
    }

    private void ApplyDiscordPreset(DiscordPreset preset)
    {
        bool previous = _discordLoading;
        _discordLoading = true;
        try
        {
            var s = App.Settings;
            s.DiscordMode = preset.Mode;
            s.DiscordPreset = preset.Name;
            s.DiscordDetails = preset.Details;
            s.DiscordState = preset.State;
            s.DiscordLargeImage = preset.LargeImage;
            s.DiscordLargeText = preset.LargeText;
            s.DiscordSmallImage = preset.SmallImage;
            s.DiscordSmallText = preset.SmallText;
            s.DiscordShowTimer = preset.ShowTimer;
            s.DiscordButton1Label = preset.Button1Label;
            s.DiscordButton1Url = preset.Button1Url;
            s.DiscordButton2Label = preset.Button2Label;
            s.DiscordButton2Url = preset.Button2Url;

            DiscordDetailsBox.Text = preset.Details;
            DiscordStateBox.Text = preset.State;
            DiscordLargeImageBox.Text = preset.LargeImage;
            DiscordLargeTextBox.Text = preset.LargeText;
            DiscordSmallImageBox.Text = preset.SmallImage;
            DiscordSmallTextBox.Text = preset.SmallText;
            DiscordButton1LabelBox.Text = preset.Button1Label;
            DiscordButton1UrlBox.Text = preset.Button1Url;
            DiscordButton2LabelBox.Text = preset.Button2Label;
            DiscordButton2UrlBox.Text = preset.Button2Url;
            DiscordTimerToggle.IsChecked = preset.ShowTimer;

            SetDiscordModeChecks(preset.Mode);
            UpdateDiscordPresetSelection();
            UpdateDiscordModeUi();
        }
        finally
        {
            _discordLoading = previous;
        }
        App.NotifySettingsChanged(false);
        RefreshDiscordPreview();
    }

    private void DiscordField_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading || _discordLoading || !IsInitialized) return;
        var s = App.Settings;
        if (ReferenceEquals(sender, DiscordDetailsBox))
            s.DiscordDetails = DiscordPresenceBuilder.CleanText(DiscordDetailsBox.Text, 128);
        else if (ReferenceEquals(sender, DiscordStateBox))
            s.DiscordState = DiscordPresenceBuilder.CleanText(DiscordStateBox.Text, 128);
        else if (ReferenceEquals(sender, DiscordLargeImageBox))
            s.DiscordLargeImage = DiscordPresenceBuilder.CleanText(DiscordLargeImageBox.Text, 512);
        else if (ReferenceEquals(sender, DiscordLargeTextBox))
            s.DiscordLargeText = DiscordPresenceBuilder.CleanText(DiscordLargeTextBox.Text, 128);
        else if (ReferenceEquals(sender, DiscordSmallImageBox))
            s.DiscordSmallImage = DiscordPresenceBuilder.CleanText(DiscordSmallImageBox.Text, 512);
        else if (ReferenceEquals(sender, DiscordSmallTextBox))
            s.DiscordSmallText = DiscordPresenceBuilder.CleanText(DiscordSmallTextBox.Text, 128);
        else if (ReferenceEquals(sender, DiscordButton1LabelBox))
            s.DiscordButton1Label = DiscordPresenceBuilder.CleanText(DiscordButton1LabelBox.Text, 32);
        else if (ReferenceEquals(sender, DiscordButton1UrlBox))
            s.DiscordButton1Url = DiscordPresenceBuilder.CleanText(DiscordButton1UrlBox.Text, 512);
        else if (ReferenceEquals(sender, DiscordButton2LabelBox))
            s.DiscordButton2Label = DiscordPresenceBuilder.CleanText(DiscordButton2LabelBox.Text, 32);
        else if (ReferenceEquals(sender, DiscordButton2UrlBox))
            s.DiscordButton2Url = DiscordPresenceBuilder.CleanText(DiscordButton2UrlBox.Text, 512);
        else
            return;

        MarkDiscordCustom();
        App.NotifySettingsChanged(false);
        RefreshDiscordPreview();
    }

    private void DiscordTimer_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _discordLoading || !IsInitialized) return;
        App.Settings.DiscordShowTimer = DiscordTimerToggle.IsChecked == true;
        MarkDiscordCustom();
        App.NotifySettingsChanged(false);
        RefreshDiscordPreview();
    }

    private void DiscordApplicationId_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _discordLoading || !IsInitialized) return;
        App.Settings.DiscordApplicationId = DiscordPresenceBuilder.NormalizeApplicationId(DiscordApplicationIdBox.Text);
        App.NotifySettingsChanged(false);
    }

    private void DiscordApplicationId_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading || _discordLoading || !IsInitialized) return;
        string normalized = DiscordPresenceBuilder.NormalizeApplicationId(DiscordApplicationIdBox.Text);
        if (DiscordApplicationIdBox.Text != normalized)
        {
            _discordLoading = true;
            try { DiscordApplicationIdBox.Text = normalized; }
            finally { _discordLoading = false; }
        }
        App.Settings.DiscordApplicationId = normalized;
        App.NotifySettingsChanged(false);
    }

    private void DiscordReconnect_Click(object sender, RoutedEventArgs e)
    {
        App.Discord?.Reconnect();
    }

    private void DiscordPortal_Click(object sender, RoutedEventArgs e)
    {
        FileActions.OpenUrl("https://discord.com/developers/applications");
    }

    private void OnDiscordStatusChanged(DiscordStatus status)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ApplyDiscordStatus(status));
            return;
        }
        ApplyDiscordStatus(status);
    }

    private void ApplyDiscordStatus(DiscordStatus? status)
    {
        if (!IsInitialized) return;
        status ??= new DiscordStatus(
            DiscordConnectionState.Disabled,
            "Rich Presence выключен",
            "Включите тумблер, чтобы показывать активность в Discord.");
        DiscordStatusText.Text = status.Text;
        DiscordStatusDetail.Text = status.Detail;
        string brushKey = status.State switch
        {
            DiscordConnectionState.Connected => "SuccessBrush",
            DiscordConnectionState.Connecting => "AccentBrush",
            DiscordConnectionState.Hidden => "WarningBrush",
            DiscordConnectionState.NoApplicationId => "WarningBrush",
            DiscordConnectionState.DiscordNotRunning => "WarningBrush",
            DiscordConnectionState.InvalidApplicationId => "DangerBrush",
            DiscordConnectionState.Error => "DangerBrush",
            _ => "TextMutedBrush",
        };
        DiscordStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brushKey);
        DiscordReconnectButton.IsEnabled = App.Settings.DiscordEnabled;
    }

    private void RefreshDiscordPreview()
    {
        if (!IsInitialized) return;
        var settings = App.Settings;
        var context = App.Shell?.DiscordContext ?? new DiscordPresenceContext(
            AppStartUnix: DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        DiscordActivityPlan plan;
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            plan = App.Discord?.BuildPreview(settings, context)
                   ?? DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(settings), context, now, now);
        }
        catch
        {
            plan = DiscordActivityPlan.Hidden;
        }

        bool hidden = !plan.Visible;
        PreviewDetails.Text = hidden ? "Rich Presence скрыт" : plan.Details;
        PreviewState.Text = hidden ? "Режим «Скрыто»: активность не отправляется" : plan.State;
        _discordPreviewStartUnix = plan.StartUnix;
        UpdateDiscordPreviewTimer();

        bool hasImage = !hidden && !string.IsNullOrEmpty(plan.LargeImage);
        PreviewAssetPill.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
        PreviewAssetText.Text = hasImage ? ShortenDiscordText(plan.LargeImage!, 20) : "";

        PreviewButtonsPanel.Children.Clear();
        if (!hidden)
        {
            foreach (var button in plan.Buttons)
            {
                var chip = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2D, 0x31)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0x4E, 0x50, 0x58)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(13, 7, 13, 7),
                    Margin = new Thickness(0, 0, 8, 8),
                    ToolTip = button.Url,
                    Child = new TextBlock
                    {
                        Text = button.Label,
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF3, 0xF5)),
                    },
                };
                PreviewButtonsPanel.Children.Add(chip);
            }
        }

        PreviewFooterText.Text = BuildDiscordPreviewFooter(plan, hidden);
        PreviewCard.Opacity = hidden ? 0.72 : 1.0;
    }

    private void UpdateDiscordPreviewTimer()
    {
        if (!IsInitialized) return;
        if (_discordPreviewStartUnix is long start)
        {
            PreviewTimerPanel.Visibility = Visibility.Visible;
            PreviewTimerText.Text = DiscordPresenceBuilder.FormatTimer(
                start, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        else
        {
            PreviewTimerPanel.Visibility = Visibility.Collapsed;
        }
    }

    private static string BuildDiscordPreviewFooter(DiscordActivityPlan plan, bool hidden)
    {
        if (hidden) return "Активность не отправляется в Discord.";
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(plan.LargeImage)) parts.Add($"картинка: {ShortenDiscordText(plan.LargeImage!, 30)}");
        if (!string.IsNullOrEmpty(plan.LargeText)) parts.Add($"подпись: «{ShortenDiscordText(plan.LargeText!, 36)}»");
        if (!string.IsNullOrEmpty(plan.SmallImage)) parts.Add($"малая: {ShortenDiscordText(plan.SmallImage!, 30)}");
        if (!string.IsNullOrEmpty(plan.SmallText)) parts.Add($"малая подпись: «{ShortenDiscordText(plan.SmallText!, 36)}»");
        if (plan.Buttons.Count > 0) parts.Add($"кнопок: {plan.Buttons.Count}");
        return parts.Count == 0
            ? "Иконка Screeny используется, если картинка не задана."
            : "Ассеты: " + string.Join(" · ", parts);
    }

    private static string ShortenDiscordText(string text, int maxLength)
    {
        if (text.Length <= maxLength) return text;
        return text[..Math.Max(1, maxLength - 1)] + "…";
    }
}
