namespace Lithium.Core.Skins;

/// <summary>
/// Скин по умолчанию, нарисованный в коде (классическая модель, 64×64): его показывает главный экран,
/// когда у профиля нет своего скина. Своих ресурсов и чужих текстур не требуется.
/// </summary>
public static class DefaultSkin
{
    static SkinTexture? _tex;
    public static SkinTexture Texture => _tex ??= new SkinTexture(SkinImage.PrepareForRender(Build()), false);

    static RawImage Build()
    {
        const int W = 64;
        var px = new byte[W * W * 4];

        void Rect(int x, int y, int w, int h, uint rgb)
        {
            for (int j = y; j < y + h; j++)
                for (int i = x; i < x + w; i++)
                {
                    int o = (j * W + i) * 4;
                    px[o] = (byte)(rgb >> 16); px[o + 1] = (byte)(rgb >> 8); px[o + 2] = (byte)rgb; px[o + 3] = 255;
                }
        }

        const uint Skin = 0xB98A6A, SkinShade = 0xA67859, Hair = 0x3E2A1A, Shirt = 0x2FA6A8, ShirtDark = 0x278F91,
            Pants = 0x3A3A86, Shoe = 0x585858, White = 0xFFFFFF, Pupil = 0x4A3F8F, Mouth = 0x7A4A3C;

        // Голова
        Rect(8, 0, 8, 8, Hair);                         // верх
        Rect(16, 0, 8, 8, Hair);                        // низ
        Rect(8, 8, 8, 8, Skin);                         // лицо
        Rect(8, 8, 8, 2, Hair);                         // чёлка
        Rect(8, 10, 1, 1, Hair); Rect(15, 10, 1, 1, Hair);
        Rect(9, 12, 1, 1, White); Rect(10, 12, 1, 1, Pupil);   // глаза
        Rect(13, 12, 1, 1, Pupil); Rect(14, 12, 1, 1, White);
        Rect(11, 13, 2, 1, SkinShade);                  // нос
        Rect(11, 14, 2, 1, Mouth);                      // рот
        Rect(0, 8, 8, 8, Hair); Rect(4, 11, 4, 5, Skin);       // правая сторона: затылок — волосы, лицо — кожа
        Rect(16, 8, 8, 8, Hair); Rect(16, 11, 4, 5, Skin);     // левая сторона
        Rect(24, 8, 8, 8, Hair);                        // затылок

        // Тело
        Rect(20, 16, 8, 4, Shirt); Rect(28, 16, 8, 4, ShirtDark);
        Rect(16, 20, 4, 12, Shirt); Rect(20, 20, 8, 12, Shirt); Rect(28, 20, 4, 12, Shirt); Rect(32, 20, 8, 12, Shirt);

        // Руки (правая — по 40,16; левая — по 32,48): рукав 4 px, ниже кожа
        void Arm(int topX, int topY, int sideX, int sideY)
        {
            Rect(topX, topY, 4, 4, Shirt); Rect(topX + 4, topY, 4, 4, Skin);
            for (int f = 0; f < 4; f++)
            {
                Rect(sideX + f * 4, sideY, 4, 4, Shirt);
                Rect(sideX + f * 4, sideY + 4, 4, 8, Skin);
            }
        }
        Arm(44, 16, 40, 20);
        Arm(36, 48, 32, 52);

        // Ноги (правая — по 0,16; левая — по 16,48): штаны, внизу ботинки
        void Leg(int topX, int topY, int sideX, int sideY)
        {
            Rect(topX, topY, 4, 4, Pants); Rect(topX + 4, topY, 4, 4, Shoe);
            for (int f = 0; f < 4; f++)
            {
                Rect(sideX + f * 4, sideY, 4, 10, Pants);
                Rect(sideX + f * 4, sideY + 10, 4, 2, Shoe);
            }
        }
        Leg(4, 16, 0, 20);
        Leg(20, 48, 16, 52);

        return new RawImage(W, W, px);
    }
}
