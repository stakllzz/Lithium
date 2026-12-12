using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lithium.Core.Skins;

/// <summary>Каталог скинов и плащей на диске для общего сервера: ник → текстуры. Первый, кто загрузил скин или плащ под ником, получает на него права по ключу.</summary>
public sealed class FileSkinDirectory : ISkinDirectory
{
    sealed class Rec
    {
        public string Hash { get; set; } = "";
        public string Variant { get; set; } = "classic";
        public string KeyHash { get; set; } = "";
        public string CapeHash { get; set; } = "";   // в profiles.json, записанном до появления плащей, поля нет — тогда пусто
    }

    readonly string _dir, _texDir, _file;
    readonly int _maxProfiles;
    readonly object _lock = new();
    Dictionary<string, Rec> _byName = new(StringComparer.Ordinal);
    Dictionary<string, string> _uuidToName = new();

    public FileSkinDirectory(string dir, int maxProfiles = 5000)
    {
        _dir = dir; _maxProfiles = maxProfiles;
        _texDir = Path.Combine(dir, "textures");
        _file = Path.Combine(dir, "profiles.json");
        Directory.CreateDirectory(_texDir);
        if (File.Exists(_file))
            _byName = JsonSerializer.Deserialize<Dictionary<string, Rec>>(File.ReadAllText(_file)) ?? new();
        foreach (var n in _byName.Keys) _uuidToName[SkinIds.OfflineUuid(n)] = n;
    }

    public SkinProfile? ByUuid(string uuidNoDash)
    {
        lock (_lock) return _uuidToName.TryGetValue(uuidNoDash, out var n) ? Make(n) : null;
    }

    public SkinProfile? ByName(string name)
    {
        lock (_lock) return _byName.ContainsKey(name) ? Make(name) : null;
    }

    /// <summary>Профиль для игры; null, если у ника нет ни скина, ни плаща (запись остаётся, чтобы ник не перехватили).</summary>
    SkinProfile? Make(string name)
    {
        var r = _byName[name];
        if (r.Hash == "" && r.CapeHash == "") return null;
        return new SkinProfile(SkinIds.OfflineUuid(name), name, r.Hash, r.Variant == "slim" ? SkinVariant.Slim : SkinVariant.Classic,
            r.CapeHash == "" ? null : r.CapeHash);
    }

    public byte[]? Texture(string hash)
    {
        var p = Path.Combine(_texDir, hash + ".png");
        return File.Exists(p) ? File.ReadAllBytes(p) : null;
    }

    static string KeyHashOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    /// <summary>Запись ника для владельца ключа: если ник свободен — создаёт её, если занят — проверяет ключ. Вызывать под _lock.</summary>
    (Rec? Rec, int Status, string Message) Claim(string name, string key, bool create)
    {
        var keyHash = KeyHashOf(key);
        if (_byName.TryGetValue(name, out var rec))
        {
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(rec.KeyHash), Encoding.ASCII.GetBytes(keyHash)))
                return (null, 403, "Этот ник уже занят другим ключом");
            return (rec, 200, "OK");
        }
        if (!create) return (null, 404, "Такого ника нет");
        if (_byName.Count >= _maxProfiles) return (null, 507, "На сервере больше нет места");
        rec = new Rec { KeyHash = keyHash };
        _byName[name] = rec;
        _uuidToName[SkinIds.OfflineUuid(name)] = name;
        return (rec, 200, "OK");
    }

    void Persist()
    {
        File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_byName));
        File.Move(_file + ".tmp", _file, true);
    }

    /// <summary>Удаляет файл текстуры, если на него больше никто не ссылается (ни как на скин, ни как на плащ). Вызывать под _lock.</summary>
    void DropIfUnused(string hash)
    {
        if (hash == "" || _byName.Values.Any(r => r.Hash == hash || r.CapeHash == hash)) return;
        try { File.Delete(Path.Combine(_texDir, hash + ".png")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* старая текстура не критична, останется лишним файлом; Log тут недоступен: файл собирает и сервер скинов */ }
    }

    static (int Status, string Message)? CheckRequest(string name, string key)
    {
        if (!SkinIds.IsValidNick(name)) return (400, "Ник: 3–16 символов, латиница, цифры и «_»");
        if (key.Length < 16 || key.Length > 200) return (403, "Неверный ключ");
        return null;
    }

    public (int Status, string Message) Upload(string name, SkinVariant variant, string key, byte[] png)
    {
        if (CheckRequest(name, key) is { } bad) return bad;
        try { SkinImage.Inspect(png); }
        catch (SkinException e) { return (400, e.Message); }

        var hash = Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant();

        lock (_lock)
        {
            var (rec, status, msg) = Claim(name, key, create: true);
            if (rec == null) return (status, msg);
            var oldHash = rec.Hash;
            File.WriteAllBytes(Path.Combine(_texDir, hash + ".png"), png);
            rec.Hash = hash;
            rec.Variant = variant == SkinVariant.Slim ? "slim" : "classic";
            Persist();
            if (oldHash != hash) DropIfUnused(oldHash);
        }
        return (200, "OK");
    }

    /// <summary>Сохраняет плащ ника. Файлы старых размеров (22×17, 46×22) приводятся к 64×32.</summary>
    public (int Status, string Message) UploadCape(string name, string key, byte[] png)
    {
        if (CheckRequest(name, key) is { } bad) return bad;
        try { png = CapeImage.Normalize(png); }
        catch (SkinException e) { return (400, e.Message); }

        var hash = Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant();

        lock (_lock)
        {
            var (rec, status, msg) = Claim(name, key, create: true);
            if (rec == null) return (status, msg);
            var oldHash = rec.CapeHash;
            File.WriteAllBytes(Path.Combine(_texDir, hash + ".png"), png);
            rec.CapeHash = hash;
            Persist();
            if (oldHash != hash) DropIfUnused(oldHash);
        }
        return (200, "OK");
    }

    /// <summary>Убирает плащ ника (скин остаётся). 404 — ника или плаща нет.</summary>
    public (int Status, string Message) DeleteCape(string name, string key)
    {
        if (CheckRequest(name, key) is { } bad) return bad;
        lock (_lock)
        {
            var (rec, status, msg) = Claim(name, key, create: false);
            if (rec == null) return (status, msg);
            if (rec.CapeHash == "") return (404, "Плаща нет");
            var old = rec.CapeHash;
            rec.CapeHash = "";
            Persist();
            DropIfUnused(old);
        }
        return (200, "OK");
    }
}
