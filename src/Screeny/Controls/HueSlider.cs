using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Screeny.Services;

namespace Screeny.Controls;

/// <summary>Радужная полоса выбора оттенка (0–360°).</summary>
public sealed class HueSlider : FrameworkElement
{
    private double _value = 250;
    private bool _dragging;

    public event EventHandler? HueChanged;
    public event EventHandler? DragCompleted;

    public HueSlider()
    {
        Focusable = false;
        Cursor = Cursors.Hand;
        Height = 24;
        SnapsToDevicePixels = true;
    }

    public double Value
    {
        get => _value;
        set
        {
            _value = ((value % 360) + 360) % 360;
            InvalidateVisual();
        }
    }

    public void SetValue(double v, bool raise = false)
    {
        _value = ((v % 360) + 360) % 360;
        InvalidateVisual();
        if (raise) HueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;
        const double radius = 12;
        var rect = new Rect(0, 0, w, h);

        dc.PushClip(new RectangleGeometry(rect, radius, radius));
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        foreach (var (hue, col) in new (double, Color)[]
                 {
                     (0, Color.FromRgb(255, 0, 0)),
                     (60, Color.FromRgb(255, 255, 0)),
                     (120, Color.FromRgb(0, 255, 0)),
                     (180, Color.FromRgb(0, 255, 255)),
                     (240, Color.FromRgb(0, 0, 255)),
                     (300, Color.FromRgb(255, 0, 255)),
                     (360, Color.FromRgb(255, 0, 0)),
                 })
            brush.GradientStops.Add(new GradientStop(col, hue / 360.0));
        brush.Freeze();
        dc.DrawRectangle(brush, null, rect);
        dc.Pop();

        double x = Math.Clamp(_value / 360.0 * (w - 1), 0, w - 1);
        var center = new Point(x, h / 2);
        var shadow = new SolidColorBrush(Color.FromArgb(130, 0, 0, 0));
        var white = new SolidColorBrush(Colors.White);
        var dark = new SolidColorBrush(Color.FromArgb(180, 10, 12, 22));
        shadow.Freeze();
        white.Freeze();
        dark.Freeze();
        var shadowPen = new Pen(shadow, 5);
        var whitePen = new Pen(white, 2.2);
        var darkPen = new Pen(dark, 1);
        shadowPen.Freeze();
        whitePen.Freeze();
        darkPen.Freeze();
        dc.DrawEllipse(null, shadowPen, center, 8.2, 8.2);
        dc.DrawEllipse(white, darkPen, center, 8.2, 8.2);
        dc.DrawEllipse(null, whitePen, center, 8.2, 8.2);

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
        double w = ActualWidth;
        if (w < 2) return;
        _value = Math.Clamp(p.X / (w - 1) * 360.0, 0, 360);
        InvalidateVisual();
        HueChanged?.Invoke(this, EventArgs.Empty);
    }
}
