using System.IO;
using System.Reflection;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;
using Screeny.Controls;

namespace SelectionTest;

internal static class Program
{
    private static readonly string OutDir = @"C:\deepseek-harness\Screeny\screenshots";

    [STAThread]
    private static void Main()
    {
        WinForms.Application.SetHighDpiMode(WinForms.HighDpiMode.PerMonitorV2);
        WinForms.Application.EnableVisualStyles();
        var form = new SelectionForm(3, System.Windows.Media.Color.FromRgb(124, 92, 255));
        int step = 0;
        var timer = new WinForms.Timer { Interval = 350 };
        form.Shown += (_, _) =>
        {
            form.Enabled = false; // не даём реальной мыши вмешаться в тестовые состояния
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    switch (step)
                    {
                        case 0:
                            SetState(form, "Dragging", new Drawing.Rectangle(2100, 150, 640, 360), 0, secondMonitor: true);
                            step = 1;
                            timer.Start();
                            break;
                        case 1:
                            Capture("selection-dragging", 1900, 0, 1920, 1080);
                            SetState(form, "Countdown", new Drawing.Rectangle(2100, 150, 640, 360), 3, secondMonitor: true);
                            step = 2;
                            timer.Start();
                            break;
                        case 2:
                            Capture("selection-countdown", 1900, 0, 1920, 1080);
                            SetState(form, "Idle", Drawing.Rectangle.Empty, 0, secondMonitor: false);
                            step = 3;
                            timer.Start();
                            break;
                        default:
                            Capture("selection-idle-primary", 0, 0, 1920, 1080);
                            form.Close();
                            break;
                    }
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(OutDir, "selection-test-error.txt"), ex.ToString());
                    form.Close();
                }
            };
            timer.Start();
        };
        WinForms.Application.Run(form);
    }

    private static void SetState(SelectionForm form, string phase, Drawing.Rectangle selection, int countdownLeft, bool secondMonitor)
    {
        var type = typeof(SelectionForm);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        type.GetField("_phase", flags)!.SetValue(form, Enum.Parse(type.GetField("_phase", flags)!.FieldType, phase));
        type.GetField("_selection", flags)!.SetValue(form, selection);
        type.GetField("_countdownLeft", flags)!.SetValue(form, countdownLeft);
        var monitor = secondMonitor ? new Drawing.Rectangle(1920, 0, 1920, 1080) : new Drawing.Rectangle(0, 0, 1920, 1080);
        type.GetField("_activeMonitor", flags)!.SetValue(form, monitor);
        form.Invalidate();
        WinForms.Application.DoEvents();
    }

    private static void Capture(string name, int x, int y, int w, int h)
    {
        using var bmp = new Drawing.Bitmap(w, h);
        using (var g = Drawing.Graphics.FromImage(bmp))
            g.CopyFromScreen(x, y, 0, 0, new Drawing.Size(w, h));
        bmp.Save(Path.Combine(OutDir, name + ".png"), Drawing.Imaging.ImageFormat.Png);
    }
}
