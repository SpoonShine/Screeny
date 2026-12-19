using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Screeny.Models;

namespace Screeny.Controls;

/// <summary>Визуальные пресеты положения текста: сетка 3×3 с миниатюрами, а не текстовый список.</summary>
public partial class PositionPicker : UserControl
{
    private readonly List<(TextPosition Pos, RadioButton Button)> _buttons = [];
    private bool _suppress;
    private TextPosition _selected = TextPosition.Center;

    public event EventHandler<TextPosition>? PositionChanged;

    public TextPosition SelectedPosition
    {
        get => _selected;
        set
        {
            if (!Enum.IsDefined(value)) return;
            _selected = value;
            _suppress = true;
            foreach (var (pos, button) in _buttons)
                button.IsChecked = pos == value;
            _suppress = false;
        }
    }

    public PositionPicker()
    {
        InitializeComponent();
        BuildButtons();
        SelectedPosition = _selected;
    }

    private void BuildButtons()
    {
        var style = TryFindResource("PositionButtonStyle") as Style;
        foreach (var spec in Presets.TextPositions)
        {
            var rb = new RadioButton
            {
                Style = style,
                GroupName = "TextPositionGroup",
                Tag = spec.Value,
                ToolTip = spec.Name,
                Margin = new Thickness(4),
                Height = 48,
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null,
                IsChecked = spec.Value == _selected,
            };
            rb.SetValue(AutomationProperties.NameProperty, spec.Name);

            var frame = new Grid { Width = 44, Height = 28 };
            var outline = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
            };
            outline.SetResourceReference(Border.BackgroundProperty, "StageBrush");
            outline.SetResourceReference(Border.BorderBrushProperty, "BorderStrongBrush");
            frame.Children.Add(outline);

            var bars = new StackPanel
            {
                HorizontalAlignment = spec.Left ? HorizontalAlignment.Left : spec.Right ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                VerticalAlignment = spec.Top ? VerticalAlignment.Top : spec.Bottom ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                Margin = new Thickness(6, 5, 6, 5),
            };
            var topBar = MakeBar(13);
            var bottomBar = MakeBar(9);
            bottomBar.Margin = new Thickness(0, 2.5, 0, 0);
            bars.Children.Add(topBar);
            bars.Children.Add(bottomBar);
            frame.Children.Add(bars);

            rb.Content = frame;
            rb.Checked += (sender, _) =>
            {
                if (_suppress) return;
                var pos = (TextPosition)((RadioButton)sender).Tag;
                if (_selected == pos) return;
                _selected = pos;
                PositionChanged?.Invoke(this, pos);
            };
            _buttons.Add((spec.Value, rb));
            PositionGrid.Children.Add(rb);
        }
    }

    private static Border MakeBar(double width)
    {
        var bar = new Border
        {
            Width = width,
            Height = 2.6,
            CornerRadius = new CornerRadius(1.3),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        bar.SetBinding(Border.BackgroundProperty, new Binding("Foreground")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(RadioButton), 1),
        });
        return bar;
    }
}
