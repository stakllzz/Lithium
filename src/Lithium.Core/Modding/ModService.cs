namespace Lithium.Core.Modding;

/// <summary>
/// Установка, обновление, включение и удаление контента инстанса.
/// Один и тот же код обслуживает моды (mods/*.jar), текстурпаки (resourcepacks/*.zip), шейдеры (shaderpacks/*.zip)
/// и датапаки (saves/&lt;мир&gt;/datapacks/*.zip) — отличаются папка, расширение файла, файл-индекс и то,
/// что у всего, кроме модов, нет загрузчика и зависимостей. Для датапаков перед работой нужно задать <see cref="World"/>.
/// </summary>
public class ModService
{
    const string Off = ".disabled";
    readonly IModProvider[] _providers;

    public ContentKind Kind { get; }
    string Ext => Kind == ContentKind.Mod ? ".jar" : ".zip";
    string IndexName => Kind switch
    {
        ContentKind.Mod => "lithium-mods.json",
        ContentKind.ShaderPack => "lithium-shaderpacks.json",
        ContentKind.DataPack => "lithium-datapacks.json",
        _ => "lithium-resourcepacks.json"
    };
    string Noun => Kind switch
    {
        ContentKind.Mod => "мод",
        ContentKind.ShaderPack => "шейдер",
        ContentKind.DataPack => "датапак",
        _ => "текстурпак"
    };

    /// <summary>Мир, в чью папку datapacks ставятся датапаки (только для <see cref="ContentKind.DataPack"/>).</summary>
    public string? World { get; set; }

    /// <param name="providers">Для тестов можно подставить свои источники; по умолчанию Modrinth и CurseForge.</param>
    public ModService(Settings s, ContentKind kind = ContentKind.Mod, IModProvider[]? providers = null)
    {
        Kind = kind;
        _providers = providers ?? new IModProvider[] { new ModrinthProvider(), new CurseForgeProvider(() => s.CurseForgeKey) };
    }

    public IModProvider Get(string name) => _providers.First(p => p.Name == name);

    public static string ModsDir(Instance i) => Path.Combine(i.GameDir, "mods");
    public static string ResourcePacksDir(Instance i) => Path.Combine(i.GameDir, "resourcepacks");
    public static string ShaderPacksDir(Instance i) => Path.Combine(i.GameDir, "shaderpacks");
    public static string SavesDir(Instance i) => Path.Combine(i.GameDir, "saves");
    public static string DataPacksDir(Instance i, string world) => Path.Combine(SavesDir(i), Path.GetFileName(world), "datapacks");

    /// <summary>Миры инстанса (папки в saves), самые свежие первыми.</summary>
    public static List<string> ListWorlds(Instance i)
    {
        var saves = SavesDir(i);
        if (!Directory.Exists(saves)) return new List<string>();
        return new DirectoryInfo(saves).GetDirectories()
            .OrderByDescending(d => d.LastWriteTimeUtc)
            .Select(d => d.Name).ToList();
    }

    public string Dir(Instance i) => Kind switch
    {
        ContentKind.Mod => ModsDir(i),
        ContentKind.ShaderPack => ShaderPacksDir(i),
        ContentKind.DataPack => string.IsNullOrWhiteSpace(World)
            ? throw new InvalidOperationException("Сначала выберите мир: датапаки ставятся в конкретный мир.")
            : DataPacksDir(i, World),
        _ => ResourcePacksDir(i)
    };

    // Индекс датапаков лежит рядом с ними, в папке мира: у каждого мира свой набор
    string IndexPath(Instance i) => Kind == ContentKind.DataPack
        ? Path.Combine(Dir(i), IndexName)
        : Path.Combine(i.GameDir, IndexName);
    ModIndex Load(Instance i) => JsonStore.Load<ModIndex>(IndexPath(i));
    void Save(Instance i, ModIndex idx) => JsonStore.Save(IndexPath(i), idx);
    static string Safe(string n) => Path.GetFileName(n);

    /// <summary>Поиск в выбранном источнике с учётом типа контента (для всего, кроме модов, загрузчик не нужен).</summary>
    public Task<List<ModEntry>> Search(string source, string query, Instance i, int offset, string sort, CancellationToken ct) =>
        Get(source).Search(query, i.McVersion, i.Loader, offset, sort, ct, Kind);

    /// <summary>Установленное: из индекса лаунчера + любые файлы, положенные в папку вручную.</summary>
    public List<InstalledMod> ListInstalled(Instance i)
    {
        Directory.CreateDirectory(Dir(i));
        var files = Directory.GetFiles(Dir(i)).Select(p => Path.GetFileName(p)).ToList();
        var on = files.Where(f => f.EndsWith(Ext, StringComparison.OrdinalIgnoreCase)).ToHashSet();
        var off = files.Where(f => f.EndsWith(Ext + Off, StringComparison.OrdinalIgnoreCase)).Select(f => f[..^Off.Length]).ToHashSet();

        var res = new List<InstalledMod>();
        foreach (var m in Load(i).Mods)
        {
            if (on.Contains(m.FileName)) { m.Disabled = false; res.Add(m); }
            else if (off.Contains(m.FileName)) { m.Disabled = true; res.Add(m); }
        }
        foreach (var f in on.Concat(off).Distinct().Where(f => res.All(m => m.FileName != f)))
            res.Add(new InstalledMod { Source = "local", Title = Path.GetFileNameWithoutExtension(f), FileName = f, Disabled = !on.Contains(f) });
        return res.OrderBy(m => m.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task Install(Instance i, ModEntry e, IProgress<ProgressInfo>? pr, CancellationToken ct,
        HashSet<string>? seen = null, int depth = 0)
    {
        if (Kind == ContentKind.Mod && i.Loader == LoaderType.Vanilla) throw new InvalidOperationException("Для Vanilla моды недоступны.");
        seen ??= new HashSet<string>();
        if (!seen.Add(e.Source + ":" + e.ProjectId)) return;

        var prov = Get(e.Source);
        pr?.Report(new ProgressInfo($"Поиск файла: {e.Title}", -1));
        var f = await prov.GetLatest(e.ProjectId, i.McVersion, i.Loader, ct, Kind)
            ?? throw new InvalidOperationException(Kind == ContentKind.Mod
                ? $"Для «{e.Title}» нет файла под {i.McVersion} / {i.Loader}."
                : $"Для «{e.Title}» нет файла под Minecraft {i.McVersion}.");
        if (f.Url == null)
            throw new InvalidOperationException($"Автор «{e.Title}» запретил загрузку через сторонние лаунчеры — скачайте {Noun} вручную со страницы проекта.");

        Directory.CreateDirectory(Dir(i));
        var name = Safe(f.FileName);
        pr?.Report(new ProgressInfo($"Загрузка {name}", -1));
        await Http.Download(f.Url, Path.Combine(Dir(i), name), f.Hash, 0, f.HashAlg, ct);

        var idx = Load(i);
        var old = idx.Mods.FirstOrDefault(m => m.Source == e.Source && m.ProjectId == e.ProjectId);
        if (old != null)
        {
            if (!string.Equals(old.FileName, name, StringComparison.OrdinalIgnoreCase)) TryDelete(Path.Combine(Dir(i), old.FileName));
            TryDelete(Path.Combine(Dir(i), old.FileName + Off));
            idx.Mods.Remove(old);
        }
        idx.Mods.Add(new InstalledMod { Source = e.Source, ProjectId = e.ProjectId, Title = e.Title, FileName = name, VersionId = f.VersionId, LatestVersionId = f.VersionId });
        Save(i, idx);
        Log.Info($"Установлен {Noun} {e.Title} ({name})");

        if (Kind == ContentKind.Mod && depth < 3)
            foreach (var dep in f.RequiredDeps)
            {
                if (Load(i).Mods.Any(m => m.Source == e.Source && m.ProjectId == dep)) continue;
                var de = await prov.GetProject(dep, ct);
                if (de != null) await Install(i, de, pr, ct, seen, depth + 1);
            }
    }

    public async Task CheckUpdates(Instance i, CancellationToken ct)
    {
        var idx = Load(i);
        foreach (var m in idx.Mods)
        {
            try { m.LatestVersionId = (await Get(m.Source).GetLatest(m.ProjectId, i.McVersion, i.Loader, ct, Kind))?.VersionId ?? m.VersionId; }
            catch (Exception e) when (e is not OperationCanceledException) { Log.Warn($"Проверка {m.Title}: {e.Message}"); }
        }
        Save(i, idx);
    }

    public Task Update(Instance i, InstalledMod m, IProgress<ProgressInfo>? pr, CancellationToken ct) =>
        Install(i, new ModEntry(m.Source, m.ProjectId, m.Title), pr, ct);

    /// <summary>Выключить без удаления: файл переименовывается в *.disabled — игра его не видит.</summary>
    public void SetEnabled(Instance i, InstalledMod m, bool enabled)
    {
        var file = Path.Combine(Dir(i), Safe(m.FileName));
        var dis = file + Off;
        if (enabled && File.Exists(dis)) File.Move(dis, file, true);
        else if (!enabled && File.Exists(file)) File.Move(file, dis, true);
        m.Disabled = !enabled;
        Log.Info($"{char.ToUpper(Noun[0])}{Noun[1..]} {m.Title}: {(enabled ? "включён" : "выключен")}");
    }

    public void Remove(Instance i, InstalledMod m)
    {
        var file = Path.Combine(Dir(i), Safe(m.FileName));
        TryDelete(file);
        TryDelete(file + Off);
        var idx = Load(i);
        idx.Mods.RemoveAll(x => x.FileName == m.FileName);
        Save(i, idx);
        Log.Info($"Удалён {Noun} {m.Title}");
    }

    static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch (Exception e) { Log.Warn("Не удалось удалить " + p + ": " + e.Message); } }
}
