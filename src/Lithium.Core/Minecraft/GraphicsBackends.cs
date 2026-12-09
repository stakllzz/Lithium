namespace Lithium.Core.Minecraft;

/// <summary>
/// Выбор графического API (OpenGL / Vulkan). В Minecraft Java он появился в 26.2 как настройка «Graphics API»
/// и хранится в options.txt строкой <c>preferredGraphicsBackend:"default" | "opengl" | "vulkan"</c>.
/// Лаунчер переключает именно эту строку, поэтому выбор совпадает с тем, что показывает сама игра.
/// До 26.2 доступен только OpenGL, и лаунчер ничего не трогает.
/// </summary>
public static class GraphicsBackends
{
    public const string Key = "preferredGraphicsBackend";
    public const string OpenGL = "opengl";
    public const string Vulkan = "vulkan";

    static readonly Regex VersionRx = new(@"^(\d+)\.(\d+)", RegexOptions.Compiled);

    /// <summary>«26.2», «26.3-snapshot-4», «26.4-pre-1» → (26, 2). Старая схема «1.21.4» даёт major = 1.</summary>
    static bool TryParse(string mc, out int major, out int minor)
    {
        major = minor = 0;
        var m = VersionRx.Match(mc ?? "");
        return m.Success && int.TryParse(m.Groups[1].Value, out major) && int.TryParse(m.Groups[2].Value, out minor);
    }

    /// <summary>Есть ли у версии выбор графического API (Minecraft 26.2 и новее).</summary>
    public static bool IsSupported(string mc) =>
        TryParse(mc, out var major, out var minor) && (major > 26 || (major == 26 && minor >= 2));

    /// <summary>
    /// Что игра выберет при значении «default»: с 26.4 это Vulkan, раньше (26.2–26.3) — OpenGL.
    /// Используется только для начального положения переключателя; реальный выбор делает сама игра.
    /// </summary>
    public static bool DefaultIsVulkan(string mc) =>
        TryParse(mc, out var major, out var minor) && (major > 26 || (major == 26 && minor >= 4));

    /// <summary>
    /// Записывает выбор инстанса в options.txt перед запуском. Пустое значение — не вмешиваемся.
    /// Строка записывается при каждом запуске: игра сама сбрасывает её в «default» после сбоя на старте.
    /// </summary>
    public static void Apply(Instance inst)
    {
        var want = inst.GraphicsBackend;
        if (want is not (OpenGL or Vulkan) || !IsSupported(inst.McVersion)) return;

        var path = Path.Combine(inst.GameDir, "options.txt");
        Directory.CreateDirectory(inst.GameDir);

        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        var line = $"{Key}:\"{want}\"";
        int i = lines.FindIndex(l => l.StartsWith(Key + ":", StringComparison.Ordinal));
        if (i >= 0)
        {
            if (lines[i] == line) return;       // уже как нужно — файл не трогаем
            lines[i] = line;
        }
        else lines.Add(line);

        var tmp = path + ".lithium.tmp";
        File.WriteAllLines(tmp, lines);
        File.Move(tmp, path, overwrite: true);
        Log.Info($"Графический API инстанса: {want} (options.txt)");
    }
}
