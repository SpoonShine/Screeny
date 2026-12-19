using System.Globalization;
using System.Windows.Media;

namespace Screeny.Services;

/// <summary>Цветовые преобразования, светимость и подбор акцентов для адаптивной темы.</summary>
public static class ColorUtils
{
    public static Color Parse(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var s = hex.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length == 4)
            s = $"#{s[1]}{s[1]}{s[2]}{s[2]}{s[3]}{s[3]}";
        if (s.Length != 7) return fallback;
        try
        {
            return Color.FromRgb(
                byte.Parse(s.AsSpan(1, 2), NumberStyles.HexNumber),
                byte.Parse(s.AsSpan(3, 2), NumberStyles.HexNumber),
                byte.Parse(s.AsSpan(5, 2), NumberStyles.HexNumber));
        }
        catch
        {
            return fallback;
        }
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    public static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    public static double ContrastRatio(Color a, Color b)
    {
        double la = RelativeLuminance(a), lb = RelativeLuminance(b);
        double hi = Math.Max(la, lb), lo = Math.Min(la, lb);
        return (hi + 0.05) / (lo + 0.05);
    }

    public static Color Blend(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static Color Lighten(Color c, double amount) => Blend(c, Colors.White, amount);

    public static Color Darken(Color c, double amount) => Blend(c, Colors.Black, amount);

    public static (double H, double S, double V) RgbToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double d = max - min;
        double h = 0;
        if (d > 1e-9)
        {
            if (Math.Abs(max - r) < 1e-9) h = 60 * (((g - b) / d) % 6);
            else if (Math.Abs(max - g) < 1e-9) h = 60 * (((b - r) / d) + 2);
            else h = 60 * (((r - g) / d) + 4);
        }
        if (h < 0) h += 360;
        double s = max <= 1e-9 ? 0 : d / max;
        return (h, s, max);
    }

    public static Color HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        double c = v * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = v - c;
        double r, g, b;
        if (h < 60) { r = c; g = x; b = 0; }
        else if (h < 120) { r = x; g = c; b = 0; }
        else if (h < 180) { r = 0; g = c; b = x; }
        else if (h < 240) { r = 0; g = x; b = c; }
        else if (h < 300) { r = x; g = 0; b = c; }
        else { r = c; g = 0; b = x; }
        return Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }

    public static Color RotateHue(Color c, double degrees)
    {
        var (h, s, v) = RgbToHsv(c);
        return HsvToRgb(h + degrees, s, v);
    }

    public static Color MixHsv(Color c, double hueShift, double satMul, double valMul)
    {
        var (h, s, v) = RgbToHsv(c);
        return HsvToRgb(h + hueShift, s * satMul, v * valMul);
    }

    /// <summary>Средняя относительная яркость палитры — определяет светлую или тёмную тему.</summary>
    public static double AverageLuminance(IReadOnlyList<Color> colors)
    {
        if (colors.Count == 0) return 0;
        double sum = 0;
        foreach (var c in colors) sum += RelativeLuminance(c);
        return sum / colors.Count;
    }

    public static bool PaletteIsLight(IReadOnlyList<Color> colors) => AverageLuminance(colors) > 0.56;

    /// <summary>Подбирает выразительный цвет-акцент из палитры фона.</summary>
    public static Color PickAccent(IReadOnlyList<Color> colors, int skipIndex = -1)
    {
        Color best = colors.Count > 0 ? colors[0] : Color.FromRgb(124, 92, 255);
        double bestScore = double.NegativeInfinity;
        for (int i = 0; i < colors.Count; i++)
        {
            if (i == skipIndex) continue;
            var c = colors[i];
            var (_, s, v) = RgbToHsv(c);
            double lum = RelativeLuminance(c);
            double score = s * 0.9 + Math.Min(lum, 0.7) * 0.55 + v * 0.25;
            if (score > bestScore) { bestScore = score; best = c; }
        }
        return best;
    }

    /// <summary>Меняет яркость, подмешивая белый или чёрный, чтобы попасть в целевой диапазон.</summary>
    public static Color AdjustLuminance(Color c, double target)
    {
        double current = RelativeLuminance(c);
        if (Math.Abs(current - target) < 0.004) return c;
        Color toward = current < target ? Colors.White : Colors.Black;
        double lo = 0, hi = 1;
        Color result = c;
        for (int i = 0; i < 24; i++)
        {
            double mid = (lo + hi) / 2;
            var candidate = Blend(c, toward, mid);
            double lum = RelativeLuminance(candidate);
            if (Math.Abs(lum - target) < 0.002) { result = candidate; break; }
            if (current < target)
            {
                if (lum < target) lo = mid; else hi = mid;
            }
            else
            {
                if (lum > target) lo = mid; else hi = mid;
            }
            result = candidate;
        }
        return result;
    }

    public static Color EnsureAccent(Color c, bool lightTheme)
    {
        double lum = RelativeLuminance(c);
        if (lightTheme)
        {
            if (lum > 0.46) return AdjustLuminance(c, 0.40);
            if (lum < 0.20) return AdjustLuminance(c, 0.28);
            return c;
        }
        if (lum < 0.38) return AdjustLuminance(c, 0.46);
        if (lum > 0.74) return AdjustLuminance(c, 0.66);
        return c;
    }

    public static Color EnsureAccentText(Color accent, bool lightTheme)
    {
        double lum = RelativeLuminance(accent);
        if (lightTheme)
            return lum > 0.34 ? AdjustLuminance(accent, 0.27) : accent;
        return lum < 0.60 ? AdjustLuminance(accent, 0.68) : accent;
    }

    public static Color ForegroundOn(Color background)
    {
        double lum = RelativeLuminance(background);
        double contrastWhite = 1.05 / (lum + 0.05);
        double contrastBlack = (lum + 0.05) / 0.05;
        return contrastBlack >= contrastWhite ? Color.FromRgb(10, 12, 22) : Colors.White;
    }

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }
}
