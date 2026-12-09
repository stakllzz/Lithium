namespace Lithium.Core.Infra;

public record DownloadJob(string Url, string Path, string? Sha1 = null, long Size = 0);

public static class Http
{
    public static readonly HttpClient Client = Create();

    static HttpClient Create()
    {
        var c = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LithiumLauncher/1.0 (Lithium Launcher; github.com/lithium-launcher)");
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

<<<<<<< HEAD
    public static Task<(HttpStatusCode Status, string Body)> PostJson(string url, string json, CancellationToken ct = default,
        params (string, string)[] headers) =>
        Post(url, new StringContent(json, Encoding.UTF8, "application/json"), ct, headers.Append(("Accept", "application/json")).ToArray());
=======
<<<<<<< HEAD
    public static Task<(HttpStatusCode Status, string Body)> PostJson(string url, string json, CancellationToken ct = default,
        params (string, string)[] headers) =>
        Post(url, new StringContent(json, Encoding.UTF8, "application/json"), ct, headers.Append(("Accept", "application/json")).ToArray());
=======
    public static Task<(HttpStatusCode Status, string Body)> PostJson(string url, string json, CancellationToken ct = default) =>
        Post(url, new StringContent(json, Encoding.UTF8, "application/json"), ct, ("Accept", "application/json"));
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047

    /// <summary>Скачивает файл с повторами и проверкой хеша. Существующий корректный файл пропускается.</summary>
    public static async Task Download(string url, string dest, string? hash = null, long size = 0,
        string alg = "SHA1", CancellationToken ct = default)
    {
        if (File.Exists(dest))
        {
            bool ok = size > 0 ? new FileInfo(dest).Length == size
                    : hash != null ? string.Equals(FileHash(dest, alg), hash, StringComparison.OrdinalIgnoreCase)
                    : true;
            if (ok) return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            var tmp = dest + "." + Environment.CurrentManagedThreadId + ".part";
            try
            {
                using (var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var src = await resp.Content.ReadAsStreamAsync(ct);
                    await using var fs = File.Create(tmp);
                    await src.CopyToAsync(fs, ct);
                }
                if (hash != null && !FileHash(tmp, alg).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Контрольная сумма не совпала: {url}");
                File.Move(tmp, dest, true);
                return;
            }
            catch (OperationCanceledException) { try { File.Delete(tmp); } catch { } throw; }
            catch (Exception e)
            {
                last = e;
                try { File.Delete(tmp); } catch { }
                Log.Warn($"Загрузка {url}: попытка {attempt}/3 — {e.Message}");
                await Task.Delay(400 * attempt, ct);
            }
        }
        throw new IOException($"Не удалось скачать {url}", last);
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
                await Http.Download(j.Url, j.Path, j.Sha1, j.Size, "SHA1", t);
                pr?.Report(new ProgressInfo($"{stage} ({Interlocked.Increment(ref done)}/{total})", (double)done / total));
            });
    }
}
