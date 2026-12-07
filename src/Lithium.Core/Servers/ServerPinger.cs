using System.Net.Sockets;

namespace Lithium.Core.Servers;

public record ServerStatus(bool Online, int LatencyMs, string Motd, int Players, int MaxPlayers,
    string Version, string? Favicon, string? Error);

/// <summary>Server List Ping (Minecraft 1.7+): handshake → status → ping. SRV-записи DNS не разрешаются.</summary>
public static class ServerPinger
{
    static ServerStatus Fail(string error) => new(false, 0, "", 0, 0, "", null, error);

    public static async Task<ServerStatus> Ping(string address, CancellationToken ct = default)
    {
        var (host, port) = ServerAddress.Parse(address);
        if (host.Length == 0) return Fail("Адрес не указан");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            using var tcp = new TcpClient { NoDelay = true };
            await tcp.ConnectAsync(host, port, cts.Token);
            var net = tcp.GetStream();

            using (var hs = new MemoryStream())
            {
                WriteVarInt(hs, 0x00);                                   // handshake
                WriteVarInt(hs, 767);                                    // версия протокола (для статуса не важна)
                var hostBytes = Encoding.UTF8.GetBytes(host);
                WriteVarInt(hs, hostBytes.Length);
                hs.Write(hostBytes, 0, hostBytes.Length);
                hs.WriteByte((byte)(port >> 8));
                hs.WriteByte((byte)(port & 0xFF));
                WriteVarInt(hs, 1);                                      // next state = status
                await SendPacket(net, hs.ToArray(), cts.Token);
            }
            await SendPacket(net, new byte[] { 0x00 }, cts.Token);       // status request

            var resp = await ReadPacket(net, cts.Token);
            int pos = 0;
            if (ReadVarInt(resp, ref pos) != 0x00) return Fail("Неожиданный ответ сервера");
            int len = ReadVarInt(resp, ref pos);
            if (len < 0 || pos + len > resp.Length) return Fail("Повреждённый ответ сервера");
            var json = Encoding.UTF8.GetString(resp, pos, len);

            var ping = new byte[9];
            ping[0] = 0x01;
            long stamp = Environment.TickCount64;
            for (int k = 0; k < 8; k++) ping[1 + k] = (byte)(stamp >> (56 - 8 * k));
            var sw = Stopwatch.StartNew();
            await SendPacket(net, ping, cts.Token);
            await ReadPacket(net, cts.Token);
            sw.Stop();

            return ParseStatus(json, (int)sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) { return Fail("Нет ответа (таймаут)"); }
        catch (SocketException e)
        {
            return Fail(e.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.TryAgain => "Сервер не найден",
                SocketError.ConnectionRefused => "Подключение отклонено",
                _ => "Сервер недоступен"
            });
        }
        catch (Exception e) { return Fail("Ошибка: " + e.Message); }
    }

    static ServerStatus ParseStatus(string json, int latency)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string version = "";
        if (root.TryGetProperty("version", out var ver) && ver.ValueKind == JsonValueKind.Object
            && ver.TryGetProperty("name", out var vn) && vn.ValueKind == JsonValueKind.String)
            version = Clean(vn.GetString() ?? "");

        int online = 0, max = 0;
        if (root.TryGetProperty("players", out var pl) && pl.ValueKind == JsonValueKind.Object)
        {
            if (pl.TryGetProperty("online", out var o) && o.TryGetInt32(out var oi)) online = oi;
            if (pl.TryGetProperty("max", out var m) && m.TryGetInt32(out var mi)) max = mi;
        }

        var motd = root.TryGetProperty("description", out var d) ? Clean(Flatten(d)) : "";
        string? favicon = root.TryGetProperty("favicon", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        return new ServerStatus(true, latency, motd, online, max, version, favicon, null);
    }

    static string Flatten(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
                return e.GetString() ?? "";
            case JsonValueKind.Array:
                return string.Concat(e.EnumerateArray().Select(Flatten));
            case JsonValueKind.Object:
                var sb = new StringBuilder();
                if (e.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
                if (e.TryGetProperty("extra", out var x) && x.ValueKind == JsonValueKind.Array)
                    foreach (var c in x.EnumerateArray()) sb.Append(Flatten(c));
                return sb.ToString();
            default:
                return "";
        }
    }

    static string Clean(string s) => Regex.Replace(s, "§.", "").Trim();

    static void WriteVarInt(Stream s, int value)
    {
        uint v = (uint)value;
        while (true)
        {
            if ((v & ~0x7Fu) == 0) { s.WriteByte((byte)v); return; }
            s.WriteByte((byte)((v & 0x7F) | 0x80));
            v >>= 7;
        }
    }

    static async Task SendPacket(Stream net, byte[] body, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        WriteVarInt(ms, body.Length);
        ms.Write(body, 0, body.Length);
        var bytes = ms.ToArray();
        await net.WriteAsync(bytes, 0, bytes.Length, ct);
        await net.FlushAsync(ct);
    }

    static async Task<int> ReadVarIntAsync(Stream s, CancellationToken ct)
    {
        int result = 0, shift = 0;
        var b = new byte[1];
        while (true)
        {
            await s.ReadExactlyAsync(b.AsMemory(0, 1), ct);
            result |= (b[0] & 0x7F) << shift;
            if ((b[0] & 0x80) == 0) return result;
            shift += 7;
            if (shift > 35) throw new IOException("VarInt слишком длинный");
        }
    }

    static async Task<byte[]> ReadPacket(Stream s, CancellationToken ct)
    {
        int len = await ReadVarIntAsync(s, ct);
        if (len <= 0 || len > 4_000_000) throw new IOException("Некорректная длина пакета");
        var buf = new byte[len];
        await s.ReadExactlyAsync(buf.AsMemory(0, len), ct);
        return buf;
    }

    static int ReadVarInt(byte[] buf, ref int pos)
    {
        int result = 0, shift = 0;
        while (pos < buf.Length)
        {
            byte b = buf[pos++];
            result |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) return result;
            shift += 7;
            if (shift > 35) break;
        }
        return -1;
    }
}
