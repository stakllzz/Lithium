namespace Lithium.Core.Minecraft;

/// <summary>Скачивает файлы игры из официальных источников Mojang. Ничего не поставляется вместе с лаунчером.</summary>
public class MinecraftInstaller(VersionService versions)
{
    public static string JsonPath(string id) => Path.Combine(AppPaths.Versions, id, id + ".json");
    public static string ClientJar(string id) => Path.Combine(AppPaths.Versions, id, id + ".jar");
    public static string NativesDir(string id) => Path.Combine(AppPaths.Versions, id, "natives");

    static VersionJson Read(string id)
    {
        var p = JsonPath(id);
        if (!File.Exists(p)) throw new FileNotFoundException($"Не найден профиль версии «{id}». Переустановите инстанс.");
        return JsonSerializer.Deserialize<VersionJson>(File.ReadAllText(p), JsonStore.Opts)!;
    }

    public async Task EnsureVanillaJson(string id, CancellationToken ct)
    {
        var p = JsonPath(id);
        if (File.Exists(p)) return;
        var e = (await versions.GetManifest(ct)).FirstOrDefault(x => x.Id == id)
            ?? throw new InvalidOperationException($"Версия {id} не найдена в манифесте Mojang.");
        await Http.Download(e.Url, p, e.Sha1, 0, "SHA1", ct);
    }

    /// <summary>Читает профиль версии и сливает его с родителем (inheritsFrom).</summary>
    public static VersionJson Resolve(string id)
    {
        var v = Read(id);
        if (string.IsNullOrEmpty(v.InheritsFrom)) { v.BaseId = v.Id; return v; }
        var p = Resolve(v.InheritsFrom);
        var r = new VersionJson
        {
            Id = v.Id, Type = v.Type ?? p.Type, MainClass = v.MainClass ?? p.MainClass,
            MinecraftArguments = v.MinecraftArguments ?? p.MinecraftArguments,
            AssetIndex = v.AssetIndex ?? p.AssetIndex, Assets = v.Assets ?? p.Assets,
            Downloads = v.Downloads ?? p.Downloads, JavaVersion = v.JavaVersion ?? p.JavaVersion,
            Logging = v.Logging ?? p.Logging, BaseId = p.BaseId
        };
        if (p.Arguments != null || v.Arguments != null)
            r.Arguments = new ArgumentsJson
            {
                Game = (p.Arguments?.Game ?? new()).Concat(v.Arguments?.Game ?? new()).ToList(),
                Jvm = (p.Arguments?.Jvm ?? new()).Concat(v.Arguments?.Jvm ?? new()).ToList()
            };
        r.Libraries = v.Libraries.Concat(p.Libraries).GroupBy(LibKey).Select(g => g.First()).ToList();
        return r;
    }

    static string LibKey(Library l)
    {
        var p = l.Name.Split(':');
        return p.Length > 3 ? $"{p[0]}:{p[1]}:{p[3]}" : $"{p[0]}:{p[1]}";
    }

    public async Task Install(VersionJson v, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var c = v.Downloads?.Client;
        if (c?.Url == null) throw new InvalidOperationException("В профиле версии нет ссылки на клиент.");
        pr?.Report(new ProgressInfo("Загрузка клиента Minecraft", -1));
        await Http.Download(c.Url, ClientJar(v.BaseId), c.Sha1, c.Size, "SHA1", ct);

        var jobs = new List<DownloadJob>();
        foreach (var f in Libs.Main(v))
        {
            if (f.Url == null) { if (!File.Exists(f.Path)) Log.Warn("Библиотека отсутствует и не имеет URL: " + f.Path); continue; }
            jobs.Add(new DownloadJob(f.Url, f.Path, f.Sha1, f.Size));
        }
        var natives = Libs.Natives(v).ToList();
        foreach (var (f, _) in natives)
            if (f.Url != null) jobs.Add(new DownloadJob(f.Url, f.Path, f.Sha1, f.Size));
        await Downloader.RunAll(jobs.DistinctBy(j => j.Path).ToList(), "Загрузка библиотек", pr, ct);

        ExtractNatives(v, natives);
        await InstallAssets(v, pr, ct);

        var lf = v.Logging?.Client?.File;
        if (lf?.Url != null)
            await Http.Download(lf.Url, Path.Combine(AppPaths.Assets, "log_configs", lf.Id), lf.Sha1, lf.Size, "SHA1", ct);
        Log.Info($"Версия {v.Id} установлена");
    }

    static void ExtractNatives(VersionJson v, List<(LibFile File, Library Lib)> natives)
    {
        var dir = NativesDir(v.Id);
        Directory.CreateDirectory(dir);
        if (natives.Count == 0 || Directory.EnumerateFileSystemEntries(dir).Any()) return;
        var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        foreach (var (f, lib) in natives)
        {
            using var zip = ZipFile.OpenRead(f.Path);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/') || e.FullName.StartsWith("META-INF/")) continue;
                if (lib.Extract?.Exclude?.Any(x => e.FullName.StartsWith(x)) == true) continue;
                var dest = Path.GetFullPath(Path.Combine(dir, e.FullName));
                if (!dest.StartsWith(root)) continue;   // защита от zip-slip
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
            }
        }
    }

    public static string GameAssetsDir(VersionJson v)
    {
        var idx = Path.Combine(AppPaths.Assets, "indexes", (v.AssetIndex?.Id ?? "legacy") + ".json");
        if (File.Exists(idx) && JsonNode.Parse(File.ReadAllText(idx))?["virtual"]?.GetValue<bool>() == true)
            return Path.Combine(AppPaths.Assets, "virtual", "legacy");
        return AppPaths.Assets;
    }

    async Task InstallAssets(VersionJson v, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var ai = v.AssetIndex ?? throw new InvalidOperationException("В профиле версии нет asset index.");
        var idxPath = Path.Combine(AppPaths.Assets, "indexes", ai.Id + ".json");
        await Http.Download(ai.Url!, idxPath, ai.Sha1, ai.Size, "SHA1", ct);
        var idx = JsonNode.Parse(await File.ReadAllTextAsync(idxPath, ct))!;
        var objs = idx["objects"]!.AsObject();
        bool virt = idx["virtual"]?.GetValue<bool>() == true;
        var jobs = new List<DownloadJob>();
        foreach (var (_, node) in objs)
        {
            var h = node!["hash"]!.GetValue<string>();
            jobs.Add(new DownloadJob($"https://resources.download.minecraft.net/{h[..2]}/{h}",
                Path.Combine(AppPaths.Assets, "objects", h[..2], h), h, node["size"]!.GetValue<long>(), TrustSize: true));
        }
        await Downloader.RunAll(jobs.DistinctBy(j => j.Path).ToList(), "Загрузка ресурсов", pr, ct, 16);
        if (virt)
            foreach (var (name, node) in objs)
            {
                var h = node!["hash"]!.GetValue<string>();
                var dest = Path.Combine(AppPaths.Assets, "virtual", "legacy", name.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(dest)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(AppPaths.Assets, "objects", h[..2], h), dest);
            }
    }
}
