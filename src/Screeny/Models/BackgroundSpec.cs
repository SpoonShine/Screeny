using System.Windows.Media;

namespace Screeny.Models;

/// <summary>Готовое к отрисовке описание фона приложения.</summary>
public sealed class BackgroundSpec
{
    public BackgroundMode Mode { get; init; } = BackgroundMode.Gradient;
    public IReadOnlyList<Color> Colors { get; init; } = Array.Empty<Color>();
    public double Angle { get; init; } = 135;
}
