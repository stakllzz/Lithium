using System.IO.Pipes;
using System.Net.Sockets;

namespace Lithium.Core.Discord;

public record PresenceActivity(string Details, string State, DateTimeOffset? Start,
    string LargeImage, string LargeText, string ButtonLabel, string ButtonUrl);

/// <summary>Подстановки вида {instance} в шаблонах строк Rich Presence.</summary>
public static class PresenceTemplate
{
    static readonly Regex Rx = new(@"\{(\w+)\}", RegexOptions.Compiled);

    public static string Apply(string? template, IReadOnlyDictionary<string, string> vars)
    {
        var s = Rx.Replace(template ?? "", m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
        s = Regex.Replace(s, @"\s{2,}", " ");
        return s.Trim().Trim('·', '—', '|', ' ');
    }
}

/// <summary>
/// Минимальный клиент Discord IPC (без внешних библиотек): handshake + SET_ACTIVITY.
/// Windows — именованный канал discord-ipc-N, Linux/macOS — unix-сокет.
/// </summary>
public sealed class DiscordRpc : IDisposable
{
    readonly SemaphoreSlim _gate = new(1, 1);
    Stream? _stream;
    string _appId = "";
    DateTime _nextTry = DateTime.MinValue;

    public bool Connected => _stream != null;
    public string? LastError { get; private set; }

    /// <summary>Задаёт Application ID. Если он изменился — соединение пересоздаётся.</summary>
    public async Task Configure(string appId)
    {
        appId = (appId ?? "").Trim();
        await _gate.WaitAsync();
        try
        {
            if (appId != _appId) { _appId = appId; Disconnect(); }
            _nextTry = DateTime.MinValue;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Показывает активность; null — убирает её из профиля.</summary>
    public async Task SetActivity(PresenceActivity? activity)
    {
        await _gate.WaitAsync();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            if (!await EnsureConnected(cts.Token)) return;

            var payload = new JsonObject
            {
                ["cmd"] = "SET_ACTIVITY",
                ["args"] = new JsonObject
                {
                    ["pid"] = Environment.ProcessId,
                    ["activity"] = activity == null ? null : BuildActivity(activity)
                },
                ["nonce"] = Guid.NewGuid().ToString()
            };
            await WriteFrame(_stream!, 1, payload.ToJsonString(), cts.Token);

            for (int k = 0; k < 4; k++)
            {
                var (op, body) = await ReadFrame(_stream!, cts.Token);
                if (op == 3) { await WriteFrame(_stream!, 4, body, cts.Token); continue; }   // PING → PONG
                if (op == 2) throw new IOException("Discord закрыл соединение: " + body);
                if (body.Contains("\"evt\":\"ERROR\"")) { LastError = "Discord отклонил активность: " + Short(body); Log.Warn(LastError); }
                else LastError = null;
                break;
            }
        }
        catch (Exception e)
        {
            LastError = "Discord: " + e.Message;
            Log.Warn("Discord RPC: " + e.Message);
            Disconnect();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Убирает активность и закрывает соединение.</summary>
    public async Task Shutdown()
    {
        if (!Connected) return;
        await SetActivity(null);
        await _gate.WaitAsync();
        try { Disconnect(); } finally { _gate.Release(); }
    }

    public void Dispose() => Disconnect();

    void Disconnect()
    {
        try { _stream?.Dispose(); } catch { /* уже закрыт */ }
        _stream = null;
    }

    async Task<bool> EnsureConnected(CancellationToken ct)
    {
        if (_stream != null) return true;
        if (_appId.Length == 0) { LastError = "Не указан Application ID"; return false; }
        if (DateTime.UtcNow < _nextTry) return false;
        _nextTry = DateTime.UtcNow.AddSeconds(10);

        bool found = false;
        for (int n = 0; n < 10; n++)
        {
            Stream? s = await OpenPipe(n, ct);
            if (s == null) continue;
            found = true;
            try
            {
                await WriteFrame(s, 0, new JsonObject { ["v"] = 1, ["client_id"] = _appId }.ToJsonString(), ct);
                var (op, body) = await ReadFrame(s, ct);
                if (op == 1 && body.Contains("READY"))
                {
                    _stream = s;
                    LastError = null;
                    Log.Info("Discord RPC подключён");
                    return true;
                }
                LastError = op == 2 ? "Discord не принял Application ID: " + Short(body) : "Неожиданный ответ Discord: " + Short(body);
                Log.Warn(LastError);
                s.Dispose();
                return false;
            }
            catch (Exception e)
            {
                s.Dispose();
                LastError = "Discord: " + e.Message;
            }
        }
        if (!found) LastError = "Discord не запущен (или недоступен канал IPC)";
        return false;
    }

    static async Task<Stream?> OpenPipe(int n, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{n}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await pipe.ConnectAsync(300, ct); return pipe; }
            catch { pipe.Dispose(); return null; }
        }
        foreach (var dir in UnixDirs())
        {
            var path = Path.Combine(dir, $"discord-ipc-{n}");
            if (!File.Exists(path)) continue;
            var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await sock.ConnectAsync(new UnixDomainSocketEndPoint(path), ct);
                return new NetworkStream(sock, true);
            }
            catch { sock.Dispose(); }
        }
        return null;
    }

    static IEnumerable<string> UnixDirs()
    {
        var bases = new[]
        {
            Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), Environment.GetEnvironmentVariable("TMPDIR"),
            Environment.GetEnvironmentVariable("TMP"), Environment.GetEnvironmentVariable("TEMP"), "/tmp"
        };
        foreach (var b in bases.Where(x => !string.IsNullOrEmpty(x)).Distinct())
        {
            yield return b!;
            yield return Path.Combine(b!, "app/com.discordapp.Discord");   // Flatpak
            yield return Path.Combine(b!, "snap.discord");                 // Snap
        }
    }

    static async Task WriteFrame(Stream s, int op, string json, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var buf = new byte[8 + body.Length];
        BitConverter.TryWriteBytes(buf.AsSpan(0, 4), op);
        BitConverter.TryWriteBytes(buf.AsSpan(4, 4), body.Length);
        body.CopyTo(buf, 8);
        await s.WriteAsync(buf, 0, buf.Length, ct);
        await s.FlushAsync(ct);
    }

    static async Task<(int Op, string Body)> ReadFrame(Stream s, CancellationToken ct)
    {
        var head = new byte[8];
        await s.ReadExactlyAsync(head.AsMemory(0, 8), ct);
        int op = BitConverter.ToInt32(head, 0), len = BitConverter.ToInt32(head, 4);
        if (len < 0 || len > (1 << 20)) throw new IOException("Некорректный кадр Discord");
        var body = new byte[len];
        await s.ReadExactlyAsync(body.AsMemory(0, len), ct);
        return (op, Encoding.UTF8.GetString(body));
    }

    static JsonObject BuildActivity(PresenceActivity a)
    {
        var o = new JsonObject();
        var details = Clip(a.Details);
        var state = Clip(a.State);
        if (details.Length >= 2) o["details"] = details;
        if (state.Length >= 2) o["state"] = state;
        if (a.Start is { } st) o["timestamps"] = new JsonObject { ["start"] = st.ToUnixTimeSeconds() };

        var assets = new JsonObject();
        if (!string.IsNullOrWhiteSpace(a.LargeImage))
        {
            assets["large_image"] = a.LargeImage.Trim();
            var text = Clip(a.LargeText);
            if (text.Length >= 2) assets["large_text"] = text;
        }
        if (assets.Count > 0) o["assets"] = assets;

        if (!string.IsNullOrWhiteSpace(a.ButtonLabel)
            && Uri.TryCreate((a.ButtonUrl ?? "").Trim(), UriKind.Absolute, out var u)
            && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
        {
            o["buttons"] = new JsonArray(new JsonObject { ["label"] = Clip(a.ButtonLabel, 32), ["url"] = u.ToString() });
        }
        return o;
    }

    static string Clip(string? s, int max = 128)
    {
        s = (s ?? "").Trim();
        return s.Length > max ? s[..max] : s;
    }

    static string Short(string s) => s.Length > 160 ? s[..160] + "…" : s;
}
