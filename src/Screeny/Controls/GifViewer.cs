using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Screeny.Models;
using Screeny.Services;

namespace Screeny.Controls;

/// <summary>Анимированный предпросмотр GIF с опциональным WYSIWYG-наложением текста.</summary>
public sealed class GifViewer : FrameworkElement
{
    private GifAnimation? _animation;
    private BitmapSource? _staticImage;
    private BitmapSource? _currentFrame;
    private TextOverlayLayout? _overlayLayout;
    private DispatcherTimer? _timer;
    private int _frameIndex;
    private double _cornerRadius = 16;

    public GifAnimation? Animation => _animation;

    public double CornerRadius
    {
        get => _cornerRadius;
        set { _cornerRadius = Math.Max(0, value); InvalidateVisual(); }
    }

    public TextOverlayLayout? OverlayLayout
    {
        get => _overlayLayout;
        set { _overlayLayout = value; InvalidateVisual(); }
    }

    public GifViewer()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SnapsToDevicePixels = true;
        Loaded += (_, _) => StartIfNeeded();
        Unloaded += (_, _) => StopTimer();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) StartIfNeeded();
            else StopTimer();
        };
        ThemeManager.ThemeChanged += (_, _) => Dispatcher.BeginInvoke(InvalidateVisual);
    }

    public void SetAnimation(GifAnimation? animation)
    {
        StopTimer();
        if (!ReferenceEquals(_animation, animation))
            _animation?.Dispose();
        _animation = animation;
        _staticImage = null;
        _currentFrame = null;
        _frameIndex = 0;
        InvalidateVisual();
        StartIfNeeded();
    }

    public void SetStatic(BitmapSource? bitmap)
    {
        StopTimer();
        _animation?.Dispose();
        _animation = null;
        _staticImage = bitmap;
        _currentFrame = null;
        _frameIndex = 0;
        InvalidateVisual();
    }

    public void Clear()
    {
        StopTimer();
        _animation?.Dispose();
        _animation = null;
        _staticImage = null;
        _currentFrame = null;
        _overlayLayout = null;
        _frameIndex = 0;
        InvalidateVisual();
    }

    private void StartIfNeeded()
    {
        if (!IsVisible || _animation == null || _animation.FrameCount <= 1 || _timer != null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = DelayFor(_frameIndex),
        };
        _timer.Tick += OnTick;
        _timer.Start();
    }

    private TimeSpan DelayFor(int frameIndex)
    {
        if (_animation == null) return TimeSpan.FromMilliseconds(100);
        int cs = _frameIndex >= 0 && _frameIndex < _animation.DelaysCs.Count ? _animation.DelaysCs[_frameIndex] : 10;
        return TimeSpan.FromMilliseconds(Math.Clamp(cs * 10.0, 16, 2000));
    }

    private void StopTimer()
    {
        if (_timer == null) return;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _timer = null;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_animation == null || _animation.FrameCount == 0)
        {
            StopTimer();
            return;
        }
        _frameIndex = (_frameIndex + 1) % _animation.FrameCount;
        _currentFrame = _animation.GetFrame(_frameIndex);
        InvalidateVisual();
        if (_timer != null)
            _timer.Interval = DelayFor(_frameIndex);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;
        var rect = new Rect(0, 0, w, h);
        var stage = TryFindResource("StageBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(7, 10, 18));
        dc.PushClip(new RectangleGeometry(rect, _cornerRadius, _cornerRadius));
        dc.DrawRectangle(stage, null, rect);

        BitmapSource? bitmap = null;
        int iw = 0, ih = 0;
        if (_animation != null && _animation.FrameCount > 0)
        {
            _frameIndex = Math.Clamp(_frameIndex, 0, _animation.FrameCount - 1);
            _currentFrame ??= _animation.GetFrame(_frameIndex);
            bitmap = _currentFrame;
            iw = _animation.Width > 0 ? _animation.Width : (bitmap?.PixelWidth ?? 1);
            ih = _animation.Height > 0 ? _animation.Height : (bitmap?.PixelHeight ?? 1);
        }
        else if (_staticImage != null)
        {
            bitmap = _staticImage;
            iw = bitmap.PixelWidth;
            ih = bitmap.PixelHeight;
        }

        if (bitmap != null && iw > 0 && ih > 0)
        {
            double scale = Math.Min(w / iw, h / ih);
            double dw = iw * scale, dh = ih * scale;
            var dest = new Rect((w - dw) / 2, (h - dh) / 2, dw, dh);
            dc.DrawImage(bitmap, dest);
            if (_overlayLayout is { IsEmpty: false } layout)
                DrawOverlay(dc, dest, layout);
        }
        dc.Pop();
    }

    private void DrawOverlay(DrawingContext dc, Rect dest, TextOverlayLayout layout)
    {
        double sx = dest.Width / Math.Max(1, layout.ImageWidth);
        double sy = dest.Height / Math.Max(1, layout.ImageHeight);
        double s = Math.Min(sx, sy);
        if (s <= 0.0001) return;

        var typeface = new Typeface(new FontFamily(TextOverlayLayout.FontFamilyName), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };

        for (int i = 0; i < layout.Lines.Count; i++)
        {
            var line = layout.Lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            double fontSize = Math.Max(2, layout.FontPx * s);
            var ft = new FormattedText(line, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, fontSize, Brushes.White, pixelsPerDip);
            double x = dest.X + (layout.BlockX + layout.LineOffset(i)) * s;
            double lineTop = dest.Y + layout.BlockY * s + i * layout.LineHeight * s;
            group.Children.Add(ft.BuildGeometry(new Point(x, lineTop)));
        }
        if (group.Children.Count == 0) return;

        var shadowBrush = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        shadowBrush.Freeze();
        var fillBrush = new SolidColorBrush(Color.FromRgb(255, 255, 255));
        fillBrush.Freeze();
        var borderBrush = new SolidColorBrush(Color.FromArgb(238, 0, 0, 0));
        borderBrush.Freeze();
        double border = Math.Max(1.2, layout.BorderWidth * s * 2.0);
        var pen = new Pen(borderBrush, border)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();

        double off = Math.Max(1.3, layout.ShadowOffset * s);
        dc.PushTransform(new TranslateTransform(off, off));
        dc.DrawGeometry(shadowBrush, null, group);
        dc.Pop();
        dc.DrawGeometry(fillBrush, pen, group);
    }
}
