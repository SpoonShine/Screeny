using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Screeny.Services;

public sealed record FfmpegProgress(double? Percent, double Seconds, string Stage);

public sealed class FfmpegRunOptions
{
    public bool Progress { get; init; }
    public double? TotalSeconds { get; init; }
    public string? LogPath { get; init; } = AppPaths.FfmpegLogFile;
    public TimeSpan? Timeout { get; init; }
    public Action<FfmpegProgress>? OnProgress { get; init; }
    public CancellationToken CancellationToken { get; init; }
}

public sealed class FfmpegResult
{
    public int ExitCode { get; init; }
    public string StdErr { get; init; } = "";
    public string? LogPath { get; init; }
    public bool TimedOut { get; init; }
    public bool Cancelled { get; init; }
    public bool Started { get; init; } = true;
    public string CommandLine { get; init; } = "";
    public bool Success => Started && !Cancelled && !TimedOut && ExitCode == 0;
}

public sealed record ImageProbe(int Width, int Height, double? DurationSeconds);

/// <summary>Запуск ffmpeg.exe без шелла, сбор stderr в лог и разбор прогресса.</summary>
public sealed class FfmpegService
{
    private static readonly Regex TimeRegex = new(@"out_time_us=(\d+)", RegexOptions.Compiled);
    private static readonly Regex TimeMsRegex = new(@"out_time_ms=(\d+)", RegexOptions.Compiled);
    private static readonly Regex HmsRegex = new(@"out_time=(\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex DurationRegex = new(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex VideoSizeRegex = new(@"Stream #0:\d+.*?Video:.*?(\d{2,5})x(\d{2,5})", RegexOptions.Compiled);

    public string? ExePath { get; private set; }
    public bool IsAvailable => !string.IsNullOrEmpty(ExePath) && File.Exists(ExePath);
    public string? ResolvedFrom { get; private set; }

    public FfmpegService()
    {
        Locate();
    }

    public void Locate()
    {
        var checkedDirs = new List<string>();
        string? found = null;
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 7 && !string.IsNullOrEmpty(dir); i++)
        {
            checkedDirs.Add(dir);
            var candidate = Path.Combine(dir, "ffmpeg.exe");
            if (File.Exists(candidate)) { found = candidate; break; }
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
        if (found == null)
        {
            var cwd = Environment.CurrentDirectory;
            var candidate = Path.Combine(cwd, "ffmpeg.exe");
            if (File.Exists(candidate)) found = candidate;
        }
        if (found == null)
        {
            foreach (var pathDir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(pathDir.Trim(), "ffmpeg.exe");
                    if (File.Exists(candidate)) { found = candidate; break; }
                }
                catch { }
            }
        }
        ExePath = found;
        ResolvedFrom = found == null ? null : Path.GetDirectoryName(found);
    }

    public async Task<FfmpegResult> RunAsync(IReadOnlyList<string> args, FfmpegRunOptions? options = null)
    {
        options ??= new FfmpegRunOptions();
        if (!IsAvailable || ExePath == null)
        {
            return new FfmpegResult
            {
                ExitCode = -1,
                Started = false,
                StdErr = "ffmpeg.exe не найден. Положите ffmpeg.exe рядом с Screeny.exe.",
                CommandLine = "ffmpeg " + string.Join(" ", args),
            };
        }

        var psi = new ProcessStartInfo
        {
            FileName = ExePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(ExePath) ?? AppContext.BaseDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        var commandLine = "ffmpeg " + string.Join(" ", args.Select(QuoteForLog));
        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
            {
                return new FfmpegResult { ExitCode = -1, Started = false, StdErr = "Не удалось запустить ffmpeg.exe.", CommandLine = commandLine };
            }
        }
        catch (Exception ex)
        {
            return new FfmpegResult { ExitCode = -1, Started = false, StdErr = ex.Message, CommandLine = commandLine };
        }

        try { process.StandardInput.Close(); } catch { }

        var stderr = new StringBuilder();
        var stderrLock = new object();
        double lastReported = -1;
        bool ended = false;

        var stderrTask = Task.Run(async () =>
        {
            try
            {
                string? line;
                while ((line = await process.StandardError.ReadLineAsync()) != null)
                {
                    lock (stderrLock)
                    {
                        if (stderr.Length < 200_000) stderr.AppendLine(line);
                    }
                }
            }
            catch { }
        });

        var stdoutTask = Task.Run(async () =>
        {
            try
            {
                string? line;
                while ((line = await process.StandardOutput.ReadLineAsync()) != null)
                {
                    if (!options.Progress) continue;
                    double? seconds = null;
                    double? percent = null;
                    Match m;
                    if ((m = TimeRegex.Match(line)).Success ||
                        (m = TimeMsRegex.Match(line)).Success)
                    {
                        if (double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var us))
                            seconds = us / 1_000_000.0;
                    }
                    else if ((m = HmsRegex.Match(line)).Success)
                    {
                        seconds = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 +
                                  double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                    }

                    if (line.StartsWith("progress=end", StringComparison.Ordinal))
                    {
                        ended = true;
                        percent = 1.0;
                    }
                    else if (seconds.HasValue && options.TotalSeconds is > 0.01)
                    {
                        percent = Math.Clamp(seconds.Value / options.TotalSeconds.Value, 0, 0.995);
                    }

                    if (seconds.HasValue || percent.HasValue)
                    {
                        double reportKey = percent ?? seconds ?? -2;
                        if (Math.Abs(reportKey - lastReported) > 0.004 || ended)
                        {
                            lastReported = reportKey;
                            try
                            {
                                options.OnProgress?.Invoke(new FfmpegProgress(
                                    percent,
                                    seconds ?? 0,
                                    ended ? "end" : "encoding"));
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
        });

        bool timedOut = false, cancelled = false;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(options.CancellationToken);
        if (options.Timeout.HasValue) cts.CancelAfter(options.Timeout.Value);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = options.CancellationToken.IsCancellationRequested;
            timedOut = !cancelled;
            try { process.Kill(entireProcessTree: true); } catch { }
            try { await process.WaitForExitAsync().ConfigureAwait(false); } catch { }
        }

        await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        int exitCode = -1;
        try { exitCode = process.ExitCode; } catch { }

        string errText;
        lock (stderrLock) errText = stderr.ToString();

        if (options.LogPath != null)
        {
            try
            {
                var dir = Path.GetDirectoryName(options.LogPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                sb.AppendLine($"# Screeny · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine("# " + commandLine);
                sb.AppendLine($"# exit={exitCode} timedOut={timedOut} cancelled={cancelled}");
                sb.AppendLine();
                sb.AppendLine(errText);
                File.WriteAllText(options.LogPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        return new FfmpegResult
        {
            ExitCode = exitCode,
            StdErr = errText,
            LogPath = options.LogPath,
            TimedOut = timedOut,
            Cancelled = cancelled,
            Started = true,
            CommandLine = commandLine,
        };
    }

    public async Task<ImageProbe?> ProbeAsync(string input, CancellationToken ct = default)
    {
        var args = new[]
        {
            "-hide_banner", "-nostdin", "-i", input,
        };
        var res = await RunAsync(args, new FfmpegRunOptions
        {
            LogPath = null,
            Timeout = TimeSpan.FromSeconds(25),
            CancellationToken = ct,
        }).ConfigureAwait(false);
        if (string.IsNullOrEmpty(res.StdErr)) return null;

        // У ICO и подобных контейнеров несколько видеопотоков: берём самый крупный кадр.
        int w = 0, h = 0;
        foreach (Match size in VideoSizeRegex.Matches(res.StdErr))
        {
            int cw = int.Parse(size.Groups[1].Value), ch = int.Parse(size.Groups[2].Value);
            if ((long)cw * ch > (long)w * h) { w = cw; h = ch; }
        }
        if (w == 0 || h == 0) return null;
        double? duration = null;
        var dm = DurationRegex.Match(res.StdErr);
        if (dm.Success)
        {
            duration = int.Parse(dm.Groups[1].Value) * 3600 + int.Parse(dm.Groups[2].Value) * 60 +
                       double.Parse(dm.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        return new ImageProbe(w, h, duration);
    }

    /// <summary>Извлекает первый кадр изображения/гифки в PNG и загружает его для превью.</summary>
    public async Task<BitmapSource?> ExtractPreviewAsync(string input, int maxWidth = 1600, int maxHeight = 1200, CancellationToken ct = default)
    {
        var tmp = AppPaths.NewTempFile(".png");
        try
        {
            var args = new[]
            {
                "-y", "-hide_banner", "-loglevel", "error", "-nostdin",
                "-i", input,
                "-frames:v", "1",
                "-vf", $"scale=w='min({maxWidth},iw)':h='min({maxHeight},ih)':force_original_aspect_ratio=decrease:flags=lanczos",
                "-update", "1",
                tmp,
            };
            var res = await RunAsync(args, new FfmpegRunOptions
            {
                LogPath = null,
                Timeout = TimeSpan.FromSeconds(40),
                CancellationToken = ct,
            }).ConfigureAwait(false);
            if (!res.Success || !File.Exists(tmp)) return null;
            return LoadBitmap(tmp);
        }
        catch
        {
            return null;
        }
        finally
        {
            AppPaths.TryDelete(tmp);
        }
    }

    public static BitmapSource? LoadBitmap(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            bmp.StreamSource = fs;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static string QuoteForLog(string arg)
    {
        if (arg.Length == 0) return "\"\"";
        if (arg.All(c => char.IsLetterOrDigit(c) || "-_./:=+\\".Contains(c))) return arg;
        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }
}
