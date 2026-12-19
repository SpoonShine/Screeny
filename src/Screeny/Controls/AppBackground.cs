using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Screeny.Models;
using Screeny.Services;

namespace Screeny.Controls;

/// <summary>Живой фон главного окна: рисует выбранный режим и плавно анимирует «Сияние», «Волны» и «Закат».</summary>
public sealed class AppBackground : FrameworkElement
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DispatcherTimer? _timer;

    public AppBackground()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Loaded += (_, _) => { ConfigureTimer(); InvalidateVisual(); };
        Unloaded += (_, _) => StopTimer();
        IsVisibleChanged += (_, _) => { ConfigureTimer(); InvalidateVisual(); };
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        ConfigureTimer();
        InvalidateVisual();
    }

    private void ConfigureTimer()
    {
        if (!IsVisible || !BackgroundRenderer.IsAnimated(ThemeManager.Background.Mode))
        {
            StopTimer();
            return;
        }
        if (_timer != null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _timer.Tick += (_, _) => InvalidateVisual();
        _timer.Start();
    }

    private void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        BackgroundRenderer.Draw(dc, new Rect(0, 0, w, h), ThemeManager.Background, _clock.Elapsed.TotalSeconds);
    }
}
