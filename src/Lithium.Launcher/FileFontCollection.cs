using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;

namespace Lithium.Launcher;

/// <summary>
/// Коллекция шрифтов Avalonia из одного файла на диске (.ttf / .otf). Встроенная EmbeddedFontCollection умеет читать
/// только avares://, поэтому для пользовательского файла нужна своя. Регистрируется через FontManager.AddFontCollection,
/// после чего шрифт доступен по строке вида «fonts:Custom1#Имя семейства».
/// Файл содержит одно начертание, поэтому оно отдаётся на любой вес и наклон (жирный текст будет обычным).
/// </summary>
internal sealed class FileFontCollection : IFontCollection
{
    readonly Uri _key;
    readonly byte[] _data;
    MemoryStream? _stream;      // должен жить, пока жив шрифт: Skia читает данные из потока лениво
    IGlyphTypeface? _face;
    FontFamily? _family;

    public FileFontCollection(Uri key, byte[] data)
    {
        _key = key;
        _data = data;
    }

    public string FamilyName => _face?.FamilyName ?? "";

    public Uri Key => _key;
    public int Count => _family == null ? 0 : 1;
    public FontFamily this[int index] => index == 0 && _family != null ? _family : throw new ArgumentOutOfRangeException(nameof(index));

    public void Initialize(IFontManagerImpl fontManager)
    {
        _stream = new MemoryStream(_data, writable: false);
        var face = CreateFace(fontManager, _stream);
        if (face != null)
        {
            _face = face;
            _family = new FontFamily(_key.OriginalString + "#" + face.FamilyName);
        }
    }

    /// <summary>
    /// Создаёт гарнитуру из потока. Прямой вызов fontManager.TryCreateGlyphTypeface(Stream, …) в Avalonia 11.2.3 у вас
    /// не собирается (компилятор считает метод недоступным), поэтому метод ищется у платформенной реализации по сигнатуре.
    /// </summary>
    static IGlyphTypeface? CreateFace(IFontManagerImpl fontManager, Stream stream)
    {
        try
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var m in fontManager.GetType().GetMethods(all))
            {
                if (!m.Name.EndsWith("TryCreateGlyphTypeface", StringComparison.Ordinal)) continue;
                var ps = m.GetParameters();
                if (ps.Length != 3 || ps[0].ParameterType != typeof(Stream)) continue;

                // Второй параметр — перечисление FontSimulations; значение по умолчанию (0) означает «без имитации»
                var args = new object?[] { stream, Activator.CreateInstance(ps[1].ParameterType), null };
                if (m.Invoke(fontManager, args) is true && args[2] is IGlyphTypeface face) return face;
            }
            Log.Warn("Свой шрифт: у платформенного менеджера шрифтов нет метода создания гарнитуры из потока");
        }
        catch (Exception e) { Log.Warn("Свой шрифт: не удалось создать гарнитуру: " + e.Message); }
        return null;
    }

    public bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
        [NotNullWhen(true)] out IGlyphTypeface? glyphTypeface)
    {
        if (_face != null && string.Equals(familyName, _face.FamilyName, StringComparison.OrdinalIgnoreCase))
        {
            glyphTypeface = _face;
            return true;
        }
        glyphTypeface = null;
        return false;
    }

    public bool TryGetFamilyTypefaces(string familyName, [NotNullWhen(true)] out IReadOnlyList<Typeface>? familyTypefaces)
    {
        if (_family != null && _face != null && string.Equals(familyName, _face.FamilyName, StringComparison.OrdinalIgnoreCase))
        {
            familyTypefaces = new[] { new Typeface(_family) };
            return true;
        }
        familyTypefaces = null;
        return false;
    }

    // Подбор запасного шрифта для знака оставляем остальным коллекциям и системе
    public bool TryMatchCharacter(int codepoint, FontStyle fontStyle, FontWeight fontWeight, FontStretch fontStretch,
        string? familyName, CultureInfo? culture, out Typeface typeface)
    {
        typeface = default;
        return false;
    }

    public IEnumerator<FontFamily> GetEnumerator()
    {
        if (_family != null) yield return _family;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void Dispose()
    {
        _face?.Dispose();
        _stream?.Dispose();
    }
}
