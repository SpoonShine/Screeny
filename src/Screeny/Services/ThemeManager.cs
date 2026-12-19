using System.Windows;
using System.Windows.Media;
using Screeny.Models;

namespace Screeny.Services;

/// <summary>
/// Вычисляет адаптивную тему (светлую/тёмную) из палитры фона и обновляет DynamicResource-ки brush-ей.
/// Все элементы интерфейса используют эти ключи, поэтому фон, акценты и читаемость меняются на лету.
/// </summary>
public static class ThemeManager
{
    public static BackgroundSpec Background { get; private set; } =
        new() { Mode = BackgroundMode.Gradient, Colors = [Color.FromRgb(8, 11, 26)], Angle = 135 };

    public static bool IsLight { get; private set; }
    public static Color Accent { get; private set; } = Color.FromRgb(124, 92, 255);
    public static Color Accent2 { get; private set; } = Color.FromRgb(34, 211, 238);
    public static Color AccentText { get; private set; } = Color.FromRgb(167, 139, 250);
    public static Color TextOnAccent { get; private set; } = Colors.White;
    public static Color BaseColor { get; private set; } = Color.FromRgb(8, 11, 26);
    public static Color PrimaryText { get; private set; } = Color.FromRgb(248, 250, 252);

    public static event EventHandler? ThemeChanged;

    public static void Apply(AppSettings settings)
    {
        var colors = new List<Color>();
        foreach (var hex in settings.BackgroundColors)
            colors.Add(ColorUtils.Parse(hex, Color.FromRgb(8, 11, 26)));
        if (colors.Count == 0) colors.Add(Color.FromRgb(8, 11, 26));

        bool light = ColorUtils.PaletteIsLight(colors);
        IsLight = light;

        var rawAccent = ColorUtils.PickAccent(colors);
        int accentIndex = -1;
        for (int i = 0; i < colors.Count; i++)
            if (colors[i] == rawAccent) { accentIndex = i; break; }

        Color rawAccent2;
        if (colors.Count > 1)
        {
            rawAccent2 = ColorUtils.PickAccent(colors, accentIndex);
            if (rawAccent2 == rawAccent)
                rawAccent2 = ColorUtils.RotateHue(rawAccent, 42);
        }
        else
        {
            rawAccent2 = ColorUtils.RotateHue(rawAccent, 42);
        }

        Accent = ColorUtils.EnsureAccent(rawAccent, light);
        Accent2 = ColorUtils.EnsureAccent(rawAccent2, light);
        if (Accent2 == Accent)
            Accent2 = ColorUtils.EnsureAccent(ColorUtils.RotateHue(Accent, 46), light);
        AccentText = ColorUtils.EnsureAccentText(Accent, light);
        TextOnAccent = ColorUtils.ForegroundOn(Accent);

        BaseColor = light
            ? ColorUtils.Lighten(colors[0], 0.72)
            : ColorUtils.Darken(colors[0], 0.35);
        PrimaryText = light ? Color.FromRgb(11, 18, 32) : Color.FromRgb(248, 250, 252);

        Background = new BackgroundSpec
        {
            Mode = settings.BackgroundMode,
            Colors = colors,
            Angle = settings.GradientAngle,
        };

        var res = Application.Current?.Resources;
        if (res == null) return;

        Color textPrimary, textSecondary, textMuted;
        Color surface, surfaceStrong, surfaceAlt, surfaceHover, sidebar, input, inputHover;
        Color buttonSurface, buttonHover, border, borderStrong, overlay, scrim, stage, scrollThumb, track, toggleOff, divider;
        Color danger, dangerSoft, success, successSoft, warning, warningSoft;

        if (light)
        {
            textPrimary = Color.FromRgb(11, 18, 32);
            textSecondary = Color.FromRgb(51, 65, 85);
            textMuted = Color.FromRgb(100, 116, 139);
            surface = Color.FromArgb(0xDB, 0xFF, 0xFF, 0xFF);
            surfaceStrong = Color.FromArgb(0xF7, 0xFF, 0xFF, 0xFF);
            surfaceAlt = Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF);
            surfaceHover = Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF);
            sidebar = Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF);
            input = Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF);
            inputHover = Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF);
            buttonSurface = Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF);
            buttonHover = Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF);
            border = Color.FromArgb(0x22, 15, 23, 42);
            borderStrong = Color.FromArgb(0x3D, 15, 23, 42);
            overlay = Color.FromArgb(0xA6, 8, 11, 20);
            scrim = Color.FromArgb(0x12, 255, 255, 255);
            stage = Color.FromArgb(0xEB, 8, 11, 20);
            scrollThumb = Color.FromArgb(0x55, 15, 23, 42);
            track = Color.FromArgb(0x33, 15, 23, 42);
            toggleOff = Color.FromRgb(182, 194, 210);
            divider = Color.FromArgb(0x1F, 15, 23, 42);
            danger = Color.FromRgb(220, 38, 38);
            dangerSoft = Color.FromArgb(0x22, 220, 38, 38);
            success = Color.FromRgb(5, 150, 105);
            successSoft = Color.FromArgb(0x22, 5, 150, 105);
            warning = Color.FromRgb(217, 119, 6);
            warningSoft = Color.FromArgb(0x22, 217, 119, 6);
        }
        else
        {
            textPrimary = Color.FromRgb(248, 250, 252);
            textSecondary = Color.FromRgb(203, 213, 232);
            textMuted = Color.FromRgb(139, 155, 180);
            surface = Color.FromArgb(0xC4, 13, 18, 32);
            surfaceStrong = Color.FromArgb(0xF5, 11, 15, 27);
            surfaceAlt = Color.FromArgb(0x8C, 21, 27, 46);
            surfaceHover = Color.FromArgb(0x24, 255, 255, 255);
            sidebar = Color.FromArgb(0xAA, 8, 11, 22);
            input = Color.FromArgb(0x80, 6, 9, 18);
            inputHover = Color.FromArgb(0xA6, 12, 16, 30);
            buttonSurface = Color.FromArgb(0x1A, 255, 255, 255);
            buttonHover = Color.FromArgb(0x2E, 255, 255, 255);
            border = Color.FromArgb(0x26, 255, 255, 255);
            borderStrong = Color.FromArgb(0x47, 255, 255, 255);
            overlay = Color.FromArgb(0xB8, 6, 8, 16);
            scrim = Color.FromArgb(0x1C, 0, 0, 0);
            stage = Color.FromArgb(0xCC, 6, 9, 17);
            scrollThumb = Color.FromArgb(0x55, 255, 255, 255);
            track = Color.FromArgb(0x30, 255, 255, 255);
            toggleOff = Color.FromArgb(0x55, 255, 255, 255);
            divider = Color.FromArgb(0x22, 255, 255, 255);
            danger = Color.FromRgb(255, 107, 129);
            dangerSoft = Color.FromArgb(0x2E, 255, 107, 129);
            success = Color.FromRgb(52, 211, 153);
            successSoft = Color.FromArgb(0x26, 52, 211, 153);
            warning = Color.FromRgb(251, 191, 36);
            warningSoft = Color.FromArgb(0x26, 251, 191, 36);
        }

        SetBrush(res, "WindowBackgroundBrush", BaseColor);
        SetBrush(res, "TextPrimaryBrush", textPrimary);
        SetBrush(res, "TextSecondaryBrush", textSecondary);
        SetBrush(res, "TextMutedBrush", textMuted);
        SetBrush(res, "TextOnAccentBrush", TextOnAccent);
        SetBrush(res, "TextAccentBrush", AccentText);
        SetBrush(res, "SurfaceBrush", surface);
        SetBrush(res, "SurfaceStrongBrush", surfaceStrong);
        SetBrush(res, "SurfaceAltBrush", surfaceAlt);
        SetBrush(res, "SurfaceHoverBrush", surfaceHover);
        SetBrush(res, "SidebarBrush", sidebar);
        SetBrush(res, "InputBrush", input);
        SetBrush(res, "InputHoverBrush", inputHover);
        SetBrush(res, "ButtonSurfaceBrush", buttonSurface);
        SetBrush(res, "ButtonSurfaceHoverBrush", buttonHover);
        SetBrush(res, "BorderBrush", border);
        SetBrush(res, "BorderStrongBrush", borderStrong);
        SetBrush(res, "AccentBrush", Accent);
        SetBrush(res, "Accent2Brush", Accent2);
        SetBrush(res, "AccentSoftBrush", ColorUtils.WithAlpha(Accent, 0x2E));
        SetBrush(res, "AccentSoftStrongBrush", ColorUtils.WithAlpha(Accent, 0x4D));
        SetBrush(res, "AccentBorderBrush", ColorUtils.WithAlpha(Accent, 0xA6));
        SetBrush(res, "AccentGlowBrush", ColorUtils.WithAlpha(Accent, 0x66));
        SetBrush(res, "DangerBrush", danger);
        SetBrush(res, "DangerSoftBrush", dangerSoft);
        SetBrush(res, "SuccessBrush", success);
        SetBrush(res, "SuccessSoftBrush", successSoft);
        SetBrush(res, "WarningBrush", warning);
        SetBrush(res, "WarningSoftBrush", warningSoft);
        SetBrush(res, "OverlayBrush", overlay);
        SetBrush(res, "ScrimBrush", scrim);
        SetBrush(res, "StageBrush", stage);
        SetBrush(res, "ScrollThumbBrush", scrollThumb);
        SetBrush(res, "TrackBrush", track);
        SetBrush(res, "ToggleOffBrush", toggleOff);
        SetBrush(res, "DividerBrush", divider);

        var grad = new LinearGradientBrush(Accent, Accent2, new Point(0, 0), new Point(1, 1));
        grad.Freeze();
        res["AccentGradientBrush"] = grad;

        var hero = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };
        hero.GradientStops.Add(new GradientStop(Accent, 0));
        hero.GradientStops.Add(new GradientStop(Accent2, 1));
        hero.Freeze();
        res["AccentGradientHorizontalBrush"] = hero;

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void SetBrush(ResourceDictionary res, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }

    /// <summary>Публичный помощник: получить текущий цвет в формате System.Drawing для WinForms-оверлеев.</summary>
    public static System.Drawing.Color ToDrawing(Color c) => System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
}
