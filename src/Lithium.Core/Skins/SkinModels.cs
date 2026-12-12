using System.Security.Cryptography;
using System.Text;

namespace Lithium.Core.Skins;

/// <summary>Тип модели игрока: обычные руки (4 px, Steve) или тонкие (3 px, Alex).</summary>
public enum SkinVariant { Classic, Slim }

public class SkinException(string message) : Exception(message);

/// <summary>Изображение в формате RGBA, 8 бит на канал, без предумножения альфы.</summary>
public sealed class RawImage(int width, int height, byte[] rgba)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Rgba { get; } = rgba;
}

/// <summary>Текстура, готовая к показу на 3D-модели. Cape — плащ (подготовленный CapeImage.PrepareForRender) или null.</summary>
public sealed record SkinTexture(RawImage Image, bool Slim, RawImage? Cape = null);

/// <summary>Профиль, который сервер скинов отдаёт игре. Пустой Hash — своего скина нет; пустой или null CapeHash — нет плаща.</summary>
public sealed record SkinProfile(string Uuid, string Name, string Hash, SkinVariant Variant, string? CapeHash = null);

/// <summary>Источник данных для сервера скинов: локальная библиотека лаунчера или каталог на диске.</summary>
public interface ISkinDirectory
{
    SkinProfile? ByUuid(string uuidNoDash);
    SkinProfile? ByName(string name);
    /// <summary>PNG по хешу: и скин, и плащ (хеш — SHA-256 файла, поэтому имена не пересекаются).</summary>
    byte[]? Texture(string hash);
}

public static class SkinIds
{
    /// <summary>UUID офлайн-игрока — ровно тот же, что считает Minecraft (MD5 от «OfflinePlayer:ник», версия 3).</summary>
    public static string OfflineUuid(string name)
    {
        var b = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        b[6] = (byte)((b[6] & 0x0f) | 0x30);
        b[8] = (byte)((b[8] & 0x3f) | 0x80);
        return Convert.ToHexString(b).ToLowerInvariant();
    }

    public static string NormalizeUuid(string s) => s.Replace("-", "").ToLowerInvariant();

    public static bool IsValidNick(string s) =>
        s.Length is >= 3 and <= 16 && s.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_');
}
