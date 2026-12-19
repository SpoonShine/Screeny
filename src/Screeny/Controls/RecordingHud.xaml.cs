using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Screeny.Models;

namespace Screeny.Controls;

/// <summary>Компактная плавающая панель записи. Показывается только если рядом с выбранной областью есть свободное место,
/// чтобы не попасть в записываемый GIF. Иначе остаются трей и горячая клавиша Ctrl+Shift+F9.</summary>
public partial class RecordingHud : Window
{
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private CaptureRegion _region;
    private bool _stopped;

    public event EventHandler? StopRequested;

    public RecordingHud(CaptureRegion region)
    {
        _region = region;
        InitializeComponent();
    }

    /// <summary>Показывает панель рядом с областью. Возвращает false, если свободного места нет.</summary>
    public bool ShowAndPlace(CaptureRegion region)
    {
        _region = region;
        Opacity = 0;
        Show();
        UpdateLayout();
        bool placed = PlaceNearRegion(show: true);
        if (!placed)
        {
            Close();
            return false;
        }
        Opacity = 1;
        return true;
    }

    public void SetElapsed(TimeSpan elapsed)
    {
        if (elapsed.TotalHours >= 1)
            TimerText.Text = $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        else
            TimerText.Text = $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private bool PlaceNearRegion(bool show)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return false;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        int h = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        if (w <= 0 || h <= 0) return false;

        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        const int gap = 12;
        const int edge = 8;

        (int X, int Y)[] candidates =
        [
            (_region.X + (_region.Width - w) / 2, _region.Bottom + gap),
            (_region.X + (_region.Width - w) / 2, _region.Y - gap - h),
            (_region.X - gap - w, _region.Y + (_region.Height - h) / 2),
            (_region.Right + gap, _region.Y + (_region.Height - h) / 2),
            (_region.Right - w, _region.Bottom + gap),
            (_region.X, _region.Y - gap - h),
            (_region.Right - w, _region.Y - gap - h),
            (_region.Right + gap, _region.Bottom - h),
        ];

        foreach (var (x, y) in candidates)
        {
            if (x < vx + edge || y < vy + edge || x + w > vx + vw - edge || y + h > vy + vh - edge)
                continue;
            bool overlaps = x < _region.Right && x + w > _region.X && y < _region.Bottom && y + h > _region.Y;
            if (overlaps) continue;
            SetWindowPos(hwnd, new IntPtr(-1), x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            return true;
        }
        return false;
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_stopped) return;
        _stopped = true;
        StopButton.IsEnabled = false;
        StopRequested?.Invoke(this, EventArgs.Empty);
    }

    public void CloseHud()
    {
        try
        {
            if (IsVisible) Close();
        }
        catch { }
    }
}
