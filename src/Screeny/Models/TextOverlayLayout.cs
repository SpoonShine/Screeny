using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Screeny.Services;

namespace Screeny.Models;

/// <summary>Геометрия текста, посчитанная один раз для исходного размера GIF.
/// Превью рисует по этим метрикам, а FFmpeg получает те же строки/размер/отступы (пропорционально масштабу).</summary>
public sealed class TextOverlayLayout
{
    public const string FontFile = "segoeuib.ttf";
    public const string FontFamilyName = "Segoe UI";

    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    public IReadOnlyList<string> Lines { get; init; } = [];
    public IReadOnlyList<double> LineWidths { get; init; } = [];
    public double FontPx { get; init; }
    public double LineHeight { get; init; }
    public double TextWidth { get; init; }
    public double TextHeight { get; init; }
    public double BlockX { get; init; }
    public double BlockY { get; init; }
    public double MarginPx { get; init; }
    public double BorderWidth { get; init; }
    public double ShadowOffset { get; init; }
    public TextPosition Position { get; init; }
    public bool AlignCenter { get; init; }
    public bool AlignRight { get; init; }
    public bool IsEmpty => Lines.Count == 0 || Lines.All(string.IsNullOrWhiteSpace);

    public double LineOffset(int index)
    {
        if (index < 0 || index >= LineWidths.Count) return 0;
        double w = LineWidths[index];
        if (AlignCenter) return (TextWidth - w) / 2;
        if (AlignRight) return TextWidth - w;
        return 0;
    }

    public TextOverlayLayout Scaled(double factor)
    {
        if (Math.Abs(factor - 1.0) < 0.0001) return this;
        double f = Math.Max(0.01, factor);
        return new TextOverlayLayout
        {
            ImageWidth = Math.Max(1, (int)Math.Round(ImageWidth * f)),
            ImageHeight = Math.Max(1, (int)Math.Round(ImageHeight * f)),
            Lines = Lines,
            LineWidths = LineWidths.Select(w => w * f).ToList(),
            FontPx = Math.Max(4, FontPx * f),
            LineHeight = LineHeight * f,
            TextWidth = TextWidth * f,
            TextHeight = TextHeight * f,
            BlockX = BlockX * f,
            BlockY = BlockY * f,
            MarginPx = MarginPx * f,
            BorderWidth = Math.Max(1.5, BorderWidth * f),
            ShadowOffset = Math.Max(1.2, ShadowOffset * f),
            Position = Position,
            AlignCenter = AlignCenter,
            AlignRight = AlignRight,
        };
    }
}

public static class TextLayoutEngine
{
    private static readonly Typeface BoldFace = new(
        new FontFamily(TextOverlayLayout.FontFamilyName), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public static TextOverlayLayout Build(string? text, int imageWidth, int imageHeight, TextPosition position, double sizePercent)
    {
        var spec = Presets.TextPos(position);
        imageWidth = Math.Max(1, imageWidth);
        imageHeight = Math.Max(1, imageHeight);
        string normalized = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (normalized.Length == 0)
        {
            return new TextOverlayLayout
            {
                ImageWidth = imageWidth,
                ImageHeight = imageHeight,
                Position = position,
                AlignCenter = spec.CenterX,
                AlignRight = spec.Right,
            };
        }

        var paragraphs = normalized.Split('\n');
        double margin = Math.Max(8, Math.Round(Math.Min(imageWidth, imageHeight) * 0.055));
        double maxWidth = Math.Max(24, imageWidth - margin * 2);
        double maxHeight = Math.Max(24, imageHeight * 0.84);
        double baseSize = Math.Max(6, imageHeight * Math.Clamp(sizePercent, 2, 30) / 100.0);
        double size = baseSize;

        var cache = new Dictionary<(string, long), double>();
        double Measure(string s, double fontSize)
        {
            var key = (s, (long)Math.Round(fontSize * 100));
            if (cache.TryGetValue(key, out var cached)) return cached;
            var shown = string.IsNullOrEmpty(s) ? " " : s;
            var ft = new FormattedText(shown, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                BoldFace, fontSize, Brushes.White, 1.0);
            double w = ft.WidthIncludingTrailingWhitespace;
            cache[key] = w;
            return w;
        }

        List<string> lines = [];
        for (int iteration = 0; iteration < 30; iteration++)
        {
            lines = WrapAll(paragraphs, size, maxWidth, Measure);
            double advance = size * 1.33;
            double widest = lines.Count == 0 ? 0 : lines.Max(l => Measure(l, size));
            double totalHeight = lines.Count == 0 ? 0 : (lines.Count - 1) * advance + size * 0.95;
            if (widest <= maxWidth + 0.5 && totalHeight <= maxHeight + 0.5)
                break;
            size *= 0.92;
            if (size <= 4.5)
            {
                size = 4.5;
                lines = WrapAll(paragraphs, size, maxWidth, Measure);
                break;
            }
        }

        var lineWidths = lines.Select(l => Measure(l, size)).ToList();
        double textWidth = lineWidths.Count == 0 ? 0 : lineWidths.Max();
        // Межстрочный интервал FFmpeg drawtext (line_spacing=0) для Segoe UI Bold ≈ 1.33 × fontsize.
        double lh = size * 1.33;
        double textHeight = lines.Count == 0 ? 0 : (lines.Count - 1) * lh + size * 0.95;

        double blockX = spec.Left ? margin
            : spec.CenterX ? (imageWidth - textWidth) / 2.0
            : imageWidth - margin - textWidth;
        double blockY = spec.Top ? margin
            : spec.Middle ? (imageHeight - textHeight) / 2.0
            : imageHeight - margin - textHeight;
        blockX = Math.Clamp(blockX, 2, Math.Max(2, imageWidth - textWidth - 2));
        blockY = Math.Clamp(blockY, 2, Math.Max(2, imageHeight - textHeight - 2));

        return new TextOverlayLayout
        {
            ImageWidth = imageWidth,
            ImageHeight = imageHeight,
            Lines = lines,
            LineWidths = lineWidths,
            FontPx = size,
            LineHeight = lh,
            TextWidth = textWidth,
            TextHeight = textHeight,
            BlockX = blockX,
            BlockY = blockY,
            MarginPx = margin,
            BorderWidth = Math.Max(2, size * 0.060),
            ShadowOffset = Math.Max(2, size * 0.045),
            Position = position,
            AlignCenter = spec.CenterX,
            AlignRight = spec.Right,
        };
    }

    private static List<string> WrapAll(string[] paragraphs, double fontSize, double maxWidth,
        Func<string, double, double> measure)
    {
        var result = new List<string>();
        foreach (var raw in paragraphs)
        {
            var words = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                result.Add("");
                continue;
            }
            string cur = "";
            foreach (var word in words)
            {
                string candidate = cur.Length == 0 ? word : cur + " " + word;
                if (cur.Length == 0 || measure(candidate, fontSize) <= maxWidth + 0.5)
                {
                    cur = candidate;
                }
                else
                {
                    result.Add(cur);
                    cur = word;
                }
            }
            if (cur.Length > 0) result.Add(cur);
        }
        return result;
    }
}
