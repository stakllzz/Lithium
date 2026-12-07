namespace Lithium.Core.Modding;

public record PackVersion(string VersionId, string VersionName, string FileName, string Url, string? Sha512, string? Sha1);
public record PackExportResult(string Path, int Linked, int Bundled, int Overrides);

/// <summary>
/// Сборки Modrinth (.mrpack): импорт из файла, установка из каталога Modrinth и экспорт инстанса.
/// Формат: zip с modrinth.index.json (список файлов по ссылкам + версии игры и загрузчика)
/// и папками overrides/ и client-overrides/, содержимое которых копируется в папку игры.
/// </summary>
public class ModpackService(InstanceStore store)
{
    const string Api = "https://api.modrinth.com/v2";
    const long MaxOverridesBytes = 4L * 1024 * 1024 * 1024;

    // Спецификация .mrpack разрешает скачивание только с этих хостов
    static readonly string[] AllowedHosts = { "cdn.modrinth.com", "github.com", "raw.githubusercontent.com", "gitlab.com" };

    // Что попадает в overrides при экспорте (миры, логи, скриншоты, servers.dat — намеренно нет)
    static readonly string[] OverrideDirs = { "config", "defaultconfigs", "kubejs", "scripts", "resourcepacks", "shaderpacks", "datapacks" };
    static readonly string[] OverrideFiles = { "options.txt", "optionsshaders.txt" };

    static string E(string s) => Uri.EscapeDataString(s);

    sealed record PackFile(string Rel, string Dest, List<string> Urls, string? Sha512, string? Sha1);

    // ------------------------------------------------------------------ каталог Modrinth

    public static async Task<List<ModEntry>> SearchPacks(string query, int offset, string sort, CancellationToken ct)
    {
        var index = sort is "relevance" or "downloads" or "follows" or "newest" or "updated" ? sort : "relevance";
        if (query.Length == 0 && index == "relevance") index = "downloads";
        var facets = "[[\"project_type:modpack\"]]";
        var url = $"{Api}/search?query={E(query)}&facets={E(facets)}&limit=20&offset={offset}&index={index}";
        var hits = JsonNode.Parse(await Http.GetString(url, ct))!["hits"]!.AsArray();
        return hits.Select(h => new ModEntry("Modrinth", h!["project_id"]!.GetValue<string>(), h["title"]!.GetValue<string>(),
            h["description"]?.GetValue<string>() ?? "", h["author"]?.GetValue<string>() ?? "",
            h["downloads"]?.GetValue<long>() ?? 0, h["icon_url"]?.GetValue<string>() ?? "")).ToList();
    }

    public static async Task<PackVersion?> GetLatestPackVersion(string projectId, CancellationToken ct)
    {
        var arr = JsonNode.Parse(await Http.GetString($"{Api}/project/{E(projectId)}/version?include_changelog=false", ct))!.AsArray();
        // Список идёт от новых к старым: берём новейший release, иначе новейший beta/alpha
        var v = arr.FirstOrDefault(x => x?["version_type"]?.GetValue<string>() == "release") ?? arr.FirstOrDefault();
        if (v == null) return null;
        var file = v["files"]?.AsArray().FirstOrDefault(f =>
            f?["filename"]?.GetValue<string>()?.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase) == true);
        if (file == null) return null;
        var url = file["url"]?.GetValue<string>();
        if (url == null || !IsAllowed(url)) return null;
        return new PackVersion(v["id"]!.GetValue<string>(), v["name"]?.GetValue<string>() ?? v["version_number"]?.GetValue<string>() ?? "",
            file["filename"]!.GetValue<string>(), url,
            file["hashes"]?["sha512"]?.GetValue<string>(), file["hashes"]?["sha1"]?.GetValue<string>());
    }

    /// <summary>Скачивает последнюю версию сборки с Modrinth и импортирует её.</summary>
    public async Task<Instance> InstallFromModrinth(ModEntry e, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        pr?.Report(new ProgressInfo($"Поиск версии сборки «{e.Title}»…", -1));
        var v = await GetLatestPackVersion(e.ProjectId, ct)
            ?? throw new InvalidOperationException($"У сборки «{e.Title}» нет файла .mrpack.");
        var dest = Path.Combine(AppPaths.Cache, "modpacks", Path.GetFileName(v.FileName));
        pr?.Report(new ProgressInfo($"Загрузка {v.FileName}…", -1));
        await Http.Download(v.Url, dest, v.Sha512 ?? v.Sha1, 0, v.Sha512 != null ? "SHA512" : "SHA1", ct);
        return await Import(dest, pr, ct);
    }

    // ------------------------------------------------------------------ импорт

    public async Task<Instance> Import(string mrpackPath, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        pr?.Report(new ProgressInfo("Чтение сборки…", -1));
        using var zip = ZipFile.OpenRead(mrpackPath);
        var root = ReadIndex(zip);

        var deps = root["dependencies"] as JsonObject ?? throw new InvalidDataException("В сборке не указаны зависимости (версия Minecraft и загрузчик).");
        var mc = deps["minecraft"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(mc)) throw new InvalidDataException("В сборке не указана версия Minecraft.");
        var (loader, loaderVersion) = ParseLoader(deps, mc);

        var name = root["name"]?.GetValue<string>()?.Trim();
        var inst = new Instance
        {
            Name = string.IsNullOrEmpty(name) ? "Сборка" : name,
            McVersion = mc, Loader = loader, LoaderVersion = loaderVersion
        };
        store.Add(inst);
        Log.Info($"Импорт сборки «{inst.Name}» ({inst.Summary}) из {mrpackPath}");

        try
        {
            var files = ReadFiles(root, inst.GameDir);
            await DownloadFiles(files, pr, ct);
            pr?.Report(new ProgressInfo("Копирование настроек сборки…", -1));
            ExtractOverrides(zip, inst.GameDir, ct);
            pr?.Report(new ProgressInfo("Привязка модов к Modrinth…", -1));
            await RegisterMods(inst, files, ct);
        }
        catch
        {
            // Не оставляем наполовину установленный инстанс
            try { store.Remove(inst, true); } catch (Exception e) { Log.Warn("Очистка после неудачного импорта: " + e.Message); }
            throw;
        }
        return inst;
    }

    static JsonObject ReadIndex(ZipArchive zip)
    {
        var entry = zip.GetEntry("modrinth.index.json")
            ?? throw new InvalidDataException("Это не сборка Modrinth: в архиве нет файла modrinth.index.json.");
        if (entry.Length > 16 * 1024 * 1024) throw new InvalidDataException("Файл описания сборки слишком большой.");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        var root = JsonNode.Parse(reader.ReadToEnd()) as JsonObject
            ?? throw new InvalidDataException("Файл описания сборки повреждён.");
        if ((root["formatVersion"]?.GetValue<int>() ?? 1) != 1)
            throw new NotSupportedException("Эта версия формата сборки пока не поддерживается.");
        var game = root["game"]?.GetValue<string>();
        if (game != null && game != "minecraft") throw new NotSupportedException($"Сборки для игры «{game}» не поддерживаются.");
        return root;
    }

    static (LoaderType, string) ParseLoader(JsonObject deps, string mc)
    {
        string? Get(string key) => deps[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        if (Get("fabric-loader") is { Length: > 0 } fabric) return (LoaderType.Fabric, fabric);
        // В списке версий Forge идентификатор имеет вид «1.20.1-47.1.0»
        if (Get("forge") is { Length: > 0 } forge) return (LoaderType.Forge, forge.StartsWith(mc + "-") ? forge : $"{mc}-{forge}");
        if (Get("neoforge") is { Length: > 0 } neo) return (LoaderType.NeoForge, neo);
        if (deps.ContainsKey("quilt-loader"))
            throw new NotSupportedException("Эта сборка требует Quilt, а лаунчер пока поддерживает только Fabric, Forge и NeoForge.");
        return (LoaderType.Vanilla, "");
    }

    static List<PackFile> ReadFiles(JsonObject root, string gameDir)
    {
        var baseFull = Path.GetFullPath(gameDir);
        var res = new List<PackFile>();
        foreach (var f in root["files"]?.AsArray() ?? new JsonArray())
        {
            if (f == null) continue;
            if (f["env"]?["client"]?.GetValue<string>() == "unsupported") continue;   // файл только для сервера

            var rel = f["path"]?.GetValue<string>() ?? throw new InvalidDataException("В списке файлов сборки есть запись без пути.");
            var dest = SafePath(baseFull, rel);
            var sha512 = f["hashes"]?["sha512"]?.GetValue<string>();
            var sha1 = f["hashes"]?["sha1"]?.GetValue<string>();
            if (sha512 == null && sha1 == null) throw new InvalidDataException($"У файла {rel} нет контрольной суммы — установка небезопасна.");

            var urls = (f["downloads"]?.AsArray() ?? new JsonArray())
                .Select(x => x?.GetValue<string>()).Where(u => !string.IsNullOrEmpty(u) && IsAllowed(u!)).Select(u => u!).ToList();
            if (urls.Count == 0)
                throw new InvalidDataException($"Для файла {rel} нет разрешённых ссылок (допустимы Modrinth CDN, GitHub и GitLab).");
            res.Add(new PackFile(rel, dest, urls, sha512, sha1));
        }
        return res;
    }

    static async Task DownloadFiles(List<PackFile> files, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        int total = files.Count, done = 0;
        if (total == 0) return;
        pr?.Report(new ProgressInfo($"Загрузка файлов сборки (0/{total})", 0));
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, async (f, t) =>
        {
            Exception? last = null;
            foreach (var url in f.Urls)   // по очереди пробуем зеркала
            {
                try
                {
                    if (f.Sha512 != null) await Http.Download(url, f.Dest, f.Sha512, 0, "SHA512", t);
                    else await Http.Download(url, f.Dest, f.Sha1, 0, "SHA1", t);
                    last = null;
                    break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e) { last = e; }
            }
            if (last != null) throw new IOException($"Не удалось скачать {f.Rel}: {last.Message}", last);
            pr?.Report(new ProgressInfo($"Загрузка файлов сборки ({Interlocked.Increment(ref done)}/{total})", (double)done / total));
        });
    }

    /// <summary>overrides/ — для всех, client-overrides/ — поверх них; server-overrides/ пропускается.</summary>
    static void ExtractOverrides(ZipArchive zip, string gameDir, CancellationToken ct)
    {
        var baseFull = Path.GetFullPath(gameDir);
        long total = 0;
        foreach (var prefix in new[] { "overrides/", "client-overrides/" })
        {
            foreach (var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var name = e.FullName.Replace('\\', '/');
                if (!name.StartsWith(prefix, StringComparison.Ordinal) || e.Name.Length == 0) continue;

                var dest = SafePath(baseFull, name[prefix.Length..]);
                total += e.Length;
                if (total > MaxOverridesBytes) throw new InvalidDataException("Слишком большой объём файлов в сборке (больше 4 ГБ).");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
            }
        }
    }

    /// <summary>Находит моды сборки на Modrinth по хешам, чтобы они появились в «Установлено» с проверкой обновлений.</summary>
    static async Task RegisterMods(Instance inst, List<PackFile> files, CancellationToken ct)
    {
        try
        {
            var mods = files.Where(f => f.Sha512 != null
                && f.Rel.Replace('\\', '/').StartsWith("mods/", StringComparison.OrdinalIgnoreCase)
                && f.Rel.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)).ToList();
            if (mods.Count == 0) return;

            var versions = new Dictionary<string, (string ProjectId, string VersionId)>(StringComparer.OrdinalIgnoreCase);
            foreach (var chunk in mods.Select(m => m.Sha512!).Chunk(200))
            {
                var body = new JsonObject
                {
                    ["hashes"] = new JsonArray(chunk.Select(h => (JsonNode?)JsonValue.Create(h)).ToArray()),
                    ["algorithm"] = "sha512"
                };
                var (st, text) = await Http.PostJson($"{Api}/version_files", body.ToJsonString(), ct);
                if ((int)st >= 400) continue;
                foreach (var kv in JsonNode.Parse(text)!.AsObject())
                {
                    var pid = kv.Value?["project_id"]?.GetValue<string>();
                    var vid = kv.Value?["id"]?.GetValue<string>();
                    if (pid != null && vid != null) versions[kv.Key] = (pid, vid);
                }
            }
            if (versions.Count == 0) return;

            var titles = new Dictionary<string, string>();
            foreach (var chunk in versions.Values.Select(v => v.ProjectId).Distinct().Chunk(100))
            {
                try
                {
                    var url = $"{Api}/projects?ids={E(JsonSerializer.Serialize(chunk))}";
                    foreach (var p in JsonNode.Parse(await Http.GetString(url, ct))!.AsArray())
                    {
                        var id = p?["id"]?.GetValue<string>();
                        var title = p?["title"]?.GetValue<string>();
                        if (id != null && title != null) titles[id] = title;
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { Log.Warn("Названия проектов Modrinth: " + e.Message); }
            }

            var idx = new ModIndex();
            foreach (var m in mods)
            {
                if (!versions.TryGetValue(m.Sha512!, out var v)) continue;
                var fileName = Path.GetFileName(m.Dest);
                idx.Mods.Add(new InstalledMod
                {
                    Source = "Modrinth", ProjectId = v.ProjectId, FileName = fileName,
                    Title = titles.TryGetValue(v.ProjectId, out var t) ? t : Path.GetFileNameWithoutExtension(fileName),
                    VersionId = v.VersionId, LatestVersionId = v.VersionId
                });
            }
            if (idx.Mods.Count > 0) JsonStore.Save(Path.Combine(inst.GameDir, "lithium-mods.json"), idx);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Warn("Привязка модов сборки к Modrinth не удалась: " + e.Message);   // не критично
        }
    }

    // ------------------------------------------------------------------ экспорт

    public async Task<PackExportResult> Export(Instance inst, string dest, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var gameDir = Path.GetFullPath(inst.GameDir);
        var modsDir = Path.Combine(gameDir, "mods");
        var jars = Directory.Exists(modsDir) ? Directory.GetFiles(modsDir, "*.jar") : Array.Empty<string>();

        pr?.Report(new ProgressInfo("Подсчёт контрольных сумм модов…", -1));
        var hashed = await Task.Run(() => jars
            .Select(p => (Path: p, Sha1: Http.FileHash(p, "SHA1"), Sha512: Http.FileHash(p, "SHA512"))).ToList(), ct);

        pr?.Report(new ProgressInfo("Поиск модов на Modrinth…", -1));
        var known = await LookupFiles(hashed.Select(h => h.Sha512).ToList(), ct);

        var deps = new JsonObject { ["minecraft"] = inst.McVersion };
        switch (inst.Loader)
        {
            case LoaderType.Fabric:
                deps["fabric-loader"] = RequireLoaderVersion(inst);
                break;
            case LoaderType.Forge:
                var fv = RequireLoaderVersion(inst);
                deps["forge"] = fv.StartsWith(inst.McVersion + "-") ? fv[(inst.McVersion.Length + 1)..] : fv;
                break;
            case LoaderType.NeoForge:
                deps["neoforge"] = RequireLoaderVersion(inst);
                break;
        }

        var filesArr = new JsonArray();
        var bundled = new List<string>();
        foreach (var h in hashed)
        {
            ct.ThrowIfCancellationRequested();
            if (known.TryGetValue(h.Sha512, out var file) && file["url"]?.GetValue<string>() is { } url && IsAllowed(url))
            {
                filesArr.Add(new JsonObject
                {
                    ["path"] = "mods/" + Path.GetFileName(h.Path),
                    ["hashes"] = new JsonObject { ["sha1"] = h.Sha1, ["sha512"] = h.Sha512 },
                    ["env"] = new JsonObject { ["client"] = "required", ["server"] = "required" },
                    ["downloads"] = new JsonArray(JsonValue.Create(url)),
                    ["fileSize"] = new FileInfo(h.Path).Length
                });
            }
            else bundled.Add(h.Path);   // не с Modrinth (CurseForge, свои моды) — кладём внутрь архива
        }

        var index = new JsonObject
        {
            ["formatVersion"] = 1,
            ["game"] = "minecraft",
            ["versionId"] = DateTime.Now.ToString("yyyy.MM.dd"),
            ["name"] = inst.Name,
            ["summary"] = $"Экспорт из Lithium Launcher · {inst.Summary}",
            ["files"] = filesArr,
            ["dependencies"] = deps
        };

        pr?.Report(new ProgressInfo("Запись архива…", -1));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dest))!);
        int overrideCount = 0;
        {
            await using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

            var entry = zip.CreateEntry("modrinth.index.json", CompressionLevel.Optimal);
            await using (var s = entry.Open())
            {
                var bytes = Encoding.UTF8.GetBytes(index.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                await s.WriteAsync(bytes, 0, bytes.Length, ct);
            }

            foreach (var jar in bundled)
                zip.CreateEntryFromFile(jar, "overrides/mods/" + Path.GetFileName(jar), CompressionLevel.Optimal);

            foreach (var (full, entryName) in CollectOverrides(gameDir))
            {
                ct.ThrowIfCancellationRequested();
                zip.CreateEntryFromFile(full, entryName, CompressionLevel.Optimal);
                overrideCount++;
            }
        }

        Log.Info($"Экспорт сборки «{inst.Name}»: {filesArr.Count} модов по ссылкам, {bundled.Count} внутри архива, {overrideCount} файлов настроек → {dest}");
        return new PackExportResult(dest, filesArr.Count, bundled.Count, overrideCount);
    }

    static string RequireLoaderVersion(Instance i) =>
        string.IsNullOrEmpty(i.LoaderVersion)
            ? throw new InvalidOperationException("У инстанса не выбрана версия загрузчика: укажите её на странице «Инстансы» и сохраните.")
            : i.LoaderVersion;

    static IEnumerable<(string Full, string Entry)> CollectOverrides(string gameDir)
    {
        foreach (var d in OverrideDirs)
        {
            var dir = Path.Combine(gameDir, d);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                yield return (f, "overrides/" + Path.GetRelativePath(gameDir, f).Replace('\\', '/'));
        }
        foreach (var n in OverrideFiles)
        {
            var f = Path.Combine(gameDir, n);
            if (File.Exists(f)) yield return (f, "overrides/" + n);
        }
    }

    /// <summary>sha512 → описание файла на Modrinth (если такой файл там есть).</summary>
    static async Task<Dictionary<string, JsonNode>> LookupFiles(List<string> sha512, CancellationToken ct)
    {
        var res = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in sha512.Chunk(200))
        {
            try
            {
                var body = new JsonObject
                {
                    ["hashes"] = new JsonArray(chunk.Select(h => (JsonNode?)JsonValue.Create(h)).ToArray()),
                    ["algorithm"] = "sha512"
                };
                var (st, text) = await Http.PostJson($"{Api}/version_files", body.ToJsonString(), ct);
                if ((int)st >= 400) continue;
                foreach (var kv in JsonNode.Parse(text)!.AsObject())
                {
                    var file = kv.Value?["files"]?.AsArray().FirstOrDefault(f =>
                        string.Equals(f?["hashes"]?["sha512"]?.GetValue<string>(), kv.Key, StringComparison.OrdinalIgnoreCase));
                    if (file != null) res[kv.Key] = file;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException) { Log.Warn("Поиск модов на Modrinth: " + e.Message); }
        }
        return res;
    }

    // ------------------------------------------------------------------ безопасность

    static bool IsAllowed(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && AllowedHosts.Contains(u.Host, StringComparer.OrdinalIgnoreCase);

    /// <summary>Путь внутри папки игры; «..», абсолютные пути и диски запрещены (защита от записи за пределы инстанса).</summary>
    static string SafePath(string baseFull, string rel)
    {
        rel = (rel ?? "").Replace('\\', '/');
        if (rel.Length == 0 || rel.StartsWith('/') || rel.Contains(':') || rel.Split('/').Any(p => p == ".."))
            throw new InvalidDataException($"Недопустимый путь в сборке: {rel}");
        var full = Path.GetFullPath(Path.Combine(baseFull, rel));
        var prefix = baseFull.EndsWith(Path.DirectorySeparatorChar) ? baseFull : baseFull + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Путь выходит за пределы папки инстанса: {rel}");
        return full;
    }
}
