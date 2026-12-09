namespace Lithium.Core.Modding;

public record PackVersion(string VersionId, string VersionName, string FileName, string Url, string? Sha512, string? Sha1);
public record PackExportResult(string Path, int Linked, int Bundled, int Overrides);
<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
/// <summary>Итог импорта: инстанс, формат сборки и моды, которые не удалось скачать автоматически.</summary>
public record PackImportResult(Instance Instance, string Format, List<string> Skipped);

/// <summary>
/// Сборки: импорт из файла, установка из каталога Modrinth и экспорт инстанса. Формат определяется по содержимому архива:
/// • Modrinth (.mrpack) — modrinth.index.json (файлы по ссылкам + версии игры и загрузчика) и папки overrides/, client-overrides/;
/// • CurseForge (.zip) — manifest.json (projectID/fileID) и папка overrides/; ссылки берутся через API CurseForge (нужен ключ);
/// • Prism Launcher / MultiMC (.zip) — mmc-pack.json + instance.cfg и папка .minecraft/ со всеми файлами.
/// </summary>
public class ModpackService(InstanceStore store, Func<string>? curseKey = null, string curseApi = "https://api.curseforge.com/v1")
<<<<<<< HEAD
=======
=======

/// <summary>
/// Сборки Modrinth (.mrpack): импорт из файла, установка из каталога Modrinth и экспорт инстанса.
/// Формат: zip с modrinth.index.json (список файлов по ссылкам + версии игры и загрузчика)
/// и папками overrides/ и client-overrides/, содержимое которых копируется в папку игры.
/// </summary>
public class ModpackService(InstanceStore store)
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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
<<<<<<< HEAD
        return (await Import(dest, pr, ct)).Instance;
=======
<<<<<<< HEAD
        return (await Import(dest, pr, ct)).Instance;
=======
        return await Import(dest, pr, ct);
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    }

    // ------------------------------------------------------------------ импорт

<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    /// <summary>Импортирует сборку из файла. Формат (Modrinth, CurseForge, Prism/MultiMC) определяется по содержимому.</summary>
    public async Task<PackImportResult> Import(string path, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        pr?.Report(new ProgressInfo("Чтение сборки…", -1));
        ZipArchive zip;
        try { zip = ZipFile.OpenRead(path); }
        catch (InvalidDataException) { throw new InvalidDataException("Файл не похож на сборку: это не zip-архив."); }

        using (zip)
        {
            return Detect(zip) switch
            {
                PackFormat.Modrinth => await ImportModrinth(zip, path, pr, ct),
                PackFormat.CurseForge => await ImportCurseForge(zip, path, pr, ct),
                PackFormat.Prism => await ImportPrism(zip, path, pr, ct),
                _ => throw new InvalidDataException("Не удалось определить формат сборки. Поддерживаются: .mrpack (Modrinth), " +
                                                    ".zip CurseForge (manifest.json) и .zip Prism Launcher / MultiMC (mmc-pack.json).")
            };
        }
    }

    async Task<PackImportResult> ImportModrinth(ZipArchive zip, string path, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
<<<<<<< HEAD
=======
=======
    public async Task<Instance> Import(string mrpackPath, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        pr?.Report(new ProgressInfo("Чтение сборки…", -1));
        using var zip = ZipFile.OpenRead(mrpackPath);
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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
<<<<<<< HEAD
        Log.Info($"Импорт сборки Modrinth «{inst.Name}» ({inst.Summary}) из {path}");
=======
<<<<<<< HEAD
        Log.Info($"Импорт сборки Modrinth «{inst.Name}» ({inst.Summary}) из {path}");
=======
        Log.Info($"Импорт сборки «{inst.Name}» ({inst.Summary}) из {mrpackPath}");
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047

        try
        {
            var files = ReadFiles(root, inst.GameDir);
            await DownloadFiles(files, pr, ct);
            pr?.Report(new ProgressInfo("Копирование настроек сборки…", -1));
<<<<<<< HEAD
            ExtractOverrides(zip, inst.GameDir, ct, new[] { "overrides/", "client-overrides/" });
=======
<<<<<<< HEAD
            ExtractOverrides(zip, inst.GameDir, ct, new[] { "overrides/", "client-overrides/" });
=======
            ExtractOverrides(zip, inst.GameDir, ct);
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            pr?.Report(new ProgressInfo("Привязка модов к Modrinth…", -1));
            await RegisterMods(inst, files, ct);
        }
        catch
        {
            // Не оставляем наполовину установленный инстанс
            try { store.Remove(inst, true); } catch (Exception e) { Log.Warn("Очистка после неудачного импорта: " + e.Message); }
            throw;
        }
<<<<<<< HEAD
        return new PackImportResult(inst, "Modrinth", new List<string>());
=======
<<<<<<< HEAD
        return new PackImportResult(inst, "Modrinth", new List<string>());
=======
        return inst;
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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
<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        if (Get("quilt-loader") is { Length: > 0 } quilt) return (LoaderType.Quilt, quilt);
        // В списке версий Forge идентификатор имеет вид «1.20.1-47.1.0»
        if (Get("forge") is { Length: > 0 } forge) return (LoaderType.Forge, forge.StartsWith(mc + "-") ? forge : $"{mc}-{forge}");
        if (Get("neoforge") is { Length: > 0 } neo) return (LoaderType.NeoForge, neo);
<<<<<<< HEAD
=======
=======
        // В списке версий Forge идентификатор имеет вид «1.20.1-47.1.0»
        if (Get("forge") is { Length: > 0 } forge) return (LoaderType.Forge, forge.StartsWith(mc + "-") ? forge : $"{mc}-{forge}");
        if (Get("neoforge") is { Length: > 0 } neo) return (LoaderType.NeoForge, neo);
        if (deps.ContainsKey("quilt-loader"))
            throw new NotSupportedException("Эта сборка требует Quilt, а лаунчер пока поддерживает только Fabric, Forge и NeoForge.");
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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

<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    /// <summary>
    /// Копирует файлы архива из папок с указанными префиксами в папку игры (для .mrpack: overrides/, затем client-overrides/ поверх;
    /// server-overrides/ пропускается). skipTop — папки верхнего уровня, которые переносить не нужно (логи и т. п.).
    /// </summary>
    static void ExtractOverrides(ZipArchive zip, string gameDir, CancellationToken ct, string[] prefixes, ISet<string>? skipTop = null)
    {
        var baseFull = Path.GetFullPath(gameDir);
        long total = 0;
        foreach (var prefix in prefixes)
<<<<<<< HEAD
=======
=======
    /// <summary>overrides/ — для всех, client-overrides/ — поверх них; server-overrides/ пропускается.</summary>
    static void ExtractOverrides(ZipArchive zip, string gameDir, CancellationToken ct)
    {
        var baseFull = Path.GetFullPath(gameDir);
        long total = 0;
        foreach (var prefix in new[] { "overrides/", "client-overrides/" })
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        {
            foreach (var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var name = e.FullName.Replace('\\', '/');
<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || e.Name.Length == 0) continue;

                var rel = name[prefix.Length..];
                if (skipTop != null && skipTop.Contains(rel.Split('/')[0])) continue;
                var dest = SafePath(baseFull, rel);
<<<<<<< HEAD
=======
=======
                if (!name.StartsWith(prefix, StringComparison.Ordinal) || e.Name.Length == 0) continue;

                var dest = SafePath(baseFull, name[prefix.Length..]);
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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

<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    // ------------------------------------------------------------------ zip-сборки: CurseForge и Prism / MultiMC

    enum PackFormat { Unknown, Modrinth, CurseForge, Prism }

    sealed record CfFile(int ProjectId, int FileId, string FileName, string Url, string? Sha1, string Folder, string Title);

    static PackFormat Detect(ZipArchive zip)
    {
        if (zip.GetEntry("modrinth.index.json") != null) return PackFormat.Modrinth;
        if (zip.GetEntry("manifest.json") is { } m && TryReadJson(m, out var j) && j["minecraft"] is JsonObject) return PackFormat.CurseForge;
        if (FindShallow(zip, "mmc-pack.json") != null) return PackFormat.Prism;
        return PackFormat.Unknown;
    }

    /// <summary>Файл в корне архива или в единственной папке верхнего уровня (так упаковывает MultiMC).</summary>
    static ZipArchiveEntry? FindShallow(ZipArchive zip, string file) =>
        zip.Entries.FirstOrDefault(e =>
        {
            var n = e.FullName.Replace('\\', '/');
            return n.Equals(file, StringComparison.OrdinalIgnoreCase)
                || (n.Count(c => c == '/') == 1 && n.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase));
        });

    static JsonObject ReadJson(ZipArchiveEntry e, string what)
    {
        if (e.Length > 16 * 1024 * 1024) throw new InvalidDataException($"Файл {what} слишком большой.");
        using var reader = new StreamReader(e.Open(), Encoding.UTF8);
        return JsonNode.Parse(reader.ReadToEnd()) as JsonObject ?? throw new InvalidDataException($"Файл {what} повреждён.");
    }

    static bool TryReadJson(ZipArchiveEntry e, out JsonObject json)
    {
        try { json = ReadJson(e, e.Name); return true; }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { json = null!; return false; }
    }

    // ---- CurseForge ----

    async Task<PackImportResult> ImportCurseForge(ZipArchive zip, string path, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var manifest = ReadJson(zip.GetEntry("manifest.json")!, "manifest.json");
        var mcObj = manifest["minecraft"] as JsonObject ?? throw new InvalidDataException("В сборке не указана версия Minecraft.");
        var mc = mcObj["version"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(mc)) throw new InvalidDataException("В сборке не указана версия Minecraft.");
        var (loader, loaderVersion) = ParseCurseLoader(mcObj, mc);

        var refs = new List<(int Project, int File)>();
        foreach (var f in manifest["files"]?.AsArray() ?? new JsonArray())
        {
            if (f?["projectID"] is not { } p || f["fileID"] is not { } fl) continue;
            refs.Add((p.GetValue<int>(), fl.GetValue<int>()));
        }

        // Ссылки на файлы нужно получить до создания инстанса: без ключа или сети на диске ничего не остаётся
        var key = curseKey?.Invoke()?.Trim();
        if (refs.Count > 0 && string.IsNullOrEmpty(key))
            throw new InvalidOperationException("Это сборка CurseForge: для установки нужен ключ CurseForge API. " +
                                                "Укажите его в «Настройки → Интеграции» (бесплатно: console.curseforge.com).");
        pr?.Report(new ProgressInfo("Запрос списка модов у CurseForge…", -1));
        var (ready, skipped) = refs.Count == 0
            ? (new List<CfFile>(), new List<string>())
            : await ResolveCurseForge(refs, key!, ct);

        var name = manifest["name"]?.GetValue<string>()?.Trim();
        var inst = new Instance
        {
            Name = string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(path) : name,
            McVersion = mc, Loader = loader, LoaderVersion = loaderVersion
        };
        store.Add(inst);
        Log.Info($"Импорт сборки CurseForge «{inst.Name}» ({inst.Summary}) из {path}: файлов {ready.Count}, пропущено {skipped.Count}");

        try
        {
            var baseFull = Path.GetFullPath(inst.GameDir);
            var files = ready.Select(f =>
            {
                var rel = f.Folder + "/" + f.FileName;
                return new PackFile(rel, SafePath(baseFull, rel), new List<string> { f.Url }, null, f.Sha1);
            }).ToList();
            await DownloadFiles(files, pr, ct);

            pr?.Report(new ProgressInfo("Копирование настроек сборки…", -1));
            var overrides = (manifest["overrides"]?.GetValue<string>() ?? "overrides").Trim('/', '\\');
            ExtractOverrides(zip, inst.GameDir, ct, new[] { (overrides.Length == 0 ? "overrides" : overrides) + "/" });

            RegisterCurseMods(inst, ready);
            WriteManualList(inst, skipped);
        }
        catch
        {
            try { store.Remove(inst, true); } catch (Exception e) { Log.Warn("Очистка после неудачного импорта: " + e.Message); }
            throw;
        }
        foreach (var line in skipped) Log.Warn("Не скачано автоматически: " + line);
        return new PackImportResult(inst, "CurseForge", skipped);
    }

    /// <summary>«forge-47.1.0», «fabric-0.15.7», «neoforge-21.1.77», «quilt-0.26.0» → загрузчик и его версия в нашем формате.</summary>
    static (LoaderType, string) ParseCurseLoader(JsonObject mcObj, string mc)
    {
        var loaders = (mcObj["modLoaders"] as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
        var pick = loaders.FirstOrDefault(l => l["primary"] is JsonValue pv && pv.TryGetValue<bool>(out var b) && b) ?? loaders.FirstOrDefault();
        var id = pick?["id"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(id)) return (LoaderType.Vanilla, "");

        var dash = id.IndexOf('-');
        var kind = (dash > 0 ? id[..dash] : id).ToLowerInvariant();
        var ver = dash > 0 ? id[(dash + 1)..] : "";   // пустая версия — при установке возьмётся последняя
        return kind switch
        {
            "forge" => (LoaderType.Forge, ver.Length == 0 || ver.StartsWith(mc + "-") ? ver : $"{mc}-{ver}"),
            "neoforge" => (LoaderType.NeoForge, ver),
            "fabric" => (LoaderType.Fabric, ver),
            "quilt" => (LoaderType.Quilt, ver),
            _ => throw new NotSupportedException($"Загрузчик «{kind}» лаунчер не поддерживает.")
        };
    }

    /// <summary>Узнаёт у CurseForge имена, типы и ссылки файлов. Файлы с запретом на сторонние лаунчеры не скачиваются, а попадают в список.</summary>
    async Task<(List<CfFile> Ready, List<string> Skipped)> ResolveCurseForge(List<(int Project, int File)> refs, string key, CancellationToken ct)
    {
        var h = ("x-api-key", key);
        static string Cut(string t) => t.Length > 200 ? t[..200] : t;

        var files = new Dictionary<int, JsonNode>();
        foreach (var chunk in refs.Select(r => r.File).Distinct().Chunk(500))
        {
            var body = new JsonObject { ["fileIds"] = new JsonArray(chunk.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()) };
            var (st, text) = await Http.PostJson($"{curseApi}/mods/files", body.ToJsonString(), ct, h);
            if ((int)st is 401 or 403)
                throw new InvalidOperationException("CurseForge отклонил ключ API. Проверьте ключ в «Настройки → Интеграции».");
            if ((int)st >= 400) throw new HttpRequestException($"CurseForge: HTTP {(int)st}: {Cut(text)}", null, st);
            foreach (var f in JsonNode.Parse(text)?["data"]?.AsArray() ?? new JsonArray())
                if (f?["id"] is { } id) files[id.GetValue<int>()] = f;
        }

        // Названия и типы проектов (классы: 6 моды, 12 текстурпаки, 6552 шейдеры, 6945 датапаки)
        var projects = new Dictionary<int, (string Name, int ClassId, string? Url)>();
        foreach (var chunk in refs.Select(r => r.Project).Distinct().Chunk(500))
        {
            var body = new JsonObject { ["modIds"] = new JsonArray(chunk.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()) };
            var (st, text) = await Http.PostJson($"{curseApi}/mods", body.ToJsonString(), ct, h);
            if ((int)st >= 400) { Log.Warn($"CurseForge: названия проектов не получены (HTTP {(int)st})"); continue; }   // не критично
            foreach (var p in JsonNode.Parse(text)?["data"]?.AsArray() ?? new JsonArray())
            {
                if (p?["id"] is not { } id) continue;
                projects[id.GetValue<int>()] = (p["name"]?.GetValue<string>() ?? $"проект {id}", p["classId"]?.GetValue<int>() ?? 6,
                    p["links"]?["websiteUrl"]?.GetValue<string>());
            }
        }

        var ready = new List<CfFile>();
        var skipped = new List<string>();
        foreach (var (projectId, fileId) in refs.Distinct())
        {
            projects.TryGetValue(projectId, out var proj);
            var title = proj.Name ?? $"проект {projectId}";
            var page = proj.Url is { Length: > 0 } u ? $"{u.TrimEnd('/')}/files/{fileId}" : $"https://www.curseforge.com/projects/{projectId}";

            if (!files.TryGetValue(fileId, out var f)) { skipped.Add($"{title} — файл {fileId} не найден: {page}"); continue; }
            var fileName = Path.GetFileName(f["fileName"]?.GetValue<string>() ?? "");
            var url = f["downloadUrl"]?.GetValue<string>();
            if (string.IsNullOrEmpty(url))
            {
                // Автор запретил распространение через сторонние лаунчеры: не обходим, а просим скачать вручную
                skipped.Add($"{title} ({fileName}) — автор запретил скачивание сторонними лаунчерами, скачайте вручную: {page}");
                continue;
            }
            if (fileName.Length == 0 || !IsCurseCdn(url)) { skipped.Add($"{title} — недоверенный адрес загрузки, скачайте вручную: {page}"); continue; }

            var sha1 = f["hashes"]?.AsArray().FirstOrDefault(x => x?["algo"]?.GetValue<int>() == 1)?["value"]?.GetValue<string>();
            var folder = proj.ClassId switch { 12 => "resourcepacks", 6552 => "shaderpacks", 6945 => "datapacks", _ => "mods" };
            ready.Add(new CfFile(projectId, fileId, fileName, url, sha1, folder, title));
        }
        return (ready, skipped);
    }

    static bool IsCurseCdn(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host == "forgecdn.net" || u.Host.EndsWith(".forgecdn.net", StringComparison.OrdinalIgnoreCase)
            || u.Host == "curseforge.com" || u.Host.EndsWith(".curseforge.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Моды CurseForge записываются в «Установлено» с привязкой к проекту, чтобы работала проверка обновлений.</summary>
    static void RegisterCurseMods(Instance inst, List<CfFile> ready)
    {
        try
        {
            var idx = new ModIndex();
            foreach (var f in ready.Where(f => f.Folder == "mods"))
                idx.Mods.Add(new InstalledMod
                {
                    Source = "CurseForge", ProjectId = f.ProjectId.ToString(), FileName = f.FileName, Title = f.Title,
                    VersionId = f.FileId.ToString(), LatestVersionId = f.FileId.ToString()
                });
            if (idx.Mods.Count > 0) JsonStore.Save(Path.Combine(inst.GameDir, "lithium-mods.json"), idx);
        }
        catch (Exception e) { Log.Warn("Привязка модов сборки к CurseForge не удалась: " + e.Message); }   // не критично
    }

    /// <summary>Список модов для ручной загрузки кладётся в папку игры, чтобы его не потерять после закрытия окна.</summary>
    static void WriteManualList(Instance inst, List<string> skipped)
    {
        if (skipped.Count == 0) return;
        try
        {
            var lines = new List<string>
            {
                "Эти файлы не удалось скачать автоматически. Скачайте их вручную и положите в нужную папку (обычно mods):", ""
            };
            lines.AddRange(skipped);
            File.WriteAllLines(Path.Combine(inst.GameDir, "lithium-manual-downloads.txt"), lines);
        }
        catch (Exception e) { Log.Warn("Не удалось записать список ручных загрузок: " + e.Message); }
    }

    // ---- Prism Launcher / MultiMC ----

    async Task<PackImportResult> ImportPrism(ZipArchive zip, string path, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var packEntry = FindShallow(zip, "mmc-pack.json")!;
        var prefix = packEntry.FullName.Replace('\\', '/')[..^"mmc-pack.json".Length];   // "" или "ИмяПапки/"
        var root = ReadJson(packEntry, "mmc-pack.json");
        var comps = (root["components"] as JsonArray ?? throw new InvalidDataException("В mmc-pack.json нет списка компонентов."))
            .OfType<JsonObject>().ToList();
        string? Ver(string uid) => comps.FirstOrDefault(c => c["uid"]?.GetValue<string>() == uid)?["version"]?.GetValue<string>();

        var mc = Ver("net.minecraft");
        if (string.IsNullOrWhiteSpace(mc)) throw new InvalidDataException("В сборке не указана версия Minecraft.");
        var (loader, loaderVersion) = PrismLoader(Ver, mc);

        // instance.cfg — обычный файл «ключ=значение»: берём название и, если задано, объём памяти
        var cfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (zip.GetEntry(prefix + "instance.cfg") is { Length: < 1024 * 1024 } ce)
        {
            using var r = new StreamReader(ce.Open(), Encoding.UTF8);
            string? line;
            while ((line = r.ReadLine()) != null)
            {
                var eq = line.IndexOf('=');
                if (eq > 0) cfg[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
        }

        var gameRoot = new[] { prefix + ".minecraft/", prefix + "minecraft/" }.FirstOrDefault(p =>
            zip.Entries.Any(e => e.FullName.Replace('\\', '/').StartsWith(p, StringComparison.OrdinalIgnoreCase)));
        if (gameRoot == null) throw new InvalidDataException("В сборке нет папки .minecraft (или minecraft) с файлами игры.");

        var name = cfg.GetValueOrDefault("name");
        var inst = new Instance
        {
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name,
            McVersion = mc, Loader = loader, LoaderVersion = loaderVersion
        };
        if (cfg.GetValueOrDefault("OverrideMemory") == "true" && int.TryParse(cfg.GetValueOrDefault("MaxMemAlloc"), out var mem) && mem >= 512)
            inst.MaxRamMb = mem;
        store.Add(inst);
        Log.Info($"Импорт сборки Prism/MultiMC «{inst.Name}» ({inst.Summary}) из {path}");

        try
        {
            pr?.Report(new ProgressInfo("Копирование файлов сборки…", -1));
            ExtractOverrides(zip, inst.GameDir, ct, new[] { gameRoot }, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "logs", "crash-reports" });

            // Моды уже лежат в архиве; находим их на Modrinth по хешам, чтобы работала проверка обновлений
            pr?.Report(new ProgressInfo("Привязка модов к Modrinth…", -1));
            var modsDir = Path.Combine(inst.GameDir, "mods");
            var jars = Directory.Exists(modsDir) ? Directory.GetFiles(modsDir, "*.jar") : Array.Empty<string>();
            var files = jars.Select(p => new PackFile("mods/" + Path.GetFileName(p), p, new List<string>(), Http.FileHash(p, "SHA512"), null)).ToList();
            await RegisterMods(inst, files, ct);
        }
        catch
        {
            try { store.Remove(inst, true); } catch (Exception e) { Log.Warn("Очистка после неудачного импорта: " + e.Message); }
            throw;
        }
        return new PackImportResult(inst, "Prism / MultiMC", new List<string>());
    }

    static (LoaderType, string) PrismLoader(Func<string, string?> ver, string mc)
    {
        if (ver("net.fabricmc.fabric-loader") is { Length: > 0 } fabric) return (LoaderType.Fabric, fabric);
        if (ver("org.quiltmc.quilt-loader") is { Length: > 0 } quilt) return (LoaderType.Quilt, quilt);
        if (ver("net.neoforged") is { Length: > 0 } neo) return (LoaderType.NeoForge, neo);
        if (ver("net.minecraftforge") is { Length: > 0 } forge) return (LoaderType.Forge, forge.StartsWith(mc + "-") ? forge : $"{mc}-{forge}");
        return (LoaderType.Vanilla, "");
    }

<<<<<<< HEAD
=======
=======
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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
<<<<<<< HEAD
            case LoaderType.Quilt:
                deps["quilt-loader"] = RequireLoaderVersion(inst);
                break;
=======
<<<<<<< HEAD
            case LoaderType.Quilt:
                deps["quilt-loader"] = RequireLoaderVersion(inst);
                break;
=======
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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
