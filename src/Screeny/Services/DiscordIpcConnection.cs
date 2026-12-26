using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Screeny.Services;

public enum DiscordIpcFailure
{
    NotRunning,
    InvalidClientId,
    ConnectionLost,
    Rejected,
    Timeout,
}

public sealed class DiscordIpcException : Exception
{
    public DiscordIpcFailure Kind { get; }

    public DiscordIpcException(DiscordIpcFailure kind, string message) : base(message)
    {
        Kind = kind;
    }
}

/// <summary>
/// Минимальный клиент Discord IPC: локальный named pipe, handshake и SET_ACTIVITY.
/// Реализован без внешних библиотек, чтобы Screeny оставался self-contained.
/// </summary>
public sealed class DiscordIpcConnection : IAsyncDisposable
{
    private const int OpHandshake = 0;
    private const int OpFrame = 1;
    private const int OpClose = 2;
    private const int OpPing = 3;
    private const int OpPong = 4;
    private const int MaxFrameBytes = 8 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private bool _disposed;

    public string ApplicationId { get; }
    public string PipeName { get; }

    private DiscordIpcConnection(NamedPipeClientStream pipe, string applicationId)
    {
        _pipe = pipe;
        ApplicationId = applicationId;
        PipeName = pipe.GetType().Name;
    }

    public static async Task<DiscordIpcConnection> ConnectAsync(string applicationId, string pipePrefix, CancellationToken ct)
    {
        var id = DiscordPresenceBuilder.NormalizeApplicationId(applicationId);
        if (!DiscordPresenceBuilder.IsValidApplicationId(id))
            throw new DiscordIpcException(DiscordIpcFailure.InvalidClientId, "Некорректный Application ID.");

        var candidates = ResolvePipeIndices(pipePrefix);
        if (candidates.Count == 0)
            throw new DiscordIpcException(DiscordIpcFailure.NotRunning, "Discord не запущен или IPC-канал недоступен.");

        foreach (int index in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var pipe = new NamedPipeClientStream(".", $"{pipePrefix}-{index}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(450, ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                continue;
            }
            catch (IOException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                continue;
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            var connection = new DiscordIpcConnection(pipe, id);
            try
            {
                await connection.HandshakeAsync(ct).ConfigureAwait(false);
                return connection;
            }
            catch (DiscordIpcException)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Discord закрыл IPC-канал во время подключения.");
            }
        }

        throw new DiscordIpcException(DiscordIpcFailure.NotRunning, "Discord не запущен или IPC-канал недоступен.");
    }

    /// <summary>
    /// Discord открывает discord-ipc-0..9. Сначала смотрим, какие каналы реально существуют:
    /// так Screeny мгновенно понимает, что Discord закрыт, вместо десяти таймаутов по 450 мс.
    /// </summary>
    private static List<int> ResolvePipeIndices(string pipePrefix)
    {
        try
        {
            var result = new List<int>();
            foreach (var path in Directory.GetFiles(@"\\.\pipe\"))
            {
                string name = Path.GetFileName(path);
                if (!name.StartsWith(pipePrefix + "-", StringComparison.OrdinalIgnoreCase)) continue;
                string suffix = name[(pipePrefix.Length + 1)..];
                if (suffix.Length == 0) continue;
                bool digits = true;
                foreach (char ch in suffix)
                    if (ch is < '0' or > '9') { digits = false; break; }
                if (digits && int.TryParse(suffix, out int index) && index is >= 0 and < 10)
                    result.Add(index);
            }
            result.Sort();
            return result;
        }
        catch
        {
            // Перечисление pipe-каналов может быть запрещено политикой ОС — пробуем стандартные номера.
            return [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];
        }
    }

    private async Task HandshakeAsync(CancellationToken ct)
    {
        await SendFrameAsync(OpHandshake, new Dictionary<string, object?>
        {
            ["v"] = 1,
            ["client_id"] = ApplicationId,
        }, ct).ConfigureAwait(false);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            while (true)
            {
                var frame = await ReadFrameAsync(timeout.Token).ConfigureAwait(false);
                if (frame == null)
                    throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Discord закрыл соединение во время handshake.");
                if (frame.Opcode == OpPing)
                {
                    await SendPongAsync(frame.Payload, ct).ConfigureAwait(false);
                    continue;
                }
                if (frame.Opcode == OpClose)
                    throw ParseClose(frame.Payload);
                if (frame.Opcode != OpFrame) continue;

                using var doc = ParseJson(frame.Payload);
                if (doc == null)
                    throw new DiscordIpcException(DiscordIpcFailure.Rejected, "Discord вернул некорректный ответ handshake.");
                var root = doc.RootElement;
                string? evt = GetString(root, "evt");
                if (string.Equals(evt, "READY", StringComparison.OrdinalIgnoreCase))
                    return;
                if (string.Equals(evt, "ERROR", StringComparison.OrdinalIgnoreCase))
                    throw new DiscordIpcException(DiscordIpcFailure.Rejected, ReadErrorMessage(root, "Discord отклонил подключение."));
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DiscordIpcException(DiscordIpcFailure.Timeout, "Discord не ответил на handshake.");
        }
    }

    /// <summary>Отправляет SET_ACTIVITY (activity = null очищает статус) и ждёт ответ с тем же nonce.</summary>
    public async Task SendActivityAsync(Dictionary<string, object?>? activity, string nonce, CancellationToken ct)
    {
        var payload = new Dictionary<string, object?>
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new Dictionary<string, object?>
            {
                ["pid"] = Environment.ProcessId,
                ["activity"] = activity,
            },
            ["nonce"] = nonce,
        };
        await SendFrameAsync(OpFrame, payload, ct).ConfigureAwait(false);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            while (true)
            {
                var frame = await ReadFrameAsync(timeout.Token).ConfigureAwait(false);
                if (frame == null)
                    throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Discord закрыл соединение.");
                if (frame.Opcode == OpPing)
                {
                    await SendPongAsync(frame.Payload, ct).ConfigureAwait(false);
                    continue;
                }
                if (frame.Opcode == OpClose)
                    throw ParseClose(frame.Payload);
                if (frame.Opcode != OpFrame) continue;

                using var doc = ParseJson(frame.Payload);
                if (doc == null) continue;
                var root = doc.RootElement;
                string? frameNonce = GetString(root, "nonce");
                string? evt = GetString(root, "evt");
                if (string.Equals(evt, "ERROR", StringComparison.OrdinalIgnoreCase))
                    throw new DiscordIpcException(DiscordIpcFailure.Rejected, ReadErrorMessage(root, "Discord отклонил активность."));
                if (frameNonce != null && frameNonce != nonce) continue;
                if (frameNonce == null && !string.Equals(GetString(root, "cmd"), "SET_ACTIVITY", StringComparison.OrdinalIgnoreCase)) continue;
                return;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DiscordIpcException(DiscordIpcFailure.Timeout, "Discord не ответил на обновление активности.");
        }
        catch (IOException)
        {
            throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Связь с Discord потеряна.");
        }
        catch (ObjectDisposedException)
        {
            throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Соединение с Discord закрыто.");
        }
    }

    public async Task ClearActivityAsync(CancellationToken ct)
    {
        try
        {
            await SendActivityAsync(null, NewNonce(), ct).ConfigureAwait(false);
        }
        catch
        {
            // Очистка — best effort: при выходе или отключении важнее не зависнуть.
        }
    }

    /// <summary>PONG должен вернуть тот же payload, что пришёл в PING.</summary>
    private async Task SendPongAsync(byte[] payload, CancellationToken ct)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), OpPong);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), payload.Length);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DiscordIpcConnection));
            await _pipe.WriteAsync(header, ct).ConfigureAwait(false);
            if (payload.Length > 0)
                await _pipe.WriteAsync(payload, ct).ConfigureAwait(false);
            await _pipe.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Не удалось ответить на PING Discord.");
        }
        catch (ObjectDisposedException)
        {
            throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Соединение с Discord закрыто.");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task SendFrameAsync(int opcode, object? payload, CancellationToken ct)
    {
        byte[] json = payload == null ? "null"u8.ToArray() : JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), json.Length);

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DiscordIpcConnection));
            await _pipe.WriteAsync(header, ct).ConfigureAwait(false);
            if (json.Length > 0)
                await _pipe.WriteAsync(json, ct).ConfigureAwait(false);
            await _pipe.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Не удалось записать данные в Discord.");
        }
        catch (ObjectDisposedException)
        {
            throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Соединение с Discord закрыто.");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<Frame?> ReadFrameAsync(CancellationToken ct)
    {
        try
        {
            var header = new byte[8];
            if (!await ReadExactlyAsync(header, ct).ConfigureAwait(false))
                return null;
            int opcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
            int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
            if (length < 0 || length > MaxFrameBytes)
                throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Discord прислал слишком большой кадр.");
            var payload = new byte[length];
            if (length > 0 && !await ReadExactlyAsync(payload, ct).ConfigureAwait(false))
                return null;
            return new Frame(opcode, payload);
        }
        catch (IOException)
        {
            throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Связь с Discord потеряна.");
        }
        catch (ObjectDisposedException)
        {
            throw new DiscordIpcException(DiscordIpcFailure.ConnectionLost, "Соединение с Discord закрыто.");
        }
    }

    private async Task<bool> ReadExactlyAsync(byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await _pipe.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read <= 0) return false;
            offset += read;
        }
        return true;
    }

    private static JsonDocument? ParseJson(byte[] payload)
    {
        try { return JsonDocument.Parse(payload); }
        catch (JsonException) { return null; }
    }

    private static string? GetString(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string ReadErrorMessage(JsonElement root, string fallback)
    {
        if (root.ValueKind != JsonValueKind.Object) return fallback;
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            var message = GetString(data, "message");
            if (!string.IsNullOrWhiteSpace(message)) return message!;
        }
        return GetString(root, "message") ?? fallback;
    }

    private static DiscordIpcException ParseClose(byte[] payload)
    {
        int code = 0;
        string message = "";
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.TryGetProperty("code", out var codeEl) && codeEl.TryGetInt32(out int c)) code = c;
            if (root.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.String)
                message = msgEl.GetString() ?? "";
        }
        catch (JsonException) { }

        if (code == 4000 || message.Contains("Invalid Client ID", StringComparison.OrdinalIgnoreCase))
            return new DiscordIpcException(DiscordIpcFailure.InvalidClientId,
                string.IsNullOrWhiteSpace(message) ? "Invalid Client ID" : message);
        return new DiscordIpcException(DiscordIpcFailure.Rejected,
            string.IsNullOrWhiteSpace(message) ? $"Discord закрыл соединение (код {code})." : message);
    }

    public static string NewNonce() => Guid.NewGuid().ToString("N");

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try { await _pipe.DisposeAsync().ConfigureAwait(false); } catch { }
        _writeLock.Dispose();
    }

    private sealed record Frame(int Opcode, byte[] Payload);
}
