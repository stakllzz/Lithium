namespace Lithium.Core.Modding;

public enum CompatState
{
    /// <summary>Для целевой версии и загрузчика есть файл.</summary>
    Ready,
    /// <summary>Файла под целевую версию нет.</summary>
    NoBuild,
    /// <summary>Мод добавлен вручную: что это за проект, лаунчер не знает.</summary>
    Unknown,
    /// <summary>Каталог не ответил или отказал (например, не указан ключ CurseForge).</summary>
    Error
}

/// <param name="MissingDeps">Названия обязательных зависимостей, которых нет среди установленных модов.</param>
public record CompatItem(InstalledMod Mod, CompatState State, string Detail, List<string> MissingDeps);

public record CompatReport(string Mc, LoaderType Loader, List<CompatItem> Items)
{
    public int Count(CompatState s) => Items.Count(x => x.State == s);
    public int WithMissingDeps => Items.Count(x => x.MissingDeps.Count > 0);
    public bool AllReady => Items.Count > 0 && Items.All(x => x.State == CompatState.Ready && x.MissingDeps.Count == 0);
}

/// <summary>
/// Проверка совместимости модов инстанса: есть ли для каждого мода файл под выбранную версию Minecraft и загрузчик
/// (то есть «можно ли обновить игру»), и все ли обязательные зависимости на месте.
/// Ничего не скачивает и не меняет: только спрашивает каталоги (Modrinth, CurseForge).
/// </summary>
public class CompatibilityService(ModService mods)
{
    const int Parallel = 4;

    public async Task<CompatReport> Check(Instance i, string targetMc, LoaderType targetLoader,
        IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        if (mods.Kind != ContentKind.Mod) throw new InvalidOperationException("Проверка совместимости есть только у модов.");
        if (targetLoader == LoaderType.Vanilla) throw new InvalidOperationException("Для Vanilla моды недоступны.");
        if (string.IsNullOrWhiteSpace(targetMc)) throw new InvalidOperationException("Укажите версию Minecraft.");

        var installed = mods.ListInstalled(i);
        var items = new CompatItem[installed.Count];
        var names = new Dictionary<string, string>();   // «Источник:проект» → название, чтобы не спрашивать одно и то же дважды
        using var gate = new SemaphoreSlim(Parallel);
        int done = 0;

        var tasks = installed.Select((m, idx) => Task.Run(async () =>
        {
            await gate.WaitAsync(ct);
            try { items[idx] = await CheckOne(m, installed, targetMc, targetLoader, names, ct); }
            finally
            {
                gate.Release();
                var n = Interlocked.Increment(ref done);
                pr?.Report(new ProgressInfo($"Проверка модов: {n} из {installed.Count}", (double)n / Math.Max(1, installed.Count)));
            }
        }, ct)).ToList();
        await Task.WhenAll(tasks);

        // Сначала проблемные: нет сборки, потом ошибки, потом неизвестные, потом готовые
        static int Rank(CompatItem x) => x.State switch
        {
            CompatState.NoBuild => 0, CompatState.Error => 1, CompatState.Unknown => 2, _ => x.MissingDeps.Count > 0 ? 0 : 3
        };
        var sorted = items.OrderBy(Rank).ThenBy(x => x.Mod.Title, StringComparer.OrdinalIgnoreCase).ToList();
        Log.Info($"Совместимость с {targetMc} / {targetLoader}: готово {sorted.Count(x => x.State == CompatState.Ready)} из {sorted.Count}");
        return new CompatReport(targetMc, targetLoader, sorted);
    }

    async Task<CompatItem> CheckOne(InstalledMod m, List<InstalledMod> all, string mc, LoaderType loader,
        Dictionary<string, string> names, CancellationToken ct)
    {
        var none = new List<string>();
        if (m.Source == "local" || string.IsNullOrEmpty(m.ProjectId))
            return new CompatItem(m, CompatState.Unknown, "добавлен вручную — проверить нельзя", none);
        try
        {
            var prov = mods.Get(m.Source);
            var f = await prov.GetLatest(m.ProjectId, mc, loader, ct, ContentKind.Mod);
            if (f == null) return new CompatItem(m, CompatState.NoBuild, $"нет файла под {mc} / {loader}", none);

            var missing = new List<string>();
            foreach (var dep in f.RequiredDeps)
            {
                if (all.Any(x => x.Source == m.Source && x.ProjectId == dep)) continue;

                var key = m.Source + ":" + dep;
                string? title;
                lock (names) names.TryGetValue(key, out title);
                if (title == null)
                {
                    title = (await prov.GetProject(dep, ct))?.Title ?? dep;
                    lock (names) names[key] = title;
                }
                if (!InstalledByHand(all, title)) missing.Add(title);
            }

            var detail = f.Url == null
                ? "файл есть, но автор запретил скачивание через лаунчер — только вручную"
                : $"найден файл {f.FileName}";
            return new CompatItem(m, CompatState.Ready, detail, missing);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            Log.Warn($"Совместимость {m.Title}: {e.Message}");
            return new CompatItem(m, CompatState.Error, e.Message, none);
        }
    }

    static string Norm(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>Зависимость могли положить вручную (без записи в индексе): ищем по названию в именах установленных файлов.</summary>
    static bool InstalledByHand(List<InstalledMod> all, string title)
    {
        var t = Norm(title);
        if (t.Length < 3) return false;
        return all.Any(x => x.Source == "local" && (Norm(x.Title).Contains(t) || Norm(x.FileName).Contains(t)));
    }
}
