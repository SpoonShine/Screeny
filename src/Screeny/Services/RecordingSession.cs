using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Screeny.Models;

namespace Screeny.Services;

public sealed class RecordingEndedEventArgs : EventArgs
{
    public int ExitCode { get; init; }
    public string StdErr { get; init; } = "";
    public string IntermediatePath { get; init; } = "";
    public string LogPath { get; init; } = "";
    public bool StopRequested { get; init; }
}

public sealed class RecordingStopResult
{
    public bool Success { get; init; }
    public string IntermediatePath { get; init; } = "";
    public string LogPath { get; init; } = "";
    public string StdErr { get; init; } = "";
    public int ExitCode { get; init; }
    public string? Error { get; init; }
}

/// <summary>Захват выбранной области через gdigrab в промежуточный MKV (H.264 ultrafast).
/// Промежуточный файл затем перекодируется в GIF с контролем качества и лимита размера.</summary>
public sealed class RecordingSession : IDisposable
{
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private readonly Process _process;
    private readonly StringBuilder _stderr = new();
    private readonly object _stderrLock = new();
    private readonly Task _exitTask;
    private int _exitCode = -1;
    private int _disposed;

    public CaptureRegion Region { get; }
    public int Fps { get; }
    public string IntermediatePath { get; }
    public string LogPath { get; }
    public string CommandLine { get; }
    public DateTime StartedAt { get; }
    public bool StopRequested { get; private set; }
    public bool HasExited => _exitTask.IsCompleted;

    public event EventHandler<RecordingEndedEventArgs>? UnexpectedExit;

    private RecordingSession(Process process, CaptureRegion region, int fps, string intermediate, string logPath, string commandLine)
    {
        _process = process;
        Region = region;
        Fps = fps;
        IntermediatePath = intermediate;
        LogPath = logPath;
        CommandLine = commandLine;
        StartedAt = DateTime.Now;
        SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
        _exitTask = Task.Run(ExitWatcherAsync);
    }

    public static RecordingSession? Start(CaptureRegion region, AppSettings settings, FfmpegService ffmpeg, out string? error)
    {
        error = null;
        if (ffmpeg.ExePath == null || !ffmpeg.IsAvailable)
        {
            error = "ffmpeg.exe не найден. Положите его рядом с Screeny.exe.";
            return null;
        }

        int w = region.Width & ~1;
        int h = region.Height & ~1;
        if (w < 16 || h < 16)
        {
            error = "Область слишком маленькая: минимум 16 × 16 пикселей.";
            return null;
        }
        region = region with { Width = w, Height = h };

        string intermediate = AppPaths.NewTempFile(".mkv");
        AppPaths.TryDelete(intermediate);
        int fps = Math.Clamp(settings.Fps, AppSettings.MinFps, AppSettings.MaxFps);
        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error", "-nostats",
            "-f", "gdigrab",
            "-framerate", fps.ToString(),
            "-draw_mouse", settings.ShowCursor ? "1" : "0",
            "-offset_x", region.X.ToString(),
            "-offset_y", region.Y.ToString(),
            "-video_size", $"{region.Width}x{region.Height}",
            "-i", "desktop",
            "-an",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p",
            "-g", Math.Max(1, fps).ToString(),
            intermediate,
        };

        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg.ExePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(ffmpeg.ExePath) ?? AppContext.BaseDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var commandLine = "ffmpeg " + string.Join(" ", args);

        var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                error = "Не удалось запустить ffmpeg.exe.";
                process.Dispose();
                AppPaths.TryDelete(intermediate);
                return null;
            }
        }
        catch (Exception ex)
        {
            error = "Не удалось запустить ffmpeg.exe: " + ex.Message;
            process.Dispose();
            AppPaths.TryDelete(intermediate);
            return null;
        }

        // Даём ffmpeg мгновение на ошибку старта (например, занятый gdigrab или неверная область).
        Thread.Sleep(180);
        if (process.HasExited)
        {
            string err = "";
            try { err = process.StandardError.ReadToEnd(); } catch { }
            error = string.IsNullOrWhiteSpace(err)
                ? "FFmpeg завершился сразу после запуска. Проверьте область и лог."
                : err.Trim();
            try { process.Dispose(); } catch { }
            AppPaths.TryDelete(intermediate);
            return null;
        }

        return new RecordingSession(process, region, fps, intermediate, AppPaths.FfmpegLogFile, commandLine);
    }

    private async Task ExitWatcherAsync()
    {
        try
        {
            var errTask = Task.Run(async () =>
            {
                try
                {
                    string? line;
                    while ((line = await _process.StandardError.ReadLineAsync().ConfigureAwait(false)) != null)
                    {
                        lock (_stderrLock)
                        {
                            if (_stderr.Length < 150_000) _stderr.AppendLine(line);
                        }
                    }
                }
                catch { }
            });
            var outTask = Task.Run(async () =>
            {
                try { while (await _process.StandardOutput.ReadLineAsync().ConfigureAwait(false) != null) { } }
                catch { }
            });

            await _process.WaitForExitAsync().ConfigureAwait(false);
            try { _exitCode = _process.ExitCode; } catch { }
            await Task.WhenAll(errTask, outTask).ConfigureAwait(false);
        }
        catch { }

        string err;
        lock (_stderrLock) err = _stderr.ToString();
        WriteLog(err);
        SetThreadExecutionState(ES_CONTINUOUS);
        if (!StopRequested)
        {
            try
            {
                UnexpectedExit?.Invoke(this, new RecordingEndedEventArgs
                {
                    ExitCode = _exitCode,
                    StdErr = err,
                    IntermediatePath = IntermediatePath,
                    LogPath = LogPath,
                    StopRequested = false,
                });
            }
            catch { }
        }
    }

    /// <summary>Просит FFmpeg корректно завершиться (q в stdin), ждёт файл и возвращает результат.</summary>
    public async Task<RecordingStopResult> StopAsync()
    {
        StopRequested = true;
        try
        {
            await _process.StandardInput.WriteAsync("q\n").ConfigureAwait(false);
            await _process.StandardInput.FlushAsync().ConfigureAwait(false);
        }
        catch { }

        try
        {
            await _exitTask.WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try { _process.Kill(entireProcessTree: true); } catch { }
            try { await _exitTask.WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false); } catch { }
        }
        catch { }

        try { await _exitTask.ConfigureAwait(false); } catch { }

        string err;
        lock (_stderrLock) err = _stderr.ToString();
        long size = 0;
        try { if (File.Exists(IntermediatePath)) size = new FileInfo(IntermediatePath).Length; } catch { }

        bool ok = size > 0 && (_exitCode == 0 || err.Length == 0);
        string? error = null;
        if (!ok)
        {
            error = size == 0
                ? "Не удалось сохранить запись: промежуточный файл пуст. Проверьте лог FFmpeg."
                : "FFmpeg завершился с ошибкой при сохранении записи. Проверьте лог.";
        }

        return new RecordingStopResult
        {
            Success = ok,
            IntermediatePath = IntermediatePath,
            LogPath = LogPath,
            StdErr = err,
            ExitCode = _exitCode,
            Error = error,
        };
    }

    private void WriteLog(string err)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            var sb = new StringBuilder();
            sb.AppendLine($"# Screeny · запись · {StartedAt:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine("# " + CommandLine);
            sb.AppendLine($"# region={Region.X},{Region.Y} {Region.Width}x{Region.Height} fps={Fps} exit={_exitCode}");
            sb.AppendLine();
            sb.AppendLine(err);
            File.WriteAllText(LogPath, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            if (!_process.HasExited)
            {
                try { _process.Kill(entireProcessTree: true); } catch { }
            }
        }
        catch { }
        try { _process.Dispose(); } catch { }
        SetThreadExecutionState(ES_CONTINUOUS);
    }
}
