using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Screeny.Models;
using Screeny.Services;

namespace ScreenySmoke;

internal static class Program
{
    private static readonly string Root = @"C:\deepseek-harness\Screeny";
    private static readonly string OutDir = Path.Combine(Root, "research", "smoke");
    private static int _failures;
    private static int _checks;

    private static void Check(bool ok, string what, string? detail = null)
    {
        _checks++;
        if (ok) Console.WriteLine($"  PASS  {what}" + (detail != null ? $" [{detail}]" : ""));
        else { _failures++; Console.WriteLine($"  FAIL  {what}" + (detail != null ? $" [{detail}]" : "")); }
    }

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Directory.CreateDirectory(OutDir);
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "all";
        var ffmpeg = new FfmpegService();
        var encoder = new GifEncoderService(ffmpeg);
        Console.WriteLine($"ffmpeg: {ffmpeg.ExePath} (available={ffmpeg.IsAvailable})");
        if (!ffmpeg.IsAvailable) return 2;

        try
        {
            if (mode is "all" or "formats") await TestFormats(ffmpeg);
            if (mode is "all" or "image") await TestImage(encoder, ffmpeg);
            if (mode is "all" or "text") await TestText(encoder);
            if (mode is "all" or "limit") await TestLimit(encoder, ffmpeg);
            if (mode is "all" or "trim") await TestTrim(encoder, ffmpeg);
            if (mode is "all" or "record") await TestRecord(encoder, ffmpeg);
        }
        catch (Exception ex)
        {
            _failures++;
            Console.WriteLine("UNHANDLED: " + ex);
        }

        Console.WriteLine($"\n=== checks={_checks} failures={_failures} ===");
        return _failures == 0 ? 0 : 1;
    }

    private static async Task TestFormats(FfmpegService ffmpeg)
    {
        Console.WriteLine("\n== formats: probe + preview ==");
        var files = new[]
        {
            "testcard.png", "alpha.png", "testcard.jpg", "testcard.webp", "alpha.webp", "testcard.avif",
            "testcard.gif", "testcard.bmp", "testcard.tif", "testcard.tga", "testcard.ico", "testcard.ppm",
            "testcard.qoi", "testcard.jxl", "testcard.exr", "testcard.hdr", "testcard.pcx", "testcard.sgi",
            "testcard_extra_jp2.jp2", "testcard_extra_j2k.j2k",
        };
        foreach (var name in files)
        {
            string path = Path.Combine(Root, "research", "samples", name);
            if (!File.Exists(path)) { Console.WriteLine($"  skip  {name} (missing)"); continue; }
            var probe = await ffmpeg.ProbeAsync(path);
            var preview = await ffmpeg.ExtractPreviewAsync(path);
            Check(probe != null && probe.Width > 0 && preview != null, $"decode {name}",
                probe != null ? $"{probe.Width}x{probe.Height}, preview {preview?.PixelWidth}x{preview?.PixelHeight}" : "probe failed");
        }
    }

    private static async Task TestImage(GifEncoderService encoder, FfmpegService ffmpeg)
    {
        Console.WriteLine("\n== image -> static 2-frame GIF ==");
        string src = Path.Combine(Root, "research", "samples", "testcard.png");
        var probe = await ffmpeg.ProbeAsync(src);
        Check(probe != null, "probe testcard.png", probe == null ? null : $"{probe.Width}x{probe.Height}");
        if (probe == null) return;

        foreach (var quality in new[] { GifQuality.Compact, GifQuality.High, GifQuality.Maximum })
        {
            string outPath = Path.Combine(OutDir, $"image-testcard-{quality}.gif");
            var req = new GifEncodeRequest
            {
                Kind = GifEncodeKind.Image, SourcePath = src, OutputPath = outPath,
                SourceWidth = probe.Width, SourceHeight = probe.Height,
                DurationSeconds = 0.2, Fps = 10, Quality = quality, MaxFileSizeMb = 20,
            };
            var res = await encoder.EncodeAsync(req);
            var info = GifInspector.Read(outPath);
            Check(res.Success && info != null && info.DelaysCs.Count == 2 && info.HasLoop && info.LoopCount == 0,
                $"image {quality}", $"success={res.Success} frames={info?.DelaysCs.Count} loop={info?.LoopCount} size={res.SizeBytes} dims={res.Width}x{res.Height} note={res.Note ?? "-"} err={res.Error ?? "-"}");
            if (info != null) Check(info.Width == res.Width && info.Height == res.Height, $"image {quality} dims match");
        }

        // Alpha image keeps transparency and exactly two frames.
        string alpha = Path.Combine(Root, "research", "samples", "alpha.png");
        var aprobe = await ffmpeg.ProbeAsync(alpha);
        if (aprobe != null)
        {
            string outPath = Path.Combine(OutDir, "image-alpha.gif");
            var res = await encoder.EncodeAsync(new GifEncodeRequest
            {
                Kind = GifEncodeKind.Image, SourcePath = alpha, OutputPath = outPath,
                SourceWidth = aprobe.Width, SourceHeight = aprobe.Height,
                DurationSeconds = 0.2, Fps = 10, Quality = GifQuality.High, MaxFileSizeMb = 20,
            });
            var info = GifInspector.Read(outPath);
            Check(res.Success && info?.DelaysCs.Count == 2, "alpha image -> 2 frames", $"size={res.SizeBytes} err={res.Error ?? "-"}");
        }

        // Animated GIF / AVIF / WebP as image input: still a static 2-frame GIF.
        foreach (var name in new[] { "gif_variable_delays.gif", "testcard.avif", "testcard.webp" })
        {
            string srcPath = Path.Combine(Root, "research", "samples", name);
            if (!File.Exists(srcPath)) { Console.WriteLine($"  skip  {name} (missing)"); continue; }
            var p = await ffmpeg.ProbeAsync(srcPath);
            if (p == null) { Check(false, $"probe {name}"); continue; }
            string outPath = Path.Combine(OutDir, $"image-from-{Path.GetFileNameWithoutExtension(name)}.gif");
            var res = await encoder.EncodeAsync(new GifEncodeRequest
            {
                Kind = GifEncodeKind.Image, SourcePath = srcPath, OutputPath = outPath,
                SourceWidth = p.Width, SourceHeight = p.Height,
                DurationSeconds = 0.2, Fps = 10, Quality = GifQuality.High, MaxFileSizeMb = 20,
            });
            var info = GifInspector.Read(outPath);
            Check(res.Success && info?.DelaysCs.Count == 2, $"image input {name} -> 2 frames",
                $"success={res.Success} frames={info?.DelaysCs.Count} dims={res.Width}x{res.Height} size={res.SizeBytes} err={res.Error ?? "-"}");
        }

        // Limit forcing resize for the huge test card.
        string limited = Path.Combine(OutDir, "image-testcard-limit1mb.gif");
        var lreq = new GifEncodeRequest
        {
            Kind = GifEncodeKind.Image, SourcePath = src, OutputPath = limited,
            SourceWidth = probe.Width, SourceHeight = probe.Height,
            DurationSeconds = 0.2, Fps = 10, Quality = GifQuality.Maximum, MaxFileSizeMb = 1,
        };
        var lres = await encoder.EncodeAsync(lreq);
        Check(lres.Success && new FileInfo(limited).Length <= 1024 * 1024, "image limit 1 MB respected",
            $"size={lres.SizeBytes} dims={lres.Width}x{lres.Height} note={lres.Note ?? "-"} err={lres.Error ?? "-"}");
    }

    private static async Task TestText(GifEncoderService encoder)
    {
        Console.WriteLine("\n== text on GIF ==");
        string src = Path.Combine(Root, "research", "samples", "gif_variable_delays.gif");
        var anim = GifAnimation.TryLoad(src);
        Check(anim != null && anim.FrameCount == 3, "GDI+ decode variable-delay GIF",
            anim == null ? "null" : $"frames={anim.FrameCount} dims={anim.Width}x{anim.Height} delays=[{string.Join(",", anim.DelaysCs)}] dur={anim.Duration.TotalMilliseconds}ms");
        if (anim == null) return;
        var frame0 = anim.GetFrame(0);
        var frame2 = anim.GetFrame(2);
        Check(frame0 != null && frame0.PixelWidth == anim.Width && frame0.PixelHeight == anim.Height,
            "GDI+ frame 0 full canvas", $"{frame0?.PixelWidth}x{frame0?.PixelHeight}");
        Check(frame2 != null && frame2.PixelWidth == anim.Width && frame2.PixelHeight == anim.Height,
            "GDI+ frame 2 full canvas", $"{frame2?.PixelWidth}x{frame2?.PixelHeight}");

        string text = "Привет, мир!\nScreeny на GIF";
        foreach (var (pos, name) in new[] { (TextPosition.Center, "center"), (TextPosition.BottomCenter, "bottom"), (TextPosition.TopLeft, "topleft") })
        {
            var layout = TextLayoutEngine.Build(text, anim.Width, anim.Height, pos, 8);
            Check(!layout.IsEmpty && layout.Lines.Count == 2, $"layout {name}", $"font={F(layout.FontPx)}px lines=[{string.Join(" | ", layout.Lines)}] block=({F(layout.BlockX)},{F(layout.BlockY)})");
            string outPath = Path.Combine(OutDir, $"text-{name}.gif");
            var res = await encoder.EncodeAsync(new GifEncodeRequest
            {
                Kind = GifEncodeKind.Text, SourcePath = src, OutputPath = outPath,
                SourceWidth = anim.Width, SourceHeight = anim.Height,
                DurationSeconds = anim.Duration.TotalSeconds, Fps = Math.Clamp((int)Math.Round(anim.AverageFps), 2, 60),
                Quality = GifQuality.High, MaxFileSizeMb = 20, TextLayout = layout,
                PreserveTiming = true, HasLoop = anim.HasLoop, LoopCount = anim.LoopCount,
            });
            var info = GifInspector.Read(outPath);
            Check(res.Success && info != null && info.DelaysCs.SequenceEqual(anim.DelaysCs),
                $"text {name} timing preserved", $"success={res.Success} frames={info?.DelaysCs.Count} delays=[{string.Join(",", info?.DelaysCs ?? [])}] size={res.SizeBytes} err={res.Error ?? "-"} note={res.Note ?? "-"}");
            Check(info != null && info.HasLoop == anim.HasLoop && info.LoopCount == anim.LoopCount,
                $"text {name} loop preserved", $"in=({anim.HasLoop},{anim.LoopCount}) out=({info?.HasLoop},{info?.LoopCount})");
            if (res.Success)
            {
                await ExtractFrame(outPath, Path.Combine(OutDir, $"text-{name}-frame0.png"));
                await ExtractFrame(outPath, Path.Combine(OutDir, $"text-{name}-frame2.png"), 2);
            }
        }

        // Long text auto-fit.
        string longText = "Это длинный текст, который должен автоматически уменьшиться и перенестись на несколько строк, чтобы точно поместиться на GIF и не обрезаться по краям.";
        var l = TextLayoutEngine.Build(longText, anim.Width, anim.Height, TextPosition.TopCenter, 10);
        Check(!l.IsEmpty && l.Lines.Count >= 2 && l.TextWidth <= anim.Width - l.MarginPx * 2 + 1, "auto-fit long text",
            $"font={F(l.FontPx)} lines={l.Lines.Count} width={F(l.TextWidth)}<= {F(anim.Width - l.MarginPx * 2)}");

        // Alpha GIF keeps transparency after drawtext + palettegen/paletteuse.
        string alphaSrc = Path.Combine(Root, "research", "samples", "gif_alpha_2frame.gif");
        if (File.Exists(alphaSrc))
        {
            var alphaAnim = GifAnimation.TryLoad(alphaSrc);
            if (alphaAnim != null)
            {
                var alayout = TextLayoutEngine.Build("Альфа", alphaAnim.Width, alphaAnim.Height, TextPosition.BottomCenter, 8);
                string alphaOut = Path.Combine(OutDir, "text-alpha.gif");
                var ares = await encoder.EncodeAsync(new GifEncodeRequest
                {
                    Kind = GifEncodeKind.Text, SourcePath = alphaSrc, OutputPath = alphaOut,
                    SourceWidth = alphaAnim.Width, SourceHeight = alphaAnim.Height,
                    DurationSeconds = alphaAnim.Duration.TotalSeconds, Fps = Math.Clamp((int)Math.Round(alphaAnim.AverageFps), 2, 60),
                    Quality = GifQuality.High, MaxFileSizeMb = 20, TextLayout = alayout,
                    PreserveTiming = true, HasLoop = alphaAnim.HasLoop, LoopCount = alphaAnim.LoopCount,
                });
                var ainfo = GifInspector.Read(alphaOut);
                bool transparent = false;
                if (ares.Success)
                {
                    try
                    {
                        using var bmp = new System.Drawing.Bitmap(alphaOut);
                        transparent = bmp.GetPixel(0, 0).A == 0 || bmp.GetPixel(bmp.Width - 1, 0).A == 0;
                    }
                    catch { }
                }
                Check(ares.Success && ainfo?.DelaysCs.Count == alphaAnim.FrameCount && transparent,
                    "alpha GIF + text keeps 2 frames and transparency",
                    $"success={ares.Success} frames={ainfo?.DelaysCs.Count} transparent={transparent} size={ares.SizeBytes} err={ares.Error ?? "-"}");
                alphaAnim.Dispose();
            }
        }

        // Mono background layout still builds text on light palette image.
        var light = ColorUtils.PaletteIsLight([ColorUtils.Parse("#F8FAFC", System.Windows.Media.Colors.White), ColorUtils.Parse("#C7D2FE", System.Windows.Media.Colors.White)]);
        Check(light, "light palette detection");
        anim.Dispose();
    }

    private static async Task ExtractFrame(string gif, string png, int index = 0)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = Path.Combine(Root, "ffmpeg.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("-y"); psi.ArgumentList.Add("-hide_banner"); psi.ArgumentList.Add("-loglevel"); psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i"); psi.ArgumentList.Add(gif);
        psi.ArgumentList.Add("-vf"); psi.ArgumentList.Add($"select=eq(n\\,{index})");
        psi.ArgumentList.Add("-frames:v"); psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-update"); psi.ArgumentList.Add("1");
        psi.ArgumentList.Add(png);
        using var p = System.Diagnostics.Process.Start(psi);
        if (p != null) await p.WaitForExitAsync();
    }

    private static async Task TestLimit(GifEncoderService encoder, FfmpegService ffmpeg)
    {
        Console.WriteLine("\n== max file size ladder / trim (busy synthetic 640x360@20) ==");
        string busy10 = Path.Combine(OutDir, "busy-640x360-20fps-10s.mkv");
        string busy30 = Path.Combine(OutDir, "busy-640x360-20fps-30s.mkv");
        if (!File.Exists(busy10)) await GenerateBusy(ffmpeg, busy10, 10);
        if (!File.Exists(busy30)) await GenerateBusy(ffmpeg, busy30, 30);
        Check(File.Exists(busy10) && File.Exists(busy30), "generated busy intermediate clips",
            $"10s={(File.Exists(busy10) ? new FileInfo(busy10).Length / 1024 : 0)}KB, 30s={(File.Exists(busy30) ? new FileInfo(busy30).Length / 1024 : 0)}KB");

        foreach (var (src, dur, mb, label) in new[]
                 {
                     (busy10, 10.0, 2, "10s-limit2mb"),
                     (busy10, 10.0, 1, "10s-limit1mb"),
                     (busy30, 30.0, 1, "30s-limit1mb"),
                 })
        {
            if (!File.Exists(src)) continue;
            string outPath = Path.Combine(OutDir, $"limit-{label}.gif");
            var before = DateTime.UtcNow;
            var res = await encoder.EncodeAsync(new GifEncodeRequest
            {
                Kind = GifEncodeKind.Recording, SourcePath = src, OutputPath = outPath,
                SourceWidth = 640, SourceHeight = 360,
                DurationSeconds = dur, Fps = 20, Quality = GifQuality.Maximum, MaxFileSizeMb = mb,
            });
            var info = GifInspector.Read(outPath);
            double seconds = (DateTime.UtcNow - before).TotalSeconds;
            Check(res.Success && res.SizeBytes <= mb * 1024L * 1024L, $"limit {mb} MB respected ({label})",
                $"success={res.Success} size={res.SizeBytes} ({FileActions.FormatSize(res.SizeBytes)}) frames={info?.DelaysCs.Count} dur={res.DurationSeconds:0.##}s in {seconds:0.0}s trim={res.Trimmed} note={res.Note ?? "-"} err={res.Error ?? "-"}");
            if (res.Success && label == "10s-limit1mb")
                Check(res.Note != null, "adaptation note present for 1 MB busy clip", res.Note ?? "-");
        }
    }

    private static async Task TestTrim(GifEncoderService encoder, FfmpegService ffmpeg)
    {
        Console.WriteLine("\n== trim fallback (120s busy clip, limit 1 MB) ==");
        string busy = Path.Combine(OutDir, "busy-640x360-20fps-120s.mkv");
        if (!File.Exists(busy))
        {
            Console.WriteLine("  generating 120s busy clip...");
            await GenerateBusy(ffmpeg, busy, 120);
        }
        Check(File.Exists(busy), "generated 120s busy clip", File.Exists(busy) ? $"{new FileInfo(busy).Length / 1024}KB" : "missing");
        if (!File.Exists(busy)) return;
        string outPath = Path.Combine(OutDir, "trim-120s-limit1mb.gif");
        var before = DateTime.UtcNow;
        var res = await encoder.EncodeAsync(new GifEncodeRequest
        {
            Kind = GifEncodeKind.Recording, SourcePath = busy, OutputPath = outPath,
            SourceWidth = 640, SourceHeight = 360,
            DurationSeconds = 120, Fps = 20, Quality = GifQuality.Maximum, MaxFileSizeMb = 1,
        });
        var info = GifInspector.Read(outPath);
        double seconds = (DateTime.UtcNow - before).TotalSeconds;
        Check(res.Success && res.SizeBytes <= 1024 * 1024, "trimmed GIF within 1 MB",
            $"success={res.Success} size={res.SizeBytes} ({FileActions.FormatSize(res.SizeBytes)}) frames={info?.DelaysCs.Count} dur={res.DurationSeconds:0.##}s trim={res.Trimmed} in {seconds:0.0}s note={res.Note ?? "-"} err={res.Error ?? "-"}");
        Check(res.Trimmed && res.DurationSeconds < 119, "trim fallback actually shortened duration",
            $"trim={res.Trimmed} dur={res.DurationSeconds:0.##}s");
    }

    private static async Task GenerateBusy(FfmpegService ffmpeg, string output, int seconds)
    {
        var args = new[]
        {
            "-y", "-hide_banner", "-loglevel", "error", "-nostdin",
            "-f", "lavfi", "-i", $"testsrc2=size=640x360:rate=20:duration={seconds}",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p", "-an", output,
        };
        var r = await ffmpeg.RunAsync(args, new FfmpegRunOptions { LogPath = null });
        if (!r.Success) Console.WriteLine("  busy generation failed: " + r.StdErr);
    }

    private static async Task TestRecord(GifEncoderService encoder, FfmpegService ffmpeg)
    {
        Console.WriteLine("\n== gdigrab recording -> GIF ==");
        var settings = AppSettings.CreateDefault();
        settings.Sanitize();
        settings.Fps = 15;
        settings.MaxFileSizeMb = 10;
        settings.Quality = GifQuality.High;
        settings.ShowCursor = false;
        var region = new CaptureRegion(1920, 0, 640, 360);
        Console.WriteLine($"  recording region {region.X},{region.Y} {region.Width}x{region.Height} @{settings.Fps} fps for ~2.5s...");
        var session = RecordingSession.Start(region, settings, ffmpeg, out var error);
        Check(session != null, "RecordingSession.Start", error ?? "ok");
        if (session == null) return;
        session.UnexpectedExit += (_, e) => Console.WriteLine($"  UNEXPECTED EXIT rc={e.ExitCode} err={e.StdErr.Trim()}");
        await Task.Delay(2500);
        var stop = await session.StopAsync();
        Check(stop.Success, "RecordingSession.Stop", $"rc={stop.ExitCode} size={(File.Exists(stop.IntermediatePath) ? new FileInfo(stop.IntermediatePath).Length : 0)} err={stop.Error ?? "-"}");
        session.Dispose();
        if (!stop.Success) return;

        var probe = await ffmpeg.ProbeAsync(stop.IntermediatePath);
        Check(probe != null && probe.Width == 640 && probe.Height == 360, "intermediate MKV probe", probe == null ? "null" : $"{probe.Width}x{probe.Height} dur={probe.DurationSeconds:0.##}s");

        string outPath = Path.Combine(OutDir, "record-test.gif");
        var res = await encoder.EncodeAsync(new GifEncodeRequest
        {
            Kind = GifEncodeKind.Recording, SourcePath = stop.IntermediatePath, OutputPath = outPath,
            SourceWidth = 640, SourceHeight = 360,
            DurationSeconds = Math.Max(0.1, probe?.DurationSeconds ?? 2.5), Fps = settings.Fps,
            Quality = settings.Quality, MaxFileSizeMb = settings.MaxFileSizeMb,
        });
        var info = GifInspector.Read(outPath);
        Check(res.Success && info != null && info.DelaysCs.Count > 0, "record -> GIF",
            $"success={res.Success} frames={info?.DelaysCs.Count} dims={res.Width}x{res.Height} dur={res.DurationSeconds:0.##}s size={res.SizeBytes} note={res.Note ?? "-"} err={res.Error ?? "-"}");
        if (res.Success)
        {
            await ExtractFrame(outPath, Path.Combine(OutDir, "record-test-frame0.png"));
            var anim = GifAnimation.TryLoad(outPath);
            Check(anim != null && anim.FrameCount == info?.DelaysCs.Count, "GDI+ can preview recorded GIF", anim == null ? "null" : $"frames={anim.FrameCount} {anim.Width}x{anim.Height}");
            var fr = anim?.GetFrame(0);
            Check(fr != null, "preview frame decoded", fr == null ? "null" : $"{fr.PixelWidth}x{fr.PixelHeight}");
            anim?.Dispose();
        }
        AppPaths.TryDelete(stop.IntermediatePath);
    }
}
