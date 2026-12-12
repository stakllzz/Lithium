using System.IO.Compression;
using System.Text;

namespace Lithium.Core.Skins;

/// <summary>Чтение PNG без сторонних библиотек, проверка размеров и приведение старых скинов (64×32) к новому формату.</summary>
public static class SkinImage
{
    public const int MaxFileBytes = 512 * 1024;
    static readonly byte[] Sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    static int ReadInt(byte[] b, int p) => (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];

    /// <summary>Быстрая проверка: это PNG допустимого для скина размера. Возвращает ширину и высоту.</summary>
    public static (int W, int H) Inspect(byte[] png)
    {
        var (w, h) = ReadHeader(png);
        if (w < 64 || w > 1024 || w % 64 != 0 || !(h == w || h * 2 == w))
            throw new SkinException($"Размер {w}×{h} не подходит: нужна текстура 64×64 или 64×32 (можно кратный размер, например 128×128).");
        return (w, h);
    }

    // ---------------------------------------------------------------- декодер PNG

    public static RawImage Decode(byte[] png)
    {
        var (w, h) = Inspect(png);
        return DecodePng(png, w, h);
    }

    /// <summary>Заголовок PNG: сигнатура, размер файла и размеры без проверки на «скиновость» (её делают Inspect и CapeImage.Inspect).</summary>
    internal static (int W, int H) ReadHeader(byte[] png)
    {
        if (png.Length > MaxFileBytes)
            throw new SkinException($"Файл слишком большой — не больше {MaxFileBytes / 1024} КБ.");
        if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(Sig) || Encoding.ASCII.GetString(png, 12, 4) != "IHDR")
            throw new SkinException("Это не PNG-изображение.");
        return (ReadInt(png, 16), ReadInt(png, 20));
    }

    /// <summary>Декодирует PNG с уже проверенными размерами (w×h из его заголовка).</summary>
    internal static RawImage DecodePng(byte[] png, int w, int h)
    {
        int depth = 0, ctype = 0, interlace = 0, pos = 8;
        byte[]? plte = null, trns = null;
        using var idat = new MemoryStream();
        while (pos + 12 <= png.Length)
        {
            int len = ReadInt(png, pos), data = pos + 8;
            if (len < 0 || (long)data + len + 4 > png.Length) throw new SkinException("Файл PNG повреждён.");
            var type = Encoding.ASCII.GetString(png, pos + 4, 4);
            switch (type)
            {
                case "IHDR": depth = png[data + 8]; ctype = png[data + 9]; interlace = png[data + 12]; break;
                case "PLTE": plte = png.AsSpan(data, len).ToArray(); break;
                case "tRNS": trns = png.AsSpan(data, len).ToArray(); break;
                case "IDAT": idat.Write(png, data, len); break;
            }
            if (type == "IEND") break;
            pos = data + len + 4;
        }
        if (interlace != 0) throw new SkinException("Чересстрочный PNG не поддерживается — пересохраните файл без interlace.");

        int channels = ctype switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new SkinException("Неподдерживаемый тип PNG.") };
        bool okDepth = ctype switch
        {
            0 => depth is 1 or 2 or 4 or 8 or 16,
            3 => depth is 1 or 2 or 4 or 8,
            _ => depth is 8 or 16
        };
        if (!okDepth) throw new SkinException("Неподдерживаемая глубина цвета PNG.");
        if (ctype == 3 && plte == null) throw new SkinException("В PNG нет палитры.");

        int bpp = channels * depth, rowBytes = (w * bpp + 7) / 8, bpb = Math.Max(1, bpp / 8), stride = rowBytes + 1;
        var raw = new byte[stride * h];
        idat.Position = 0;
        try
        {
            using var z = new ZLibStream(idat, CompressionMode.Decompress);
            int got = 0;
            while (got < raw.Length)
            {
                int n = z.Read(raw, got, raw.Length - got);
                if (n <= 0) break;
                got += n;
            }
            if (got < raw.Length) throw new SkinException("Файл PNG повреждён (не хватает данных).");
        }
        catch (InvalidDataException) { throw new SkinException("Файл PNG повреждён."); }

        for (int y = 0; y < h; y++)   // обратная фильтрация строк
        {
            int row = y * stride + 1, prev = row - stride;
            int ft = raw[row - 1];
            for (int i = 0; i < rowBytes; i++)
            {
                int a = i >= bpb ? raw[row + i - bpb] : 0;
                int b = y > 0 ? raw[prev + i] : 0;
                int c = y > 0 && i >= bpb ? raw[prev + i - bpb] : 0;
                int x = raw[row + i];
                x = ft switch
                {
                    0 => x,
                    1 => x + a,
                    2 => x + b,
                    3 => x + ((a + b) >> 1),
                    4 => x + Paeth(a, b, c),
                    _ => throw new SkinException("Файл PNG повреждён (неверный фильтр).")
                };
                raw[row + i] = (byte)x;
            }
        }

        int Sample(int row, int idx)
        {
            switch (depth)
            {
                case 8: return raw[row + idx];
                case 16: return (raw[row + idx * 2] << 8) | raw[row + idx * 2 + 1];
                default:
                    int bit = idx * depth, shift = 8 - depth - (bit & 7);
                    return (raw[row + (bit >> 3)] >> shift) & ((1 << depth) - 1);
            }
        }
        int To8(int v) => depth switch { 8 => v, 16 => v >> 8, _ => v * 255 / ((1 << depth) - 1) };
        int Key(int i) => trns != null && trns.Length >= i * 2 + 2 ? (trns[i * 2] << 8) | trns[i * 2 + 1] : -1;

        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int row = y * stride + 1;
            for (int x = 0; x < w; x++)
            {
                int r, g, b, a = 255, o = (y * w + x) * 4;
                switch (ctype)
                {
                    case 0:
                    {
                        int v = Sample(row, x);
                        r = g = b = To8(v);
                        if (Key(0) == v) a = 0;
                        break;
                    }
                    case 2:
                    {
                        int vr = Sample(row, x * 3), vg = Sample(row, x * 3 + 1), vb = Sample(row, x * 3 + 2);
                        r = To8(vr); g = To8(vg); b = To8(vb);
                        if (trns != null && Key(0) == vr && Key(1) == vg && Key(2) == vb) a = 0;
                        break;
                    }
                    case 3:
                    {
                        int idx = Sample(row, x);
                        if (idx * 3 + 2 >= plte!.Length) throw new SkinException("Файл PNG повреждён (палитра).");
                        r = plte[idx * 3]; g = plte[idx * 3 + 1]; b = plte[idx * 3 + 2];
                        if (trns != null && idx < trns.Length) a = trns[idx];
                        break;
                    }
                    case 4:
                        r = g = b = To8(Sample(row, x * 2));
                        a = To8(Sample(row, x * 2 + 1));
                        break;
                    default:
                        r = To8(Sample(row, x * 4)); g = To8(Sample(row, x * 4 + 1));
                        b = To8(Sample(row, x * 4 + 2)); a = To8(Sample(row, x * 4 + 3));
                        break;
                }
                rgba[o] = (byte)r; rgba[o + 1] = (byte)g; rgba[o + 2] = (byte)b; rgba[o + 3] = (byte)a;
            }
        }
        return new RawImage(w, h, rgba);
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    // ---------------------------------------------------------------- приведение к формату 64×64

    /// <summary>Как это делает сама игра: старый скин 64×32 дополняется зеркальными левой рукой и ногой,
    /// основные части делаются непрозрачными. Результат — квадратная текстура для рендера.</summary>
    public static RawImage PrepareForRender(RawImage src)
    {
        int w = src.Width, s = w / 64;
        bool legacy = src.Height * 2 == w;
        var px = new byte[w * w * 4];
        Array.Copy(src.Rgba, px, src.Rgba.Length);

        if (legacy)
        {
            // если у «шляпы» нет ни одного прозрачного пикселя, слой считается отсутствующим
            bool anyTransparent = false;
            for (int y = 0; y < 32 * s && !anyTransparent; y++)
                for (int x = 32 * s; x < 64 * s; x++)
                    if (px[(y * w + x) * 4 + 3] < 128) { anyTransparent = true; break; }
            if (!anyTransparent)
                for (int y = 0; y < 32 * s; y++)
                    for (int x = 32 * s; x < 64 * s; x++) px[(y * w + x) * 4 + 3] = 0;

            // (x, y, смещение по x, смещение по y, ширина, высота) — в координатах 64×64
            void Mirror(int x, int y, int dx, int dy, int cw, int ch)
            {
                for (int j = 0; j < ch * s; j++)
                    for (int i = 0; i < cw * s; i++)
                    {
                        int from = ((y * s + j) * w + x * s + (cw * s - 1 - i)) * 4;
                        int to = (((y + dy) * s + j) * w + (x + dx) * s + i) * 4;
                        Buffer.BlockCopy(px, from, px, to, 4);
                    }
            }
            Mirror(4, 16, 16, 32, 4, 4);   // левая нога
            Mirror(8, 16, 16, 32, 4, 4);
            Mirror(0, 20, 24, 32, 4, 12);
            Mirror(4, 20, 16, 32, 4, 12);
            Mirror(8, 20, 8, 32, 4, 12);
            Mirror(12, 20, 16, 32, 4, 12);
            Mirror(44, 16, -8, 32, 4, 4);  // левая рука
            Mirror(48, 16, -8, 32, 4, 4);
            Mirror(40, 20, 0, 32, 4, 12);
            Mirror(44, 20, -8, 32, 4, 12);
            Mirror(48, 20, -16, 32, 4, 12);
            Mirror(52, 20, -8, 32, 4, 12);
        }

        void Opaque(int x0, int y0, int x1, int y1)
        {
            for (int y = y0 * s; y < y1 * s; y++)
                for (int x = x0 * s; x < x1 * s; x++) px[(y * w + x) * 4 + 3] = 255;
        }
        Opaque(0, 0, 32, 16);    // голова
        Opaque(0, 16, 64, 32);   // тело, правые рука и нога
        Opaque(16, 48, 48, 64);  // левые нога и рука
        return new RawImage(w, w, px);
    }

    /// <summary>Тонкие руки определяются так же, как это делают редакторы: у модели Alex крайний столбец руки пуст.
    /// Принимает исходную текстуру (до PrepareForRender, который делает руки непрозрачными).</summary>
    public static bool DetectSlim(RawImage src)
    {
        if (src.Height != src.Width) return false;   // старый формат 64×32 — только обычные руки
        var modern = src;
        int w = modern.Width, s = w / 64;
        bool ColumnEmpty(int x, int y0, int y1)
        {
            for (int y = y0 * s; y < y1 * s; y++)
                for (int xx = x * s; xx < (x + 1) * s; xx++)
                    if (modern.Rgba[(y * w + xx) * 4 + 3] != 0) return false;
            return true;
        }
        return ColumnEmpty(47, 20, 32) && ColumnEmpty(55, 20, 32);
    }

    /// <summary>Лицо игрока (голова и шляпа) для значка в списке: BGRA с предумноженной альфой, размер (8·scale)².</summary>
    public static byte[] RenderFace(RawImage modern, int scale)
    {
        int n = 8 * scale, w = modern.Width, k = w / 64;
        var o = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int tx = (x * 8 / n), ty = (y * 8 / n);
                int bi = ((8 + ty) * k * w + (8 + tx) * k) * 4;
                int hi = ((8 + ty) * k * w + (40 + tx) * k) * 4;
                int ha = modern.Rgba[hi + 3];
                double r = modern.Rgba[bi], g = modern.Rgba[bi + 1], b = modern.Rgba[bi + 2];
                double hr = modern.Rgba[hi], hg = modern.Rgba[hi + 1], hb = modern.Rgba[hi + 2], f = ha / 255.0;
                r = hr * f + r * (1 - f); g = hg * f + g * (1 - f); b = hb * f + b * (1 - f);
                int d = (y * n + x) * 4;
                o[d] = (byte)b; o[d + 1] = (byte)g; o[d + 2] = (byte)r; o[d + 3] = 255;
            }
        return o;
    }
}
