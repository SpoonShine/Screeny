using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using Screeny.Models;

namespace Screeny.Services;

/// <summary>Иконка в системном трее и контекстное меню (WinForms NotifyIcon).</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notify;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _recordItem;
    private readonly ToolStripMenuItem _stopItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _exitItem;
    private readonly Icon _appIcon;
    private readonly Icon _recordIcon;
    private bool _recording;
    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? RecordRequested;
    public event EventHandler? StopRequested;
    public event EventHandler? ExitRequested;

    public TrayService()
    {
        _appIcon = LoadIcon("pack://application:,,,/Assets/app.ico") ?? SystemIcons.Application;
        _recordIcon = LoadIcon("pack://application:,,,/Assets/recording.ico") ?? _appIcon;

        _openItem = new ToolStripMenuItem("Открыть Screeny");
        _recordItem = new ToolStripMenuItem("Записать область");
        _stopItem = new ToolStripMenuItem("Остановить запись") { Enabled = false };
        _settingsItem = new ToolStripMenuItem("Настройки…");
        _exitItem = new ToolStripMenuItem("Выход");

        _openItem.Click += (_, _) => Raise(OpenRequested);
        _recordItem.Click += (_, _) => Raise(RecordRequested);
        _stopItem.Click += (_, _) => Raise(StopRequested);
        _settingsItem.Click += (_, _) => Raise(SettingsRequested);
        _exitItem.Click += (_, _) => Raise(ExitRequested);

        _menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = System.Drawing.Color.FromArgb(16, 20, 34),
            ForeColor = System.Drawing.Color.FromArgb(242, 245, 252),
            Font = new Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Regular),
            Padding = new Padding(4, 5, 4, 5),
            Renderer = new ScreenyMenuRenderer(),
        };
        foreach (var item in new ToolStripItem[] { _openItem, _recordItem, _stopItem, new ToolStripSeparator(), _settingsItem, new ToolStripSeparator(), _exitItem })
        {
            if (item is ToolStripMenuItem mi)
            {
                mi.ForeColor = System.Drawing.Color.FromArgb(242, 245, 252);
                mi.Padding = new Padding(4, 3, 18, 3);
            }
            _menu.Items.Add(item);
        }
        // «Открыть» — жирным, как основное действие.
        _openItem.Font = new Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Bold);

        _notify = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "Screeny — GIF Studio",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _notify.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Raise(OpenRequested);
        };
        _notify.BalloonTipClicked += (_, _) => Raise(OpenRequested);
    }

    public bool IsRecording => _recording;

    public void SetRecording(bool recording, CaptureRegion? region = null)
    {
        _recording = recording;
        _stopItem.Enabled = recording;
        _recordItem.Enabled = !recording;
        _notify.Icon = recording ? _recordIcon : _appIcon;
        _notify.Text = recording
            ? "Screeny — идёт запись · Ctrl+Shift+F9"
            : "Screeny — GIF Studio";
    }

    public void ShowBalloon(string title, string text, bool warning = false)
    {
        if (_disposed) return;
        try
        {
            _notify.ShowBalloonTip(3800, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
        catch { }
    }

    private void Raise(EventHandler? handler)
    {
        if (handler == null) return;
        var app = Application.Current;
        if (app?.Dispatcher != null && !app.Dispatcher.CheckAccess())
            app.Dispatcher.BeginInvoke(() => handler.Invoke(this, EventArgs.Empty));
        else
            handler.Invoke(this, EventArgs.Empty);
    }

    private static Icon? LoadIcon(string uri)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri(uri, UriKind.Absolute));
            if (info?.Stream == null) return null;
            using var stream = info.Stream;
            using var temp = new Icon(stream);
            return new Icon(temp, new System.Drawing.Size(32, 32));
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _notify.Visible = false;
            _notify.Dispose();
            _menu.Dispose();
            _appIcon.Dispose();
            if (!ReferenceEquals(_recordIcon, _appIcon)) _recordIcon.Dispose();
        }
        catch { }
    }
}

internal sealed class ScreenyMenuRenderer : ToolStripProfessionalRenderer
{
    public ScreenyMenuRenderer() : base(new ScreenyColorTable()) { RoundedEdges = true; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (!e.Item.Enabled) e.TextColor = System.Drawing.Color.FromArgb(112, 126, 148);
        else if (e.Item.Selected) e.TextColor = System.Drawing.Color.White;
        else e.TextColor = System.Drawing.Color.FromArgb(242, 245, 252);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var rect = new Rectangle(10, e.Item.Height / 2, e.Item.Width - 20, 1);
        using var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(42, 255, 255, 255));
        e.Graphics.DrawLine(pen, rect.Left, rect.Top, rect.Right, rect.Top);
    }
}

internal sealed class ScreenyColorTable : ProfessionalColorTable
{
    private static readonly System.Drawing.Color Back = System.Drawing.Color.FromArgb(16, 20, 34);
    private static readonly System.Drawing.Color Hover = System.Drawing.Color.FromArgb(44, 54, 86);
    private static readonly System.Drawing.Color Border = System.Drawing.Color.FromArgb(48, 255, 255, 255);

    public override System.Drawing.Color ToolStripDropDownBackground => Back;
    public override System.Drawing.Color ImageMarginGradientBegin => Back;
    public override System.Drawing.Color ImageMarginGradientMiddle => Back;
    public override System.Drawing.Color ImageMarginGradientEnd => Back;
    public override System.Drawing.Color MenuBorder => Border;
    public override System.Drawing.Color MenuItemBorder => System.Drawing.Color.Transparent;
    public override System.Drawing.Color MenuItemSelected => Hover;
    public override System.Drawing.Color MenuItemSelectedGradientBegin => Hover;
    public override System.Drawing.Color MenuItemSelectedGradientEnd => Hover;
    public override System.Drawing.Color MenuItemPressedGradientBegin => Hover;
    public override System.Drawing.Color MenuItemPressedGradientEnd => Hover;
    public override System.Drawing.Color SeparatorDark => Border;
    public override System.Drawing.Color SeparatorLight => System.Drawing.Color.Transparent;
    public override System.Drawing.Color ToolStripBorder => Border;
}
