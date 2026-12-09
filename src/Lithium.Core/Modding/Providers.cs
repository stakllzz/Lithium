namespace Lithium.Core.Modding;

public class ModrinthProvider(string api = "https://api.modrinth.com/v2") : IModProvider
{
    readonly string Api = api;
    public string Name => "Modrinth";
    static string Cat(LoaderType l) => l.ToString().ToLowerInvariant();
<<<<<<< HEAD
    /// <summary>Quilt загружает и моды Fabric, поэтому для него ищем в обеих категориях.</summary>
    static string[] Cats(LoaderType l) => l == LoaderType.Quilt ? new[] { "quilt", "fabric" } : new[] { Cat(l) };
=======
<<<<<<< HEAD
    /// <summary>Quilt загружает и моды Fabric, поэтому для него ищем в обеих категориях.</summary>
    static string[] Cats(LoaderType l) => l == LoaderType.Quilt ? new[] { "quilt", "fabric" } : new[] { Cat(l) };
=======
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    static string E(string s) => Uri.EscapeDataString(s);

    public async Task<List<ModEntry>> Search(string q, string mc, LoaderType l, int offset, string sort, CancellationToken ct,
        ContentKind kind = ContentKind.Mod)
    {
<<<<<<< HEAD
        var cats = string.Join(",", Cats(l).Select(c => $"\"categories:{c}\""));
        var facets = kind == ContentKind.Mod
            ? $"[[\"project_type:mod\"],[{cats}],[\"versions:{mc}\"]]"
=======
<<<<<<< HEAD
        var cats = string.Join(",", Cats(l).Select(c => $"\"categories:{c}\""));
        var facets = kind == ContentKind.Mod
            ? $"[[\"project_type:mod\"],[{cats}],[\"versions:{mc}\"]]"
=======
        var facets = kind == ContentKind.Mod
            ? $"[[\"project_type:mod\"],[\"categories:{Cat(l)}\"],[\"versions:{mc}\"]]"
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            : $"[[\"project_type:resourcepack\"],[\"versions:{mc}\"]]";
        var index = sort is "relevance" or "downloads" or "follows" or "newest" or "updated" ? sort : "relevance";
        if (q.Length == 0 && index == "relevance") index = "downloads";
        var url = $"{Api}/search?query={E(q)}&facets={E(facets)}&limit=20&offset={offset}&index={index}";
        var hits = JsonNode.Parse(await Http.GetString(url, ct))!["hits"]!.AsArray();
        return hits.Select(h => new ModEntry(Name, h!["project_id"]!.GetValue<string>(), h["title"]!.GetValue<string>(),
            h["description"]?.GetValue<string>() ?? "", h["author"]?.GetValue<string>() ?? "",
            h["downloads"]?.GetValue<long>() ?? 0, h["icon_url"]?.GetValue<string>() ?? "")).ToList();
    }

    static readonly HashSet<string> SkipFileTypes = new() { "sources-jar", "dev-jar", "javadoc-jar" };

    public async Task<ModFile?> GetLatest(string id, string mc, LoaderType l, CancellationToken ct, ContentKind kind = ContentKind.Mod)
    {
        // У текстурпаков на Modrinth загрузчик всегда «minecraft», поэтому фильтр по загрузчику только для модов.
<<<<<<< HEAD
        var loaders = kind == ContentKind.Mod
            ? $"&loaders={E("[" + string.Join(",", Cats(l).Select(c => $"\"{c}\"")) + "]")}" : "";
=======
<<<<<<< HEAD
        var loaders = kind == ContentKind.Mod
            ? $"&loaders={E("[" + string.Join(",", Cats(l).Select(c => $"\"{c}\"")) + "]")}" : "";
=======
        var loaders = kind == ContentKind.Mod ? $"&loaders={E($"[\"{Cat(l)}\"]")}" : "";
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        var url = $"{Api}/project/{E(id)}/version?game_versions={E($"[\"{mc}\"]")}{loaders}&include_changelog=false";
        var arr = JsonNode.Parse(await Http.GetString(url, ct))!.AsArray();
        // Список отсортирован от новых к старым: берём новейший release, иначе новейший beta/alpha.
        var v = arr.FirstOrDefault(x => x!["version_type"]?.GetValue<string>() == "release") ?? arr.FirstOrDefault();
        if (v == null) return null;
        var files = v["files"]!.AsArray();
        var f = files.FirstOrDefault(x => x!["primary"]?.GetValue<bool>() == true)
             ?? files.FirstOrDefault(x => !SkipFileTypes.Contains(x!["file_type"]?.GetValue<string>() ?? ""))
             ?? files.FirstOrDefault();
        if (f == null) return null;

        var deps = new List<string>();
        foreach (var d in kind == ContentKind.Mod ? v["dependencies"]?.AsArray() ?? new JsonArray() : new JsonArray())
        {
            if (d!["dependency_type"]?.GetValue<string>() != "required") continue;
            var pid = d["project_id"]?.GetValue<string>();
            if (pid == null && d["version_id"] != null)   // зависимость указана только версией
            {
                try { pid = JsonNode.Parse(await Http.GetString($"{Api}/version/{E(d["version_id"]!.GetValue<string>())}", ct))!["project_id"]?.GetValue<string>(); }
                catch (Exception e) when (e is not OperationCanceledException) { Log.Warn("Modrinth dependency: " + e.Message); }
            }
            if (pid != null && !deps.Contains(pid)) deps.Add(pid);
        }
        return new ModFile(v["id"]!.GetValue<string>(), f["filename"]!.GetValue<string>(), f["url"]!.GetValue<string>(),
            f["hashes"]?["sha512"]?.GetValue<string>(), "SHA512", deps);
    }

    public async Task<ModEntry?> GetProject(string id, CancellationToken ct)
    {
        try
        {
            var p = JsonNode.Parse(await Http.GetString($"{Api}/project/{E(id)}", ct))!;
            return new ModEntry(Name, p["id"]!.GetValue<string>(), p["title"]!.GetValue<string>(), p["description"]?.GetValue<string>() ?? "");
        }
        catch (Exception e) { Log.Warn("Modrinth project: " + e.Message); return null; }
    }
}

public class CurseForgeProvider(Func<string> key, string api = "https://api.curseforge.com/v1") : IModProvider
{
    readonly string Api = api;
    public string Name => "CurseForge";
    static string E(string s) => Uri.EscapeDataString(s);

    (string, string) H()
    {
        var k = key();
        if (string.IsNullOrWhiteSpace(k))
            throw new InvalidOperationException("Укажите ключ CurseForge API в настройках (бесплатно: console.curseforge.com).");
        return ("x-api-key", k.Trim());
    }

    // CurseForge sortField: 2 популярность, 3 обновление, 6 загрузки, 11 дата выхода
    static int Sort(string s) => s switch { "downloads" => 6, "updated" => 3, "newest" => 11, _ => 2 };

<<<<<<< HEAD
    // Quilt запускает моды Fabric, а проектов с отметкой Quilt на CurseForge почти нет — ищем по Fabric
    static int Loader(LoaderType l) => l switch { LoaderType.Forge => 1, LoaderType.Fabric => 4, LoaderType.Quilt => 4, LoaderType.NeoForge => 6, _ => 0 };
=======
<<<<<<< HEAD
    // Quilt запускает моды Fabric, а проектов с отметкой Quilt на CurseForge почти нет — ищем по Fabric
    static int Loader(LoaderType l) => l switch { LoaderType.Forge => 1, LoaderType.Fabric => 4, LoaderType.Quilt => 4, LoaderType.NeoForge => 6, _ => 0 };
=======
    static int Loader(LoaderType l) => l switch { LoaderType.Forge => 1, LoaderType.Fabric => 4, LoaderType.NeoForge => 6, _ => 0 };
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047

    static ModEntry Map(JsonNode x) => new("CurseForge", x["id"]!.GetValue<int>().ToString(), x["name"]!.GetValue<string>(),
        x["summary"]?.GetValue<string>() ?? "",
        x["authors"] is JsonArray { Count: > 0 } authors ? authors[0]?["name"]?.GetValue<string>() ?? "" : "",   // у проекта может не быть авторов
        (long)(x["downloadCount"]?.GetValue<double>() ?? 0), x["logo"]?["thumbnailUrl"]?.GetValue<string>() ?? "");

    public async Task<List<ModEntry>> Search(string q, string mc, LoaderType l, int offset, string sort, CancellationToken ct,
        ContentKind kind = ContentKind.Mod)
    {
        // classId: 6 — моды, 12 — текстурпаки (resource packs); тип загрузчика только у модов.
        var cls = kind == ContentKind.Mod ? 6 : 12;
        var loader = kind == ContentKind.Mod ? $"&modLoaderType={Loader(l)}" : "";
        var url = $"{Api}/mods/search?gameId=432&classId={cls}&gameVersion={E(mc)}{loader}&searchFilter={E(q)}&sortField={Sort(sort)}&sortOrder=desc&pageSize=20&index={offset}";
        var data = JsonNode.Parse(await Http.GetString(url, ct, H()))!["data"]!.AsArray();
        return data.Select(x => Map(x!)).ToList();
    }

    public async Task<ModFile?> GetLatest(string id, string mc, LoaderType l, CancellationToken ct, ContentKind kind = ContentKind.Mod)
    {
        var loader = kind == ContentKind.Mod ? $"&modLoaderType={Loader(l)}" : "";
        var url = $"{Api}/mods/{E(id)}/files?gameVersion={E(mc)}{loader}&pageSize=50";
        var files = JsonNode.Parse(await Http.GetString(url, ct, H()))!["data"]!.AsArray();
        var f = files.OrderByDescending(x => DateTime.Parse(x!["fileDate"]!.GetValue<string>())).FirstOrDefault();
        if (f == null) return null;
        var sha1 = f["hashes"]?.AsArray().FirstOrDefault(h => h!["algo"]!.GetValue<int>() == 1)?["value"]?.GetValue<string>();
        var deps = (kind == ContentKind.Mod ? f["dependencies"]?.AsArray() ?? new JsonArray() : new JsonArray())
            .Where(d => d!["relationType"]!.GetValue<int>() == 3)
            .Select(d => d!["modId"]!.GetValue<int>().ToString()).ToList();
        // downloadUrl == null означает, что автор запретил распространение через сторонние лаунчеры.
        return new ModFile(f["id"]!.GetValue<int>().ToString(), f["fileName"]!.GetValue<string>(),
            f["downloadUrl"]?.GetValue<string>(), sha1, "SHA1", deps);
    }

    public async Task<ModEntry?> GetProject(string id, CancellationToken ct)
    {
        try { return Map(JsonNode.Parse(await Http.GetString($"{Api}/mods/{E(id)}", ct, H()))!["data"]!); }
        catch (Exception e) { Log.Warn("CurseForge project: " + e.Message); return null; }
    }
}
