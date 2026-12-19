using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;
using Screeny.Services;

namespace Screeny.Models;

/// <summary>GIF-анимация для предпросмотра. Кадры декодируются через GDI+ (он корректно склеивает
/// кадры-фрагменты и возвращает полный холст), а в WPF отдаются по одному — так большие GIF не съедают память.</summary>
public sealed class GifAnimation : IDisposable
{
    private readonly object _sync = new();
    private Drawing.Image? _image;
    private DrawingImaging.FrameDimension? _frameDimension;
    private bool _disposed;

    public string SourcePath { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    public int FrameCount { get; init; }
    public IReadOnlyList<int> DelaysCs { get; init; } = [];
    public TimeSpan Duration { get; init; }
    public bool HasLoop { get; init; }
    public int LoopCount { get; init; }
    public int PreviewWidth { get; init; }
    public int PreviewHeight { get; init; }

    public double AverageFps
    {
        get
        {
            if (FrameCount == 0 || Duration.TotalSeconds <= 0.001) return 10;
            return Math.Clamp(FrameCount / Duration.TotalSeconds, 1, 60);
        }
    }

    private GifAnimation(Drawing.Image image, DrawingImaging.FrameDimension? frameDimension,
        string path, int width, int height, int frameCount, IReadOnlyList<int> delays,
        TimeSpan duration, bool hasLoop, int loopCount, int previewWidth, int previewHeight)
    {
        _image = image;
        _frameDimension = frameDimension;
        SourcePath = path;
        Width = width;
        Height = height;
        FrameCount = frameCount;
        DelaysCs = delays;
        Duration = duration;
        HasLoop = hasLoop;
        LoopCount = loopCount;
        PreviewWidth = previewWidth;
        PreviewHeight = previewHeight;
    }

    public static GifAnimation? TryLoad(string path)
    {
        Drawing.Image? image = null;
        try
        {
            var info = GifInspector.Read(path);
            image = Drawing.Image.FromFile(path);

            Guid dimensionId = Guid.Empty;
            foreach (var id in image.FrameDimensionsList)
            {
                if (id == Drawing.Imaging.FrameDimension.Time.Guid) { dimensionId = id; break; }
                if (dimensionId == Guid.Empty) dimensionId = id;
            }
            DrawingImaging.FrameDimension? frameDimension = dimensionId != Guid.Empty
                ? new DrawingImaging.FrameDimension(dimensionId)
                : null;
            int frameCount = frameDimension != null ? Math.Max(1, image.GetFrameCount(frameDimension)) : 1;

            // Задержки кадров из GIF (PropertyTagFrameDelay, 1/100 с).
            var delays = new List<int>();
            try
            {
                var prop = image.GetPropertyItem(0x5100);
                if (prop?.Value is { Length: > 0 } value)
                {
                    for (int i = 0; i + 3 < value.Length && delays.Count < frameCount; i += 4)
                    {
                        int cs = BitConverter.ToInt32(value, i);
                        delays.Add(cs <= 0 ? 10 : Math.Clamp(cs, 1, 1000));
                    }
                }
            }
            catch { }

            if (delays.Count < frameCount)
            {
                for (int i = delays.Count; i < frameCount; i++)
                {
                    int cs = 10;
                    if (info != null && i < info.DelaysCs.Count && info.DelaysCs[i] > 0)
                        cs = Math.Clamp(info.DelaysCs[i], 1, 1000);
                    delays.Add(cs);
                }
            }
            if (delays.Count > frameCount) delays.RemoveRange(frameCount, delays.Count - frameCount);

            int width = image.Width;
            int height = image.Height;
            double maxPreview = 1280.0;
            double scale = Math.Min(1.0, maxPreview / Math.Max(1, Math.Max(width, height)));
            int pw = Math.Max(1, (int)Math.Round(width * scale));
            int ph = Math.Max(1, (int)Math.Round(height * scale));

            var duration = TimeSpan.FromMilliseconds(delays.Sum() * 10.0);
            return new GifAnimation(image, frameDimension, path, width, height, frameCount, delays, duration,
                info?.HasLoop ?? false, info?.LoopCount ?? 0, pw, ph);
        }
        catch
        {
            try { image?.Dispose(); } catch { }
            return null;
        }
    }

    /// <summary>Возвращает кадр как WPF BitmapSource (полный холст, с альфой), уменьшенный для превью.</summary>
    public BitmapSource? GetFrame(int index)
    {
        lock (_sync)
        {
            if (_disposed || _image == null) return null;
            try
            {
                int idx = Math.Clamp(index, 0, Math.Max(0, FrameCount - 1));
                if (_frameDimension != null && FrameCount > 1)
                    _image.SelectActiveFrame(_frameDimension, idx);

                int pw = PreviewWidth, ph = PreviewHeight;
                using var bmp = new Drawing.Bitmap(pw, ph, DrawingImaging.PixelFormat.Format32bppPArgb);
                using (var g = Drawing.Graphics.FromImage(bmp))
                {
                    g.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.HighQuality;
                    g.DrawImage(_image, new Drawing.Rectangle(0, 0, pw, ph), new Drawing.Rectangle(0, 0, Width, Height), Drawing.GraphicsUnit.Pixel);
                }

                var data = bmp.LockBits(new Drawing.Rectangle(0, 0, pw, ph), DrawingImaging.ImageLockMode.ReadOnly, DrawingImaging.PixelFormat.Format32bppPArgb);
                try
                {
                    int stride = data.Stride;
                    var pixels = new byte[Math.Abs(stride) * ph];
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                    var source = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
                    source.Freeze();
                    return source;
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
            }
            catch
            {
                return null;
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            try { _image?.Dispose(); } catch { }
            _image = null;
            _frameDimension = null;
        }
    }
}
