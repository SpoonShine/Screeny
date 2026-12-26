using System.Text.Encodings.Web;
using System.Text.Json;
using Screeny.Models;


namespace Screeny.Services;

/// <summary>
/// Фоновый сервис Discord Rich Presence: держит IPC-подключение, следит за настройками
/// и текущим экраном Screeny, отправляет SET_ACTIVITY и автоматически переподключается.
/// </summary>
public sealed class DiscordPresenceService : IDisposable
{
    private static readonly JsonSerializerOptions ActivityJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _pipePrefix;
    private readonly object _gate = new();
    private readonly object _statusGate = new();
    private readonly SemaphoreSlim _signal = new(0, 1);

    private DiscordSettingsSnapshot? _snapshot;
    private DiscordPresenceContext _context = new();
    private DiscordStatus _status = new(
        DiscordConnectionState.Disabled,
        "Rich Presence выключен",
        "Включите тумблер, чтобы показывать активность в Discord.");

    private CancellationTokenSource? _cts;
    private Task? _worker;
    private int _started;
    private int _stopRequested;
    private volatile bool _forceReconnect;

    private string? _lastKey;
    private string? _lastActivityJson;
    private long _lastSentUnix;
    private long _presenceStartUnix;

    public event Action<DiscordStatus>? StatusChanged;

    public DiscordPresenceService(string pipePrefix = "discord-ipc")
    {
        _pipePrefix = string.IsNullOrWhiteSpace(pipePrefix) ? "discord-ipc" : pipePrefix;
    }

    public DiscordStatus Status
    {
        get
        {
            lock (_statusGate) return _status;
        }
    }

    public DiscordPresenceContext Context
    {
        get
        {
            lock (_gate) return _context;
        }
    }

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        Interlocked.Exchange(ref _stopRequested, 0);
        _cts = new CancellationTokenSource();
        _worker = Task.Run(() => WorkerAsync(_cts.Token));
    }

    public void Update(AppSettings settings, DiscordPresenceContext context)
    {
        var snapshot = DiscordSettingsSnapshot.From(settings);
        lock (_gate)
        {
            _snapshot = snapshot;
            _context = context;
        }
        Signal();
    }

    public void Reconnect()
    {
        _forceReconnect = true;
        Signal();
    }

    /// <summary>Активность для предпросмотра в настройках; не требует подключения к Discord.</summary>
    public DiscordActivityPlan BuildPreview(AppSettings settings, DiscordPresenceContext context)
    {
        var snapshot = DiscordSettingsSnapshot.From(settings);
        long now = NowUnix();
        long start = _presenceStartUnix > 0 ? _presenceStartUnix : now;
        return DiscordPresenceBuilder.Build(snapshot, context, now, start);
    }

    private void Signal()
    {
        try { _signal.Release(); }
        catch (SemaphoreFullException) { }
        catch (ObjectDisposedException) { }
    }

    private (DiscordSettingsSnapshot? Snapshot, DiscordPresenceContext Context) ReadState()
    {
        lock (_gate) return (_snapshot, _context);
    }

    private void SetStatus(DiscordStatus next)
    {
        lock (_statusGate)
        {
            if (_status == next) return;
            _status = next;
        }
        try { StatusChanged?.Invoke(next); }
        catch { }
    }

    private static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private async Task WorkerAsync(CancellationToken ct)
    {
        DiscordIpcConnection? connection = null;
        string? connectionAppId = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var (snapshot, context) = ReadState();

                if (snapshot == null || !snapshot.Enabled)
                {
                    if (connection != null)
                    {
                        await CloseConnectionAsync(connection).ConfigureAwait(false);
                        connection = null;
                        connectionAppId = null;
                    }
                    ResetTracking();
                    SetStatus(new DiscordStatus(
                        DiscordConnectionState.Disabled,
                        "Rich Presence выключен",
                        "Включите тумблер, чтобы показывать активность в Discord."));
                    await WaitAsync(1200, ct).ConfigureAwait(false);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(snapshot.ApplicationId))
                {
                    if (connection != null)
                    {
                        await CloseConnectionAsync(connection).ConfigureAwait(false);
                        connection = null;
                        connectionAppId = null;
                    }
                    ResetTracking();
                    SetStatus(new DiscordStatus(
                        DiscordConnectionState.NoApplicationId,
                        "Укажите Application ID",
                        "Создайте приложение в Discord Developer Portal и вставьте Application ID."));
                    await WaitAsync(1000, ct).ConfigureAwait(false);
                    continue;
                }

                if (!DiscordPresenceBuilder.IsValidApplicationId(snapshot.ApplicationId))
                {
                    if (connection != null)
                    {
                        await CloseConnectionAsync(connection).ConfigureAwait(false);
                        connection = null;
                        connectionAppId = null;
                    }
                    ResetTracking();
                    SetStatus(new DiscordStatus(
                        DiscordConnectionState.InvalidApplicationId,
                        "Некорректный Application ID",
                        "Application ID — это 15–25 цифр из Discord Developer Portal."));
                    await WaitAsync(1000, ct).ConfigureAwait(false);
                    continue;
                }

                if (_forceReconnect)
                {
                    _forceReconnect = false;
                    if (connection != null)
                    {
                        await CloseConnectionAsync(connection).ConfigureAwait(false);
                        connection = null;
                        connectionAppId = null;
                    }
                }

                if (connection == null || connectionAppId != snapshot.ApplicationId)
                {
                    if (connection != null)
                    {
                        await CloseConnectionAsync(connection).ConfigureAwait(false);
                        connection = null;
                        connectionAppId = null;
                    }
                    SetStatus(new DiscordStatus(
                        DiscordConnectionState.Connecting,
                        "Подключение к Discord…",
                        "Ищем запущенный Discord и проверяем Application ID."));
                    try
                    {
                        connection = await DiscordIpcConnection.ConnectAsync(snapshot.ApplicationId, _pipePrefix, ct).ConfigureAwait(false);
                        connectionAppId = snapshot.ApplicationId;
                        ResetTracking();
                        SetStatus(new DiscordStatus(
                            DiscordConnectionState.Connected,
                            "Подключено",
                            "Rich Presence обновляется вместе с экраном Screeny.",
                            Connected: true));
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (DiscordIpcException ex)
                    {
                        SetStatus(MapException(ex));
                        int delay = ex.Kind == DiscordIpcFailure.InvalidClientId ? 4000 : 2500;
                        await WaitAsync(delay, ct).ConfigureAwait(false);
                        continue;
                    }
                    catch (Exception ex)
                    {
                        SetStatus(new DiscordStatus(
                            DiscordConnectionState.Error,
                            "Ошибка подключения к Discord",
                            ex.Message,
                            Error: true));
                        await WaitAsync(3000, ct).ConfigureAwait(false);
                        continue;
                    }
                }

                long now = NowUnix();
                long startForBuild = _presenceStartUnix > 0 ? _presenceStartUnix : now;
                var draft = DiscordPresenceBuilder.Build(snapshot, context, now, startForBuild);
                if (draft.Key != _lastKey || _presenceStartUnix <= 0)
                {
                    _lastKey = draft.Key;
                    _presenceStartUnix = now;
                    _lastActivityJson = null;
                }
                var plan = DiscordPresenceBuilder.Build(snapshot, context, now, _presenceStartUnix);
                var activity = BuildActivity(plan);
                string activityJson = activity == null ? "null" : JsonSerializer.Serialize(activity, ActivityJsonOptions);
                bool hidden = !plan.Visible;

                if (activityJson != _lastActivityJson || now - _lastSentUnix >= 15)
                {
                    try
                    {
                        await connection.SendActivityAsync(activity, DiscordIpcConnection.NewNonce(), ct).ConfigureAwait(false);
                        _lastActivityJson = activityJson;
                        _lastSentUnix = now;
                        SetStatus(hidden
                            ? new DiscordStatus(
                                DiscordConnectionState.Hidden,
                                "Rich Presence скрыт",
                                "Режим «Скрыто»: активность не показывается в Discord.",
                                Connected: true)
                            : new DiscordStatus(
                                DiscordConnectionState.Connected,
                                "Подключено",
                                "Rich Presence обновляется вместе с экраном Screeny.",
                                Connected: true));
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (DiscordIpcException ex)
                    {
                        await CloseConnectionAsync(connection).ConfigureAwait(false);
                        connection = null;
                        connectionAppId = null;
                        ResetTracking();
                        SetStatus(MapException(ex));
                        await WaitAsync(1500, ct).ConfigureAwait(false);
                        continue;
                    }
                    catch (Exception ex)
                    {
                        await CloseConnectionAsync(connection).ConfigureAwait(false);
                        connection = null;
                        connectionAppId = null;
                        ResetTracking();
                        SetStatus(new DiscordStatus(
                            DiscordConnectionState.Error,
                            "Discord отклонил активность",
                            ex.Message,
                            Error: true));
                        await WaitAsync(2000, ct).ConfigureAwait(false);
                        continue;
                    }
                }
                else if (hidden)
                {
                    SetStatus(new DiscordStatus(
                        DiscordConnectionState.Hidden,
                        "Rich Presence скрыт",
                        "Режим «Скрыто»: активность не показывается в Discord.",
                        Connected: true));
                }

                await WaitAsync(1000, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            if (connection != null)
            {
                try
                {
                    using var clearCts = new CancellationTokenSource(900);
                    await connection.ClearActivityAsync(clearCts.Token).ConfigureAwait(false);
                }
                catch { }
                try { await connection.DisposeAsync().ConfigureAwait(false); } catch { }
            }
        }
    }

    private async Task WaitAsync(int milliseconds, CancellationToken ct)
    {
        try
        {
            await _signal.WaitAsync(milliseconds, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    private void ResetTracking()
    {
        _lastKey = null;
        _lastActivityJson = null;
        _lastSentUnix = 0;
        _presenceStartUnix = 0;
    }

    private static async Task CloseConnectionAsync(DiscordIpcConnection connection)
    {
        try
        {
            using var cts = new CancellationTokenSource(900);
            await connection.ClearActivityAsync(cts.Token).ConfigureAwait(false);
        }
        catch { }
        try { await connection.DisposeAsync().ConfigureAwait(false); } catch { }
    }

    private static DiscordStatus MapException(DiscordIpcException ex) => ex.Kind switch
    {
        DiscordIpcFailure.NotRunning => new DiscordStatus(
            DiscordConnectionState.DiscordNotRunning,
            "Discord не запущен",
            "Запустите Discord для Windows — Screeny подключится автоматически."),
        DiscordIpcFailure.InvalidClientId => new DiscordStatus(
            DiscordConnectionState.InvalidApplicationId,
            "Application ID отклонён",
            "Discord ответил «Invalid Client ID». Проверьте Application ID в Developer Portal.",
            Error: true),
        DiscordIpcFailure.Timeout => new DiscordStatus(
            DiscordConnectionState.DiscordNotRunning,
            "Discord не отвечает",
            "Проверьте, что Discord запущен, и нажмите «Проверить»."),
        DiscordIpcFailure.ConnectionLost => new DiscordStatus(
            DiscordConnectionState.DiscordNotRunning,
            "Связь с Discord потеряна",
            "Переподключаемся к Discord…"),
        _ => new DiscordStatus(
            DiscordConnectionState.Error,
            "Discord отклонил активность",
            ex.Message,
            Error: true),
    };

    /// <summary>Собирает объект activity для SET_ACTIVITY (null — очистить статус).</summary>
    public static Dictionary<string, object?>? BuildActivity(DiscordActivityPlan plan)
    {
        if (!plan.Visible) return null;
        var activity = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(plan.Details)) activity["details"] = plan.Details;
        if (!string.IsNullOrWhiteSpace(plan.State)) activity["state"] = plan.State;
        if (plan.StartUnix is long start) activity["timestamps"] = new Dictionary<string, object?> { ["start"] = start };

        var assets = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(plan.LargeImage)) assets["large_image"] = plan.LargeImage;
        if (!string.IsNullOrWhiteSpace(plan.LargeText)) assets["large_text"] = plan.LargeText;
        if (!string.IsNullOrWhiteSpace(plan.SmallImage)) assets["small_image"] = plan.SmallImage;
        if (!string.IsNullOrWhiteSpace(plan.SmallText)) assets["small_text"] = plan.SmallText;
        if (assets.Count > 0) activity["assets"] = assets;

        if (plan.Buttons.Count > 0)
        {
            activity["buttons"] = plan.Buttons
                .Take(2)
                .Select(b => new Dictionary<string, object?> { ["label"] = b.Label, ["url"] = b.Url })
                .ToList();
        }
        return activity;
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _stopRequested, 1) == 1) return;
        try { _cts?.Cancel(); } catch { }
        Signal();
        try { _worker?.Wait(1600); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _worker = null;
        Interlocked.Exchange(ref _started, 0);
    }

    public void Dispose()
    {
        Stop();
        try { _signal.Dispose(); } catch { }
    }
}
