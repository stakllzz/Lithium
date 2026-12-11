using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lithium.Core.Skins;

/// <summary>Каталог скинов на диске для общего сервера: ник → текстура. Первый, кто загрузил скин под ником, получает на него права по ключу.</summary>
public sealed class FileSkinDirectory : ISkinDirectory
{
    sealed class Rec
    {
        public string Hash { get; set; } = "";
        public string Variant { get; set; } = "classic";
        public string KeyHash { get; set; } = "";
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

    SkinProfile Make(string name)
    {
        var r = _byName[name];
        return new SkinProfile(SkinIds.OfflineUuid(name), name, r.Hash, r.Variant == "slim" ? SkinVariant.Slim : SkinVariant.Classic);
    }

    public byte[]? Texture(string hash)
    {
        var p = Path.Combine(_texDir, hash + ".png");
        return File.Exists(p) ? File.ReadAllBytes(p) : null;
    }

    public (int Status, string Message) Upload(string name, SkinVariant variant, string key, byte[] png)
    {
        if (!SkinIds.IsValidNick(name)) return (400, "Ник: 3–16 символов, латиница, цифры и «_»");
        if (key.Length < 16 || key.Length > 200) return (403, "Неверный ключ");
        try { SkinImage.Inspect(png); }
        catch (SkinException e) { return (400, e.Message); }

        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant();

        lock (_lock)
        {
            if (_byName.TryGetValue(name, out var rec))
            {
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(rec.KeyHash), Encoding.ASCII.GetBytes(keyHash)))
                    return (403, "Этот ник уже занят другим ключом");
            }
            else
            {
                if (_byName.Count >= _maxProfiles) return (507, "На сервере больше нет места");
                rec = new Rec { KeyHash = keyHash };
                _byName[name] = rec;
                _uuidToName[SkinIds.OfflineUuid(name)] = name;
            }
            var oldHash = rec.Hash;
            File.WriteAllBytes(Path.Combine(_texDir, hash + ".png"), png);
            rec.Hash = hash;
            rec.Variant = variant == SkinVariant.Slim ? "slim" : "classic";
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_byName));
            File.Move(_file + ".tmp", _file, true);
            if (oldHash != "" && oldHash != hash && !_byName.Values.Any(r => r.Hash == oldHash))
                try { File.Delete(Path.Combine(_texDir, oldHash + ".png")); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* старая текстура не критична, останется лишним файлом; Log тут недоступен: файл собирает и сервер скинов */ }
        }
        return (200, "OK");
    }
}
