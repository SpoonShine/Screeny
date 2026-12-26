namespace Screeny.Models;

public enum BackgroundMode
{
    Gradient,
    Mono,
    Aurora,
    Waves,
    Sunset,
}

public enum GifQuality
{
    Compact,
    Balanced,
    High,
    Maximum,
}

public enum TextPosition
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    Center,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

/// <summary>Режим отображения активности в Discord Rich Presence.</summary>
public enum DiscordPresenceMode
{
    /// <summary>Следит за текущим экраном Screeny: запись, обработка, конвертация, текст, настройки.</summary>
    Auto,
    /// <summary>Всегда показывает запись области (даже когда Screeny не пишет).</summary>
    Recording,
    /// <summary>Всегда показывает творческий процесс «Создаю GIF».</summary>
    Creative,
    /// <summary>Пользовательские строки и оформление.</summary>
    Custom,
    /// <summary>Активность не отправляется в Discord, подключение не нужно.</summary>
    Hidden,
}
