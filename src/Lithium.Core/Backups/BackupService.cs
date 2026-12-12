using System.Globalization;
using System.IO.Compression;

namespace Lithium.Core.Backups;

/// <summary>Что копируем: Worlds — папка saves; Config — настройки; Full — весь инстанс, кроме логов и кеша.</summary>
public enum BackupKind { Worlds, Config, Full }
/// <summary>Откуда копия: Manual — по кнопке, Auto — перед запуском игры, Safety — перед восстановлением.</summary>
public enum BackupTag { Manual, Auto, Safety }

public record BackupInfo(string Path, BackupKind Kind, BackupTag Tag, DateTime Created, long Size)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Резервные копии инстансов: zip-архивы в папке данных лаунчера (backups/&lt;id инстанса&gt;/), вне самого инстанса,
/// чтобы удаление инстанса или сбой в игре не унесли и копии. Имя файла хранит всё нужное: время, тип и происхождение.
/// Перед восстановлением всегда делается страховочная копия того, что будет заменено.
/// </summary>
public class BackupService(string? root = null)
{
    const long MaxRestoreBytes = 64L * 1024 * 1024 * 1024;
    const string Stamp = "yyyyMMdd-HHmmss";

    readonly string _root = root ?? Path.Combine(AppPaths.Root, "backups");

    static readonly string[] ConfigDirs = { "config", "defaultconfigs" };
    static readonly string[] ConfigFiles = { "options.txt", "optionsof.txt", "optionsshaders.txt", "servers.dat", "lithium-mods.json" };
    static readonly HashSet<string> FullSkipDirs = new(StringComparer.OrdinalIgnoreCase) { "logs", "crash-reports", ".mixin.out", ".fabric", ".cache", "debug" };

    public string DirFor(Instance i) => Path.Combine(_root, i.Id);

    // ------------------------------------------------------------------ что копировать

    static EnumerationOptions Walk => new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    /// <summary>Файлы для копии: полный путь и путь внутри архива (с «/»).</summary>
    public static List<(string Full, string Rel)> Select(string gameDir, BackupKind kind)
    {
        var res = new List<(string, string)>();
        void AddDir(string dir, Func<string, bool>? skip = null)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, "*", Walk))
            {
                var rel = Path.GetRelativePath(gameDir, f).Replace('\\', '/');
                if (Path.GetFileName(f).Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;   // замок мира: игра держит его открытым
                if (skip?.Invoke(rel) == true) continue;
                res.Add((f, rel));
            }
        }

        switch (kind)
        {
            case BackupKind.Worlds:
                AddDir(Path.Combine(gameDir, "saves"));
                break;
            case BackupKind.Config:
                foreach (var d in ConfigDirs) AddDir(Path.Combine(gameDir, d));
                foreach (var f in ConfigFiles)
                    if (File.Exists(Path.Combine(gameDir, f))) res.Add((Path.Combine(gameDir, f), f));
                break;
            default:
                AddDir(gameDir, rel => FullSkipDirs.Contains(rel.Split('/')[0]) || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
                break;
        }
        return res;
    }

    static string NothingToCopy(BackupKind k) => k switch
    {
        BackupKind.Worlds => "В инстансе нет миров: папка saves пуста или ещё не создана.",
        BackupKind.Config => "В инстансе нет настроек для копирования.",
        _ => "В инстансе нет файлов для копирования."
    };

    // ------------------------------------------------------------------ создание

    public Task<BackupInfo> Create(Instance inst, BackupKind kind, BackupTag tag, IProgress<ProgressInfo>? pr = null, CancellationToken ct = default) =>
        Task.Run(() => CreateCore(inst, kind, tag, pr, ct), ct);

    BackupInfo CreateCore(Instance inst, BackupKind kind, BackupTag tag, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var files = Select(inst.GameDir, kind);
        if (files.Count == 0) throw new InvalidOperationException(NothingToCopy(kind));

        var dir = DirFor(inst);
        Directory.CreateDirectory(dir);
        var baseName = $"{DateTime.Now.ToString(Stamp, CultureInfo.InvariantCulture)}_{kind.ToString().ToLowerInvariant()}_{tag.ToString().ToLowerInvariant()}";
        var path = Path.Combine(dir, baseName + ".zip");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"{baseName}-{n}.zip");   // две копии в одну секунду
        var part = path + ".part";

        long total = files.Sum(f => new FileInfo(f.Full).Length), done = 0;
        int copied = 0, skipped = 0, lastPct = -1;
        try
        {
            using (var fs = File.Create(part))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var buf = new byte[81920];
                foreach (var (full, rel) in files)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        // Игра может держать файлы открытыми, поэтому читаем с общим доступом
                        using var src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var entry = zip.CreateEntry(rel, CompressionLevel.Fastest);
                        entry.LastWriteTime = File.GetLastWriteTime(full);
                        using var dst = entry.Open();
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            dst.Write(buf, 0, n);
                            done += n;
                            int pct = total == 0 ? 100 : (int)(100 * done / total);
                            if (pct != lastPct) { lastPct = pct; pr?.Report(new ProgressInfo($"Резервная копия: {pct}%", pct / 100.0)); }
                        }
                        copied++;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // Файл недоступен (занят или удалён во время копирования): пропускаем, но помним
                        skipped++;
                        Log.Warn($"Резервная копия: пропущен {rel}: {e.Message}");
                    }
                }
            }
            if (copied == 0) throw new IOException("Ни один файл не удалось прочитать: возможно, они заняты другой программой.");
            File.Move(part, path);
        }
        catch
        {
            try { File.Delete(part); } catch { /* временный файл не критичен */ }
            throw;
        }

        if (skipped > 0) Log.Warn($"Резервная копия {Path.GetFileName(path)}: пропущено файлов: {skipped}");
        Log.Info($"Резервная копия создана: {Path.GetFileName(path)} ({copied} файлов, {new FileInfo(path).Length / 1024} КБ)");
        return new BackupInfo(path, kind, tag, DateTime.Now, new FileInfo(path).Length);
    }

    // ------------------------------------------------------------------ список и удаление

    public List<BackupInfo> List(Instance inst)
    {
        var dir = DirFor(inst);
        var res = new List<BackupInfo>();
        if (!Directory.Exists(dir)) return res;
        foreach (var f in Directory.EnumerateFiles(dir, "*.zip"))
            if (TryParse(f, out var info)) res.Add(info);
        return res.OrderByDescending(b => b.Created).ThenByDescending(b => b.FileName).ToList();
    }

    static bool TryParse(string path, out BackupInfo info)
    {
        info = null!;
        // 20261209-153000_worlds_auto[-2].zip
        var name = Path.GetFileNameWithoutExtension(path);
        var parts = name.Split('_');
        if (parts.Length != 3) return false;
        var tagPart = parts[2];
        int dash = tagPart.IndexOf('-');
        if (dash > 0) tagPart = tagPart[..dash];
        if (!DateTime.TryParseExact(parts[0], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var created)) return false;
        if (!Enum.TryParse<BackupKind>(parts[1], true, out var kind) || !Enum.TryParse<BackupTag>(tagPart, true, out var tag)) return false;
        info = new BackupInfo(path, kind, tag, created, new FileInfo(path).Length);
        return true;
    }

    public void Delete(BackupInfo b)
    {
        if (File.Exists(b.Path)) File.Delete(b.Path);
        var dir = Path.GetDirectoryName(b.Path)!;
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { /* пустая папка не мешает */ }
    }

    /// <summary>Оставляет только последние keep копий с этим происхождением; возвращает, сколько удалено.</summary>
    public int Prune(Instance inst, BackupTag tag, int keep)
    {
        int removed = 0;
        foreach (var b in List(inst).Where(b => b.Tag == tag).Skip(Math.Max(0, keep)))
        {
            try { Delete(b); removed++; }
            catch (Exception e) { Log.Warn($"Не удалось удалить старую копию {b.FileName}: {e.Message}"); }
        }
        return removed;
    }

    // ------------------------------------------------------------------ восстановление

    /// <summary>
    /// Восстанавливает копию. Сначала проверяется весь архив (пути, размер), потом делается страховочная копия
    /// текущего состояния и только затем файлы заменяются; для копий миров каждый восстанавливаемый мир заменяется целиком.
    /// </summary>
    public async Task<int> Restore(Instance inst, BackupInfo b, IProgress<ProgressInfo>? pr = null, CancellationToken ct = default)
    {
        var plan = await Task.Run(() => Validate(inst, b), ct);   // ошибки в архиве — до любых изменений на диске

        try { await Create(inst, b.Kind, BackupTag.Safety, pr, ct); }
        catch (InvalidOperationException) { /* заменять нечего — страховка не нужна */ }

        var n = await Task.Run(() => RestoreCore(inst, b, plan, pr, ct), ct);
        Prune(inst, BackupTag.Safety, 5);
        return n;
    }

    sealed record Plan(List<(string Entry, string Dest)> Files, long Bytes, List<string> Worlds);

    Plan Validate(Instance inst, BackupInfo b)
    {
        var baseFull = Path.GetFullPath(inst.GameDir);
        var files = new List<(string, string)>();
        var worlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;

        using var zip = ZipFile.OpenRead(b.Path);
        foreach (var e in zip.Entries)
        {
            var name = e.FullName.Replace('\\', '/');
            if (name.EndsWith('/') || e.Name.Length == 0) continue;
            var dest = SafePath(baseFull, name);
            bytes += e.Length;
            if (bytes > MaxRestoreBytes) throw new InvalidDataException("Слишком большой объём данных в копии (больше 64 ГБ).");
            files.Add((e.FullName, dest));
            var seg = name.Split('/');
            if (b.Kind == BackupKind.Worlds && seg.Length > 2 && seg[0].Equals("saves", StringComparison.OrdinalIgnoreCase)) worlds.Add(seg[1]);
        }
        if (files.Count == 0) throw new InvalidDataException("Копия пуста.");
        return new Plan(files, bytes, worlds.ToList());
    }

    int RestoreCore(Instance inst, BackupInfo b, Plan plan, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var baseFull = Path.GetFullPath(inst.GameDir);

        // Копия мира заменяет мир целиком: иначе удалённые с тех пор файлы остались бы «хвостом» из новой версии
        foreach (var w in plan.Worlds)
        {
            var dir = SafePath(baseFull, "saves/" + w);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        using var zip = ZipFile.OpenRead(b.Path);
        long done = 0; int lastPct = -1, count = 0;
        foreach (var (entryName, dest) in plan.Files)
        {
            ct.ThrowIfCancellationRequested();
            var e = zip.GetEntry(entryName)!;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, true);
            count++;
            done += e.Length;
            int pct = plan.Bytes == 0 ? 100 : (int)(100 * done / plan.Bytes);
            if (pct != lastPct) { lastPct = pct; pr?.Report(new ProgressInfo($"Восстановление: {pct}%", pct / 100.0)); }
        }
        Log.Info($"Копия {b.FileName} восстановлена: {count} файлов");
        return count;
    }

    /// <summary>Путь внутри папки инстанса; выход за её пределы (.., абсолютные пути) запрещён.</summary>
    static string SafePath(string baseFull, string rel)
    {
        var full = Path.GetFullPath(Path.Combine(baseFull, rel));
        var prefix = baseFull.EndsWith(Path.DirectorySeparatorChar) ? baseFull : baseFull + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Копия содержит недопустимый путь: {rel}");
        return full;
    }
}
