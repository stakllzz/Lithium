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
    public const string CustomKey = "Custom";

    static FontChoice? _custom;
    static int _customSeq;

    /// <summary>Свой шрифт пользователя, если он загружен.</summary>
    public static FontChoice? Custom => _custom;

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

    public static FontChoice Find(string? key) =>
        key == CustomKey && _custom != null ? _custom : (All.FirstOrDefault(f => f.Key == key) ?? All[0]);

    /// <summary>
    /// Загружает свой шрифт (.ttf / .otf) из файла и регистрирует его в менеджере шрифтов Avalonia.
    /// Файл целиком читается в память, так что на диске он не блокируется.
    /// </summary>
    public static bool LoadCustom(string path, out string? error)
    {
        error = null;
        try
        {
            var size = new FileInfo(path).Length;
            if (size == 0 || size > 32L * 1024 * 1024) { error = "файл пустой или слишком большой"; return false; }

            var key = new Uri("fonts:Custom" + (++_customSeq));
            var collection = new FileFontCollection(key, File.ReadAllBytes(path));
            FontManager.Current.AddFontCollection(collection);

            var name = collection.FamilyName;
            if (collection.Count == 0 || string.IsNullOrWhiteSpace(name)) { error = "файл не похож на шрифт"; return false; }
            if (name.Contains(',') || name.Contains('#')) { error = "в названии семейства шрифта есть , или #"; return false; }

            _custom = new FontChoice(CustomKey, name, Path.GetFileName(path), key.OriginalString + "#" + name);
            return true;
        }
        catch (Exception e)
        {
            Log.Warn("Свой шрифт не загружен: " + e.Message);
            error = e.Message;
            return false;
        }
    }

    /// <summary>Загружает сохранённый свой шрифт при запуске. Если файла нет или он испорчен, остаётся шрифт по умолчанию.</summary>
    public static void LoadSaved(Settings s)
    {
        if (string.IsNullOrWhiteSpace(s.CustomFont)) return;
        var path = Path.Combine(AppPaths.Fonts, Path.GetFileName(s.CustomFont));
        if (File.Exists(path)) LoadCustom(path, out _);
    }

    public static void ClearCustom() => _custom = null;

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
