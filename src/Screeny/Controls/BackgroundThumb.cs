using System.Windows;
using System.Windows.Media;
using Screeny.Models;
using Screeny.Services;

namespace Screeny.Controls;

/// <summary>Мини-превью фона: используется в карточках режимов и в иллюстрации на главной.</summary>
public sealed class BackgroundThumb : FrameworkElement
{
    private BackgroundMode? _mode;
    private bool _useCurrentMode;
    private double _cornerRadius = 10;

    public BackgroundMode? Mode
    {
        get => _mode;
        set { _mode = value; InvalidateVisual(); }
    }

    public bool UseCurrentMode
    {
        get => _useCurrentMode;
        set { _useCurrentMode = value; InvalidateVisual(); }
    }

    public double CornerRadius
    {
        get => _cornerRadius;
        set { _cornerRadius = Math.Max(0, value); InvalidateVisual(); }
    }

    public BackgroundThumb()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => InvalidateVisual();
        ThemeManager.ThemeChanged += (_, _) => Dispatcher.BeginInvoke(InvalidateVisual);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        var current = ThemeManager.Background;
        var spec = new BackgroundSpec
        {
            Mode = _useCurrentMode ? current.Mode : (_mode ?? current.Mode),
            Colors = current.Colors,
            Angle = current.Angle,
        };
        BackgroundRenderer.Draw(dc, new Rect(0, 0, w, h), spec, 0.0, _cornerRadius);
    }
}
