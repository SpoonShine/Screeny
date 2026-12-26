using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Screeny.Models;
using Screeny.Services;

Console.OutputEncoding = Encoding.UTF8;

var failures = new List<string>();
void Check(bool condition, string name)
{
    if (condition) { Console.WriteLine($"  ok  {name}"); }
    else { Console.WriteLine($"FAIL  {name}"); failures.Add(name); }
}

var baseSettings = new AppSettings
{
    Fps = 24,
    DiscordEnabled = true,
    DiscordApplicationId = "123456789012345678",
    DiscordShowTimer = true,
};

// ───────────────────────────── Builder: auto ─────────────────────────────
Console.WriteLine("Builder: auto mode");
{
    long now = 1_800_000_000;
    var ctx = new DiscordPresenceContext(DiscordAppPage.Record, AppStartUnix: now - 42);
    var plan = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings), ctx, now, now - 42);
    Check(plan.Visible, "auto visible");
    Check(plan.Details == "Screeny — GIF Studio", "auto idle details");
    Check(plan.State == "Готов к записи области", "auto idle state");
    Check(plan.StartUnix == now - 42, "auto idle timer starts at app start");

    var recCtx = ctx with { IsRecording = true, RecordingStartUnix = now - 7 };
    var rec = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings), recCtx, now, now - 42);
    Check(rec.Details == "Записываю область экрана", "auto recording details");
    Check(rec.State == "GIF · 24 FPS", "auto recording state with fps");
    Check(rec.StartUnix == now - 7, "auto recording timer starts at recording start");

    var procCtx = ctx with { IsProcessing = true, ProcessingStartUnix = now - 3 };
    var proc = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings), procCtx, now, now - 42);
    Check(proc.Details == "Собираю GIF", "auto processing details");
    Check(proc.State == "Кодирую кадры и палитру", "auto processing state");
    Check(proc.StartUnix == now - 3, "auto processing timer");

    var selCtx = ctx with { IsSelecting = true };
    var sel = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings), selCtx, now, now - 42);
    Check(sel.Details == "Выбираю область для записи" && sel.StartUnix == null, "auto selecting has no timer");

    var resCtx = ctx with { IsResultOpen = true };
    var res = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings), resCtx, now, now - 42);
    Check(res.Details == "GIF готов" && res.StartUnix == null, "auto result has no timer");

    var conv = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings),
        ctx with { Page = DiscordAppPage.Convert }, now, now - 42);
    Check(conv.Details == "Конвертирую изображение в GIF", "auto convert page");
    var text = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings),
        ctx with { Page = DiscordAppPage.Text }, now, now - 42);
    Check(text.Details == "Добавляю текст на GIF", "auto text page");
    var settings = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings),
        ctx with { Page = DiscordAppPage.Settings }, now, now - 42);
    Check(settings.Details == "Настраиваю Screeny", "auto settings page");

    var noTimer = baseSettings with { DiscordShowTimer = false };
    var noTimerPlan = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(noTimer), recCtx, now, now - 42);
    Check(noTimerPlan.StartUnix == null, "timer toggle off");
}

// ───────────────────────────── Builder: modes / presets ─────────────────────────────
Console.WriteLine("Builder: modes and presets");
{
    long now = 1_800_000_000;
    var preset = Presets.DiscordPresetByName("Стример")!;
    var s = baseSettings with
    {
        DiscordMode = preset.Mode,
        DiscordPreset = preset.Name,
        DiscordDetails = preset.Details,
        DiscordState = preset.State,
        DiscordLargeText = preset.LargeText,
        DiscordButton1Label = preset.Button1Label,
        DiscordButton1Url = preset.Button1Url,
        DiscordButton2Label = preset.Button2Label,
        DiscordButton2Url = preset.Button2Url,
    };
    var plan = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(s), new DiscordPresenceContext(), now, now - 11);
    Check(plan.Details == "Готовлю GIF для чата", "preset streamer details");
    Check(plan.State == "Screeny · запись области", "preset streamer state");
    Check(plan.Buttons.Count == 2 && plan.Buttons[0].Label == "GitHub" && plan.Buttons[0].Url == "https://github.com", "preset streamer buttons");
    Check(plan.StartUnix == now - 11, "custom timer starts at presence start");
    Check(plan.LargeText == "Screeny", "preset large text");

    var creative = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings with
    {
        DiscordMode = DiscordPresenceMode.Creative,
        DiscordDetails = "",
        DiscordState = "",
    }), new DiscordPresenceContext(), now, now - 2);
    Check(creative.Details == "Создаю GIF" && creative.State == "Screeny — GIF Studio", "creative fallback strings");

    var custom = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings with
    {
        DiscordMode = DiscordPresenceMode.Custom,
        DiscordDetails = "Привет",
        DiscordState = "Мир",
        DiscordShowTimer = false,
    }), new DiscordPresenceContext(), now, now - 2);
    Check(custom.Details == "Привет" && custom.State == "Мир" && custom.StartUnix == null, "custom strings and timer off");

    var recording = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings with
    {
        DiscordMode = DiscordPresenceMode.Recording,
        DiscordDetails = "",
        DiscordState = "",
    }), new DiscordPresenceContext(IsRecording: true, RecordingStartUnix: now - 4), now, now - 99);
    Check(recording.Details == "Записываю область экрана", "recording mode fallback");
    Check(recording.State == "GIF · 24 FPS", "recording mode fps state");
    Check(recording.StartUnix == now - 4, "recording mode timer uses recording start");

    var hidden = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(baseSettings with
    {
        DiscordMode = DiscordPresenceMode.Hidden,
    }), new DiscordPresenceContext(), now, now - 2);
    Check(!hidden.Visible, "hidden mode invisible");
}

// ───────────────────────────── Builder: validation / sanitizing ─────────────────────────────
Console.WriteLine("Builder: validation");
{
    long now = 1_800_000_000;
    var s = baseSettings with
    {
        DiscordMode = DiscordPresenceMode.Custom,
        DiscordDetails = "  Много   пробелов\nи переносов  ",
        DiscordState = new string('я', 300),
        DiscordButton1Label = "Кнопка",
        DiscordButton1Url = "javascript:alert(1)",
        DiscordButton2Label = "Сайт",
        DiscordButton2Url = "https://example.com/path",
        DiscordLargeImage = "https://cdn.discordapp.com/embed/avatars/0.png",
        DiscordLargeText = "Большая картинка",
    };
    var plan = DiscordPresenceBuilder.Build(DiscordSettingsSnapshot.From(s), new DiscordPresenceContext(), now, now);
    Check(plan.Details == "Много пробелов и переносов", "whitespace normalized");
    Check(plan.State.Length == 128, "state clamped to 128");
    Check(plan.Buttons.Count == 1 && plan.Buttons[0].Label == "Сайт", "unsafe button URL skipped");
    Check(plan.LargeImage == "https://cdn.discordapp.com/embed/avatars/0.png", "image URL kept");
    Check(DiscordPresenceBuilder.NormalizeApplicationId(" Application ID: 123 456 789 012 345 678 ") == "123456789012345678", "app id digits normalized");
    Check(!DiscordPresenceBuilder.IsValidApplicationId("123"), "short app id rejected");
    Check(DiscordPresenceBuilder.IsValidApplicationId("345229890980937739"), "18-digit app id accepted");
    Check(DiscordPresenceBuilder.FormatTimer(now - 65, now) == "01:05", "timer formatting");
}

// ───────────────────────────── Mock IPC ─────────────────────────────
Console.WriteLine("IPC: mock Discord");
{
    string prefix = $"screeny-discord-test-{Environment.ProcessId}";
    await using var server = new MockDiscordServer(prefix);
    var serverTask = server.RunAsync(CancellationToken.None);

    var settings = new AppSettings
    {
        Fps = 24,
        DiscordEnabled = true,
        DiscordApplicationId = "123456789012345678",
        DiscordMode = DiscordPresenceMode.Auto,
        DiscordShowTimer = true,
    };
    using var service = new DiscordPresenceService(prefix);
    service.Start();
    service.Update(settings, new DiscordPresenceContext(DiscordAppPage.Record, AppStartUnix: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 12));

    Check(await WaitForAsync(() => service.Status.State == DiscordConnectionState.Connected, 4000), "connects to mock Discord");
    Check(server.ClientId == "123456789012345678", "handshake sends client_id");
    Check(await WaitForAsync(() => server.PongsReceived > 0, 2000), "answers Discord PING with PONG");
    Check(server.LastPongPayload == "{\"n\":1}", "PONG echoes PING payload");

    Check(await WaitForAsync(() => server.LastActivity != null, 4000), "sends initial activity");
    var first = server.LastActivity!.Value;
    Check(Text(first, "details") == "Screeny — GIF Studio", "mock initial details");
    Check(Text(first, "state") == "Готов к записи области", "mock initial state");
    Check(first.TryGetProperty("timestamps", out var ts) && ts.TryGetProperty("start", out _), "mock initial timestamp");

    // Auto recording switches the activity and timer.
    long recStart = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 5;
    service.Update(settings, new DiscordPresenceContext(DiscordAppPage.Record, IsRecording: true, RecordingStartUnix: recStart,
        AppStartUnix: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 12));
    Check(await WaitForAsync(() => Text(server.LastActivity, "details") == "Записываю область экрана", 4000), "mock auto recording details");
    var rec = server.LastActivity!.Value;
    Check(Text(rec, "state") == "GIF · 24 FPS", "mock auto recording state");
    Check(rec.TryGetProperty("timestamps", out var recTs) && recTs.GetProperty("start").GetInt64() == recStart, "mock auto recording timer");

    // Preset changes text, assets and buttons.
    var streamer = Presets.DiscordPresetByName("Стример")!;
    var customSettings = settings with
    {
        DiscordMode = streamer.Mode,
        DiscordPreset = streamer.Name,
        DiscordDetails = streamer.Details,
        DiscordState = streamer.State,
        DiscordLargeImage = "screeny_logo",
        DiscordLargeText = "Screeny",
        DiscordButton1Label = "GitHub",
        DiscordButton1Url = "https://github.com",
        DiscordButton2Label = "Discord",
        DiscordButton2Url = "https://discord.com",
    };
    service.Update(customSettings, new DiscordPresenceContext(DiscordAppPage.Record, AppStartUnix: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 12));
    Check(await WaitForAsync(() => Text(server.LastActivity, "details") == "Готовлю GIF для чата", 4000), "mock preset details");
    var streamerAct = server.LastActivity!.Value;
    Check(Text(streamerAct, "state") == "Screeny · запись области", "mock preset state");
    Check(streamerAct.TryGetProperty("assets", out var assets) && Text(assets, "large_image") == "screeny_logo" && Text(assets, "large_text") == "Screeny", "mock assets");
    Check(streamerAct.TryGetProperty("buttons", out var buttons) && buttons.GetArrayLength() == 2, "mock buttons count");

    // Hidden mode clears the activity.
    var hiddenSettings = customSettings with { DiscordMode = DiscordPresenceMode.Hidden };
    service.Update(hiddenSettings, new DiscordPresenceContext());
    Check(await WaitForAsync(() => service.Status.State == DiscordConnectionState.Hidden, 4000), "hidden mode status");
    Check(await WaitForAsync(() => server.ClearCount > 0, 4000), "hidden mode clears activity");

    service.Stop();
    await serverTask.WaitAsync(TimeSpan.FromSeconds(3));
    Check(server.Closed, "mock server saw client disconnect");
}

// ───────────────────────────── Discord not running ─────────────────────────────
Console.WriteLine("IPC: Discord not running");
{
    using var service = new DiscordPresenceService($"screeny-discord-missing-{Environment.ProcessId}");
    service.Start();
    service.Update(baseSettings, new DiscordPresenceContext());
    Check(await WaitForAsync(() => service.Status.State == DiscordConnectionState.DiscordNotRunning, 2500), "reports Discord not running quickly");
    Check(service.Status.Text == "Discord не запущен", "not-running status text");
    service.Stop();
}

// ───────────────────────────── Live Discord (optional) ─────────────────────────────
if (args.Contains("--live", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine("IPC: live Discord (official discord-rpc example app ID, test only)");
    var liveSettings = new AppSettings
    {
        Fps = 24,
        DiscordEnabled = true,
        DiscordApplicationId = "345229890980937739",
        DiscordMode = DiscordPresenceMode.Custom,
        DiscordDetails = "Screeny — GIF Studio",
        DiscordState = "Проверка Rich Presence",
        DiscordLargeText = "Screeny",
        DiscordButton1Label = "GitHub",
        DiscordButton1Url = "https://github.com",
        DiscordShowTimer = true,
    };
    using var service = new DiscordPresenceService();
    service.Start();
    service.Update(liveSettings, new DiscordPresenceContext(AppStartUnix: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3));
    Check(await WaitForAsync(() => service.Status.State == DiscordConnectionState.Connected, 5000), "live Discord connected");
    await Task.Delay(1200);
    Check(service.Status.State == DiscordConnectionState.Connected, "live status stays connected");
    Console.WriteLine($"  status: {service.Status.Text} — {service.Status.Detail}");
    service.Stop();
    await Task.Delay(300);
}

Console.WriteLine(failures.Count == 0 ? "ALL PASSED" : $"FAILED: {failures.Count}");
return failures.Count == 0 ? 0 : 1;

static string Text(JsonElement? element, string name)
{
    if (element is not JsonElement e || e.ValueKind != JsonValueKind.Object) return "";
    return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
}

static async Task<bool> WaitForAsync(Func<bool> condition, int timeoutMs)
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    while (sw.ElapsedMilliseconds < timeoutMs)
    {
        if (condition()) return true;
        await Task.Delay(40);
    }
    return condition();
}

sealed class MockDiscordServer : IAsyncDisposable
{
    private readonly NamedPipeServerStream _server;
    public string? ClientId { get; private set; }
    public JsonElement? LastActivity { get; private set; }
    public int ClearCount { get; private set; }
    public int PongsReceived { get; private set; }
    public string? LastPongPayload { get; private set; }
    public bool Closed { get; private set; }
    public string PipeName { get; }
    private readonly List<string> _activityJsons = [];

    public MockDiscordServer(string prefix)
    {
        PipeName = $"{prefix}-0";
        // Большие буферы, как у реального Discord: иначе одновременная запись PING/READY и PONG
        // может упереться в нулевой системный буфер named pipe.
        _server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
            inBufferSize: 65536, outBufferSize: 65536);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await _server.WaitForConnectionAsync(ct).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                var frame = await ReadFrameAsync(ct).ConfigureAwait(false);
                if (frame == null) break;
                if (frame.Value.Opcode == 0)
                {
                    using var doc = JsonDocument.Parse(frame.Value.Payload);
                    ClientId = doc.RootElement.TryGetProperty("client_id", out var cid) ? cid.GetString() : null;
                    // Проверяем, что клиент отвечает на PING до READY и возвращает payload.
                    await WriteFrameAsync(3, new Dictionary<string, object?> { ["n"] = 1 }, ct).ConfigureAwait(false);
                    await WriteFrameAsync(1, new Dictionary<string, object?>
                    {
                        ["cmd"] = "DISPATCH",
                        ["evt"] = "READY",
                        ["data"] = new Dictionary<string, object?> { ["v"] = 1, ["user"] = new Dictionary<string, object?> { ["id"] = "1", ["username"] = "mock" } },
                    }, ct).ConfigureAwait(false);
                }
                else if (frame.Value.Opcode == 4)
                {
                    PongsReceived++;
                    LastPongPayload = Encoding.UTF8.GetString(frame.Value.Payload);
                }
                else if (frame.Value.Opcode == 1)
                {
                    using var doc = JsonDocument.Parse(frame.Value.Payload);
                    var root = doc.RootElement;
                    string cmd = root.TryGetProperty("cmd", out var cmdEl) ? cmdEl.GetString() ?? "" : "";
                    string? nonce = root.TryGetProperty("nonce", out var nonceEl) ? nonceEl.GetString() : null;
                    JsonElement? activity = null;
                    if (cmd == "SET_ACTIVITY" && root.TryGetProperty("args", out var args) && args.TryGetProperty("activity", out var act))
                    {
                        if (act.ValueKind == JsonValueKind.Object)
                        {
                            activity = act.Clone();
                            LastActivity = activity;
                            _activityJsons.Add(act.GetRawText());
                        }
                        else
                        {
                            LastActivity = null;
                            ClearCount++;
                        }
                    }
                    await WriteFrameAsync(1, new Dictionary<string, object?>
                    {
                        ["cmd"] = "SET_ACTIVITY",
                        ["data"] = activity,
                        ["evt"] = null,
                        ["nonce"] = nonce,
                    }, ct).ConfigureAwait(false);
                }
                else if (frame.Value.Opcode == 3)
                {
                    await WriteFrameAsync(4, new Dictionary<string, object?>(), ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            Closed = true;
            try { await _server.DisposeAsync().ConfigureAwait(false); } catch { }
        }
    }

    private async Task<(int Opcode, byte[] Payload)?> ReadFrameAsync(CancellationToken ct)
    {
        var header = new byte[8];
        if (!await ReadExactlyAsync(_server, header, ct).ConfigureAwait(false)) return null;
        int op = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
        int len = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
        if (len < 0 || len > 8 * 1024 * 1024) return null;
        var payload = new byte[len];
        if (len > 0 && !await ReadExactlyAsync(_server, payload, ct).ConfigureAwait(false)) return null;
        return (op, payload);
    }

    private async Task WriteFrameAsync(int opcode, object? payload, CancellationToken ct)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(payload ?? new object());
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), json.Length);
        await _server.WriteAsync(header, ct).ConfigureAwait(false);
        await _server.WriteAsync(json, ct).ConfigureAwait(false);
        await _server.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<bool> ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read <= 0) return false;
            offset += read;
        }
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        try { if (_server.IsConnected) _server.Disconnect(); } catch { }
        try { await _server.DisposeAsync().ConfigureAwait(false); } catch { }
    }
}
