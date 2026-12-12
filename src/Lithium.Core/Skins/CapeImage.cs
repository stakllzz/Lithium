namespace Lithium.Core.Skins;

/// <summary>
/// Текстура плаща. Игра ждёт PNG 64×32 (или кратный размер, например 128×64): плащ занимает левый верхний угол 22×17,
/// остальное — место под элитры. Сам плащ — коробка 10×16×1: снаружи область (1,1)–(11,17), изнутри (12,1)–(22,17).
/// Старые форматы 22×17 и 46×22 (OptiFine) приводятся к 64×32 — по тем же координатам, поэтому ничего не смещается.
/// </summary>
public static class CapeImage
{
    public const int MaxFileBytes = SkinImage.MaxFileBytes;

    /// <summary>Пиксели с альфой ниже этого порога игра отбрасывает (шейдер entity_solid: alpha &lt; 0,1).</summary>
    const int AlphaCut = 26;

    static bool IsLegacy(int w, int h) => (w == 22 && h == 17) || (w == 46 && h == 22);

    /// <summary>Проверяет, что это PNG допустимого для плаща размера, и возвращает его размеры.</summary>
    public static (int W, int H) Inspect(byte[] png)
    {
        var (w, h) = SkinImage.ReadHeader(png);
        bool standard = w >= 64 && w <= 1024 && w % 64 == 0 && h * 2 == w;
        if (!standard && !IsLegacy(w, h))
            throw new SkinException($"Размер {w}×{h} не подходит для плаща: нужна текстура 64×32 (можно кратный размер, например 128×64) " +
                                    "или старые 22×17 и 46×22.");
        return (w, h);
    }

    /// <summary>Читает плащ в канонический вид: PNG старых размеров дополняется прозрачным полем до 64×32.</summary>
    public static RawImage Decode(byte[] png)
    {
        var (w, h) = Inspect(png);
        var img = SkinImage.DecodePng(png, w, h);
        if (!IsLegacy(w, h)) return img;

        var px = new byte[64 * 32 * 4];
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(img.Rgba, y * w * 4, px, y * 64 * 4, w * 4);
        return new RawImage(64, 32, px);
    }

    /// <summary>Проверяет файл и возвращает PNG для хранения: исходный, а для старых размеров — переписанный в 64×32.</summary>
    public static byte[] Normalize(byte[] png)
    {
        var (w, h) = Inspect(png);
        if (!IsLegacy(w, h))
        {
            SkinImage.DecodePng(png, w, h);   // заодно убеждаемся, что файл читается целиком
            return png;
        }
        return PngWriter.Encode(Decode(png));
    }

    /// <summary>Как это делает игра: полупрозрачные пиксели плаща отбрасываются, остальные рисуются без прозрачности.</summary>
    public static RawImage PrepareForRender(RawImage cape)
    {
        var px = (byte[])cape.Rgba.Clone();
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] < AlphaCut) { px[i] = px[i + 1] = px[i + 2] = px[i + 3] = 0; }
            else px[i + 3] = 255;
        }
        return new RawImage(cape.Width, cape.Height, px);
    }

    /// <summary>Внешняя сторона плаща для значка в списке: BGRA с предумноженной альфой, размер (10·scale)×(16·scale).</summary>
    public static byte[] RenderFront(RawImage cape, int scale)
    {
        int n = 10 * scale, m = 16 * scale, k = cape.Width / 64;
        var o = new byte[n * m * 4];
        for (int y = 0; y < m; y++)
            for (int x = 0; x < n; x++)
            {
                int tx = (1 + x * 10 / n) * k, ty = (1 + y * 16 / m) * k;
                int i = (ty * cape.Width + tx) * 4, d = (y * n + x) * 4;
                int a = cape.Rgba[i + 3];
                o[d] = (byte)(cape.Rgba[i + 2] * a / 255);
                o[d + 1] = (byte)(cape.Rgba[i + 1] * a / 255);
                o[d + 2] = (byte)(cape.Rgba[i] * a / 255);
                o[d + 3] = (byte)a;
            }
        return o;
    }
}
