using System.IO.Compression;
using System.Text;

namespace Lithium.Core.Skins;

/// <summary>Минимальный кодировщик PNG (RGBA, 8 бит, без фильтрации): нужен, чтобы приводить плащи старых размеров к 64×32.</summary>
public static class PngWriter
{
    static readonly uint[] Crc = BuildTable();

    static uint[] BuildTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    static uint Crc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (var b in type) c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (var b in data) c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    static void Int(Stream s, uint v) =>
        s.Write(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });

    static void Chunk(Stream s, string type, byte[] data)
    {
        var t = Encoding.ASCII.GetBytes(type);
        Int(s, (uint)data.Length);
        s.Write(t);
        s.Write(data);
        Int(s, Crc32(t, data));
    }

    public static byte[] Encode(RawImage img)
    {
        int w = img.Width, h = img.Height;
        var ihdr = new byte[13];
        ihdr[0] = (byte)(w >> 24); ihdr[1] = (byte)(w >> 16); ihdr[2] = (byte)(w >> 8); ihdr[3] = (byte)w;
        ihdr[4] = (byte)(h >> 24); ihdr[5] = (byte)(h >> 16); ihdr[6] = (byte)(h >> 8); ihdr[7] = (byte)h;
        ihdr[8] = 8; ihdr[9] = 6;   // 8 бит, RGBA; сжатие, фильтр и interlace — 0

        var raw = new byte[(w * 4 + 1) * h];
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(img.Rgba, y * w * 4, raw, y * (w * 4 + 1) + 1, w * 4);

        byte[] idat;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
            idat = ms.ToArray();
        }

        using var o = new MemoryStream();
        o.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        Chunk(o, "IHDR", ihdr);
        Chunk(o, "IDAT", idat);
        Chunk(o, "IEND", Array.Empty<byte>());
        return o.ToArray();
    }
}
