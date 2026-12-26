namespace Screeny.Models;

/// <summary>Страница Screeny, которая используется в автоматическом режиме Rich Presence.</summary>
public enum DiscordAppPage
{
    Record,
    Convert,
    Text,
    Settings,
}

/// <summary>Текущее состояние оболочки Screeny для автоматического режима.</summary>
public sealed record DiscordPresenceContext(
    DiscordAppPage Page = DiscordAppPage.Record,
    bool IsSelecting = false,
    bool IsRecording = false,
    bool IsProcessing = false,
    bool IsResultOpen = false,
    long RecordingStartUnix = 0,
    long ProcessingStartUnix = 0,
    long AppStartUnix = 0);

public sealed record DiscordButton(string Label, string Url);

public enum DiscordTimerBase
{
    None,
    RecordingStart,
    ProcessingStart,
    AppStart,
    PresenceStart,
}

/// <summary>Готовая активность: то, что уходит в Discord и показывается в предпросмотре.</summary>
public sealed record DiscordActivityPlan(
    bool Visible,
    string Details,
    string State,
    string? LargeImage,
    string? LargeText,
    string? SmallImage,
    string? SmallText,
    IReadOnlyList<DiscordButton> Buttons,
    long? StartUnix,
    string Key,
    DiscordPresenceMode Mode)
{
    public static DiscordActivityPlan Hidden { get; } = new(
        false, "", "", null, null, null, null, [], null, "hidden", DiscordPresenceMode.Hidden);
}

/// <summary>Неизменяемый снимок Discord-настроек для фонового потока.</summary>
public sealed record DiscordSettingsSnapshot(
    bool Enabled,
    string ApplicationId,
    DiscordPresenceMode Mode,
    string Preset,
    string Details,
    string State,
    string LargeImage,
    string LargeText,
    string SmallImage,
    string SmallText,
    string Button1Label,
    string Button1Url,
    string Button2Label,
    string Button2Url,
    bool ShowTimer,
    int Fps)
{
    public static DiscordSettingsSnapshot From(AppSettings s) => new(
        s.DiscordEnabled,
        s.DiscordApplicationId ?? "",
        s.DiscordMode,
        s.DiscordPreset ?? "",
        s.DiscordDetails ?? "",
        s.DiscordState ?? "",
        s.DiscordLargeImage ?? "",
        s.DiscordLargeText ?? "",
        s.DiscordSmallImage ?? "",
        s.DiscordSmallText ?? "",
        s.DiscordButton1Label ?? "",
        s.DiscordButton1Url ?? "",
        s.DiscordButton2Label ?? "",
        s.DiscordButton2Url ?? "",
        s.DiscordShowTimer,
        s.Fps);
}

public enum DiscordConnectionState
{
    Disabled,
    NoApplicationId,
    InvalidApplicationId,
    DiscordNotRunning,
    Connecting,
    Connected,
    Hidden,
    Error,
}

public sealed record DiscordStatus(
    DiscordConnectionState State,
    string Text,
    string Detail = "",
    bool Connected = false,
    bool Error = false);

/// <summary>Пресет Discord Rich Presence: режим + тексты + оформление + кнопки.</summary>
public sealed record DiscordPreset(
    string Name,
    string Description,
    DiscordPresenceMode Mode,
    string Details,
    string State,
    string LargeImage,
    string LargeText,
    string SmallImage,
    string SmallText,
    bool ShowTimer,
    string Button1Label,
    string Button1Url,
    string Button2Label,
    string Button2Url);
