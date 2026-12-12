using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lithium.Core.Skins;

/// <summary>
/// Минимальный Yggdrasil-совместимый сервер скинов (то, что ждёт authlib-injector): профиль по UUID,
/// поиск по нику, выдача PNG и подписанные свойства textures. Работает и внутри лаунчера (loopback),
/// и отдельным процессом для общего сервера.
/// </summary>
public sealed class SkinServer : IDisposable
{
    readonly ISkinDirectory _dir;
    readonly RSA _rsa;
    readonly HttpListener _http = new();
    readonly string _publicBase;
    readonly string _serverName;
    CancellationTokenSource? _cts;

    public string BaseUrl => _publicBase;
    public Action<string>? Log { get; set; }

    /// <summary>Загрузка скина: (ник, модель, ключ владельца, PNG) → (HTTP-код, сообщение). Не задан — загрузка отключена.</summary>
    public Func<string, SkinVariant, string, byte[], (int Status, string Message)>? Upload { get; set; }

    /// <summary>Загрузка плаща: (ник, ключ владельца, PNG) → (HTTP-код, сообщение). Не задан — загрузка плащей отключена.</summary>
    public Func<string, string, byte[], (int Status, string Message)>? CapeUpload { get; set; }

    /// <summary>Удаление плаща: (ник, ключ владельца) → (HTTP-код, сообщение).</summary>
    public Func<string, string, (int Status, string Message)>? CapeDelete { get; set; }

    public SkinServer(ISkinDirectory dir, RSA signingKey, string listenPrefix, string publicBaseUrl, string serverName = "Lithium Skins")
    {
        _dir = dir;
        _rsa = signingKey;
        _publicBase = publicBaseUrl.TrimEnd('/');
        _serverName = serverName;
        _http.Prefixes.Add(listenPrefix.EndsWith('/') ? listenPrefix : listenPrefix + "/");
    }

    public static RSA LoadOrCreateKey(string pemPath)
    {
        var rsa = RSA.Create();
        if (File.Exists(pemPath))
        {
            rsa.ImportFromPem(File.ReadAllText(pemPath));
            return rsa;
        }
        rsa.Dispose();
        rsa = RSA.Create(2048);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pemPath))!);
        File.WriteAllText(pemPath, rsa.ExportPkcs8PrivateKeyPem());
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(pemPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return rsa;
    }

    public string MetadataJson()
    {
        var host = new Uri(_publicBase).Host;
        var meta = new JsonObject
        {
            ["meta"] = new JsonObject
            {
                ["serverName"] = _serverName,
                ["implementationName"] = "Lithium Launcher",
                ["implementationVersion"] = "1.0",
                ["feature.non_email_login"] = true
            },
            ["skinDomains"] = new JsonArray(host),
            ["signaturePublickey"] = _rsa.ExportSubjectPublicKeyInfoPem() + "\n"
        };
        return meta.ToJsonString();
    }

    public void Start()
    {
        _http.Start();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _http.GetContextAsync(); }
                catch (Exception) { if (ct.IsCancellationRequested || !_http.IsListening) break; continue; }
                _ = Task.Run(() => Handle(ctx));
            }
        }, ct);
        Log?.Invoke("Сервер скинов запущен: " + _publicBase);
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); _http.Close(); } catch { /* сервер уже остановлен */ }
    }

    // ------------------------------------------------------------------------------------------ запросы

    void Handle(HttpListenerContext c)
    {
        try
        {
            var path = c.Request.Url!.AbsolutePath;
            var m = c.Request.HttpMethod;

            if (m == "GET" && (path == "/" || path == ""))
                Send(c, 200, "application/json", MetadataJson());
            else if (m == "GET" && path.StartsWith("/sessionserver/session/minecraft/profile/"))
            {
                var id = SkinIds.NormalizeUuid(path[(path.LastIndexOf('/') + 1)..]);
                var p = _dir.ByUuid(id);
                bool signed = string.Equals(c.Request.QueryString["unsigned"], "false", StringComparison.OrdinalIgnoreCase);
                if (p == null) Send(c, 204, null, null);
                else Send(c, 200, "application/json", ProfileJson(p, signed));
            }
            else if (m == "POST" && path == "/api/profiles/minecraft")
            {
                var names = JsonNode.Parse(ReadBody(c, 64 * 1024))?.AsArray() ?? new JsonArray();
                var res = new JsonArray();
                foreach (var n in names.Take(100))
                    if (_dir.ByName(n?.GetValue<string>() ?? "") is { } p)
                        res.Add(new JsonObject { ["id"] = p.Uuid, ["name"] = p.Name });
                Send(c, 200, "application/json", res.ToJsonString());
            }
            else if (m == "GET" && path.StartsWith("/api/users/profiles/minecraft/"))
            {
                var p = _dir.ByName(Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]));
                if (p == null) Send(c, 204, null, null);
                else Send(c, 200, "application/json", new JsonObject { ["id"] = p.Uuid, ["name"] = p.Name }.ToJsonString());
            }
            else if (m == "GET" && path.StartsWith("/textures/"))
            {
                var hash = path["/textures/".Length..];
                var bytes = hash.Length == 64 && hash.All(Uri.IsHexDigit) ? _dir.Texture(hash.ToLowerInvariant()) : null;
                if (bytes == null) Send(c, 404, null, null);
                else
                {
                    c.Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
                    Send(c, 200, "image/png", bytes);
                }
            }
            else if (m == "PUT" && path.StartsWith("/lithium/skin/") && Upload != null)
            {
                var name = Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
                var variant = string.Equals(c.Request.QueryString["variant"], "slim", StringComparison.OrdinalIgnoreCase)
                    ? SkinVariant.Slim : SkinVariant.Classic;
                var key = c.Request.Headers["X-Lithium-Key"] ?? "";
                byte[] body;
                try { body = ReadBytes(c, SkinImage.MaxFileBytes); }
                catch (InvalidDataException) { Send(c, 413, "text/plain", "Файл слишком большой"); return; }
                var (status, msg) = Upload(name, variant, key, body);
                Send(c, status, "text/plain", msg);
            }
            else if (m == "PUT" && path.StartsWith("/lithium/cape/") && CapeUpload != null)
            {
                var name = Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
                var key = c.Request.Headers["X-Lithium-Key"] ?? "";
                byte[] body;
                try { body = ReadBytes(c, CapeImage.MaxFileBytes); }
                catch (InvalidDataException) { Send(c, 413, "text/plain", "Файл слишком большой"); return; }
                var (status, msg) = CapeUpload(name, key, body);
                Send(c, status, "text/plain", msg);
            }
            else if (m == "DELETE" && path.StartsWith("/lithium/cape/") && CapeDelete != null)
            {
                var name = Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
                var key = c.Request.Headers["X-Lithium-Key"] ?? "";
                var (status, msg) = CapeDelete(name, key);
                Send(c, status, "text/plain", msg);
            }
            else Send(c, 404, null, null);
        }
        catch (Exception e)
        {
            Log?.Invoke("Ошибка запроса к серверу скинов: " + e.Message);
            try { Send(c, 500, null, null); } catch { /* клиент уже отключился */ }
        }
    }

    string ProfileJson(SkinProfile p, bool signed)
    {
        var tex = new JsonObject();
        if (!string.IsNullOrEmpty(p.Hash))   // скина может не быть — тогда у игрока стандартный, а плащ всё равно виден
        {
            var skin = new JsonObject { ["url"] = $"{_publicBase}/textures/{p.Hash}" };
            if (p.Variant == SkinVariant.Slim) skin["metadata"] = new JsonObject { ["model"] = "slim" };
            tex["SKIN"] = skin;
        }
        if (!string.IsNullOrEmpty(p.CapeHash))
            tex["CAPE"] = new JsonObject { ["url"] = $"{_publicBase}/textures/{p.CapeHash}" };
        var textures = new JsonObject
        {
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["profileId"] = p.Uuid,
            ["profileName"] = p.Name,
            ["textures"] = tex
        };
        var value = Convert.ToBase64String(Encoding.UTF8.GetBytes(textures.ToJsonString()));
        var prop = new JsonObject { ["name"] = "textures", ["value"] = value };
        if (signed)
            prop["signature"] = Convert.ToBase64String(
                _rsa.SignData(Encoding.UTF8.GetBytes(value), HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1));
        return new JsonObject { ["id"] = p.Uuid, ["name"] = p.Name, ["properties"] = new JsonArray(prop) }.ToJsonString();
    }

    static byte[] ReadBytes(HttpListenerContext c, int max)
    {
        if (c.Request.ContentLength64 > max) throw new InvalidDataException();
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int n;
        while ((n = c.Request.InputStream.Read(buf, 0, buf.Length)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > max) throw new InvalidDataException();
        }
        return ms.ToArray();
    }

    static string ReadBody(HttpListenerContext c, int max) => Encoding.UTF8.GetString(ReadBytes(c, max));

    static void Send(HttpListenerContext c, int status, string? type, object? body)
    {
        var r = c.Response;
        r.StatusCode = status;
        byte[] data = body switch { null => Array.Empty<byte>(), byte[] b => b, _ => Encoding.UTF8.GetBytes((string)body) };
        if (status == 204 || data.Length == 0) { r.ContentLength64 = 0; r.Close(); return; }
        r.ContentType = type == "application/json" || type == "text/plain" ? type + "; charset=utf-8" : type;
        r.ContentLength64 = data.Length;
        r.OutputStream.Write(data, 0, data.Length);
        r.Close();
    }
}
