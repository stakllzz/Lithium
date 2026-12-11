namespace Lithium.Core.Infra;

/// <param name="TrustSize">Для файлов, имя которых и есть хеш (ресурсы), и для тысяч файлов Java: совпавшего размера достаточно, хеш существующего файла не пересчитывается.</param>
public record DownloadJob(string Url, string Path, string? Sha1 = null, long Size = 0, bool TrustSize = false);

/// <summary>Сервер отдал больше данных, чем можно принять. Повторять загрузку бессмысленно.</summary>
public sealed class DownloadTooLargeException(string message) : IOException(message);

public static class Http
{
    /// <summary>Таймаут обычных запросов к API. Загрузки файлов им не ограничены: там действует таймаут простоя.</summary>
    static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(60);
    /// <summary>Сколько можно ждать очередную порцию данных при загрузке файла.</summary>
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);
    /// <summary>Верхний предел размера файла, если точный размер заранее неизвестен.</summary>
    public const long MaxDownloadBytes = 2L * 1024 * 1024 * 1024;

    public static readonly HttpClient Client = Create();

    static HttpClient Create()
    {
        var c = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = ApiTimeout };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"LithiumLauncher/{AppInfo.Version} (Lithium Launcher; github.com/{AppInfo.Repo})");
        return c;
    }

    public static string FileHash(string path, string alg = "SHA1")
    {
        using var fs = File.OpenRead(path);
        using HashAlgorithm h = alg.ToUpperInvariant() switch
        {
            "SHA512" => SHA512.Create(),
            "SHA256" => SHA256.Create(),
            "MD5" => MD5.Create(),
            _ => SHA1.Create()
        };
        return Convert.ToHexString(h.ComputeHash(fs)).ToLowerInvariant();
    }

    public static async Task<(HttpStatusCode Status, string Body)> Send(HttpMethod method, string url,
        HttpContent? content, CancellationToken ct, params (string, string)[] headers)
    {
        using var req = new HttpRequestMessage(method, url) { Content = content };
        foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
        using var resp = await Client.SendAsync(req, ct);
        return (resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));
    }

    public static async Task<string> GetString(string url, CancellationToken ct = default, params (string, string)[] headers)
    {
        var (st, body) = await Send(HttpMethod.Get, url, null, ct, headers);
        if ((int)st >= 400)
            throw new HttpRequestException($"HTTP {(int)st} для {url}: {(body.Length > 300 ? body[..300] : body)}", null, st);
        return body;
    }

    public static Task<(HttpStatusCode Status, string Body)> Post(string url, HttpContent content,
        CancellationToken ct = default, params (string, string)[] headers) =>
        Send(HttpMethod.Post, url, content, ct, headers);

    public static Task<(HttpStatusCode Status, string Body)> PostJson(string url, string json, CancellationToken ct = default,
        params (string, string)[] headers) =>
        Post(url, new StringContent(json, Encoding.UTF8, "application/json"), ct, headers.Append(("Accept", "application/json")).ToArray());

    /// <summary>
    /// Приводит адрес к безопасному виду: «http://» заменяется на «https://» (кроме локального хоста,
    /// нужного тестам), любая другая схема отвергается.
    /// </summary>
    public static string EnsureHttps(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u))
            throw new InvalidDataException("Некорректный адрес загрузки: " + url);
        if (u.Scheme == Uri.UriSchemeHttps) return url;
        if (u.Scheme != Uri.UriSchemeHttp)
            throw new InvalidDataException($"Схема «{u.Scheme}» не поддерживается: {url}");
        if (u.IsLoopback) return url;
        var b = new UriBuilder(u) { Scheme = Uri.UriSchemeHttps, Port = u.IsDefaultPort ? -1 : u.Port };
        return b.Uri.AbsoluteUri;
    }

    /// <summary>Годится ли уже лежащий на диске файл. Размер, если он известен, обязан совпасть; хеш проверяется, если он есть.</summary>
    static bool ExistingOk(string dest, string? hash, long size, string alg, bool trustSize)
    {
        if (size > 0 && new FileInfo(dest).Length != size) return false;
        if (hash == null || (trustSize && size > 0)) return true;
        return string.Equals(FileHash(dest, alg), hash, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Скачивает файл с повторами и проверкой размера и хеша. Существующий корректный файл пропускается.
    /// Адрес принимается только по HTTPS, размер ответа ограничен, зависшая загрузка прерывается.
    /// </summary>
    public static async Task Download(string url, string dest, string? hash = null, long size = 0,
        string alg = "SHA1", CancellationToken ct = default, bool trustSize = false)
    {
        url = EnsureHttps(url);
        if (File.Exists(dest))
        {
            if (ExistingOk(dest, hash, size, alg, trustSize)) return;
            Log.Info($"Файл повреждён или устарел, скачиваю заново: {dest}");
        }
        if (hash == null) Log.Info($"Для {url} нет контрольной суммы, проверяется только размер ответа");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        long limit = size > 0 ? size : MaxDownloadBytes;
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            var tmp = dest + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
            try
            {
                using (var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    resp.EnsureSuccessStatusCode();
                    if (resp.Content.Headers.ContentLength is long cl && cl > limit)
                        throw new DownloadTooLargeException($"Сервер обещает {cl} байт при допустимых {limit}: {url}");
                    await using var src = await resp.Content.ReadAsStreamAsync(ct);
                    await using var fs = File.Create(tmp);
                    await CopyLimited(src, fs, limit, url, ct);
                }
                if (size > 0 && new FileInfo(tmp).Length != size)
                    throw new InvalidDataException($"Размер файла не совпал ({new FileInfo(tmp).Length} вместо {size}): {url}");
                if (hash != null && !FileHash(tmp, alg).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Контрольная сумма не совпала: {url}");
                File.Move(tmp, dest, true);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { DeleteQuietly(tmp); throw; }
            catch (DownloadTooLargeException) { DeleteQuietly(tmp); throw; }
            catch (Exception e)
            {
                // Сюда попадают и таймаут простоя (отмена не по запросу пользователя): это обычный сбой сети, пробуем ещё раз
                last = e;
                DeleteQuietly(tmp);
                Log.Warn($"Загрузка {url}: попытка {attempt}/3 — {e.Message}");
                await Task.Delay(400 * attempt, ct);
            }
        }
        throw new IOException($"Не удалось скачать {url}", last);
    }

    static async Task CopyLimited(Stream src, Stream dst, long limit, string url, CancellationToken ct)
    {
        var buf = new byte[81920];
        long total = 0;
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            int n = await src.ReadAsync(buf, stall.Token);
            if (n == 0) return;
            total += n;
            if (total > limit) throw new DownloadTooLargeException($"Ответ больше допустимых {limit} байт: {url}");
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }

    static void DeleteQuietly(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) { Log.Warn($"Не удалось удалить временный файл {path}: {e.Message}"); }
    }
}

public static class Downloader
{
    public static async Task RunAll(IReadOnlyList<DownloadJob> jobs, string stage, IProgress<ProgressInfo>? pr,
        CancellationToken ct, int parallel = 8)
    {
        int total = jobs.Count, done = 0;
        if (total == 0) return;
        pr?.Report(new ProgressInfo(stage, 0));
        await Parallel.ForEachAsync(jobs, new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct },
            async (j, t) =>
            {
                await Http.Download(j.Url, j.Path, j.Sha1, j.Size, "SHA1", t, j.TrustSize);
                pr?.Report(new ProgressInfo($"{stage} ({Interlocked.Increment(ref done)}/{total})", (double)done / total));
            });
    }
}
