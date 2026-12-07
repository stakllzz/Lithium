namespace Lithium.Core.Modding;

/// <summary>
/// Определяет контент, дающий нечестное преимущество в игре. Сейчас — X-ray текстурпаки:
/// они делают блоки прозрачными, и руды видно сквозь землю и стены.
/// Распознавание эвристическое — по названию и описанию из каталога: пак, который скрывает
/// своё назначение, так не поймать, поэтому это предупреждение, а не запрет.
/// </summary>
public static class ContentGuard
{
    // Перед «x» не должно быть буквы или цифры: так «32x Ray Tracing» и «relax-ray» не считаются X-ray.
    static readonly Regex Xray = new(
        @"(?<![a-zа-я0-9])(?:x[\s_\-]?ray|х[\s_\-]?рей|икс[\s_\-]?рей)"
        + @"|рентген"
        + @"|wall[\s_\-]?hack"
        + @"|see[\s_\-]?through[\s_\-]?(?:walls?|blocks?|stone|ground|terrain|earth)"
        + @"|ore[\s_\-]?(?:esp|finder|highlight\w*|vision)"
        + @"|cave[\s_\-]?finder",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool IsXray(string? title, string? description) =>
        Xray.IsMatch(title ?? "") || Xray.IsMatch(description ?? "");

    public static bool IsXray(ModEntry e) => IsXray(e.Title, e.Description);

    public static string XrayWarning(string title) =>
        $"«{title}» похож на X-ray-пакет: он делает блоки прозрачными, и руды видно сквозь землю и стены. " +
        "Это нечестное преимущество — на большинстве серверов такой пакет считается читом и ведёт к бану. " +
        "Используйте его только в одиночной игре или там, где администрация сервера явно это разрешила.";
}
