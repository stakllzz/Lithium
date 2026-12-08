using Avalonia;
using Avalonia.Media;

namespace Lithium.Launcher;

/// <summary>Шрифт интерфейса, доступный для выбора. Все шрифты умеют кириллицу.</summary>
public sealed record FontChoice(string Key, string Name, string Description, string Family);

/// <summary>
/// Шрифты интерфейса. Файлы лежат в Assets/Fonts/&lt;Семейство&gt;/ (SIL OFL 1.1, лицензия — рядом), Inter приходит
/// пакетом Avalonia.Fonts.Inter. Выбранный шрифт кладётся в ресурсы приложения, и все тексты меняют его сразу.
/// </summary>
public static class FontTheme
{
    public const string DefaultKey = "Inter";

    // Запасные шрифты на случай, если в основном нет нужного знака
    const string Fallback = "fonts:Inter#Inter, Segoe UI Variable Text, Segoe UI, SF Pro Text, Roboto, Noto Sans, sans-serif";
    const string SystemStack = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Roboto, Noto Sans, sans-serif";

    static string Res(string folder, string family) => $"avares://LithiumLauncher/Assets/Fonts/{folder}#{family}";

    public static readonly FontChoice[] All =
    {
        new("Inter", "Inter", "Нейтральный, по умолчанию", "fonts:Inter#Inter"),
        new("IBMPlexSans", "IBM Plex Sans", "Строгий, технический", Res("IBMPlexSans", "IBM Plex Sans")),
        new("FiraSans", "Fira Sans", "Гуманистический, очень читаемый", Res("FiraSans", "Fira Sans")),
        new("PTSans", "PT Sans", "Классический, с русскими корнями", Res("PTSans", "PT Sans")),
        new("Manrope", "Manrope", "Геометричный, современный", Res("Manrope", "Manrope")),
        new("Onest", "Onest", "Мягкий, дружелюбный", Res("Onest", "Onest")),
        new("JetBrainsMono", "JetBrains Mono", "Моноширинный, для кода", Res("JetBrainsMono", "JetBrains Mono")),
        new("IBMPlexMono", "IBM Plex Mono", "Моноширинный, строгий", Res("IBMPlexMono", "IBM Plex Mono")),
        new("System", "Системный", "Шрифт вашей операционной системы", SystemStack),
    };

    public static FontChoice Find(string? key) => All.FirstOrDefault(f => f.Key == key) ?? All[0];

    /// <summary>Семейство с запасными шрифтами; для системного — без них.</summary>
    public static FontFamily Build(FontChoice c) =>
        FontFamily.Parse(c.Key is "System" ? c.Family : c.Family + ", " + Fallback);

    /// <summary>Применяет шрифт ко всему приложению. Неизвестный ключ заменяется шрифтом по умолчанию.</summary>
    public static void Apply(Application app, string? key)
    {
        var family = Build(Find(key));
        app.Resources["UiFontFamily"] = family;
        app.Resources["ContentControlThemeFontFamily"] = family;   // шрифт стандартных контролов Fluent
    }
}
