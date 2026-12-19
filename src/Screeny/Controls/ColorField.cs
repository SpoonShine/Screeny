using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Screeny.Services;

namespace Screeny.Controls;

public sealed class HsvChangedEventArgs : EventArgs
{
    public double Hue { get; init; }
    public double Saturation { get; init; }
    public double Value { get; init; }
    public Color Color { get; init; }
}

/// <summary>Поле насыщенности/яркости (SV) для кастомного редактора цвета.</summary>
public sealed class ColorField : FrameworkElement
{
    private double _hue = 250;
    private double _saturation = 0.72;
    private double _value = 0.92;
    private bool _dragging;

    public event EventHandler<HsvChangedEventArgs>? HsvChanged;
    public event EventHandler? DragCompleted;

    public ColorField()
    {
        Focusable = false;
        Cursor = Cursors.Cross;
        SnapsToDevicePixels = true;
    }

    public double Hue => _hue;
    public double Saturation => _saturation;
    public double Value => _value;

    public void SetHsv(double h, double s, double v)
    {
        _hue = ((h % 360) + 360) % 360;
        _saturation = Math.Clamp(s, 0, 1);
        _value = Math.Clamp(v, 0, 1);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;
        var rect = new Rect(0, 0, w, h);
        const double radius = 12;

        dc.PushClip(new RectangleGeometry(rect, radius, radius));
        var pure = ColorUtils.HsvToRgb(_hue, 1, 1);
        var baseBrush = new LinearGradientBrush(Colors.White, pure, new Point(0, 0.5), new Point(1, 0.5));
        baseBrush.Freeze();
        dc.DrawRectangle(baseBrush, null, rect);

        var darkOverlay = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
                new GradientStop(Color.FromArgb(255, 0, 0, 0), 1),
            },
        };
        darkOverlay.Freeze();
        dc.DrawRectangle(darkOverlay, null, rect);

        // Маркер выбранного цвета.
        double mx = _saturation * (w - 1);
        double my = (1 - _value) * (h - 1);
        var center = new Point(Math.Clamp(mx, 7, w - 7), Math.Clamp(my, 7, h - 7));
        var outer = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        outer.Freeze();
        var white = new SolidColorBrush(Colors.White);
        white.Freeze();
        var shadowPen = new Pen(outer, 5);
        var whitePen = new Pen(white, 2.2);
        shadowPen.Freeze();
        whitePen.Freeze();
        dc.DrawEllipse(null, shadowPen, center, 7.2, 7.2);
        dc.DrawEllipse(null, whitePen, center, 7.2, 7.2);
        dc.Pop();

        var borderBrush = TryFindResource("BorderStrongBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
        var borderPen = new Pen(borderBrush, 1);
        borderPen.Freeze();
        dc.DrawRoundedRectangle(null, borderPen, new Rect(0.5, 0.5, w - 1, h - 1), radius, radius);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _dragging = true;
        CaptureMouse();
        UpdateFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging && IsMouseCaptured) UpdateFromPoint(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        DragCompleted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging)
        {
            _dragging = false;
            DragCompleted?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateFromPoint(Point p)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;
        _saturation = Math.Clamp(p.X / (w - 1), 0, 1);
        _value = Math.Clamp(1 - p.Y / (h - 1), 0, 1);
        InvalidateVisual();
        HsvChanged?.Invoke(this, new HsvChangedEventArgs
        {
            Hue = _hue,
            Saturation = _saturation,
            Value = _value,
            Color = ColorUtils.HsvToRgb(_hue, _saturation, _value),
        });
    }
}
