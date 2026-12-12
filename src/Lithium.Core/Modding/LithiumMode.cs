using Lithium.Core.Minecraft;

namespace Lithium.Core.Modding;

/// <summary>Итог включения режима: что поставлено, что уже было и что поставить не удалось.</summary>
public record LithiumReport(List<string> Installed, List<string> Present, List<string> Failed, bool ModsSkipped);

/// <summary>
/// Режим "Lithium": моды оптимизации, память и сборщик мусора, по желанию — облака и частицы.
/// Память и JVM-аргументы подставляются при запуске и не затирают настройки инстанса,
/// поэтому выключение режима возвращает всё как было.
/// </summary>
public static class LithiumMode
{
    const string Source = "Modrinth";

    // ------------------------------------------------------------------ память и JVM

    /// <summary>Сколько памяти выделять игре: 4 ГБ, а на слабых машинах меньше, чтобы системе осталось своё.</summary>
    public static int RamMb(long totalBytes)
    {
        long gb = totalBytes / (1024 * 1024 * 1024);   // «8 ГБ» система обычно видит как 7,x
        return gb < 4 ? 2048 : gb < 6 ? 3072 : 4096;
    }

    public static int RamMb() => RamMb(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    static readonly Regex Replaced = new(@"^(-Xm[sx]|-XX:[+-]Use\w*GC$|-XX:MaxGCPauseMillis=|-XX:[+-]ZGenerational$)", RegexOptions.Compiled);

    /// <summary>Убирает чужие память и сборщик мусора (два сборщика сразу — Java не запустится) и добавляет свои.</summary>
    public static List<string> JvmArgs(IEnumerable<string> args)
    {
        var res = args.Where(a => !Replaced.IsMatch(a)).ToList();
        res.Add("-XX:+UseG1GC");
        res.Add("-XX:MaxGCPauseMillis=200");
        return res;
    }

    // ------------------------------------------------------------------ включение и выключение

    public static async Task<LithiumReport> Enable(Instance i, ModService mods, bool shaders, bool tuneOptions,
        IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var report = new LithiumReport(new(), new(), new(), i.Loader == LoaderType.Vanilla);
        i.LithiumMode = true;
        if (tuneOptions) TuneOptions(i);
        if (report.ModsSkipped) return report;

        // Свои моды, выключенные вместе с режимом, включаем обратно; для чего не найдётся файл — снова выключим
        foreach (var m in Own(i, mods)) mods.SetEnabled(i, m, true);

        // Embeddium — форк Sodium для Forge; на NeoForge сначала пробуем сам Sodium
        string[] renderers = i.Loader switch
        {
            LoaderType.Forge => new[] { "embeddium" },
            LoaderType.NeoForge => new[] { "sodium", "embeddium" },
            _ => new[] { "sodium" }
        };
        var renderer = await Ensure(renderers, new[] { "sodium", "embeddium", "rubidium", "optifine" });
        await Ensure(new[] { "lithium" }, new[] { "lithium" });
        await Ensure(new[] { "ferrite-core" }, new[] { "ferritecore" });
        if (shaders && renderer == "sodium") await Ensure(new[] { "iris" }, new[] { "iris", "oculus" });
        else if (shaders) report.Failed.Add("iris");
        return report;

        // Возвращает имя того, что в итоге стоит в инстансе, или null
        async Task<string?> Ensure(string[] slugs, string[] sameRole)
        {
            var installed = mods.ListInstalled(i);
            // То, что пользователь поставил сам, не трогаем и второй такой мод не добавляем
            foreach (var name in sameRole)
                if (installed.Any(m => !i.LithiumProjects.Contains(m.ProjectId) && IsMod(m.FileName, name)))
                {
                    report.Present.Add(name);
                    return name;
                }

            foreach (var slug in slugs)
            {
                try
                {
                    var project = await mods.Get(Source).GetProject(slug, ct);
                    ct.ThrowIfCancellationRequested();
                    if (project == null) continue;
                    var before = mods.ListInstalled(i).Select(m => m.FileName).ToHashSet();
                    await mods.Install(i, project, pr, ct);
                    // Запоминаем всё новое (вместе с зависимостями), чтобы выключить ровно это
                    foreach (var m in mods.ListInstalled(i))
                        if (!before.Contains(m.FileName) && m.ProjectId != "" && !i.LithiumProjects.Contains(m.ProjectId))
                            i.LithiumProjects.Add(m.ProjectId);
                    report.Installed.Add(slug);
                    return slug;
                }
                catch (Exception e) when (e is not OperationCanceledException) { Log.Warn($"Режим Lithium, {slug}: {e.Message}"); }
            }
            // Старый файл под другую версию игры уронил бы запуск
            foreach (var m in Own(i, mods).Where(m => sameRole.Any(n => IsMod(m.FileName, n)))) mods.SetEnabled(i, m, false);
            report.Failed.Add(slugs[0]);
            return null;
        }
    }

    public static void Disable(Instance i, ModService mods)
    {
        if (i.Loader != LoaderType.Vanilla)
            foreach (var m in Own(i, mods))
                mods.SetEnabled(i, m, false);
        RestoreOptions(i);
        i.LithiumMode = false;
    }

    static List<InstalledMod> Own(Instance i, ModService mods) =>
        mods.ListInstalled(i).Where(m => i.LithiumProjects.Contains(m.ProjectId)).ToList();

    static bool IsMod(string file, string name) =>
        Regex.IsMatch(file, $@"^{name}([-_](fabric|neoforge|forge|quilt))?([-_+](mc)?\d|\.jar$)", RegexOptions.IgnoreCase);

    // ------------------------------------------------------------------ options.txt

    static string OptionsPath(Instance i) => Path.Combine(i.GameDir, "options.txt");

    static void TuneOptions(Instance i)
    {
        var lines = File.Exists(OptionsPath(i)) ? File.ReadAllLines(OptionsPath(i)).ToList() : new List<string>();

        // До 1.19 значение облаков писалось без кавычек
        var old = Regex.Match(i.McVersion, @"^1\.(\d+)");
        bool quoted = !old.Success || int.Parse(old.Groups[1].Value) >= 19;
        var current = Read(lines, "renderClouds");
        if (current != null) quoted = current.StartsWith('"');
        Set("renderClouds", quoted ? "\"false\"" : "false");
        if (Read(lines, "particles") != "2") Set("particles", "1");   // 2 — минимум, меньше уже некуда
        Write(i, lines);

        void Set(string key, string value)
        {
            var prev = Read(lines, key);
            if (prev == value) return;
            i.LithiumOptions[key] = new[] { prev, value };
            Put(lines, key, value);
        }
    }

    static void RestoreOptions(Instance i)
    {
        if (i.LithiumOptions.Count == 0 || !File.Exists(OptionsPath(i))) { i.LithiumOptions.Clear(); return; }
        var lines = File.ReadAllLines(OptionsPath(i)).ToList();
        foreach (var (key, v) in i.LithiumOptions)
        {
            if (Read(lines, key) != v[1]) continue;   // пользователь поменял сам — оставляем его выбор
            if (v[0] is { } prev) Put(lines, key, prev);
            else lines.RemoveAll(l => l.StartsWith(key + ":", StringComparison.Ordinal));
        }
        Write(i, lines);
        i.LithiumOptions.Clear();
    }

    static string? Read(List<string> lines, string key) =>
        lines.FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.Ordinal))?[(key.Length + 1)..];

    static void Put(List<string> lines, string key, string value)
    {
        int n = lines.FindIndex(l => l.StartsWith(key + ":", StringComparison.Ordinal));
        if (n >= 0) lines[n] = key + ":" + value;
        else lines.Add(key + ":" + value);
    }

    static void Write(Instance i, List<string> lines)
    {
        Directory.CreateDirectory(i.GameDir);
        var tmp = OptionsPath(i) + ".lithium.tmp";
        File.WriteAllLines(tmp, lines);
        File.Move(tmp, OptionsPath(i), true);
    }
}
