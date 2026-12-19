using System.Runtime.InteropServices;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using WinForms = System.Windows.Forms;
using Screeny.Models;

namespace Screeny.Controls;

/// <summary>Полноэкранный WinForms-оверлей выбора области: скриншот, затемнение, рамка, размер и обратный отсчёт.
/// Работает в физических пикселях виртуального рабочего стола, поэтому одинаково точен на обоих мониторах.</summary>
public sealed class SelectionForm : WinForms.Form
{
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private enum Phase { Idle, Dragging, Countdown }

    private readonly int _vx, _vy, _vw, _vh;
    private readonly int _countdownSeconds;
    private readonly Drawing.Color _accent;
    private readonly Drawing.Color _accentBright;
    private readonly WinForms.Timer _countdownTimer = new() { Interval = 1000 };
    private Drawing.Bitmap? _screenshot;
    private Phase _phase = Phase.Idle;
    private Drawing.Point _start;
    private Drawing.Point _current;
    private Drawing.Rectangle _selection;
    private Drawing.Rectangle _activeMonitor;
    private int _countdownLeft;
    private string _hint = "";

    public CaptureRegion? Result { get; private set; }

    public SelectionForm(int countdownSeconds, System.Windows.Media.Color accent)
    {
        _countdownSeconds = Math.Clamp(countdownSeconds, 0, 10);
        _accent = Drawing.Color.FromArgb(255, accent.R, accent.G, accent.B);
        _accentBright = Drawing.Color.FromArgb(255,
            Math.Min(255, accent.R + 40), Math.Min(255, accent.G + 40), Math.Min(255, accent.B + 40));
        _vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        _vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        _vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        _vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (_vw <= 0 || _vh <= 0)
        {
            var b = WinForms.Screen.PrimaryScreen?.Bounds ?? new Drawing.Rectangle(0, 0, 1280, 720);
            _vx = b.X; _vy = b.Y; _vw = b.Width; _vh = b.Height;
        }
        var primary = WinForms.Screen.PrimaryScreen?.Bounds ?? new Drawing.Rectangle(_vx, _vy, _vw, _vh);
        _activeMonitor = new Drawing.Rectangle(primary.X - _vx, primary.Y - _vy, primary.Width, primary.Height);

        FormBorderStyle = WinForms.FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = WinForms.FormStartPosition.Manual;
        AutoScaleMode = WinForms.AutoScaleMode.None;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = Drawing.Color.FromArgb(6, 8, 16);
        Text = "Screeny — выбор области";
        Bounds = new Drawing.Rectangle(_vx, _vy, _vw, _vh);
        Cursor = WinForms.Cursors.Cross;

        _countdownTimer.Tick += OnCountdownTick;
        CaptureDesktop();
        KeyDown += OnKeyDown;
        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SetWindowPos(Handle, new IntPtr(-1), _vx, _vy, _vw, _vh, SWP_SHOWWINDOW);
        Activate();
        SetForegroundWindow(Handle);
        Focus();
        BringToFront();
        Invalidate();
    }

    protected override void OnFormClosed(WinForms.FormClosedEventArgs e)
    {
        _countdownTimer.Stop();
        _countdownTimer.Dispose();
        _screenshot?.Dispose();
        _screenshot = null;
        base.OnFormClosed(e);
    }

    private void CaptureDesktop()
    {
        try
        {
            _screenshot = new Drawing.Bitmap(_vw, _vh, Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var g = Drawing.Graphics.FromImage(_screenshot);
            g.CopyFromScreen(_vx, _vy, 0, 0, new Drawing.Size(_vw, _vh), Drawing.CopyPixelOperation.SourceCopy);
        }
        catch
        {
            _screenshot?.Dispose();
            _screenshot = null;
        }
    }

    private void OnKeyDown(object? sender, WinForms.KeyEventArgs e)
    {
        if (e.KeyCode == WinForms.Keys.Escape)
        {
            e.Handled = true;
            CancelSelection();
        }
    }

    private void OnMouseDown(object? sender, WinForms.MouseEventArgs e)
    {
        if (_phase == Phase.Countdown) return;
        if (e.Button == WinForms.MouseButtons.Right)
        {
            CancelSelection();
            return;
        }
        if (e.Button != WinForms.MouseButtons.Left) return;
        UpdateActiveMonitor(e.Location);
        _hint = "";
        _phase = Phase.Dragging;
        _start = _current = e.Location;
        _selection = new Drawing.Rectangle(e.Location, Drawing.Size.Empty);
        Invalidate();
    }

    private void OnMouseMove(object? sender, WinForms.MouseEventArgs e)
    {
        UpdateActiveMonitor(e.Location);
        if (_phase != Phase.Dragging) return;
        _current = e.Location;
        _selection = Normalize(_start, _current);
        Invalidate();
    }

    /// <summary>Подсказки рисуются на том мониторе, где сейчас курсор, — так они не «разрезаются» швом двух экранов.</summary>
    private void UpdateActiveMonitor(Drawing.Point clientPoint)
    {
        try
        {
            var screen = WinForms.Screen.FromPoint(new Drawing.Point(_vx + clientPoint.X, _vy + clientPoint.Y));
            var b = screen.Bounds;
            var rect = new Drawing.Rectangle(b.X - _vx, b.Y - _vy, b.Width, b.Height);
            if (rect != _activeMonitor)
            {
                _activeMonitor = rect;
                Invalidate();
            }
        }
        catch { }
    }

    private void OnMouseUp(object? sender, WinForms.MouseEventArgs e)
    {
        if (_phase != Phase.Dragging || e.Button != WinForms.MouseButtons.Left) return;
        _current = e.Location;
        var raw = Normalize(_start, _current);
        int w = raw.Width & ~1;
        int h = raw.Height & ~1;
        if (w < 16 || h < 16)
        {
            _phase = Phase.Idle;
            _selection = Drawing.Rectangle.Empty;
            _hint = "Слишком маленькая область — минимум 16 × 16 пикселей. Попробуйте ещё раз.";
            Invalidate();
            return;
        }
        _selection = new Drawing.Rectangle(raw.X, raw.Y, w, h);
        if (_countdownSeconds > 0)
        {
            _phase = Phase.Countdown;
            _countdownLeft = _countdownSeconds;
            Cursor = WinForms.Cursors.Default;
            _countdownTimer.Start();
            Invalidate();
        }
        else
        {
            FinishSelection();
        }
    }

    private void OnCountdownTick(object? sender, EventArgs e)
    {
        if (_phase != Phase.Countdown) return;
        _countdownLeft--;
        if (_countdownLeft <= 0)
        {
            _countdownTimer.Stop();
            FinishSelection();
        }
        else
        {
            Invalidate();
        }
    }

    private void FinishSelection()
    {
        Result = new CaptureRegion(_vx + _selection.X, _vy + _selection.Y, _selection.Width, _selection.Height);
        DialogResult = WinForms.DialogResult.OK;
        Close();
    }

    private void CancelSelection()
    {
        _countdownTimer.Stop();
        Result = null;
        DialogResult = WinForms.DialogResult.Cancel;
        Close();
    }

    private static Drawing.Rectangle Normalize(Drawing.Point a, Drawing.Point b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        int w = Math.Abs(a.X - b.X);
        int h = Math.Abs(a.Y - b.Y);
        return new Drawing.Rectangle(x, y, w, h);
    }

    protected override void OnPaint(WinForms.PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        var screen = new Drawing.Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
        if (_screenshot != null)
            g.DrawImageUnscaled(_screenshot, 0, 0);
        else
            g.Clear(Drawing.Color.FromArgb(10, 13, 24));

        var dim = Drawing.Color.FromArgb(_phase == Phase.Dragging ? 150 : 96, 5, 7, 15);
        using (var dimBrush = new Drawing.SolidBrush(dim))
        {
            if (_selection.Width > 0 && _selection.Height > 0 && _phase != Phase.Idle)
            {
                // Затемняем всё, кроме выбранной области.
                g.FillRectangle(dimBrush, 0, 0, ClientSize.Width, _selection.Top);
                g.FillRectangle(dimBrush, 0, _selection.Bottom, ClientSize.Width, ClientSize.Height - _selection.Bottom);
                g.FillRectangle(dimBrush, 0, _selection.Top, _selection.Left, _selection.Height);
                g.FillRectangle(dimBrush, _selection.Right, _selection.Top, ClientSize.Width - _selection.Right, _selection.Height);
            }
            else
            {
                g.FillRectangle(dimBrush, screen);
            }
        }

        if (_phase == Phase.Countdown && _selection.Width > 0)
        {
            using var veil = new Drawing.SolidBrush(Drawing.Color.FromArgb(72, 5, 7, 15));
            g.FillRectangle(veil, _selection);
            DrawSelectionFrame(g);
            DrawCountdown(g);
            return;
        }

        if (_phase == Phase.Dragging && _selection.Width > 0)
        {
            DrawSelectionFrame(g);
            DrawSizeBadge(g);
        }

        DrawInstructionPanel(g);
        if (!string.IsNullOrEmpty(_hint))
            DrawHint(g, _hint);
    }

    private void DrawSelectionFrame(Drawing.Graphics g)
    {
        var r = _selection;
        var outer = new Drawing.RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4);

        // Мягкое свечение вокруг рамки.
        using (var glowPen = new Drawing.Pen(Drawing.Color.FromArgb(62, _accent), 10f))
            g.DrawRectangle(glowPen, outer.X, outer.Y, outer.Width, outer.Height);

        using (var path = RoundedRect(outer, 10))
        using (var borderPen = new Drawing.Pen(_accentBright, 2.6f))
        using (var innerPen = new Drawing.Pen(Drawing.Color.FromArgb(140, 255, 255, 255), 1f))
        {
            g.DrawPath(borderPen, path);
            g.DrawRectangle(innerPen, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
        }

        // Угловые маркеры.
        const int hs = 8;
        var handles = new[]
        {
            new Drawing.Rectangle(r.Left - hs / 2, r.Top - hs / 2, hs, hs),
            new Drawing.Rectangle(r.Right - hs / 2, r.Top - hs / 2, hs, hs),
            new Drawing.Rectangle(r.Left - hs / 2, r.Bottom - hs / 2, hs, hs),
            new Drawing.Rectangle(r.Right - hs / 2, r.Bottom - hs / 2, hs, hs),
        };
        using (var white = new Drawing.SolidBrush(Drawing.Color.White))
        using (var shadow = new Drawing.SolidBrush(Drawing.Color.FromArgb(110, 0, 0, 0)))
        {
            foreach (var h in handles)
            {
                g.FillEllipse(shadow, h.X - 2, h.Y - 2, h.Width + 4, h.Height + 4);
                g.FillEllipse(white, h.X, h.Y, h.Width, h.Height);
            }
        }
    }

    private void DrawSizeBadge(Drawing.Graphics g)
    {
        var r = _selection;
        string text = $"{r.Width} × {r.Height}";
        using var font = new Drawing.Font("Segoe UI", 11f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point);
        var measured = g.MeasureString(text, font);
        int bw = (int)Math.Ceiling(measured.Width) + 28;
        int bh = 34;
        int minX = _activeMonitor.X + 10;
        int maxX = Math.Max(minX, _activeMonitor.Right - bw - 10);
        int bx = Math.Clamp(r.X + (r.Width - bw) / 2, minX, maxX);
        int by = r.Top - bh - 14;
        if (by < _activeMonitor.Y + 10) by = r.Top + 12;
        if (by + bh > _activeMonitor.Bottom - 10) by = Math.Max(_activeMonitor.Y + 10, r.Bottom - bh - 12);

        var pill = new Drawing.Rectangle(bx, by, bw, bh);
        using (var shadow = new Drawing.SolidBrush(Drawing.Color.FromArgb(90, 0, 0, 0)))
            FillRounded(g, shadow, new Drawing.Rectangle(bx + 2, by + 4, bw, bh), 12);
        using (var bg = new Drawing.SolidBrush(Drawing.Color.FromArgb(238, 10, 13, 24)))
        using (var pen = new Drawing.Pen(Drawing.Color.FromArgb(170, _accent), 1.2f))
        using (var path = RoundedRect(pill, 12))
        {
            g.FillPath(bg, path);
            g.DrawPath(pen, path);
        }
        using var textBrush = new Drawing.SolidBrush(Drawing.Color.White);
        using var sf = new Drawing.StringFormat { Alignment = Drawing.StringAlignment.Center, LineAlignment = Drawing.StringAlignment.Center };
        g.DrawString(text, font, textBrush, new Drawing.RectangleF(bx, by, bw, bh), sf);
    }

    private void DrawInstructionPanel(Drawing.Graphics g)
    {
        bool dragging = _phase == Phase.Dragging;
        string title = dragging ? "Отпустите кнопку — область выбрана" : "Выделите область для записи GIF";
        string subtitle = dragging
            ? "Левый край — начало, правый — конец · Esc — отмена"
            : "Потяните мышью · Esc или правая кнопка — отмена";

        using var titleFont = new Drawing.Font("Segoe UI", 14.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point);
        using var subFont = new Drawing.Font("Segoe UI", 9.5f, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Point);
        var titleSize = g.MeasureString(title, titleFont);
        var subSize = g.MeasureString(subtitle, subFont);
        int width = (int)Math.Ceiling(Math.Max(titleSize.Width, subSize.Width)) + 56;
        width = Math.Clamp(width, 380, Math.Min(700, _activeMonitor.Width - 40));
        int height = 76;
        int x = _activeMonitor.X + (_activeMonitor.Width - width) / 2;
        int y = _activeMonitor.Y + 34;
        if (_selection.Height > 0 && _selection.Top < y + height + 12)
        {
            int below = _selection.Bottom + 16;
            y = below + height <= _activeMonitor.Bottom - 16
                ? below
                : Math.Max(_activeMonitor.Y + 16, _selection.Top - height - 18);
        }
        y = Math.Clamp(y, _activeMonitor.Y + 16, Math.Max(_activeMonitor.Y + 16, _activeMonitor.Bottom - height - 16));

        var panel = new Drawing.Rectangle(x, y, width, height);
        using (var shadow = new Drawing.SolidBrush(Drawing.Color.FromArgb(100, 0, 0, 0)))
            FillRounded(g, shadow, new Drawing.Rectangle(x + 3, y + 6, width, height), 18);
        using (var bg = new Drawing.SolidBrush(Drawing.Color.FromArgb(240, 9, 12, 22)))
        using (var path = RoundedRect(panel, 18))
        {
            g.FillPath(bg, path);
            using var border = new Drawing.Pen(Drawing.Color.FromArgb(90, _accent), 1.2f);
            g.DrawPath(border, path);
        }

        // Акцентная полоска-индикатор слева.
        using (var accentBrush = new Drawing.SolidBrush(_accentBright))
            FillRounded(g, accentBrush, new Drawing.Rectangle(x + 20, y + 24, 5, height - 48), 3);

        using var white = new Drawing.SolidBrush(Drawing.Color.FromArgb(248, 250, 252));
        using var muted = new Drawing.SolidBrush(Drawing.Color.FromArgb(186, 198, 220));
        g.DrawString(title, titleFont, white, x + 38, y + 15);
        g.DrawString(subtitle, subFont, muted, x + 39, y + 43);
    }

    private void DrawHint(Drawing.Graphics g, string text)
    {
        using var font = new Drawing.Font("Segoe UI", 10.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point);
        var size = g.MeasureString(text, font);
        int w = (int)Math.Ceiling(size.Width) + 44;
        int h = 42;
        int x = _activeMonitor.X + (_activeMonitor.Width - w) / 2;
        int y = _activeMonitor.Y + 34;
        using var bg = new Drawing.SolidBrush(Drawing.Color.FromArgb(242, 60, 18, 32));
        using var border = new Drawing.Pen(Drawing.Color.FromArgb(180, 255, 120, 140), 1.2f);
        using var path = RoundedRect(new Drawing.Rectangle(x, y, w, h), 12);
        g.FillPath(bg, path);
        g.DrawPath(border, path);
        using var brush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 236, 240));
        using var sf = new Drawing.StringFormat { Alignment = Drawing.StringAlignment.Center, LineAlignment = Drawing.StringAlignment.Center };
        g.DrawString(text, font, brush, new Drawing.RectangleF(x, y, w, h), sf);
    }

    private void DrawCountdown(Drawing.Graphics g)
    {
        var center = new Drawing.PointF(_selection.X + _selection.Width / 2f, _selection.Y + _selection.Height / 2f);
        float radius = Math.Min(86, Math.Max(50, Math.Min(_selection.Width, _selection.Height) * 0.18f));

        using (var glow = new Drawing.SolidBrush(Drawing.Color.FromArgb(44, _accent)))
            g.FillEllipse(glow, center.X - radius - 26, center.Y - radius - 26, (radius + 26) * 2, (radius + 26) * 2);
        using (var backdrop = new Drawing.SolidBrush(Drawing.Color.FromArgb(238, 8, 11, 21)))
        using (var ring = new Drawing.Pen(_accentBright, 4f))
        {
            g.FillEllipse(backdrop, center.X - radius, center.Y - radius, radius * 2, radius * 2);
            g.DrawEllipse(ring, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        }

        using var numberFont = new Drawing.Font("Segoe UI", radius * 0.88f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var numberBrush = new Drawing.SolidBrush(Drawing.Color.White);
        using var sf = new Drawing.StringFormat { Alignment = Drawing.StringAlignment.Center, LineAlignment = Drawing.StringAlignment.Center };
        g.DrawString(_countdownLeft.ToString(), numberFont, numberBrush,
            new Drawing.RectangleF(center.X - radius, center.Y - radius - 2, radius * 2, radius * 2), sf);

        string caption = "Запись начнётся…";
        using var capFont = new Drawing.Font("Segoe UI", 11f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point);
        var capSize = g.MeasureString(caption, capFont);
        var capRect = new Drawing.RectangleF(center.X - capSize.Width / 2 - 16, center.Y + radius + 14, capSize.Width + 32, 34);
        using (var capBg = new Drawing.SolidBrush(Drawing.Color.FromArgb(230, 9, 12, 22)))
            FillRounded(g, capBg, Drawing.Rectangle.Round(capRect), 10);
        using var capBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(226, 232, 245));
        g.DrawString(caption, capFont, capBrush, capRect, sf);

        // Подсказка про отмену внизу.
        string cancel = "Esc или правая кнопка — отменить";
        using var cancelFont = new Drawing.Font("Segoe UI", 9.5f, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Point);
        var cs = g.MeasureString(cancel, cancelFont);
        var cr = new Drawing.RectangleF(_activeMonitor.X + (_activeMonitor.Width - cs.Width) / 2 - 18, _activeMonitor.Bottom - 58, cs.Width + 36, 32);
        using var cb = new Drawing.SolidBrush(Drawing.Color.FromArgb(190, 8, 11, 20));
        FillRounded(g, cb, Drawing.Rectangle.Round(cr), 10);
        using var cbrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(186, 198, 220));
        g.DrawString(cancel, cancelFont, cbrush, cr, sf);
    }

    private static Drawing2D.GraphicsPath RoundedRect(Drawing.RectangleF r, float radius)
    {
        var path = new Drawing2D.GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void FillRounded(Drawing.Graphics g, Drawing.Brush brush, Drawing.Rectangle r, float radius)
    {
        using var path = RoundedRect(r, radius);
        g.FillPath(brush, path);
    }
}
