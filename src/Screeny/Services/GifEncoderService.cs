using System.Globalization;
using System.IO;
using System.Text;
using Screeny.Models;

namespace Screeny.Services;

/// <summary>
/// Превращает изображение / промежуточную запись / GIF с текстом в итоговый GIF:
/// палитра, дизеринг, масштаб, FPS и автоматическая подгонка под лимит размера.
/// </summary>
public sealed class GifEncoderService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly double[] ScaleFactors = [1.0, 0.86, 0.74, 0.62, 0.52, 0.43, 0.35, 0.28, 0.22, 0.17, 0.13, 0.10, 0.08, 0.06];
    private static readonly int[] ColorCaps = [256, 192, 128, 96, 64, 48, 32, 24, 16, 16, 16, 16, 16, 12];
    private static readonly double[] FpsFactors = [1.0, 0.90, 0.78, 0.66, 0.55, 0.45, 0.35, 0.28, 0.22, 0.18, 0.14, 0.11, 0.09, 0.07];

    private readonly FfmpegService _ffmpeg;

    public GifEncoderService(FfmpegService ffmpeg) => _ffmpeg = ffmpeg;

    private sealed class Attempt
    {
        public double Scale { get; init; }
        public int Colors { get; init; }
        public string Dither { get; init; } = "sierra2_4a";
        public string Stats { get; init; } = "full";
        public int Fps { get; init; }
        public bool ApplyFps { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
    }

    public async Task<GifEncodeResult> EncodeAsync(GifEncodeRequest req, IProgress<GifEncodeProgress>? progress = null, CancellationToken ct = default)
    {
        if (!_ffmpeg.IsAvailable)
        {
            return new GifEncodeResult { Success = false, Error = "ffmpeg.exe не найден рядом с приложением.", OutputPath = req.OutputPath };
        }
        if (!File.Exists(req.SourcePath))
        {
            return new GifEncodeResult { Success = false, Error = "Исходный файл не найден.", OutputPath = req.OutputPath };
        }
        if (req.SourceWidth <= 0 || req.SourceHeight <= 0)
        {
            return new GifEncodeResult { Success = false, Error = "Не удалось определить размеры исходника.", OutputPath = req.OutputPath };
        }
        if (req.Kind == GifEncodeKind.Text && (req.TextLayout == null || req.TextLayout.IsEmpty))
        {
            return new GifEncodeResult { Success = false, Error = "Текст для наложения пуст.", OutputPath = req.OutputPath };
        }

        var baseSpec = Presets.Quality(req.Quality);
        double requestedScale = Math.Min(baseSpec.Scale, baseSpec.MaxDimension / (double)Math.Max(1, Math.Max(req.SourceWidth, req.SourceHeight)));
        long maxBytes = req.MaxFileSizeMb > 0 ? (long)req.MaxFileSizeMb * 1024L * 1024L : 0;

        string? textPath = null;
        string fontFile = ResolveFontFile();
        var tempFiles = new List<string>();
        string imageInput = req.SourcePath;
        try
        {
            if (req.Kind == GifEncodeKind.Image)
            {
                // Сначала извлекаем первый кадр в PNG: так работают любые форматы (GIF, AVIF, APNG, ICO…),
                // а входные опции -loop/-framerate остаются только у image2-совместимого PNG.
                string firstFrame = AppPaths.NewTempFile(".png");
                tempFiles.Add(firstFrame);
                var extract = await ExtractFirstFrameAsync(req.SourcePath, firstFrame, ct).ConfigureAwait(false);
                if (!extract.Success)
                {
                    return new GifEncodeResult
                    {
                        Success = false,
                        OutputPath = req.OutputPath,
                        Error = extract.Error,
                        LogPath = extract.LogPath,
                    };
                }
                imageInput = firstFrame;
            }

            if (req.Kind == GifEncodeKind.Text && req.TextLayout != null)
            {
                textPath = AppPaths.NewTempFile(".txt");
                tempFiles.Add(textPath);
                File.WriteAllText(textPath, string.Join("\n", req.TextLayout.Lines), new UTF8Encoding(false));
            }

            int attemptCount = req.Kind == GifEncodeKind.Image ? ScaleFactors.Length : 8;
            var attempts = new List<Attempt>();
            for (int i = 0; i < attemptCount; i++)
                attempts.Add(BuildAttempt(req, baseSpec, i));

            Attempt? winner = null;
            string? winnerPath = null;
            int attemptNumber = 0;
            double? trimSeconds = null;
            bool trimmed = false;
            long lastSize = 0;
            double lastActualDuration = req.DurationSeconds;
            Attempt lastAttempt = attempts[^1];
            string? logPath = null;

            // 1. Основная лестница: качество → масштаб → палитра → FPS.
            foreach (var attempt in attempts)
            {
                attemptNumber++;
                string tempOut = AppPaths.NewTempFile(".gif");
                tempFiles.Add(tempOut);
                string? filterPath = null;
                try
                {
                    string graph = BuildGraph(req, attempt, textPath, fontFile, out filterPath);
                    if (filterPath != null) tempFiles.Add(filterPath);
                    var result = await RunEncodeAsync(req, attempt, tempOut, graph, filterPath, trimSeconds, req.DurationSeconds, attemptNumber, progress, ct, imageInput)
                        .ConfigureAwait(false);
                    if (!result.Success)
                    {
                        return new GifEncodeResult
                        {
                            Success = false,
                            OutputPath = req.OutputPath,
                            Error = result.Error,
                            LogPath = result.LogPath,
                        };
                    }
                    logPath = result.LogPath;
                    long size = new FileInfo(tempOut).Length;
                    lastSize = size;
                    lastAttempt = attempt;
                    lastActualDuration = ReadActualDuration(tempOut, req.DurationSeconds);
                    if (maxBytes == 0 || size <= maxBytes)
                    {
                        winner = attempt;
                        winnerPath = tempOut;
                        break;
                    }
                    tempFiles.Remove(tempOut);
                    AppPaths.TryDelete(tempOut);
                }
                finally
                {
                    if (filterPath != null) AppPaths.TryDelete(filterPath);
                }
            }

            // 2. Если даже минимальный разумный GIF не влез — сокращаем длительность.
            if (winner == null && maxBytes > 0 && req.Kind != GifEncodeKind.Image)
            {
                for (int trimTry = 0; trimTry < 6 && winner == null; trimTry++)
                {
                    if (lastSize <= 0 || lastActualDuration <= 0.05) break;
                    double ratio = maxBytes / (double)lastSize;
                    double proposed = Math.Floor(lastActualDuration * ratio * 0.90 * 20.0) / 20.0;
                    proposed = Math.Clamp(proposed, 0.20, Math.Max(0.20, lastActualDuration - 0.10));
                    if (proposed >= lastActualDuration) proposed = Math.Max(0.20, lastActualDuration * 0.78);
                    trimSeconds = Math.Round(proposed, 2);
                    trimmed = true;
                    attemptNumber++;
                    string tempOut = AppPaths.NewTempFile(".gif");
                    tempFiles.Add(tempOut);
                    string? filterPath = null;
                    try
                    {
                        string graph = BuildGraph(req, lastAttempt, textPath, fontFile, out filterPath);
                        if (filterPath != null) tempFiles.Add(filterPath);
                        var result = await RunEncodeAsync(req, lastAttempt, tempOut, graph, filterPath, trimSeconds, trimSeconds.Value, attemptNumber, progress, ct)
                            .ConfigureAwait(false);
                        if (!result.Success)
                        {
                            return new GifEncodeResult
                            {
                                Success = false,
                                OutputPath = req.OutputPath,
                                Error = result.Error,
                                LogPath = result.LogPath,
                            };
                        }
                        logPath = result.LogPath;
                        long size = new FileInfo(tempOut).Length;
                        double actual = ReadActualDuration(tempOut, trimSeconds.Value);
                        if (size <= maxBytes)
                        {
                            winner = lastAttempt;
                            winnerPath = tempOut;
                            lastSize = size;
                            lastActualDuration = actual;
                            break;
                        }
                        lastSize = size;
                        lastActualDuration = actual;
                        tempFiles.Remove(tempOut);
                        AppPaths.TryDelete(tempOut);
                    }
                    finally
                    {
                        if (filterPath != null) AppPaths.TryDelete(filterPath);
                    }
                }
            }

            if (winner == null || winnerPath == null)
            {
                return new GifEncodeResult
                {
                    Success = false,
                    OutputPath = req.OutputPath,
                    Error = maxBytes > 0
                        ? $"Не удалось уложиться в лимит {req.MaxFileSizeMb} МБ даже после уменьшения размера и длительности. Увеличьте лимит или выберите качество ниже."
                        : "Не удалось закодировать GIF.",
                    LogPath = logPath,
                };
            }

            // 3. Переносим итог в папку пользователя.
            try
            {
                var outDir = Path.GetDirectoryName(req.OutputPath);
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                File.Move(winnerPath, req.OutputPath, overwrite: true);
                tempFiles.Remove(winnerPath);
            }
            catch (Exception ex)
            {
                return new GifEncodeResult
                {
                    Success = false,
                    OutputPath = req.OutputPath,
                    Error = "Не удалось сохранить GIF: " + ex.Message,
                    LogPath = logPath,
                };
            }

            var info = GifInspector.Read(req.OutputPath);
            int frames = info?.DelaysCs.Count ?? 0;
            double dur = info != null && info.DelaysCs.Count > 0 ? info.DelaysCs.Sum() / 100.0 : lastActualDuration;
            long finalSize = new FileInfo(req.OutputPath).Length;

            string? note = null;
            var parts = new List<string>();
            if (winner.Scale < requestedScale - 0.004)
                parts.Add($"масштаб до {Math.Round(winner.Scale * 100, MidpointRounding.AwayFromZero).ToString("0", Ru)}%");
            if (winner.Colors < baseSpec.MaxColors)
                parts.Add($"палитру до {winner.Colors} цветов");
            bool fpsReduced = winner.ApplyFps && winner.Fps < req.Fps;
            if (req.Kind == GifEncodeKind.Text && winner.ApplyFps && req.PreserveTiming && winner.Fps < Math.Round((double)req.Fps))
                fpsReduced = true;
            if (fpsReduced)
                parts.Add($"частоту до {winner.Fps} FPS");
            if (trimmed)
                parts.Add($"длительность до {dur.ToString("0.##", Ru)} с");
            if (parts.Count > 0)
                note = $"Чтобы уложиться в лимит {req.MaxFileSizeMb} МБ, Screeny автоматически уменьшил: {string.Join(", ", parts)}.";

            progress?.Report(new GifEncodeProgress(1.0, "GIF готов", attemptNumber, false, trimmed));

            return new GifEncodeResult
            {
                Success = true,
                OutputPath = req.OutputPath,
                Width = info?.Width is > 0 ? info.Width : winner.Width,
                Height = info?.Height is > 0 ? info.Height : winner.Height,
                Frames = frames,
                DurationSeconds = dur,
                SizeBytes = finalSize,
                Note = note,
                LogPath = logPath,
                Trimmed = trimmed,
            };
        }
        catch (OperationCanceledException)
        {
            return new GifEncodeResult { Success = false, OutputPath = req.OutputPath, Error = "Кодирование отменено." };
        }
        catch (Exception ex)
        {
            return new GifEncodeResult { Success = false, OutputPath = req.OutputPath, Error = "Ошибка при создании GIF: " + ex.Message };
        }
        finally
        {
            foreach (var f in tempFiles) AppPaths.TryDelete(f);
        }
    }

    private Attempt BuildAttempt(GifEncodeRequest req, QualitySpec baseSpec, int index)
    {
        double scaleFactor = index < ScaleFactors.Length ? ScaleFactors[index] : ScaleFactors[^1];
        double requestedScale = Math.Min(baseSpec.Scale, baseSpec.MaxDimension / (double)Math.Max(1, Math.Max(req.SourceWidth, req.SourceHeight)));
        double scale = Math.Clamp(requestedScale * scaleFactor, 0.05, 1.0);
        int colors = index == 0 ? baseSpec.MaxColors : Math.Min(baseSpec.MaxColors, ColorCaps[Math.Min(index, ColorCaps.Length - 1)]);
        colors = Math.Clamp(colors, 8, 256);

        int fps;
        bool applyFps;
        if (req.Kind == GifEncodeKind.Image)
        {
            fps = 10;
            applyFps = false;
        }
        else if (req.Kind == GifEncodeKind.Recording)
        {
            double mul = index == 0 ? 1.0 : FpsFactors[Math.Min(index, FpsFactors.Length - 1)];
            fps = Math.Max(1, (int)Math.Round(req.Fps * mul, MidpointRounding.AwayFromZero));
            applyFps = true;
        }
        else
        {
            if (req.PreserveTiming)
            {
                double mul = index == 0 ? 1.0 : FpsFactors[Math.Min(index, FpsFactors.Length - 1)];
                fps = Math.Max(2, (int)Math.Round(req.Fps * mul, MidpointRounding.AwayFromZero));
                applyFps = index > 0 && fps < Math.Round((double)req.Fps);
            }
            else
            {
                double mul = index == 0 ? 1.0 : FpsFactors[Math.Min(index, FpsFactors.Length - 1)];
                fps = Math.Max(1, (int)Math.Round(req.Fps * mul, MidpointRounding.AwayFromZero));
                applyFps = true;
            }
        }

        string dither = baseSpec.Dither;
        if (index > 0)
            dither = index >= 5 ? "bayer:bayer_scale=4" : "bayer:bayer_scale=3";
        string stats = index == 0 ? baseSpec.StatsMode : "diff";

        int tw = Math.Max(2, (int)Math.Round(req.SourceWidth * scale / 2.0, MidpointRounding.AwayFromZero) * 2);
        int th = Math.Max(2, (int)Math.Round(req.SourceHeight * scale / 2.0, MidpointRounding.AwayFromZero) * 2);

        return new Attempt
        {
            Scale = scale,
            Colors = colors,
            Dither = dither,
            Stats = stats,
            Fps = fps,
            ApplyFps = applyFps,
            Width = tw,
            Height = th,
        };
    }

    private string BuildGraph(GifEncodeRequest req, Attempt a, string? textPath, string fontFile, out string? filterPath)
    {
        filterPath = null;
        var sb = new StringBuilder();
        sb.Append("[0:v]");
        if (a.ApplyFps)
            sb.Append($"fps={a.Fps},");
        sb.Append($"scale={a.Width}:{a.Height}:flags=lanczos,setsar=1");
        if (req.Kind == GifEncodeKind.Text)
        {
            if (req.TextLayout == null || textPath == null)
                throw new InvalidOperationException("Текст не подготовлен.");
            double factor = a.Width / (double)Math.Max(1, req.SourceWidth);
            var layout = req.TextLayout.Scaled(factor);
            var spec = Presets.TextPos(layout.Position);
            var draw = BuildDrawText(layout, spec, textPath, fontFile);
            sb.Append(',').Append(draw);
        }
        sb.Append(",split[a][b];");
        sb.Append($"[a]palettegen=stats_mode={a.Stats}:reserve_transparent=1:max_colors={a.Colors}[p];");
        sb.Append($"[b][p]paletteuse=alpha_threshold=128:dither={a.Dither}:diff_mode=rectangle[out]");

        string graph = sb.ToString();
        if (req.Kind == GifEncodeKind.Text)
        {
            filterPath = AppPaths.NewTempFile(".filter");
            File.WriteAllText(filterPath, graph, new UTF8Encoding(false));
        }
        return graph;
    }

    private static string BuildDrawText(TextOverlayLayout layout, TextPositionSpec spec, string textPath, string fontFile)
    {
        string margin = Num(layout.MarginPx);
        string x = spec.Left ? margin : spec.CenterX ? "(w-text_w)/2" : $"w-text_w-{margin}";
        string y = spec.Top ? margin : spec.Middle ? "(h-text_h)/2" : $"h-text_h-{margin}";
        string align = spec.CenterX ? "C" : spec.Right ? "R" : "L";
        int border = Math.Max(1, (int)Math.Round(layout.BorderWidth, MidpointRounding.AwayFromZero));
        int shadow = Math.Max(1, (int)Math.Round(layout.ShadowOffset, MidpointRounding.AwayFromZero));

        return "drawtext=" +
               $"fontfile={EscPath(fontFile)}:" +
               $"textfile={EscPath(textPath)}:" +
               "expansion=none:" +
               $"fontcolor=white:fontsize={Num(layout.FontPx)}:" +
               $"borderw={border}:bordercolor=black@0.92:" +
               $"shadowx={shadow}:shadowy={shadow}:shadowcolor=black@0.68:" +
               $"text_align={align}:" +
               $"line_spacing=0:" +
               $"x={x}:y={y}";
    }

    private async Task<(bool Success, string? Error, string? LogPath)> ExtractFirstFrameAsync(string source, string pngPath, CancellationToken ct)
    {
        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error", "-nostdin",
            "-i", source,
            "-frames:v", "1", "-update", "1", "-pix_fmt", "rgba",
            pngPath,
        };
        var opts = new FfmpegRunOptions
        {
            LogPath = AppPaths.FfmpegLogFile,
            Timeout = TimeSpan.FromMinutes(5),
            CancellationToken = ct,
        };
        var result = await _ffmpeg.RunAsync(args, opts).ConfigureAwait(false);
        if (result.Cancelled)
            return (false, "Кодирование отменено.", result.LogPath);
        if (!result.Success || !File.Exists(pngPath) || new FileInfo(pngPath).Length == 0)
        {
            string detail = FirstUsefulLine(result.StdErr);
            string err = string.IsNullOrEmpty(detail)
                ? "FFmpeg не смог прочитать изображение. Проверьте формат файла."
                : "FFmpeg: " + detail;
            return (false, err, result.LogPath);
        }
        return (true, null, result.LogPath);
    }

    private async Task<(bool Success, string? Error, string? LogPath)> RunEncodeAsync(
        GifEncodeRequest req, Attempt a, string outputPath, string graph, string? filterPath,
        double? trimSeconds, double totalSeconds, int attemptNumber, IProgress<GifEncodeProgress>? progress,
        CancellationToken ct, string? imageInput = null)
    {
        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error", "-nostats", "-progress", "pipe:1",
        };

        if (req.Kind == GifEncodeKind.Image)
        {
            args.AddRange(["-loop", "1", "-framerate", "10", "-t", "0.2", "-i", imageInput ?? req.SourcePath]);
        }
        else if (trimSeconds is double trim)
        {
            args.AddRange(["-t", Num(trim), "-i", req.SourcePath]);
        }
        else
        {
            args.AddRange(["-i", req.SourcePath]);
        }

        if (filterPath != null)
            args.AddRange(["-/filter_complex", filterPath]);
        else
            args.AddRange(["-filter_complex", graph]);

        args.AddRange(["-map", "[out]", "-an", "-enc_time_base", "1/100"]);

        int loopValue = req.Kind == GifEncodeKind.Text
            ? (req.HasLoop ? Math.Clamp(req.LoopCount, 0, 65535) : -1)
            : 0;
        args.AddRange(["-loop", loopValue.ToString(Inv), outputPath]);

        bool adaptive = attemptNumber > 1 && trimSeconds == null;
        bool trimming = trimSeconds.HasValue;
        string stageMessage = trimming
            ? $"Сокращаем длительность · попытка {attemptNumber}…"
            : adaptive
                ? $"Подгоняем под лимит · попытка {attemptNumber}…"
                : "Кодируем GIF…";

        progress?.Report(new GifEncodeProgress(0, stageMessage, attemptNumber, adaptive, trimming));

        var opts = new FfmpegRunOptions
        {
            Progress = true,
            TotalSeconds = totalSeconds > 0 ? totalSeconds : null,
            LogPath = AppPaths.FfmpegLogFile,
            Timeout = TimeSpan.FromMinutes(15),
            CancellationToken = ct,
            OnProgress = p =>
            {
                if (p.Stage == "end") return;
                progress?.Report(new GifEncodeProgress(p.Percent, stageMessage, attemptNumber, adaptive, trimming));
            },
        };
        var result = await _ffmpeg.RunAsync(args, opts).ConfigureAwait(false);
        if (result.Cancelled)
            return (false, "Кодирование отменено.", result.LogPath);
        if (!result.Success || !File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
        {
            string detail = FirstUsefulLine(result.StdErr);
            string err = result.TimedOut
                ? "FFmpeg не успел закодировать GIF (превышено время ожидания)."
                : string.IsNullOrEmpty(detail)
                    ? "FFmpeg не смог закодировать GIF. Откройте лог для подробностей."
                    : "FFmpeg: " + detail;
            return (false, err, result.LogPath);
        }
        return (true, null, result.LogPath);
    }

    private static double ReadActualDuration(string path, double fallback)
    {
        try
        {
            var info = GifInspector.Read(path);
            if (info != null && info.DelaysCs.Count > 0)
            {
                double d = info.DelaysCs.Sum() / 100.0;
                if (d > 0.01) return d;
            }
        }
        catch { }
        return fallback;
    }

    private static string FirstUsefulLine(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return "";
        foreach (var raw in stderr.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("frame=", StringComparison.OrdinalIgnoreCase)) continue;
            return line.Length > 240 ? line[..240] : line;
        }
        return "";
    }

    public static string ResolveFontFile()
    {
        string windir = Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows";
        string fonts = Path.Combine(windir, "Fonts");
        foreach (var name in new[] { "segoeuib.ttf", "segoeui.ttf", "arialbd.ttf", "arial.ttf" })
        {
            var p = Path.Combine(fonts, name);
            if (File.Exists(p)) return p;
        }
        return Path.Combine(fonts, "segoeuib.ttf");
    }

    public static string EscPath(string path)
    {
        var p = path.Replace('\\', '/');
        p = p.Replace(":", "\\:");
        p = p.Replace("'", "\\'");
        return $"'{p}'";
    }

    private static string Num(double v, string format = "0.###") => v.ToString(format, Inv);
}
