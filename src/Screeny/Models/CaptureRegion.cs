namespace Screeny.Models;

/// <summary>Область экрана в физических пикселях виртуального рабочего стола.</summary>
public readonly record struct CaptureRegion(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}
