namespace Screeny.Models;

public enum GifEncodeKind
{
    Image,
    Recording,
    Text,
}

public sealed class GifEncodeRequest
{
    public GifEncodeKind Kind { get; init; }
    public required string SourcePath { get; init; }
    public required string OutputPath { get; init; }
    public int SourceWidth { get; init; }
    public int SourceHeight { get; init; }
    public double DurationSeconds { get; init; } = 0.2;
    public int Fps { get; init; } = 10;
    public GifQuality Quality { get; init; } = GifQuality.High;
    public int MaxFileSizeMb { get; init; }
    public TextOverlayLayout? TextLayout { get; init; }
    public bool PreserveTiming { get; init; }
    public bool HasLoop { get; init; }
    public int LoopCount { get; init; }
}

public sealed record GifEncodeProgress(double? Fraction, string Message, int Attempt, bool Adaptive, bool Trimming);

public sealed class GifEncodeResult
{
    public bool Success { get; init; }
    public string OutputPath { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    public int Frames { get; init; }
    public double DurationSeconds { get; init; }
    public long SizeBytes { get; init; }
    public string? Note { get; init; }
    public string? Error { get; init; }
    public string? LogPath { get; init; }
    public bool Trimmed { get; init; }
}
