// WPF и WinForms живут в одном процессе (трей и оверлей выбора области — WinForms),
// поэтому глобально закрепляем WPF-типы, а в WinForms-файлах используем полные имена.
global using Color = System.Windows.Media.Color;
global using Colors = System.Windows.Media.Colors;
global using Point = System.Windows.Point;
global using Size = System.Windows.Size;
global using Rect = System.Windows.Rect;
global using Application = System.Windows.Application;
global using MessageBox = System.Windows.MessageBox;
global using Brush = System.Windows.Media.Brush;
global using Brushes = System.Windows.Media.Brushes;
global using Pen = System.Windows.Media.Pen;
global using FontFamily = System.Windows.Media.FontFamily;
global using Image = System.Windows.Controls.Image;
global using TextBox = System.Windows.Controls.TextBox;
global using Button = System.Windows.Controls.Button;
global using CheckBox = System.Windows.Controls.CheckBox;
global using ComboBox = System.Windows.Controls.ComboBox;
global using Label = System.Windows.Controls.Label;
global using Orientation = System.Windows.Controls.Orientation;
global using HorizontalAlignment = System.Windows.HorizontalAlignment;
global using VerticalAlignment = System.Windows.VerticalAlignment;
global using Visibility = System.Windows.Visibility;
