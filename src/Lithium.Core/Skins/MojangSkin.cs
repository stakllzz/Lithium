namespace Lithium.Core.Skins;

/// <summary>
/// Скин аккаунта Microsoft для показа в лаунчере: профиль берётся у sessionserver.mojang.com,
/// PNG — только с textures.minecraft.net. Результат кешируется на диске, чтобы не упираться в лимиты Mojang
/// и показывать скин без сети.
/// </summary>
public static class MojangSkin
{
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);
    static string Dir => Path.Combine(AppPaths.Cache, "skins");
    static string PngPath(string uuid) => Path.Combine(Dir, uuid + ".png");
    static string MetaPath(string uuid) => Path.Combine(Dir, uuid + ".json");

    class Meta { public bool Slim { get; set; } public DateTime Fetched { get; set; } }

    static string? Clean(string uuid)
    {
        var u = SkinIds.NormalizeUuid(uuid ?? "");
        return u.Length == 32 && u.All(Uri.IsHexDigit) ? u : null;
    }

    /// <summary>Скин из кеша на диске или null, если его там нет.</summary>
    public static SkinTexture? FromCache(string uuid)
    {
        if (Clean(uuid) is not { } id) return null;
        try
        {
            if (!File.Exists(PngPath(id))) return null;
            var meta = JsonStore.Load<Meta>(MetaPath(id));
            return new SkinTexture(SkinImage.PrepareForRender(SkinImage.Decode(File.ReadAllBytes(PngPath(id)))), meta.Slim);
        }
        catch (Exception e) { Log.Warn("Кеш скина повреждён: " + e.Message); return null; }
    }

    /// <summary>Скачивает актуальный скин. null — у аккаунта нет своего скина (будет стандартный) или адрес не доверенный.</summary>
    public static async Task<SkinTexture?> Fetch(string uuid, CancellationToken ct)
    {
        if (Clean(uuid) is not { } id) return null;

        if (File.Exists(MetaPath(id)) && DateTime.UtcNow - JsonStore.Load<Meta>(MetaPath(id)).Fetched < Fresh)
            return FromCache(id);

        var body = await Http.GetString($"https://sessionserver.mojang.com/session/minecraft/profile/{id}", ct);
        if (string.IsNullOrWhiteSpace(body)) return null;

        var props = JsonNode.Parse(body)?["properties"]?.AsArray();
        var value = props?.FirstOrDefault(p => p?["name"]?.GetValue<string>() == "textures")?["value"]?.GetValue<string>();
        if (value == null) return null;

        var skin = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(value)))?["textures"]?["SKIN"];
        var url = skin?["url"]?.GetValue<string>();
        if (url == null) return null;
        bool slim = skin?["metadata"]?["model"]?.GetValue<string>() == "slim";

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("textures.minecraft.net", StringComparison.OrdinalIgnoreCase)) return null;

        using var resp = await Http.Client.GetAsync(uri, ct);
        resp.EnsureSuccessStatusCode();
        var png = await resp.Content.ReadAsByteArrayAsync(ct);
        if (png.Length > SkinImage.MaxFileBytes) return null;
        var raw = SkinImage.Decode(png);   // заодно проверяет, что это корректный скин

        Directory.CreateDirectory(Dir);
        await File.WriteAllBytesAsync(PngPath(id), png, ct);
        JsonStore.Save(MetaPath(id), new Meta { Slim = slim, Fetched = DateTime.UtcNow });
        return new SkinTexture(SkinImage.PrepareForRender(raw), slim);
    }
}
