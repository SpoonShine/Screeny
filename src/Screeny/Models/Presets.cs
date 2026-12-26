namespace Screeny.Models;

public sealed record QualitySpec(
    GifQuality Value,
    string Name,
    string Summary,
    string Description,
    int MaxColors,
    double Scale,
    string Dither,
    string StatsMode,
    int MaxDimension);

public sealed record BackgroundModeSpec(
    BackgroundMode Value,
    string Name,
    string Summary,
    string Description);

public sealed record TextPositionSpec(
    TextPosition Value,
    string Name,
    bool Left,
    bool CenterX,
    bool Right,
    bool Top,
    bool Middle,
    bool Bottom);

public sealed record PalettePreset(string Name, string[] Colors);

public static class Presets
{
    public static readonly IReadOnlyList<QualitySpec> Qualities =
    [
        new(GifQuality.Compact, "Компактное", "64 цвета · 70% · до 640 px",
            "Лёгкий файл для мессенджеров и быстрой отправки", 64, 0.70, "bayer:bayer_scale=3", "diff", 640),
        new(GifQuality.Balanced, "Сбалансированное", "128 цветов · 85% · до 800 px",
            "Аккуратный баланс между весом и деталями", 128, 0.85, "bayer:bayer_scale=2", "diff", 800),
        new(GifQuality.High, "Высокое", "256 цветов · 100% · до 960 px",
            "Плавные переходы и точные цвета; длинная сторона — до 960 px", 256, 1.00, "sierra2_4a", "full", 960),
        new(GifQuality.Maximum, "Максимум", "256 цветов · 100% · до 1280 px",
            "Максимальная детализация и самый большой файл; длинная сторона — до 1280 px", 256, 1.00, "floyd_steinberg", "full", 1280),
    ];

    public static QualitySpec Quality(GifQuality q) => Qualities.First(x => x.Value == q);

    public static readonly IReadOnlyList<BackgroundModeSpec> BackgroundModes =
    [
        new(BackgroundMode.Gradient, "Градиент", "N цветов и угол",
            "Плавный многоцветный переход. Выберите количество цветов и угол наклона."),
        new(BackgroundMode.Mono, "Моно", "Один цвет и глубина",
            "Один цвет задаёт тон, а Screeny подбирает к нему мягкие свет и тень."),
        new(BackgroundMode.Aurora, "Сияние", "Живые световые пятна",
            "Цветные сияния медленно дышат и перетекают в темноте или на свету."),
        new(BackgroundMode.Waves, "Волны", "Слоистые переливы",
            "Несколько полупрозрачных волн плавно колышутся, складываясь в палитру."),
        new(BackgroundMode.Sunset, "Закат", "Светило и силуэты",
            "Тёплое светило над горизонтом, слоистые горы и звёздная дымка."),
    ];

    public static BackgroundModeSpec Background(BackgroundMode m) => BackgroundModes.First(x => x.Value == m);

    public static readonly IReadOnlyList<TextPositionSpec> TextPositions =
    [
        new(TextPosition.TopLeft, "Сверху слева", true, false, false, true, false, false),
        new(TextPosition.TopCenter, "Сверху по центру", false, true, false, true, false, false),
        new(TextPosition.TopRight, "Сверху справа", false, false, true, true, false, false),
        new(TextPosition.MiddleLeft, "Слева по центру", true, false, false, false, true, false),
        new(TextPosition.Center, "Центр", false, true, false, false, true, false),
        new(TextPosition.MiddleRight, "Справа по центру", false, false, true, false, true, false),
        new(TextPosition.BottomLeft, "Снизу слева", true, false, false, false, false, true),
        new(TextPosition.BottomCenter, "Снизу по центру", false, true, false, false, false, true),
        new(TextPosition.BottomRight, "Снизу справа", false, false, true, false, false, true),
    ];

    public static TextPositionSpec TextPos(TextPosition p) => TextPositions.First(x => x.Value == p);

    public static readonly IReadOnlyList<PalettePreset> Palettes =
    [
        new("Аврора", ["#080B1A", "#1B1B4B", "#4338CA", "#7C3AED", "#0EA5E9"]),
        new("Ночной неон", ["#09090F", "#221046", "#7C3AED", "#EC4899", "#FB923C"]),
        new("Закат", ["#1B0B2E", "#4A1942", "#BE185D", "#F97316", "#FDE68A"]),
        new("Океан", ["#04131F", "#083344", "#0E7490", "#38BDF8", "#A5F3FC"]),
        new("Лес", ["#07140F", "#0B2B22", "#166534", "#10B981", "#BEF264"]),
        new("Ягоды", ["#1B0B1E", "#3B0764", "#9D174D", "#FB7185", "#FDE68A"]),
        new("Светлая", ["#F8FAFC", "#E0E7FF", "#C7D2FE", "#A5B4FC", "#818CF8"]),
        new("Графит", ["#0B0F14", "#1F2937", "#475569", "#94A3B8", "#E2E8F0"]),
    ];

    /// <summary>Быстрые цвета в редакторе: насыщенные, нейтральные и пастельные.</summary>
    public static readonly string[] QuickColors =
    [
        "#7C5CFF", "#6366F1", "#3B82F6", "#0EA5E9", "#06B6D4", "#14B8A6", "#10B981",
        "#84CC16", "#EAB308", "#F59E0B", "#F97316", "#EF4444", "#F43F5E", "#EC4899",
        "#D946EF", "#A855F7", "#8B5CF6", "#4F46E5", "#0F172A", "#1E293B", "#475569",
        "#94A3B8", "#CBD5E1", "#F1F5F9", "#FDE68A", "#FBCFE8", "#BAE6FD", "#BBF7D0",
        "#FECACA", "#DDD6FE", "#1E1B4B", "#042F2E", "#3B0764", "#4C0519", "#FF8A65",
        "#00E5FF",
    ];

    public static readonly string[] FpsPresets = ["10", "12", "15", "20", "24", "30", "50", "60"];

    /// <summary>Пресеты Discord Rich Presence. Поля можно менять — тогда пресет станет «Своё».</summary>
    public static readonly IReadOnlyList<DiscordPreset> DiscordPresets =
    [
        new("Авто", "Следит за экраном: запись, GIF, текст, настройки",
            DiscordPresenceMode.Auto,
            "", "", "", "Screeny", "", "", true, "", "", "", ""),
        new("Минимализм", "Короткий статус без таймера и кнопок",
            DiscordPresenceMode.Custom,
            "Screeny", "GIF-студия", "", "Screeny", "", "", false, "", "", "", ""),
        new("Стример", "Для тех, кто делится GIF в чате",
            DiscordPresenceMode.Custom,
            "Готовлю GIF для чата", "Screeny · запись области", "", "Screeny", "", "", true,
            "GitHub", "https://github.com", "Discord", "https://discord.com"),
        new("Разработчик", "Сборка GIF, палитры и текста",
            DiscordPresenceMode.Creative,
            "Собираю GIF", "Screeny — GIF Studio", "", "Screeny", "", "", true,
            "GitHub", "https://github.com", "", ""),
        new("Неон", "Яркий статус для неоновой мастерской",
            DiscordPresenceMode.Custom,
            "Screeny ✦ GIF Studio", "Неоновая мастерская", "", "Screeny", "", "", true,
            "GitHub", "https://github.com", "", ""),
        new("Свой статус", "Чистый холст для собственной подписи",
            DiscordPresenceMode.Custom,
            "", "", "", "", "", "", true, "", "", "", ""),
    ];

    public static DiscordPreset? DiscordPresetByName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : DiscordPresets.FirstOrDefault(p => p.Name == name);
}
