using System.Net.Sockets;

namespace Lithium.Core.Skins;

public class SkinEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string File { get; set; } = "";                 // имя файла в папке skins
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SkinVariant Variant { get; set; }
    public string Hash { get; set; } = "";                 // SHA-256 PNG-файла
    public DateTime Added { get; set; } = DateTime.UtcNow;
    [JsonIgnore] public string FullPath => Path.Combine(AppPaths.Skins, File);
}

public class SkinLibrary
{
    public List<SkinEntry> Skins { get; set; } = new();
    public Dictionary<string, string> Worn { get; set; } = new();   // id профиля → id скина
    public string UploadKey { get; set; } = "";                      // секрет для общего сервера скинов
}

/// <summary>Библиотека скинов, выбор скина для профиля и подготовка запуска игры с подменой скина.</summary>
public class SkinService(Settings settings, AccountService accounts)
{
    // Закреплённая версия агента authlib-injector и её контрольная сумма
    const string AgentUrl = "https://github.com/yushijinhun/authlib-injector/releases/download/v1.2.8/authlib-injector-1.2.8.jar";
    const string AgentSha256 = "9c7f4343e6c82034958ffb48c14a2cb0c85928be7283103ce17da00c6d5a7b10";

    public SkinLibrary Lib { get; } = JsonStore.Load<SkinLibrary>(AppPaths.SkinsFile);
    SkinServer? _server;
    readonly object _lock = new();
    readonly Dictionary<string, string> _uploaded = new();   // «сервер|ник» → хеш и модель последней загрузки

    public void Save() => JsonStore.Save(AppPaths.SkinsFile, Lib);

    public SkinEntry? Find(string? id) => id == null ? null : Lib.Skins.FirstOrDefault(s => s.Id == id);

    /// <summary>Скин профиля без сети: надетый из библиотеки (офлайн), скачанный ранее (Microsoft) или стандартный.</summary>
    public SkinTexture LocalTexture(Account? acc)
    {
        if (acc == null) return DefaultSkin.Texture;
        if (acc.IsOffline)
        {
            if (Worn(acc.Id) is { } w)
            {
                try { return new SkinTexture(LoadForRender(w), w.Variant == SkinVariant.Slim); }
                catch (Exception e) { Log.Warn($"Не удалось прочитать скин «{w.Name}»: {e.Message}"); }
            }
            return DefaultSkin.Texture;
        }
        return MojangSkin.FromCache(acc.Id) ?? DefaultSkin.Texture;
    }

    public SkinEntry? Worn(string accountId) => Lib.Worn.TryGetValue(accountId, out var id) ? Find(id) : null;

    // ------------------------------------------------------------------------------------ библиотека

    /// <summary>Проверяет PNG и добавляет его в библиотеку (копия хранится в папке данных лаунчера).</summary>
    public SkinEntry Import(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new SkinException("Файл не найден.");
        if (fi.Length > SkinImage.MaxFileBytes) throw new SkinException($"Файл слишком большой — не больше {SkinImage.MaxFileBytes / 1024} КБ.");
        var png = File.ReadAllBytes(path);
        var raw = SkinImage.Decode(png);                       // заодно проверяет, что файл читается
        var slim = SkinImage.DetectSlim(raw);                  // до PrepareForRender: он делает руки непрозрачными

        var hash = Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant();
        var id = Guid.NewGuid().ToString("N")[..12];
        Directory.CreateDirectory(AppPaths.Skins);
        var file = id + ".png";
        File.WriteAllBytes(Path.Combine(AppPaths.Skins, file), png);

        var name = Path.GetFileNameWithoutExtension(path).Trim();
        var e = new SkinEntry
        {
            Id = id, File = file, Hash = hash,
            Name = name.Length > 0 ? (name.Length > 40 ? name[..40] : name) : "Скин",
            Variant = slim ? SkinVariant.Slim : SkinVariant.Classic
        };
        Lib.Skins.Add(e);
        Save();
        Log.Info($"Скин добавлен: {e.Name} ({raw.Width}×{raw.Height}, {e.Variant})");
        return e;
    }

    public void Delete(SkinEntry e)
    {
        Lib.Skins.Remove(e);
        foreach (var k in Lib.Worn.Where(kv => kv.Value == e.Id).Select(kv => kv.Key).ToList()) Lib.Worn.Remove(k);
        try { File.Delete(e.FullPath); } catch (Exception ex) { Log.Warn("Не удалось удалить файл скина: " + ex.Message); }
        Save();
    }

    public void Wear(string accountId, SkinEntry? e)
    {
        if (e == null) Lib.Worn.Remove(accountId); else Lib.Worn[accountId] = e.Id;
        Save();
    }

    public byte[] ReadPng(SkinEntry e) => File.ReadAllBytes(e.FullPath);

    /// <summary>Текстура в виде, готовом для рендера (старый формат 64×32 уже приведён к 64×64).</summary>
    public RawImage LoadForRender(SkinEntry e) => SkinImage.PrepareForRender(SkinImage.Decode(ReadPng(e)));

    public string ServerUrl => NormalizeUrl(settings.SkinServerUrl) ?? "";

    public static string? NormalizeUrl(string? s)
    {
        s = (s ?? "").Trim().TrimEnd('/');
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? s : null;
    }

    // ------------------------------------------------------------------------------------ запуск игры

    /// <summary>
    /// JVM-аргументы, подменяющие сервер скинов (authlib-injector). Только для офлайн-профилей: для Microsoft-аккаунта
    /// подмена сломала бы вход на обычные серверы. Любая ошибка не мешает запуску — игра стартует со стандартным скином.
    /// </summary>
    public async Task<List<string>> PrepareLaunch(Account acc, CancellationToken ct)
    {
        var args = new List<string>();
        if (!acc.IsOffline) return args;
        var remote = NormalizeUrl(settings.SkinServerUrl);
        var worn = Worn(acc.Id);
        if (worn == null && remote == null) return args;

        try
        {
            var jar = await EnsureAgent(ct);
            string baseUrl, meta;
            if (remote != null)
            {
                if (worn != null) await UploadToRemote(remote, acc.Name, worn, ct);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(8));
                meta = await Http.GetString(remote + "/", cts.Token);
                if (JsonNode.Parse(meta)?["skinDomains"] == null) throw new InvalidDataException("Адрес не похож на сервер скинов.");
                baseUrl = remote;
            }
            else
            {
                var srv = EnsureLocalServer();
                baseUrl = srv.BaseUrl;
                meta = srv.MetadataJson();
            }
            args.Add($"-javaagent:{jar}={baseUrl}/");
            // метаданные передаём сами: без них агент при недоступном сервере аварийно завершает JVM
            args.Add("-Dauthlibinjector.yggdrasil.prefetched=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(meta)));
            args.Add("-Dauthlibinjector.noShowServerName");
            args.Add("-Dauthlibinjector.noLogFile");
            Log.Info(remote != null ? $"Скины: общий сервер {remote}" : "Скины: локальный сервер лаунчера");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            Log.Warn("Скины недоступны, игра запустится со стандартным скином: " + e.Message);
            args.Clear();
        }
        return args;
    }

    async Task<string> EnsureAgent(CancellationToken ct)
    {
        var dest = Path.Combine(AppPaths.Root, "tools", "authlib-injector-1.2.8.jar");
        await Http.Download(AgentUrl, dest, AgentSha256, 0, "SHA256", ct);
        return dest;
    }

    SkinServer EnsureLocalServer()
    {
        lock (_lock)
        {
            if (_server != null) return _server;
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            var key = SkinServer.LoadOrCreateKey(Path.Combine(AppPaths.Skins, "server-key.pem"));
            var srv = new SkinServer(new LocalSkinDirectory(this, accounts), key,
                $"http://127.0.0.1:{port}/", $"http://127.0.0.1:{port}") { Log = s => Lithium.Core.Infra.Log.Info(s) };
            srv.Start();
            return _server = srv;
        }
    }

    public void Stop()
    {
        lock (_lock) { _server?.Dispose(); _server = null; }
    }

    async Task UploadToRemote(string remote, string nick, SkinEntry skin, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Lib.UploadKey))
        {
            Lib.UploadKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            Save();
        }
        var stamp = skin.Hash + skin.Variant;
        var memo = remote + "|" + nick;
        if (_uploaded.TryGetValue(memo, out var last) && last == stamp) return;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            var url = $"{remote}/lithium/skin/{Uri.EscapeDataString(nick)}?variant={(skin.Variant == SkinVariant.Slim ? "slim" : "classic")}";
            var (st, body) = await Http.Send(HttpMethod.Put, url, new ByteArrayContent(ReadPng(skin)), cts.Token, ("X-Lithium-Key", Lib.UploadKey));
            if ((int)st >= 400) Log.Warn($"Сервер скинов не принял скин ({(int)st}): {body}");
            else { _uploaded[memo] = stamp; Log.Info("Скин отправлен на общий сервер"); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { Log.Warn("Сервер скинов не ответил вовремя"); }
        catch (HttpRequestException e) { Log.Warn("Не удалось отправить скин: " + e.Message); }
    }
}

/// <summary>Источник для встроенного сервера: скины, которые пользователь надел на свои офлайн-профили.</summary>
sealed class LocalSkinDirectory(SkinService skins, AccountService accounts) : ISkinDirectory
{
    SkinProfile? ForAccount(Account? a)
    {
        if (a == null || !a.IsOffline || skins.Worn(a.Id) is not { } e) return null;
        return new SkinProfile(a.Id, a.Name, e.Hash, e.Variant);
    }

    public SkinProfile? ByUuid(string uuid) => ForAccount(accounts.Store.Accounts.FirstOrDefault(a => a.Id == uuid));
    public SkinProfile? ByName(string name) => ForAccount(accounts.Store.Accounts.FirstOrDefault(a => a.Name == name));

    public byte[]? Texture(string hash)
    {
        var e = skins.Lib.Skins.FirstOrDefault(s => s.Hash == hash);
        return e != null && File.Exists(e.FullPath) ? File.ReadAllBytes(e.FullPath) : null;
    }
}
