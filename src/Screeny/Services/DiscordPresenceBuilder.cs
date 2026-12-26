using System.Text;
using Screeny.Models;

namespace Screeny.Services;

/// <summary>Превращает настройки и состояние Screeny в активность Discord Rich Presence.</summary>
public static class DiscordPresenceBuilder
{
    public const int MaxDetailsLength = 128;
    public const int MaxStateLength = 128;
    public const int MaxImageTextLength = 128;
    public const int MaxButtonLabelLength = 32;
    public const int MaxUrlLength = 512;
    public const int MaxImageLength = 512;
    public const int MinApplicationIdLength = 15;
    public const int MaxApplicationIdLength = 25;

    public const string DefaultDetails = "Screeny — GIF Studio";
    public const string DefaultState = "GIF-студия";

    public static string NormalizeApplicationId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder();
        foreach (char ch in raw)
        {
            if (ch is >= '0' and <= '9') sb.Append(ch);
            if (sb.Length >= MaxApplicationIdLength) break;
        }
        return sb.ToString();
    }

    public static bool IsValidApplicationId(string? raw)
    {
        var id = NormalizeApplicationId(raw);
        return id.Length is >= MinApplicationIdLength and <= MaxApplicationIdLength;
    }

    public static DiscordActivityPlan Build(
        DiscordSettingsSnapshot s,
        DiscordPresenceContext ctx,
        long nowUnix,
        long presenceStartUnix)
    {
        if (nowUnix <= 0) nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (presenceStartUnix <= 0) presenceStartUnix = nowUnix;

        if (s.Mode == DiscordPresenceMode.Hidden)
            return DiscordActivityPlan.Hidden;

        string details;
        string state;
        long? start;
        string autoToken;

        switch (s.Mode)
        {
            case DiscordPresenceMode.Auto:
            {
                if (ctx.IsRecording)
                {
                    details = "Записываю область экрана";
                    state = $"GIF · {s.Fps} FPS";
                    start = s.ShowTimer ? (ctx.RecordingStartUnix > 0 ? ctx.RecordingStartUnix : nowUnix) : null;
                    autoToken = $"recording:{ctx.RecordingStartUnix}";
                }
                else if (ctx.IsProcessing)
                {
                    details = "Собираю GIF";
                    state = "Кодирую кадры и палитру";
                    start = s.ShowTimer ? (ctx.ProcessingStartUnix > 0 ? ctx.ProcessingStartUnix : nowUnix) : null;
                    autoToken = $"processing:{ctx.ProcessingStartUnix}";
                }
                else if (ctx.IsSelecting)
                {
                    details = "Выбираю область для записи";
                    state = "Screeny · GIF Studio";
                    start = null;
                    autoToken = "selecting";
                }
                else if (ctx.IsResultOpen)
                {
                    details = "GIF готов";
                    state = "Можно открыть или показать в папке";
                    start = null;
                    autoToken = "result";
                }
                else
                {
                    switch (ctx.Page)
                    {
                        case DiscordAppPage.Convert:
                            details = "Конвертирую изображение в GIF";
                            state = "Screeny · GIF Studio";
                            break;
                        case DiscordAppPage.Text:
                            details = "Добавляю текст на GIF";
                            state = "Screeny · GIF Studio";
                            break;
                        case DiscordAppPage.Settings:
                            details = "Настраиваю Screeny";
                            state = "Внешность · запись · Discord";
                            break;
                        default:
                            details = DefaultDetails;
                            state = "Готов к записи области";
                            break;
                    }
                    start = s.ShowTimer ? (ctx.AppStartUnix > 0 ? ctx.AppStartUnix : nowUnix) : null;
                    autoToken = $"page:{ctx.Page}";
                }
                break;
            }
            case DiscordPresenceMode.Recording:
            {
                details = Fallback(CleanText(s.Details, MaxDetailsLength), "Записываю область экрана");
                state = Fallback(CleanText(s.State, MaxStateLength),
                    ctx.IsRecording ? $"GIF · {s.Fps} FPS" : "Screeny — GIF Studio");
                start = s.ShowTimer
                    ? (ctx.IsRecording && ctx.RecordingStartUnix > 0 ? ctx.RecordingStartUnix : presenceStartUnix)
                    : null;
                autoToken = "";
                break;
            }
            case DiscordPresenceMode.Creative:
            {
                details = Fallback(CleanText(s.Details, MaxDetailsLength), "Создаю GIF");
                state = Fallback(CleanText(s.State, MaxStateLength), "Screeny — GIF Studio");
                start = s.ShowTimer ? presenceStartUnix : null;
                autoToken = "";
                break;
            }
            default:
            {
                details = Fallback(CleanText(s.Details, MaxDetailsLength), DefaultDetails);
                state = Fallback(CleanText(s.State, MaxStateLength), DefaultState);
                start = s.ShowTimer ? presenceStartUnix : null;
                autoToken = "";
                break;
            }
        }

        var largeImage = CleanAsset(s.LargeImage);
        var largeText = CleanText(s.LargeText, MaxImageTextLength);
        var smallImage = CleanAsset(s.SmallImage);
        var smallText = CleanText(s.SmallText, MaxImageTextLength);
        var buttons = BuildButtons(s.Button1Label, s.Button1Url, s.Button2Label, s.Button2Url);

        // Ключ нужен только для сброса счётчика PresenceStart: он меняется при смене режима
        // или пресета, но не при каждом нажатии клавиши в поле details/state, иначе таймер
        // в предпросмотре и Discord прыгал бы на 00:00 после каждой буквы.
        var key = s.Mode.ToString() + "\u001f" + s.Preset + "\u001f" + autoToken;

        return new DiscordActivityPlan(
            Visible: true,
            Details: details,
            State: state,
            LargeImage: largeImage.Length == 0 ? null : largeImage,
            LargeText: largeText.Length == 0 ? null : largeText,
            SmallImage: smallImage.Length == 0 ? null : smallImage,
            SmallText: smallText.Length == 0 ? null : smallText,
            Buttons: buttons,
            StartUnix: start,
            Key: key,
            Mode: s.Mode);
    }

    public static List<DiscordButton> BuildButtons(string? label1, string? url1, string? label2, string? url2)
    {
        var buttons = new List<DiscordButton>(2);
        AddButton(buttons, label1, url1);
        AddButton(buttons, label2, url2);
        return buttons;
    }

    private static void AddButton(List<DiscordButton> buttons, string? rawLabel, string? rawUrl)
    {
        if (buttons.Count >= 2) return;
        var label = CleanText(rawLabel, MaxButtonLabelLength);
        var url = (rawUrl ?? "").Trim();
        if (label.Length == 0 || url.Length == 0) return;
        if (url.Length > MaxUrlLength) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return;
        buttons.Add(new DiscordButton(label, url));
    }

    public static string CleanText(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder();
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

    private static string CleanAsset(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var text = raw.Trim();
        foreach (char ch in text)
            if (char.IsControl(ch) || char.IsWhiteSpace(ch)) return "";
        return text.Length <= MaxImageLength ? text : text[..MaxImageLength];
    }

    private static string Fallback(string value, string fallback) =>
        value.Length >= 2 ? value : fallback;

    /// <summary>Секунды с начала активности для предпросмотра/теста.</summary>
    public static string FormatTimer(long? startUnix, long nowUnix)
    {
        if (startUnix is not long start) return "";
        long seconds = Math.Max(0, nowUnix - start);
        if (seconds >= 3600)
            return $"{(seconds / 3600)}:{seconds / 60 % 60:00}:{seconds % 60:00}";
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }

    public static string PresetLabelFor(DiscordPresenceMode mode, string? presetName)
    {
        if (!string.IsNullOrWhiteSpace(presetName) && presetName != "Своё") return presetName;
        // В режиме «Скрыто» пресет не выбран, но подпись «Скрыто» понятнее, чем «Своё».
        return mode == DiscordPresenceMode.Hidden ? "Скрыто" : "Своё";
    }
}
