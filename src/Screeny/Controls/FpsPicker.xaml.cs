using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Screeny.Models;

namespace Screeny.Controls;

/// <summary>Выпадающий список FPS с возможностью вписать собственное значение (1–60).</summary>
public partial class FpsPicker : UserControl
{
    private readonly List<RadioButton> _presetButtons = [];
    private bool _suppress;
    private int _lastValid = 20;

    public event EventHandler<int>? ValueChanged;

    public int Value { get; private set; } = 20;

    public FpsPicker()
    {
        InitializeComponent();
        BuildPresets();
        Loaded += (_, _) => SetValue(Value);
    }

    private void BuildPresets()
    {
        int group = 0;
        foreach (var preset in Presets.FpsPresets)
        {
            int fps = int.Parse(preset);
            var rb = new RadioButton
            {
                Content = preset,
                GroupName = "FpsPreset" + group++,
                Style = TryFindResource("ChipRadioStyle") as Style,
                Padding = new Thickness(0, 8, 0, 8),
                Margin = new Thickness(0, 0, 6, 6),
                FontSize = 12.5,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                ToolTip = $"{fps} кадров в секунду",
            };
            rb.Checked += (_, _) =>
            {
                if (_suppress) return;
                DropPopup.IsOpen = false;
                SetValue(fps, raise: true);
            };
            _presetButtons.Add(rb);
            PresetGrid.Children.Add(rb);
        }
    }

    public void SetValue(int value, bool raise = false)
    {
        value = Math.Clamp(value, AppSettings.MinFps, AppSettings.MaxFps);
        _lastValid = value;
        bool changed = Value != value;
        Value = value;
        _suppress = true;
        if (ValueBox.Text != value.ToString())
            ValueBox.Text = value.ToString();
        ValueBox.CaretIndex = ValueBox.Text.Length;
        ClearError();
        RefreshPresetChecks();
        _suppress = false;
        if (raise && changed)
            ValueChanged?.Invoke(this, value);
    }

    private void RefreshPresetChecks()
    {
        _suppress = true;
        foreach (var rb in _presetButtons)
            rb.IsChecked = int.TryParse(rb.Content?.ToString(), out var v) && v == Value;
        _suppress = false;
    }

    private void DropButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshPresetChecks();
        DropPopup.IsOpen = true;
    }

    private void ValueBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => c < '0' || c > '9');
    }

    private void ValueBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Up)
        {
            SetValue(Value + 1, raise: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            SetValue(Value - 1, raise: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            CommitText();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ValueBox.Text = _lastValid.ToString();
            ValueBox.CaretIndex = ValueBox.Text.Length;
            ClearError();
            e.Handled = true;
        }
    }

    private void ValueBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppress) return;
        var text = ValueBox.Text.Trim();
        if (text.Length == 0 || text == "0")
        {
            // Не ругаемся, пока пользователь стирает значение.
            ErrorText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        if (int.TryParse(text, out int v) && v >= AppSettings.MinFps && v <= AppSettings.MaxFps)
        {
            bool changed = Value != v;
            Value = v;
            _lastValid = v;
            ClearError();
            RefreshPresetChecks();
            if (changed) ValueChanged?.Invoke(this, v);
        }
        else
        {
            ShowError();
        }
    }

    private void ValueBox_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitText();
    }

    private void CommitText()
    {
        var text = ValueBox.Text.Trim();
        if (int.TryParse(text, out int v) && v >= AppSettings.MinFps && v <= AppSettings.MaxFps)
        {
            SetValue(v, raise: false);
            return;
        }
        _suppress = true;
        ValueBox.Text = _lastValid.ToString();
        _suppress = false;
        ClearError();
        if (ValueBox.IsKeyboardFocused)
            ValueBox.CaretIndex = ValueBox.Text.Length;
    }

    private void ShowError()
    {
        ErrorText.Visibility = Visibility.Visible;
        ValueBox.SetResourceReference(TextBox.BorderBrushProperty, "DangerBrush");
    }

    private void ClearError()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        ValueBox.ClearValue(TextBox.BorderBrushProperty);
    }
}
