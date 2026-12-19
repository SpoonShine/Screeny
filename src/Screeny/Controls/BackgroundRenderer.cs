using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screeny.Models;
using Screeny.Services;

namespace Screeny.Controls;

/// <summary>
/// Рисует пять режимов фона: многоцветный градиент, моно, сияние, волны и закат.
/// Используется и главным фоном приложения, и превью-карточками, поэтому выглядит одинаково везде.
/// </summary>
public static class BackgroundRenderer
{
    private static readonly Lazy<ImageBrush> GrainDark = new(() => BuildGrain(true));
    private static readonly Lazy<ImageBrush> GrainLight = new(() => BuildGrain(false));

    public static bool IsAnimated(BackgroundMode mode) =>
        mode is BackgroundMode.Aurora or BackgroundMode.Waves or BackgroundMode.Sunset;

    public static void Draw(DrawingContext dc, Rect rect, BackgroundSpec spec, double time, double cornerRadius = 0)
    {
        if (rect.Width < 2 || rect.Height < 2) return;
        var colors = spec.Colors.Count > 0
            ? spec.Colors.ToList()
            : [Color.FromRgb(8, 11, 26), Color.FromRgb(67, 56, 202), Color.FromRgb(14, 165, 233)];

        bool light = ColorUtils.PaletteIsLight(colors);
        var clip = cornerRadius > 0
            ? new RectangleGeometry(rect, cornerRadius, cornerRadius)
            : new RectangleGeometry(rect);
        dc.PushClip(clip);
        try
        {
            switch (spec.Mode)
            {
                case BackgroundMode.Gradient:
                    DrawGradient(dc, rect, colors, spec.Angle, light);
                    break;
                case BackgroundMode.Mono:
                    DrawMono(dc, rect, colors, light);
                    break;
                case BackgroundMode.Aurora:
                    DrawAurora(dc, rect, colors, light, time);
                    break;
                case BackgroundMode.Waves:
                    DrawWaves(dc, rect, colors, light, time);
                    break;
                case BackgroundMode.Sunset:
                    DrawSunset(dc, rect, colors, light, time);
                    break;
            }
            DrawGrain(dc, rect, light);
            DrawVignette(dc, rect, light);
        }
        finally
        {
            dc.Pop();
        }
    }

    // ── Градиент ─────────────────────────────────────────────────────────────
    private static void DrawGradient(DrawingContext dc, Rect r, List<Color> colors, double angle, bool light)
    {
        var (start, end) = AngleEndpoints(angle);
        var stops = new GradientStopCollection();
        for (int i = 0; i < colors.Count; i++)
            stops.Add(new GradientStop(colors[i], colors.Count == 1 ? 0 : i / (double)(colors.Count - 1)));
        var brush = new LinearGradientBrush(stops, start, end)
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        brush.Freeze();
        dc.DrawRectangle(brush, null, r);

        // Объём: световое пятно из самого яркого цвета и мягкая тень в противоположном углу.
        var glowColor = ColorUtils.PickAccent(colors);
        var glow = Radial(glowColor, light ? 0.40 : 0.46, light ? 0.18 : 0.22);
        dc.DrawEllipse(glow, null, new Point(r.X + r.Width * 0.80, r.Y + r.Height * 0.12),
            r.Width * 0.66, r.Height * 0.72);

        var shadeColor = light ? Colors.White : Colors.Black;
        var shade = Radial(shadeColor, light ? 0.48 : 0.42, light ? 0.20 : 0.16);
        dc.DrawEllipse(shade, null, new Point(r.X + r.Width * 0.10, r.Y + r.Height * 0.94),
            r.Width * 0.72, r.Height * 0.66);
    }

    // ── Моно ─────────────────────────────────────────────────────────────────
    private static void DrawMono(DrawingContext dc, Rect r, List<Color> colors, bool light)
    {
        var c = colors[0];
        Color top, bottom, glowColor;
        if (light)
        {
            top = ColorUtils.AdjustLuminance(ColorUtils.Lighten(c, 0.42), 0.82);
            bottom = ColorUtils.AdjustLuminance(ColorUtils.Lighten(c, 0.08), 0.58);
            glowColor = ColorUtils.Lighten(c, 0.55);
        }
        else
        {
            top = ColorUtils.AdjustLuminance(ColorUtils.Lighten(c, 0.18), 0.14);
            bottom = ColorUtils.AdjustLuminance(ColorUtils.Darken(c, 0.45), 0.018);
            glowColor = ColorUtils.Lighten(c, 0.32);
        }

        var bg = new LinearGradientBrush(top, bottom, new Point(0.1, 0), new Point(0.9, 1))
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        bg.Freeze();
        dc.DrawRectangle(bg, null, r);

        // Крупное световое пятно, повторяющее оттенок пользователя.
        var glow = Radial(glowColor, light ? 0.55 : 0.42, light ? 0.28 : 0.20);
        dc.DrawEllipse(glow, null, new Point(r.X + r.Width * 0.72, r.Y + r.Height * 0.26),
            r.Width * 0.62, r.Height * 0.72);

        // Тонкая световая дуга для глубины.
        var arcColor = ColorUtils.WithAlpha(light ? ColorUtils.Darken(c, 0.15) : ColorUtils.Lighten(c, 0.55), light ? (byte)40 : (byte)46);
        var pen = new Pen(new SolidColorBrush(arcColor), Math.Max(1.0, r.Height * 0.003));
        pen.Freeze();
        var arcCenter = new Point(r.X + r.Width * 0.86, r.Y + r.Height * 0.84);
        dc.DrawEllipse(null, pen, arcCenter, r.Width * 0.46, r.Height * 0.58);
        var arcCenter2 = new Point(r.X + r.Width * 0.90, r.Y + r.Height * 0.90);
        dc.DrawEllipse(null, pen, arcCenter2, r.Width * 0.32, r.Height * 0.42);

        var shade = Radial(light ? Colors.White : Colors.Black, light ? 0.32 : 0.36, 0.12);
        dc.DrawEllipse(shade, null, new Point(r.X + r.Width * 0.05, r.Y + r.Height), r.Width * 0.75, r.Height * 0.6);
    }

    // ── Сияние / Aurora ──────────────────────────────────────────────────────
    private static void DrawAurora(DrawingContext dc, Rect r, List<Color> colors, bool light, double t)
    {
        Color baseColor = light
            ? ColorUtils.AdjustLuminance(ColorUtils.Lighten(colors[0], 0.72), 0.86)
            : ColorUtils.AdjustLuminance(ColorUtils.Darken(colors[0], 0.64), 0.035);
        dc.DrawRectangle(new SolidColorBrush(baseColor), null, r);

        double min = Math.Min(r.Width, r.Height);
        double max = Math.Max(r.Width, r.Height);

        // Мягкая подложка, чтобы пятна не выглядели плоскими.
        var wash = Radial(light ? Colors.White : ColorUtils.Lighten(colors[0], 0.1), light ? 0.55 : 0.4, 0.2);
        dc.DrawEllipse(wash, null, new Point(r.X + r.Width * 0.5, r.Y + r.Height * 0.48), max * 0.72, max * 0.72);

        for (int i = 0; i < colors.Count; i++)
        {
            var c = colors[i];
            double seed = i * 1.73 + 0.6;
            double phase = t * (0.14 + 0.035 * (i % 3)) + seed;
            double x = 0.5 + 0.38 * Math.Sin(phase * 0.92 + seed * 1.31);
            double y = 0.5 + 0.34 * Math.Cos(phase * 0.77 + seed * 0.87);
            double rx = r.Width * (0.42 + 0.10 * Math.Sin(phase * 1.11 + i * 0.9));
            double ry = r.Height * (0.58 + 0.14 * Math.Cos(phase * 0.95 + i * 0.7));
            var glow = Radial(c, light ? 0.66 : 0.88, light ? 0.38 : 0.52, 0.46);
            dc.DrawEllipse(glow, null, new Point(r.X + r.Width * x, r.Y + r.Height * y), rx, ry);
        }

        // Тёплый акцент в верхнем углу — лёгкий блик.
        var accent = ColorUtils.PickAccent(colors);
        var accentGlow = Radial(light ? Colors.White : ColorUtils.Lighten(accent, 0.25), light ? 0.5 : 0.32, 0.14);
        dc.DrawEllipse(accentGlow, null, new Point(r.X + r.Width * 0.18, r.Y + r.Height * 0.12), min * 0.9, min * 0.9);
    }

    // ── Волны ────────────────────────────────────────────────────────────────
    private static void DrawWaves(DrawingContext dc, Rect r, List<Color> colors, bool light, double t)
    {
        Color top = light
            ? ColorUtils.AdjustLuminance(ColorUtils.Lighten(colors[0], 0.55), 0.84)
            : ColorUtils.AdjustLuminance(ColorUtils.Darken(colors[0], 0.62), 0.045);
        Color bottom = light
            ? ColorUtils.AdjustLuminance(ColorUtils.Lighten(colors[^1], 0.20), 0.60)
            : ColorUtils.AdjustLuminance(ColorUtils.Darken(colors[^1], 0.48), 0.028);

        var bg = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(1, 1))
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        bg.Freeze();
        dc.DrawRectangle(bg, null, r);

        var glow = Radial(light ? colors[^1] : ColorUtils.Lighten(colors[^1], 0.25), light ? 0.34 : 0.40, 0.15);
        dc.DrawEllipse(glow, null, new Point(r.X + r.Width * 0.78, r.Y + r.Height * 0.18), r.Width * 0.62, r.Height * 0.6);

        int layers = Math.Max(5, colors.Count + 1);
        for (int layer = 0; layer < layers; layer++)
        {
            double depth = layers == 1 ? 0 : layer / (double)(layers - 1);
            var baseColor = colors[(colors.Count - 1 - (layer % colors.Count) + colors.Count) % colors.Count];
            if (layer == 0) baseColor = ColorUtils.PickAccent(colors);
            var c = light ? ColorUtils.Lighten(baseColor, depth * 0.12) : ColorUtils.Darken(baseColor, depth * 0.24);
            byte alpha = (byte)Math.Round((light ? 0.42 : 0.48) * 255);
            var fill = new SolidColorBrush(ColorUtils.WithAlpha(c, alpha));
            fill.Freeze();

            double baseY = r.Y + r.Height * (0.34 + 0.58 * depth);
            double amp = r.Height * (0.052 + 0.026 * Math.Sin(layer * 1.31 + 0.8));
            double phase = t * (0.24 + 0.035 * layer) + layer * 1.42;
            double freq = 1.4 + 0.22 * (layer % 3);

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                int steps = 56;
                ctx.BeginFigure(new Point(r.X - 2, r.Bottom + 2), true, true);
                for (int s = 0; s <= steps; s++)
                {
                    double u = s / (double)steps;
                    double x = r.X + r.Width * u;
                    double wave = Math.Sin(u * Math.PI * 2 * freq + phase) * amp
                                  + Math.Sin(u * Math.PI * 2 * (freq * 1.9) - phase * 1.35 + layer) * amp * 0.38;
                    double y = baseY + wave;
                    ctx.LineTo(new Point(x, y), true, false);
                }
                ctx.LineTo(new Point(r.Right + 2, r.Bottom + 2), true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(fill, null, geo);

            // Тонкий блик по гребню волны.
            var crest = new Pen(new SolidColorBrush(ColorUtils.WithAlpha(light ? Colors.White : ColorUtils.Lighten(baseColor, 0.45), (byte)(light ? 70 : 62))), 1.2);
            crest.Freeze();
            var crestGeo = new StreamGeometry();
            using (var ctx = crestGeo.Open())
            {
                int steps = 56;
                bool first = true;
                for (int s = 0; s <= steps; s++)
                {
                    double u = s / (double)steps;
                    double x = r.X + r.Width * u;
                    double wave = Math.Sin(u * Math.PI * 2 * freq + phase) * amp
                                  + Math.Sin(u * Math.PI * 2 * (freq * 1.9) - phase * 1.35 + layer) * amp * 0.38;
                    double y = baseY + wave;
                    if (first) { ctx.BeginFigure(new Point(x, y), false, false); first = false; }
                    else ctx.LineTo(new Point(x, y), true, false);
                }
            }
            crestGeo.Freeze();
            dc.DrawGeometry(null, crest, crestGeo);
        }
    }

    // ── Закат ────────────────────────────────────────────────────────────────
    private static void DrawSunset(DrawingContext dc, Rect r, List<Color> colors, bool light, double t)
    {
        var rawAccent = ColorUtils.PickAccent(colors);
        Color top, middle, horizon, bottom;
        if (light)
        {
            top = ColorUtils.AdjustLuminance(ColorUtils.Lighten(colors[0], 0.42), 0.86);
            middle = ColorUtils.AdjustLuminance(colors[Math.Min(1, colors.Count - 1)], 0.76);
            horizon = ColorUtils.AdjustLuminance(rawAccent, 0.66);
            bottom = ColorUtils.AdjustLuminance(ColorUtils.Darken(rawAccent, 0.22), 0.46);
        }
        else
        {
            top = ColorUtils.AdjustLuminance(ColorUtils.Darken(colors[0], 0.45), 0.022);
            middle = ColorUtils.AdjustLuminance(colors[Math.Min(1, colors.Count - 1)], 0.075);
            horizon = ColorUtils.AdjustLuminance(rawAccent, 0.42);
            bottom = ColorUtils.AdjustLuminance(ColorUtils.Darken(rawAccent, 0.32), 0.035);
        }

        var stops = new GradientStopCollection
        {
            new(top, 0),
            new(middle, 0.46),
            new(ColorUtils.Blend(middle, horizon, 0.65), 0.68),
            new(horizon, 0.78),
            new(bottom, 1),
        };
        var bg = new LinearGradientBrush(stops, new Point(0.5, 0), new Point(0.5, 1))
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        bg.Freeze();
        dc.DrawRectangle(bg, null, r);

        double min = Math.Min(r.Width, r.Height);
        double sunX = r.X + r.Width * 0.73;
        double sunY = r.Y + r.Height * 0.61;
        double pulse = 0.5 + 0.5 * Math.Sin(t * 0.55);

        // Звёзды в верхней части (только для тёмной темы).
        if (!light)
        {
            for (int i = 0; i < 46; i++)
            {
                double sx = Frac(Math.Sin(i * 12.9898 + 4.1414) * 43758.5453);
                double sy = Frac(Math.Sin(i * 78.233 + 1.337) * 12543.123);
                if (sy > 0.58) continue;
                double twinkle = 0.35 + 0.35 * (0.5 + 0.5 * Math.Sin(t * (0.7 + (i % 5) * 0.16) + i * 1.7));
                byte a = (byte)(twinkle * 180);
                var starBrush = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255));
                starBrush.Freeze();
                double rad = 0.8 + (i % 4) * 0.28;
                dc.DrawEllipse(starBrush, null, new Point(r.X + sx * r.Width, r.Y + sy * r.Height * 0.62), rad, rad);
            }
        }

        // Сияние светила.
        var glowColor = light ? ColorUtils.Lighten(rawAccent, 0.35) : ColorUtils.Lighten(rawAccent, 0.22);
        var glow = Radial(glowColor, light ? 0.50 : 0.62, light ? 0.24 : 0.34, 0.42);
        dc.DrawEllipse(glow, null, new Point(sunX, sunY), min * 0.68, min * 0.68);

        // Горизонтальная дымка у горизонта.
        var haze = Radial(glowColor, light ? 0.34 : 0.42, 0.16, 0.48);
        dc.DrawEllipse(haze, null, new Point(r.X + r.Width * 0.56, r.Y + r.Height * 0.74), r.Width * 0.72, r.Height * 0.22);

        // Диск солнца.
        double sunR = min * (0.09 + 0.003 * pulse);
        var sunStops = new GradientStopCollection
        {
            new(ColorUtils.Lighten(glowColor, 0.62), 0),
            new(ColorUtils.Lighten(glowColor, 0.25), 0.55),
            new(rawAccent, 1),
        };
        var sunBrush = new RadialGradientBrush(sunStops)
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.42, 0.38),
            GradientOrigin = new Point(0.38, 0.34),
            RadiusX = 0.68,
            RadiusY = 0.68,
        };
        sunBrush.Freeze();
        dc.DrawEllipse(sunBrush, null, new Point(sunX, sunY), sunR, sunR);

        // Слоистые горы/холмы — три плана.
        Color nearColor = light
            ? ColorUtils.AdjustLuminance(ColorUtils.Darken(colors[0], 0.45), 0.28)
            : ColorUtils.AdjustLuminance(ColorUtils.Darken(colors[0], 0.68), 0.018);
        Color midColor = light
            ? ColorUtils.AdjustLuminance(ColorUtils.Blend(colors[0], rawAccent, 0.3), 0.40)
            : ColorUtils.AdjustLuminance(ColorUtils.Blend(colors[0], rawAccent, 0.22), 0.032);
        Color farColor = light
            ? ColorUtils.AdjustLuminance(ColorUtils.Lighten(colors[0], 0.12), 0.52)
            : ColorUtils.AdjustLuminance(ColorUtils.Blend(colors[0], rawAccent, 0.4), 0.058);

        DrawHills(dc, r, 0.69, 0.075, 2.1, 0.55, farColor, light ? (byte)210 : (byte)200, 1.0);
        DrawHills(dc, r, 0.78, 0.10, 1.55, 2.2, midColor, light ? (byte)225 : (byte)225, 1.0);
        DrawHills(dc, r, 0.88, 0.085, 1.15, 4.4, nearColor, (byte)255, 1.0);

        // Блик на воде/горизонте.
        var streak = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        streak.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
        streak.GradientStops.Add(new GradientStop(ColorUtils.WithAlpha(glowColor, light ? (byte)70 : (byte)110), 0.5));
        streak.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        streak.Freeze();
        dc.DrawRectangle(streak, null, new Rect(r.X + r.Width * 0.34, r.Y + r.Height * 0.735, r.Width * 0.44, Math.Max(1.5, r.Height * 0.006)));

        // Лёгкое затемнение снизу для контраста интерфейса.
        var lower = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0.55),
            EndPoint = new Point(0.5, 1),
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        lower.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
        lower.GradientStops.Add(new GradientStop(Color.FromArgb(light ? (byte)40 : (byte)92, 0, 0, 0), 1));
        lower.Freeze();
        dc.DrawRectangle(lower, null, r);
    }

    private static void DrawHills(DrawingContext dc, Rect r, double baseline, double amp, double freq, double phase, Color c, byte alpha, double layerOpacity)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(r.X - 2, r.Bottom + 2), true, true);
            int steps = 72;
            for (int s = 0; s <= steps; s++)
            {
                double u = s / (double)steps;
                double x = r.X + r.Width * u;
                double y = r.Y + r.Height * (baseline
                    - amp * (0.45 + 0.55 * Math.Sin(u * Math.PI * 2 * freq + phase))
                    - amp * 0.28 * Math.Sin(u * Math.PI * 2 * freq * 2.37 + phase * 1.8 + 0.4));
                ctx.LineTo(new Point(x, y), true, false);
            }
            ctx.LineTo(new Point(r.Right + 2, r.Bottom + 2), true, false);
        }
        geo.Freeze();
        var brush = new SolidColorBrush(ColorUtils.WithAlpha(c, alpha)) { Opacity = layerOpacity };
        brush.Freeze();
        dc.DrawGeometry(brush, null, geo);
    }

    // ── Общие слои ───────────────────────────────────────────────────────────
    private static void DrawGrain(DrawingContext dc, Rect r, bool light)
    {
        var brush = light ? GrainLight.Value : GrainDark.Value;
        dc.DrawRectangle(brush, null, r);
    }

    private static void DrawVignette(DrawingContext dc, Rect r, bool light)
    {
        var vignette = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.48),
            GradientOrigin = new Point(0.5, 0.48),
            RadiusX = 0.78,
            RadiusY = 0.82,
        };
        vignette.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
        vignette.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.52));
        vignette.GradientStops.Add(new GradientStop(Color.FromArgb(light ? (byte)34 : (byte)112, 0, 0, 0), 1));
        vignette.Freeze();
        dc.DrawRectangle(vignette, null, r);

        // Мягкий верхний свет для объёма.
        var sheen = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(light ? (byte)22 : (byte)28, 255, 255, 255), 0));
        sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.34));
        sheen.Freeze();
        dc.DrawRectangle(sheen, null, r);
    }

    private static ImageBrush BuildGrain(bool dark)
    {
        const int size = 128;
        var pixels = new byte[size * size * 4];
        var rnd = new Random(0x5EED);
        for (int i = 0; i < size * size; i++)
        {
            int value = rnd.Next(0, 2) == 0 ? 0 : 255;
            byte alpha = (byte)(rnd.Next(0, 25) + (dark ? 0 : 0));
            pixels[i * 4 + 0] = (byte)value;
            pixels[i * 4 + 1] = (byte)value;
            pixels[i * 4 + 2] = (byte)value;
            pixels[i * 4 + 3] = alpha;
        }
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bmp.Freeze();
        var brush = new ImageBrush(bmp)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, size, size),
            Stretch = Stretch.Fill,
            Opacity = dark ? 0.7 : 0.55,
        };
        brush.Freeze();
        return brush;
    }

    private static (Point Start, Point End) AngleEndpoints(double angle)
    {
        double rad = angle * Math.PI / 180.0;
        double dx = Math.Cos(rad), dy = Math.Sin(rad);
        // Проекции углов единичного квадрата на направление градиента.
        double[] ts =
        [
            0, dx, dy, dx + dy,
        ];
        double tMin = ts.Min(), tMax = ts.Max();
        double tc = 0.5 * dx + 0.5 * dy;
        var start = new Point(0.5 + dx * (tMin - tc), 0.5 + dy * (tMin - tc));
        var end = new Point(0.5 + dx * (tMax - tc), 0.5 + dy * (tMax - tc));
        return (start, end);
    }

    private static RadialGradientBrush Radial(Color color, double centerAlpha, double midAlpha, double midOffset = 0.5)
    {
        byte ca = (byte)Math.Clamp(Math.Round(centerAlpha * 255), 0, 255);
        byte ma = (byte)Math.Clamp(Math.Round(midAlpha * 255), 0, 255);
        var brush = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        brush.GradientStops.Add(new GradientStop(ColorUtils.WithAlpha(color, ca), 0));
        brush.GradientStops.Add(new GradientStop(ColorUtils.WithAlpha(color, ma), midOffset));
        brush.GradientStops.Add(new GradientStop(ColorUtils.WithAlpha(color, 0), 1));
        brush.Freeze();
        return brush;
    }

    private static double Frac(double v) => v - Math.Floor(v);
}
