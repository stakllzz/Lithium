using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Platform;

namespace Lithium.Launcher;

/// <summary>
/// Локализация интерфейса. Исходный язык лаунчера — русский: все тексты в XAML и коде написаны по-русски,
/// а английский лежит в <c>Assets/Lang/en.json</c> в виде «русский текст → перевод».
///
/// Перевод применяется на границе показа: <see cref="Install"/> подписывается на изменение текстовых свойств
/// контролов (TextBlock.Text, Content кнопок, Watermark, подсказки, заголовки окон) и подменяет русскую строку
/// английской. Поэтому переводятся и статический XAML, и динамические сообщения из ViewModel, а язык
/// переключается на лету, без перезапуска. Нет перевода — остаётся русский оригинал, ничего не ломается.
///
/// Форматы ключей в en.json:
///  • обычная строка — точное совпадение;
///  • «Привет, {0}!» — шаблон: {0}, {1}… подставляются из совпавших кусков (они переводятся рекурсивно);
///  • ключ, оканчивающийся пробелом («Ошибка: »), — префикс: переводится начало, остаток — отдельно.
/// Чтобы добавить язык, положите рядом xx.json и добавьте его в <see cref="Load"/> и в настройки.
/// </summary>
public static class Loc
{
    public static string Language { get; private set; } = "ru";
    public static bool IsEnglish => Language == "en";

    static readonly Regex Cyr = new("[А-Яа-яЁё]", RegexOptions.Compiled);
    static readonly Regex Hole = new(@"\{(\d+)\}", RegexOptions.Compiled);

    sealed record Pattern(Regex Rx, string Template, bool Prefix, int Weight);

    static Dictionary<string, string> _exact = new();
    static List<Pattern> _patterns = new();
    static List<(string Ru, string En)> _prefixes = new();
    static readonly Dictionary<string, string> Cache = new();

    // Источники: какой русский текст стоял в каком свойстве контрола (нужен, чтобы переводить обратно и заново)
    static readonly ConditionalWeakTable<AvaloniaObject, Dictionary<AvaloniaProperty, string>> Sources = new();
    static readonly List<WeakReference<AvaloniaObject>> Tracked = new();
    [ThreadStatic] static bool _writing;

    // ------------------------------------------------------------------ загрузка и язык

    /// <summary>Читает словарь и выбирает язык: сохранённый в настройках, а если не выбран — по языку системы.</summary>
    public static void Init(string? saved)
    {
        Load();
        Language = saved is "ru" or "en" ? saved
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";
    }

    static void Load()
    {
        try
        {
            using var s = AssetLoader.Open(new Uri("avares://LithiumLauncher/Assets/Lang/en.json"));
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();

            var exact = new Dictionary<string, string>();
            var patterns = new List<Pattern>();
            var prefixes = new List<(string, string)>();
            foreach (var (ru, en) in dict)
            {
                bool prefix = ru.EndsWith(' ');
                if (Hole.IsMatch(ru)) patterns.Add(Compile(ru, en, prefix));
                else
                {
                    exact[ru] = en;
                    if (prefix) prefixes.Add((ru, en));
                }
            }
            // Более конкретные шаблоны (с большим числом «постоянных» символов) проверяем первыми
            patterns.Sort((a, b) => b.Weight.CompareTo(a.Weight));
            prefixes.Sort((a, b) => b.Item1.Length.CompareTo(a.Item1.Length));
            _exact = exact; _patterns = patterns; _prefixes = prefixes;
        }
        catch (Exception e) { Log.Warn("Словарь английского не загружен: " + e.Message); }
    }

    static Pattern Compile(string ru, string en, bool prefix)
    {
        var parts = Hole.Split(ru);               // литерал, номер, литерал, номер, …
        var sb = new StringBuilder("^");
        int weight = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 0) { sb.Append(Regex.Escape(parts[i])); weight += parts[i].Length; }
            else sb.Append("(.+?)");
        }
        if (!prefix) sb.Append('$');
        return new Pattern(new Regex(sb.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant), en, prefix, weight);
    }

    /// <summary>Переключает язык и сразу перерисовывает уже созданные тексты.</summary>
    public static void SetLanguage(string lang)
    {
        if (lang is not ("ru" or "en") || lang == Language) return;
        Language = lang;
        Cache.Clear();
        ReapplyAll();
    }

    // ------------------------------------------------------------------ перевод

    /// <summary>Переводит строку на текущий язык (для кода, которому нужен перевод напрямую).</summary>
    public static string T(string s)
    {
        if (!IsEnglish || string.IsNullOrEmpty(s) || !Cyr.IsMatch(s)) return s;
        if (Cache.TryGetValue(s, out var hit)) return hit;
        var r = Translate(s, 0);
        if (Cache.Count < 4096) Cache[s] = r;
        return r;
    }

    static string Translate(string s, int depth)
    {
        if (depth > 4 || !Cyr.IsMatch(s)) return s;
        if (_exact.TryGetValue(s, out var en)) return en;

        // Лишние пробелы и переводы строк по краям не должны мешать точному совпадению
        var core = s.Trim();
        if (core.Length != s.Length && core.Length > 0 && _exact.TryGetValue(core, out en))
        {
            int lead = s.Length - s.TrimStart().Length;
            return s[..lead] + en + s[(lead + core.Length)..];
        }

        foreach (var p in _patterns)
        {
            var m = p.Rx.Match(s);
            if (!m.Success) continue;
            var res = p.Template;
            for (int i = m.Groups.Count - 1; i >= 1; i--)       // с конца, чтобы {1} не задело {10}
                res = res.Replace("{" + (i - 1) + "}", Translate(m.Groups[i].Value, depth + 1));
            if (p.Prefix) res += Translate(s[(m.Index + m.Length)..], depth + 1);
            return res;
        }

        foreach (var (ru, enPrefix) in _prefixes)
            if (s.StartsWith(ru, StringComparison.Ordinal))
                return enPrefix + Translate(s[ru.Length..], depth + 1);

        return s;
    }

    // ------------------------------------------------------------------ перехват текста контролов

    /// <summary>Подписывается на текстовые свойства контролов. Вызывать один раз, до создания окон.</summary>
    public static void Install()
    {
        // Новое значение уже записано в свойство, поэтому читаем его из самого контрола
        TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((c, _) => OnText(c, TextBlock.TextProperty, c.Text));
        ContentControl.ContentProperty.Changed.AddClassHandler<ContentControl>((c, _) => OnText(c, ContentControl.ContentProperty, c.Content as string));
        HeaderedContentControl.HeaderProperty.Changed.AddClassHandler<HeaderedContentControl>((c, _) => OnText(c, HeaderedContentControl.HeaderProperty, c.Header as string));
        TextBox.WatermarkProperty.Changed.AddClassHandler<TextBox>((c, _) => OnText(c, TextBox.WatermarkProperty, c.Watermark));
        ComboBox.PlaceholderTextProperty.Changed.AddClassHandler<ComboBox>((c, _) => OnText(c, ComboBox.PlaceholderTextProperty, c.PlaceholderText));
        ToolTip.TipProperty.Changed.AddClassHandler<Control>((c, _) => OnText(c, ToolTip.TipProperty, ToolTip.GetTip(c) as string));
        Window.TitleProperty.Changed.AddClassHandler<Window>((c, _) => OnText(c, Window.TitleProperty, c.Title));
    }

    static void OnText(AvaloniaObject obj, AvaloniaProperty prop, string? value)
    {
        if (_writing) return;   // это наша собственная запись

        if (value == null || !Cyr.IsMatch(value))
        {
            // Новый текст без кириллицы — прежний русский источник больше не актуален
            if (Sources.TryGetValue(obj, out var old)) old.Remove(prop);
            return;
        }

        if (!Sources.TryGetValue(obj, out var map))
        {
            map = new Dictionary<AvaloniaProperty, string>();
            Sources.Add(obj, map);
            Tracked.Add(new WeakReference<AvaloniaObject>(obj));
        }
        map[prop] = value;

        if (IsEnglish) Write(obj, prop, T(value));
    }

    static void Write(AvaloniaObject obj, AvaloniaProperty prop, string text)
    {
        _writing = true;
        try { obj.SetCurrentValue(prop, text); }   // SetCurrentValue — чтобы не сорвать привязку
        catch (Exception e) { Log.Warn("Loc: " + e.Message); }
        finally { _writing = false; }
    }

    static void ReapplyAll()
    {
        for (int i = Tracked.Count - 1; i >= 0; i--)
        {
            if (!Tracked[i].TryGetTarget(out var obj) || !Sources.TryGetValue(obj, out var map))
            {
                Tracked.RemoveAt(i);
                continue;
            }
            foreach (var (prop, ru) in map.ToArray())
                Write(obj, prop, IsEnglish ? T(ru) : ru);
        }
    }
}
