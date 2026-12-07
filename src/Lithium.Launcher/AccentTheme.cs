using Avalonia;
using Avalonia.Media;

namespace Lithium.Launcher;

/// <summary>
/// Строит всю акцентную палитру из одного цвета и кладёт её в ресурсы приложения.
/// В XAML все акцентные цвета подключены через DynamicResource, поэтому смена цвета видна сразу.
/// </summary>
public static class AccentTheme
{
    public const string DefaultHex = "#FFFFFF";

    public static readonly (string Name, string Hex)[] Presets =
    {
        ("Белый", "#FFFFFF"), ("Серебро", "#BDBDBD"), ("Графит", "#8C8C8C"),
        ("Лёд", "#6CB6FF"), ("Фиалка", "#A78BFA"), ("Мята", "#3DD6C6"), ("Лайм", "#B4E65C"),
        ("Янтарь", "#FFB454"), ("Коралл", "#FF8A6B"), ("Роза", "#FF7AB6")
    };

    static readonly Color Dark = Color.FromRgb(0x00, 0x00, 0x00);
    static readonly Color Surface = Color.FromRgb(0x0A, 0x0A, 0x0A);

    public static bool TryParse(string? text, out Color color)
    {
        color = default;
        var s = (text ?? "").Trim();
        if (s.Length == 0) return false;
        if (s[0] != '#') s = "#" + s;
        if (!Color.TryParse(s, out var c)) return false;
        color = Color.FromRgb(c.R, c.G, c.B);
        return true;
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Слишком тёмный цвет на тёмном фоне не виден — подтягиваем яркость.</summary>
    static Color EnsureVisible(Color c)
    {
        for (int i = 0; i < 12 && Luma(c) < 0.45; i++) c = Mix(c, Colors.White, 0.12);
        return c;
    }

    static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

    static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
    static SolidColorBrush Solid(Color c) => new SolidColorBrush(c);

    static BoxShadows Glow(string geometry, Color c, byte alpha) =>
        BoxShadows.Parse($"{geometry} #{alpha:X2}{c.R:X2}{c.G:X2}{c.B:X2}");

    public static void Apply(Application app, string? hex)
    {
        if (!TryParse(hex, out var a)) TryParse(DefaultHex, out a);
        a = EnsureVisible(a);
        var r = app.Resources;

        // Однотонные кисти акцента и его оттенки
        r["AccentBrush"] = Solid(a);
        // Светлый акцент (белый, серебро) при наведении темнеет, цветной — светлеет
        bool bright = Luma(a) > 0.8;
        r["AccentHoverBrush"] = Solid(bright ? Mix(a, Colors.Black, 0.10) : Mix(a, Colors.White, 0.14));
        r["AccentPressedBrush"] = Solid(Mix(a, Colors.Black, bright ? 0.22 : 0.12));
        r["AccentSoftBrush"] = Solid(Mix(a, Colors.White, 0.42));
        r["AccentMidBrush"] = Solid(Mix(a, Colors.White, 0.28));
        r["AccentPaleBrush"] = Solid(Mix(a, Colors.White, 0.75));
        r["AccentTint1Brush"] = Solid(Mix(Dark, a, 0.10));
        r["AccentTint2Brush"] = Solid(Mix(Dark, a, 0.15));
        r["AccentLineBrush"] = Solid(Mix(Dark, a, 0.24));
        r["AccentLine2Brush"] = Solid(Mix(Dark, a, 0.35));
        r["AtomRing1Brush"] = Solid(WithAlpha(a, 0x40));
        r["AtomRing2Brush"] = Solid(WithAlpha(a, 0x26));

        // Шапка: плоская поверхность без градиента (ключ сохранён для совместимости со стилями)
        r["HeroGradient"] = Solid(Surface);

        // Кольцо фокуса, подсветка поля ввода и огни атома
        r["FocusRing"] = Glow("0 0 0 2", a, 0xB0);
        r["GlowFocus"] = Glow("0 0 0 3", a, 0x28);
        r["GlowNucleus"] = Glow("0 0 18 0", a, 0x50);
        r["GlowElectron"] = Glow("0 0 8 1", a, 0x70);
        r["GlowElectronOut"] = Glow("0 0 12 1", a, 0x90);

        // Стандартные контролы Fluent (ползунки, флажки и т. п.)
        r["SystemAccentColor"] = a;
        r["SystemAccentColorLight1"] = Mix(a, Colors.White, 0.20);
        r["SystemAccentColorLight2"] = Mix(a, Colors.White, 0.40);
        r["SystemAccentColorLight3"] = Mix(a, Colors.White, 0.60);
        r["SystemAccentColorDark1"] = Mix(a, Colors.Black, 0.15);
        r["SystemAccentColorDark2"] = Mix(a, Colors.Black, 0.30);
        r["SystemAccentColorDark3"] = Mix(a, Colors.Black, 0.45);
        r["TextControlBorderBrushFocused"] = Solid(a);
    }
}
