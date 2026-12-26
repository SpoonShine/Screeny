using System.IO;
using System.Text.Json.Serialization;
using Screeny.Services;

namespace Screeny.Models;

/// <summary>Все пользовательские настройки Screeny. Хранятся в %LOCALAPPDATA%\Screeny\settings.json.</summary>
public sealed record AppSettings
{
    public const int MinColors = 2;
    public const int MaxColors = 6;
    public const int MinFps = 1;
    public const int MaxFps = 60;
    public const int MaxFileSizeLimitMb = 500;

    // ── Оформление ──────────────────────────────────────────────────────────
    public BackgroundMode BackgroundMode { get; set; } = BackgroundMode.Gradient;
    public List<string> BackgroundColors { get; set; } =
    [
        "#080B1A", "#1B1B4B", "#4338CA", "#7C3AED", "#0EA5E9"
    ];
    public double GradientAngle { get; set; } = 135;

    // ── Запись ─────────────────────────────────────────────────────────────
    public GifQuality Quality { get; set; } = GifQuality.High;
    public int Fps { get; set; } = 20;
    public int MaxFileSizeMb { get; set; } = 20;

    // ── Поведение ──────────────────────────────────────────────────────────
    public bool TrayOnClose { get; set; } = true;
    public bool RunAtStartup { get; set; }

    // ── Четыре дополнительные настройки ────────────────────────────────────
    public bool ShowCursor { get; set; } = true;
    public int CountdownSeconds { get; set; } = 3;
    public string SaveFolder { get; set; } = "";
    public bool AutoOpenResult { get; set; }

    // ── Discord Rich Presence ──────────────────────────────────────────────
    public bool DiscordEnabled { get; set; } = true;
    public string DiscordApplicationId { get; set; } = "";
    public DiscordPresenceMode DiscordMode { get; set; } = DiscordPresenceMode.Auto;
    public string DiscordPreset { get; set; } = "Авто";
    public string DiscordDetails { get; set; } = "";
    public string DiscordState { get; set; } = "";
    public string DiscordLargeImage { get; set; } = "";
    public string DiscordLargeText { get; set; } = "";
    public string DiscordSmallImage { get; set; } = "";
    public string DiscordSmallText { get; set; } = "";
    public string DiscordButton1Label { get; set; } = "";
    public string DiscordButton1Url { get; set; } = "";
    public string DiscordButton2Label { get; set; } = "";
    public string DiscordButton2Url { get; set; } = "";
    public bool DiscordShowTimer { get; set; } = true;

    // ── Память редактора текста / палитры ──────────────────────────────────
    public TextPosition TextPosition { get; set; } = TextPosition.Center;
    public double TextSizePercent { get; set; } = 8;
    public List<string> RecentColors { get; set; } = [];

    public static AppSettings CreateDefault() => new();

    /// <summary>Приводит значения к допустимым границам и чинит повреждённые данные.</summary>
    public void Sanitize()
    {
        if (!Enum.IsDefined(BackgroundMode)) BackgroundMode = BackgroundMode.Gradient;
        if (!Enum.IsDefined(Quality)) Quality = GifQuality.High;
        if (!Enum.IsDefined(TextPosition)) TextPosition = TextPosition.Center;

        var clean = new List<string>();
        foreach (var raw in BackgroundColors ?? [])
        {
            if (TryNormalizeHex(raw, out var hex) && !clean.Contains(hex, StringComparer.OrdinalIgnoreCase))
                clean.Add(hex);
        }
        if (clean.Count == 0)
            clean = ["#080B1A", "#1B1B4B", "#4338CA", "#7C3AED", "#0EA5E9"];
        if (clean.Count > MaxColors) clean = clean.Take(MaxColors).ToList();
        if (clean.Count < MinColors)
        {
            // Добираем гармоничные оттенки от первого цвета.
            var baseColor = ColorUtils.Parse(clean[0], System.Windows.Media.Color.FromRgb(8, 11, 26));
            for (int i = clean.Count; i < MinColors || clean.Count < 2; i++)
            {
                double shift = 38 * i;
                var derived = ColorUtils.RotateHue(baseColor, shift);
                var hex = ColorUtils.ToHex(derived);
                if (!clean.Contains(hex, StringComparer.OrdinalIgnoreCase)) clean.Add(hex);
                if (clean.Count >= MinColors) break;
            }
            if (clean.Count < 2) clean.Add("#22D3EE");
        }
        BackgroundColors = clean;

        GradientAngle = double.IsFinite(GradientAngle) ? ((GradientAngle % 360) + 360) % 360 : 135;
        Fps = Math.Clamp(Fps, MinFps, MaxFps);
        MaxFileSizeMb = Math.Clamp(MaxFileSizeMb, 0, MaxFileSizeLimitMb);
        CountdownSeconds = CountdownSeconds is 0 or 3 or 5 ? CountdownSeconds : 3;
        TextSizePercent = Math.Clamp(double.IsFinite(TextSizePercent) ? TextSizePercent : 8, 4, 16);

        var recent = new List<string>();
        foreach (var raw in RecentColors ?? [])
        {
            if (TryNormalizeHex(raw, out var hex) && !recent.Contains(hex, StringComparer.OrdinalIgnoreCase))
                recent.Add(hex);
            if (recent.Count >= 10) break;
        }
        RecentColors = recent;

        SaveFolder = (SaveFolder ?? "").Trim();
        if (SaveFolder.Length == 0)
            SaveFolder = DefaultSaveFolder();

        // Discord Rich Presence
        if (!Enum.IsDefined(DiscordMode)) DiscordMode = DiscordPresenceMode.Auto;
        DiscordApplicationId = DiscordPresenceBuilder.NormalizeApplicationId(DiscordApplicationId);
        DiscordDetails = CleanPresenceText(DiscordDetails, 128);
        DiscordState = CleanPresenceText(DiscordState, 128);
        DiscordLargeImage = CleanPresenceAsset(DiscordLargeImage);
        DiscordLargeText = CleanPresenceText(DiscordLargeText, 128);
        DiscordSmallImage = CleanPresenceAsset(DiscordSmallImage);
        DiscordSmallText = CleanPresenceText(DiscordSmallText, 128);
        DiscordButton1Label = CleanPresenceText(DiscordButton1Label, 32);
        DiscordButton1Url = CleanPresenceUrl(DiscordButton1Url);
        DiscordButton2Label = CleanPresenceText(DiscordButton2Label, 32);
        DiscordButton2Url = CleanPresenceUrl(DiscordButton2Url);
        DiscordPreset = string.IsNullOrWhiteSpace(DiscordPreset) ? "Авто" : DiscordPreset.Trim();
        if (DiscordPreset != "Своё" && !Presets.DiscordPresets.Any(p => p.Name == DiscordPreset))
            DiscordPreset = "Своё";
    }

    private static string CleanPresenceText(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new System.Text.StringBuilder();
        bool pendingSpace = false;
        foreach (char ch in raw)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (sb.Length > 0) pendingSpace = true;
                continue;
            }
            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }
            sb.Append(ch);
        }
        var text = sb.ToString().Trim();
        return text.Length <= maxLength ? text : text[..maxLength].TrimEnd();
    }

    private static string CleanPresenceAsset(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var text = raw.Trim();
        foreach (char ch in text)
            if (char.IsControl(ch) || char.IsWhiteSpace(ch)) return "";
        return text.Length <= 512 ? text : text[..512];
    }

    private static string CleanPresenceUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var text = raw.Trim();
        return text.Length <= 512 ? text : text[..512];
    }

    public static string DefaultSaveFolder()
    {
        string pictures;
        try { pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures); }
        catch { pictures = ""; }
        if (string.IsNullOrWhiteSpace(pictures))
            pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
        return Path.Combine(pictures, "Screeny");
    }

    public static bool TryNormalizeHex(string? raw, out string hex)
    {
        hex = "";
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length == 4)
            s = $"#{s[1]}{s[1]}{s[2]}{s[2]}{s[3]}{s[3]}";
        if (s.Length != 7) return false;
        for (int i = 1; i < 7; i++)
            if (!Uri.IsHexDigit(s[i])) return false;
        hex = "#" + s[1..].ToUpperInvariant();
        return true;
    }

    [JsonIgnore]
    public int VisibleColorCount => BackgroundMode == BackgroundMode.Mono ? 1 : BackgroundColors.Count;
}
