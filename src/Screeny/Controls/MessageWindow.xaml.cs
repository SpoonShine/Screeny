using System.IO;
using System.Windows;
using System.Windows.Input;
using Screeny.Services;

namespace Screeny.Controls;

/// <summary>Небольшой стилизованный диалог ошибки с кнопкой открытия лога FFmpeg.</summary>
public partial class MessageWindow : Window
{
    private readonly string? _logPath;

    public MessageWindow(string title, string message, string? logPath = null)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        _logPath = logPath;
        if (!string.IsNullOrEmpty(logPath))
        {
            LogPanel.Visibility = Visibility.Visible;
            LogText.Text = logPath;
            LogText.ToolTip = logPath;
            LogButton.Visibility = File.Exists(logPath) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public static void Show(Window? owner, string title, string message, string? logPath = null)
    {
        var win = new MessageWindow(title, message, logPath);
        if (owner != null && owner.IsVisible)
        {
            win.Owner = owner;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        win.ShowDialog();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void LogButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_logPath)) FileActions.OpenFile(_logPath);
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
