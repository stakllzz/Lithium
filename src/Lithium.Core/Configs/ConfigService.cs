using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Lithium.Core.Configs;

public record ConfigFile(string Rel, string FullPath, long Size, DateTime Modified);

/// <summary>Открытый для правки файл. Text хранится с «\n»; перенос строк и BOM запоминаются, чтобы при сохранении вернуть их как были.</summary>
public sealed class ConfigDocument
{
    public string Rel { get; init; } = "";
    public string FullPath { get; init; } = "";
    public string Text { get; init; } = "";
    public bool Bom { get; init; }
    public bool Crlf { get; init; }
    public long Size { get; init; }
    public DateTime ModifiedUtc { get; init; }
}

/// <summary>Файл изменился на диске после того, как его открыли в редакторе (например, игрой или модом).</summary>
public class ConfigConflictException(string message) : IOException(message);

/// <summary>Результат проверки синтаксиса. Supported=false — для этого типа файлов проверка не делается.</summary>
public record ConfigCheck(bool Supported, bool Ok, string Message, int Line = 0, int Column = 0);

/// <summary>
/// Правка конфигов инстанса: список файлов, чтение с проверкой кодировки, безопасное сохранение с историей версий,
/// проверка JSON и XML. Редактор не ломает файл молча: бинарные файлы, не-UTF-8 и файлы больше 2 МБ не открываются,
/// а перед каждой записью прежняя версия сохраняется (последние 10).
/// </summary>
public class ConfigService(string? historyRoot = null)
{
    public const long MaxBytes = 2 * 1024 * 1024;
    const int KeepVersions = 10;
    const string HistoryStamp = "yyyyMMdd-HHmmss-fff";

    readonly string _history = historyRoot ?? Path.Combine(AppPaths.Root, "config-history");

    static readonly HashSet<string> Editable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".toml", ".json", ".json5", ".cfg", ".conf", ".config", ".properties", ".txt", ".yml", ".yaml", ".ini",
        ".xml", ".snbt", ".mcmeta", ".lang", ".hocon", ".js", ".zs", ".csv"
    };
    static readonly string[] RootFiles = { "options.txt", "optionsof.txt", "optionsshaders.txt" };

    // ------------------------------------------------------------------ список

    public static List<ConfigFile> List(string gameDir)
    {
        var res = new List<ConfigFile>();
        void Add(string full)
        {
            try
            {
                var fi = new FileInfo(full);
                res.Add(new ConfigFile(Path.GetRelativePath(gameDir, full).Replace('\\', '/'), full, fi.Length, fi.LastWriteTime));
            }
            catch (IOException) { /* файл исчез во время просмотра */ }
        }

        var cfg = Path.Combine(gameDir, "config");
        if (Directory.Exists(cfg))
            foreach (var f in Directory.EnumerateFiles(cfg, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (Editable.Contains(Path.GetExtension(f))) Add(f);
        foreach (var name in RootFiles)
            if (File.Exists(Path.Combine(gameDir, name))) Add(Path.Combine(gameDir, name));
        return res.OrderBy(f => f.Rel, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ------------------------------------------------------------------ чтение

    public static ConfigDocument Read(string gameDir, string rel)
    {
        var full = SafePath(gameDir, rel);
        var fi = new FileInfo(full);
        if (!fi.Exists) throw new FileNotFoundException($"Файл не найден: {rel}");
        if (fi.Length > MaxBytes) throw new InvalidDataException("Файл слишком большой для редактора (больше 2 МБ).");

        byte[] bytes;
        using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
        }
        if (Array.IndexOf(bytes, (byte)0) >= 0) throw new InvalidDataException("Это не текстовый файл: редактирование отключено, чтобы его не испортить.");

        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)); }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("Файл не в кодировке UTF-8: редактирование отключено, чтобы не испортить символы. Откройте его во внешнем редакторе.");
        }

        int crlf = CountOf(text, "\r\n");
        int lf = CountOf(text, "\n") - crlf;
        return new ConfigDocument
        {
            Rel = rel, FullPath = full, Text = text.Replace("\r\n", "\n"), Bom = bom, Crlf = crlf > lf,
            Size = fi.Length, ModifiedUtc = fi.LastWriteTimeUtc
        };
    }

    static int CountOf(string s, string what)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(what, i, StringComparison.Ordinal)) >= 0) { n++; i += what.Length; }
        return n;
    }

    // ------------------------------------------------------------------ сохранение

    /// <summary>
    /// Записывает файл. Если он изменился на диске после открытия, бросает ConfigConflictException (кроме force).
    /// Прежняя версия кладётся в историю. Возвращает документ в новом состоянии.
    /// </summary>
    public ConfigDocument Save(ConfigDocument doc, string newText, bool force = false)
    {
        var fi = new FileInfo(doc.FullPath);
        if (!force && fi.Exists && (fi.LastWriteTimeUtc != doc.ModifiedUtc || fi.Length != doc.Size))
            throw new ConfigConflictException("Файл изменился на диске после открытия (возможно, игрой или модом).");

        var bytes = Encode(doc, newText);
        if (fi.Exists)
        {
            var current = File.ReadAllBytes(doc.FullPath);
            if (current.AsSpan().SequenceEqual(bytes)) return Reopen(doc);   // ничего не изменилось
            Remember(doc.FullPath, current);
        }

        var tmp = doc.FullPath + ".lithium-tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, doc.FullPath, true);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* временный файл не критичен */ } }
        return Reopen(doc);
    }

    static byte[] Encode(ConfigDocument doc, string text)
    {
        text = text.Replace("\r\n", "\n");
        if (doc.Crlf) text = text.Replace("\n", "\r\n");
        var body = new UTF8Encoding(false).GetBytes(text);
        if (!doc.Bom) return body;
        var res = new byte[body.Length + 3];
        res[0] = 0xEF; res[1] = 0xBB; res[2] = 0xBF;
        body.CopyTo(res, 3);
        return res;
    }

    ConfigDocument Reopen(ConfigDocument d)
    {
        var fi = new FileInfo(d.FullPath);
        var re = Read(Path.GetDirectoryName(d.FullPath)!, Path.GetFileName(d.FullPath));   // для проверки кодировки и актуального состояния
        return new ConfigDocument
        {
            Rel = d.Rel, FullPath = d.FullPath, Text = re.Text, Bom = re.Bom, Crlf = re.Crlf, Size = fi.Length, ModifiedUtc = fi.LastWriteTimeUtc
        };
    }

    // ------------------------------------------------------------------ история версий

    string HistoryDir(string fullPath)
    {
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(fullPath.ToLowerInvariant())))[..10];
        return Path.Combine(_history, key + "_" + Path.GetFileName(fullPath));
    }

    void Remember(string fullPath, byte[] content)
    {
        var dir = HistoryDir(fullPath);
        Directory.CreateDirectory(dir);
        // Имя — время с миллисекундами; при совпадении сдвигаем на миллисекунду, чтобы порядок по имени остался хронологическим
        var t = DateTime.Now;
        string path;
        while (File.Exists(path = Path.Combine(dir, t.ToString(HistoryStamp, CultureInfo.InvariantCulture) + ".bak"))) t = t.AddMilliseconds(1);
        File.WriteAllBytes(path, content);
        foreach (var old in Directory.EnumerateFiles(dir, "*.bak").OrderByDescending(f => f, StringComparer.Ordinal).Skip(KeepVersions))
        {
            try { File.Delete(old); } catch { /* старая версия не критична */ }
        }
    }

    /// <summary>Сохранённые прежние версии файла, новые первыми.</summary>
    public List<(DateTime When, string Path)> History(ConfigDocument doc)
    {
        var dir = HistoryDir(doc.FullPath);
        if (!Directory.Exists(dir)) return new();
        return Directory.EnumerateFiles(dir, "*.bak").OrderByDescending(f => f, StringComparer.Ordinal)
            .Select(f => (DateTime.TryParseExact(System.IO.Path.GetFileNameWithoutExtension(f), HistoryStamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : File.GetLastWriteTime(f), f))
            .ToList();
    }

    /// <summary>
    /// Возвращает предыдущую версию файла. Текущая при этом тоже уходит в историю, поэтому повторный откат вернёт её обратно.
    /// </summary>
    public ConfigDocument RevertToPrevious(ConfigDocument doc)
    {
        var prev = History(doc).FirstOrDefault();
        if (prev.Path == null) throw new InvalidOperationException("Прежних версий этого файла нет: они появляются после первого сохранения из лаунчера.");
        var old = File.ReadAllBytes(prev.Path);
        if (File.Exists(doc.FullPath)) Remember(doc.FullPath, File.ReadAllBytes(doc.FullPath));
        File.WriteAllBytes(doc.FullPath, old);
        File.Delete(prev.Path);   // использованная версия становится текущей, а не лежит в истории дублем
        return Reopen(doc);
    }

    // ------------------------------------------------------------------ проверка синтаксиса

    public static ConfigCheck Validate(string rel, string text)
    {
        var ext = Path.GetExtension(rel).ToLowerInvariant();
        try
        {
            if (ext is ".json" or ".mcmeta")
            {
                // Конфиги модов часто содержат комментарии и «лишние» запятые — строгий JSON ругался бы зря
                using var _ = System.Text.Json.JsonDocument.Parse(text, new System.Text.Json.JsonDocumentOptions
                {
                    CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true
                });
                return new ConfigCheck(true, true, "JSON корректен");
            }
            if (ext == ".xml")
            {
                var doc = new XmlDocument { XmlResolver = null };
                doc.LoadXml(text);
                return new ConfigCheck(true, true, "XML корректен");
            }
        }
        catch (System.Text.Json.JsonException e)
        {
            int line = (int)(e.LineNumber ?? 0) + 1, col = (int)(e.BytePositionInLine ?? 0) + 1;
            return new ConfigCheck(true, false, $"Ошибка JSON: строка {line}, позиция {col}", line, col);
        }
        catch (XmlException e)
        {
            return new ConfigCheck(true, false, $"Ошибка XML: строка {e.LineNumber}, позиция {e.LinePosition}", e.LineNumber, e.LinePosition);
        }
        return new ConfigCheck(false, true, "");
    }

    static string SafePath(string gameDir, string rel)
    {
        var baseFull = Path.GetFullPath(gameDir);
        var full = Path.GetFullPath(Path.Combine(baseFull, rel));
        var prefix = baseFull.EndsWith(Path.DirectorySeparatorChar) ? baseFull : baseFull + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Недопустимый путь файла.");
        return full;
    }
}
