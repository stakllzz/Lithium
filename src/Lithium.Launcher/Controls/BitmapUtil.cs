using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Lithium.Launcher.Controls;

public static class BitmapUtil
{
    /// <summary>Создаёт изображение из пикселей BGRA (альфа предумножена).</summary>
    public static WriteableBitmap FromBgra(byte[] px, int w, int h)
    {
        var bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        Fill(bmp, px, w, h);
        return bmp;
    }

    public static void Fill(WriteableBitmap bmp, byte[] px, int w, int h)
    {
        using var fb = bmp.Lock();
        for (int y = 0; y < h; y++)
            Marshal.Copy(px, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
    }
}
