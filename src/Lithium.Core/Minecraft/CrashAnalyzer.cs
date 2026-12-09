namespace Lithium.Core.Minecraft;

/// <summary>Что лаунчер может предложить сделать по кнопке в окне ошибки.</summary>
public enum CrashFix { None, OpenMods, OpenInstances, OpenAccounts, OpenSettings, UseOpenGL }

/// <summary>Результат разбора краша: человеческий заголовок, пояснение и технические подробности.</summary>
/// <param name="Kind">Короткий код причины (для логов и тестов); «unknown» — причина не распознана.</param>
/// <param name="Evidence">Для неизвестной причины: нашлись ли в выводе исключения или отчёт о краше.
/// Без улик код выхода ≠ 0 после долгой сессии чаще всего означает обычное закрытие игры.</param>
public record CrashReport(string Kind, string Title, string Message, string Details, CrashFix Fix = CrashFix.None, bool Evidence = true)
{
    public const string UnknownTitle = "Произошла неизвестная ошибка";

    public bool IsUnknown => Kind == "unknown";

    public string FixLabel => Fix switch
    {
        CrashFix.OpenMods => "Открыть моды",
        CrashFix.OpenInstances => "Настроить инстанс",
        CrashFix.OpenAccounts => "Открыть аккаунты",
        CrashFix.OpenSettings => "Открыть настройки",
        CrashFix.UseOpenGL => "Переключить на OpenGL",
        _ => ""
    };
}

/// <summary>Хвост вывода игры (stdout + stderr): последние строки, потокобезопасно.</summary>
public sealed class OutputTail(int maxLines = 500)
{
    readonly Queue<string> _lines = new();
    readonly object _gate = new();

    public void Clear() { lock (_gate) _lines.Clear(); }

    public void Add(string line)
    {
        lock (_gate)
        {
            _lines.Enqueue(line);
            while (_lines.Count > maxLines) _lines.Dequeue();
        }
    }

    public string Text() { lock (_gate) return string.Join("\n", _lines); }
}

/// <summary>
/// Разбирает вывод игры, отчёт о краше и latest.log и называет причину. Распознавание эвристическое:
/// шаблоны подобраны под сообщения Fabric Loader, Forge/NeoForge и JVM. Что не узнано — «неизвестная ошибка».
/// </summary>
public static class CrashAnalyzer
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
    static Regex R(string pattern) => new(pattern, O);

    // ---- зависимости модов (Fabric) ----
    const string Req = @"requires (?:any version|version [^\n]*?) of (?<dep>[\w.\-]+)";
    static readonly Regex DepMissing = R(@"Mod '(?<by>[^']+)' \((?<byid>[^)]+)\)[^\n]*?" + Req + @",? which is missing");
    static readonly Regex DepWrong = R(@"Mod '(?<by>[^']+)' \((?<byid>[^)]+)\)[^\n]*?" + Req + @",? but only the wrong version is present: (?<have>[^\n!]+)");
    static readonly Regex FabricApiHint = R(@"install fabric-api|NoClassDefFoundError: net/fabricmc/fabric/api|ClassNotFoundException: net\.fabricmc\.fabric\.api");

    // ---- зависимости модов (Forge / NeoForge) ----
    static readonly Regex ForgeDep = R(@"Mod ID: '(?<dep>[^']+)', Requested by: '(?<by>[^']+)', Expected range: '[^']*', Actual version: '(?<have>[^']*)'");
    static readonly Regex NeoDep = R(@"Mod (?<by>[^\n]+?) requires (?<dep>[^\n]+?) \S+ or above\s*\n\s*Currently, [^\n]*? is not installed");
    static readonly Regex ForgeDepGeneric = R(@"Missing or unsupported mandatory dependencies");

    // ---- прочее ----
    static readonly Regex Mixin = R(@"MixinApplyError|Mixin apply (?:for mod \S+ )?failed|InvalidMixinException|MixinTransformerError|Critical injection failure|Mixin transformation of [^\n]* failed|MixinTargetAlreadyLoadedException");
    static readonly Regex MixinMod = R(@"Mixin apply for mod (?<id>[\w.\-]+) failed|from mod (?<id2>[\w.\-]+)|(?<id3>[\w.\-]+)\.mixins\.json");
    static readonly Regex Duplicate = R(@"duplicate mod|is present twice|present multiple times|Duplicate mods? found");
    static readonly Regex Incompatible = R(@"Incompatible mod set|Some of your mods are incompatible|ModResolutionException");
    static readonly Regex JvmStart = R(@"Could not reserve enough space|Could not create the Java Virtual Machine|Invalid maximum heap size|The specified size exceeds the maximum representable size|insufficient memory for the Java Runtime Environment|Native memory allocation \(mmap\) failed");
    static readonly Regex OutOfMemory = R(@"OutOfMemoryError|Java heap space|GC overhead limit exceeded");
    static readonly Regex ClassVersion = R(@"UnsupportedClassVersionError[^\n]*?class file version (?<v>\d+)|class file version (?<v2>\d+)\.\d+[^\n]*?only recognizes class file versions up to|Unsupported major\.minor version (?<v3>\d+)");
    static readonly Regex VulkanFail = R(@"VK_ERROR_\w+|(?:failed|unable|cannot|can't|could not|no suitable|not supported)[^\n]{0,60}vulkan|vulkan[^\n]{0,60}(?:failed|unsupported|not supported|not available|unavailable)");
    static readonly Regex Graphics = R(@"GLFW error|Pixel format not accelerated|driver does not appear to support OpenGL|OpenGL (?:driver|error)|GLXBadFBConfig|WGL: ");
    static readonly Regex Session = R(@"Invalid session|Failed to verify username|Bad login|Authentication servers are down");
    static readonly Regex Disk = R(@"No space left on device|There is not enough space on the disk|ENOSPC");
    static readonly Regex JavaCrash = R(@"A fatal error has been detected by the Java Runtime Environment|EXCEPTION_ACCESS_VIOLATION|SIGSEGV|hs_err_pid");
    static readonly Regex Corrupt = R(@"Could not find or load main class|ClassNotFoundException: net\.minecraft|NoClassDefFoundError: net/minecraft|Invalid or corrupt jarfile|zip END header not found|invalid LOC header|ZipException|bad zip");
    static readonly Regex Access = R(@"AccessDeniedException|Access is denied|Отказано в доступе");
    static readonly Regex ExceptionLine = R(@"^(?:Exception in thread|Caused by:|java\.|net\.minecraft|org\.spongepowered|com\.mojang)[^\n]*(?:Exception|Error)[^\n]*$");

    // ------------------------------------------------------------------ сбор текста

    /// <summary>Склеивает отчёт о краше, hs_err и хвост latest.log, появившиеся после запуска игры.</summary>
    public static string CollectText(Instance inst, DateTime launchedAt)
    {
        var sb = new StringBuilder();
        var since = launchedAt.AddSeconds(-5);
        try
        {
            AppendNewest(sb, Path.Combine(inst.GameDir, "crash-reports"), "crash-*.txt", since, head: true, 64 * 1024);
            AppendNewest(sb, inst.GameDir, "hs_err_pid*.log", since, head: true, 16 * 1024);
            AppendNewest(sb, Path.Combine(inst.GameDir, "logs"), "latest.log", since, head: false, 256 * 1024);
        }
        catch (Exception e) { Log.Warn("Сбор данных о краше: " + e.Message); }
        return sb.ToString();
    }

    static void AppendNewest(StringBuilder sb, string dir, string pattern, DateTime since, bool head, int maxBytes)
    {
        if (!Directory.Exists(dir)) return;
        var file = new DirectoryInfo(dir).EnumerateFiles(pattern)
            .Where(f => f.LastWriteTime >= since)
            .OrderByDescending(f => f.LastWriteTime)
            .FirstOrDefault();
        if (file == null) return;

        try
        {
            using var fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!head && fs.Length > maxBytes) fs.Seek(fs.Length - maxBytes, SeekOrigin.Begin);
            var buf = new byte[Math.Min(maxBytes, fs.Length - fs.Position)];
            int read = fs.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
            sb.Append('\n').Append(Encoding.UTF8.GetString(buf, 0, read)).Append('\n');
        }
        catch (IOException) { /* файл занят или исчез — не страшно */ }
    }

    // ------------------------------------------------------------------ разбор

    public static CrashReport Analyze(int exitCode, string output, string extra = "")
    {
        var t = ((output ?? "") + "\n" + (extra ?? "")).Replace("\r", "");

        // 1. Fabric API — самая частая беда, поэтому проверяем первой
        foreach (Match m in DepMissing.Matches(t))
            if (IsFabricApi(m.Groups["dep"].Value))
                return FabricApi(m.Groups["by"].Value, m.Value);
        if (FabricApiHint.Match(t) is { Success: true } hint)
            return FabricApi(null, Line(t, hint.Index));

        // 2. Не хватает другого мода
        if (DepMissing.Match(t) is { Success: true } miss)
            return MissingMod(miss.Groups["by"].Value, miss.Groups["dep"].Value, miss.Value.Trim());
        if (ForgeDep.Matches(t).Cast<Match>().FirstOrDefault(m => m.Groups["have"].Value.Contains("MISSING", StringComparison.OrdinalIgnoreCase)) is { } fm)
            return MissingMod(fm.Groups["by"].Value, fm.Groups["dep"].Value, fm.Value.Trim());
        if (NeoDep.Match(t) is { Success: true } nm)
            return MissingMod(nm.Groups["by"].Value, nm.Groups["dep"].Value, nm.Value.Trim());

        // 3. Мод есть, но не той версии
        if (DepWrong.Match(t) is { Success: true } wrong)
            return WrongVersion(wrong.Groups["by"].Value, wrong.Groups["dep"].Value, wrong.Groups["have"].Value.Trim(), wrong.Value.Trim());
        if (ForgeDep.Match(t) is { Success: true } fw)
            return WrongVersion(fw.Groups["by"].Value, fw.Groups["dep"].Value, fw.Groups["have"].Value.Trim(), fw.Value.Trim());
        if (ForgeDepGeneric.IsMatch(t))
            return new("missing-deps", "Ой, одному из модов не хватает зависимостей",
                "Какой-то мод требует другие моды, которых нет в папке mods, или нужной версии. Подробности ниже: смотрите строки «Mod ID».",
                Excerpt(Lines(t, ForgeDepGeneric, 1) + "\n" + Lines(t, ForgeDep, 6)), CrashFix.OpenMods);

        // 4. Память и Java
        if (JvmStart.IsMatch(t))
            return new("jvm-start", "Ой, не получилось выделить память",
                "Java не смогла зарезервировать столько памяти, сколько указано для игры. Уменьшите объём ОЗУ в настройках инстанса (оставьте компьютеру хотя бы 2–3 ГБ) и закройте тяжёлые программы.",
                Excerpt(Lines(t, JvmStart, 3)), CrashFix.OpenInstances);
        if (OutOfMemory.IsMatch(t))
            return new("out-of-memory", "Ой, Minecraft не хватило памяти",
                "Игра выжала всю выделенную память и упала. Увеличьте объём ОЗУ в настройках инстанса (для сборок с модами обычно нужно 4–6 ГБ) или уберите тяжёлые моды и шейдеры.",
                Excerpt(Lines(t, OutOfMemory, 2)), CrashFix.OpenInstances);
        if (ClassVersion.Match(t) is { Success: true } cv)
            return OldJava(cv, Lines(t, ClassVersion, 2));

        // 5. Конфликты модов
        if (Duplicate.IsMatch(t))
            return new("duplicate-mod", "Ой, один мод лежит в двух экземплярах",
                "В папке mods нашлись две копии одного мода (часто — старая и новая версия). Оставьте только одну.",
                Excerpt(Lines(t, Duplicate, 3)), CrashFix.OpenMods);
        if (Mixin.IsMatch(t))
            return MixinCrash(t);
        if (Incompatible.IsMatch(t))
            return new("incompatible-mods", "Ой, моды друг с другом не ладят",
                "Загрузчик нашёл несовместимые моды или моды не для этой версии игры. Список проблем — в подробностях ниже; чаще всего помогает обновить или убрать названный мод.",
                Excerpt(SolutionLines(t)), CrashFix.OpenMods);

        // 6. Система и окружение
        if (VulkanFail.IsMatch(t))
            return new("vulkan", "Ой, Vulkan не завёлся",
                "Игра не смогла запустить графику через Vulkan: видеокарта или драйвер его не поддерживают. Переключите игру на OpenGL (кнопка ниже) или обновите драйвер видеокарты.",
                Excerpt(Lines(t, VulkanFail, 3)), CrashFix.UseOpenGL);
        if (Graphics.IsMatch(t))
            return new("graphics", "Ой, видеокарта не потянула",
                "Игре не удалось создать графическое окно. Обновите драйвер видеокарты; на ноутбуке с двумя видеокартами запускайте Java на дискретной. Если ставили шейдеры или оптимизационные моды — попробуйте без них.",
                Excerpt(Lines(t, Graphics, 3)));
        if (Session.IsMatch(t))
            return new("session", "Ой, сессия протухла",
                "Сервер не принял вашу сессию. Войдите в аккаунт Microsoft заново на странице «Аккаунты» и запустите игру ещё раз.",
                Excerpt(Lines(t, Session, 2)), CrashFix.OpenAccounts);
        if (Disk.IsMatch(t))
            return new("disk-full", "Ой, на диске кончилось место",
                "Игра не смогла записать файл: на диске нет свободного места. Освободите место и запустите снова.",
                Excerpt(Lines(t, Disk, 2)));
        if (Access.IsMatch(t))
            return new("access-denied", "Ой, доступ к файлу закрыт",
                "Системе не дали записать или прочитать файл. Закройте программы, которые могут держать папку игры (антивирус, облачная синхронизация, второй запуск игры), и повторите.",
                Excerpt(Lines(t, Access, 2)));
        if (Corrupt.IsMatch(t))
            return new("corrupt-files", "Ой, файл игры повреждён",
                "Один из файлов игры, библиотек или модов оказался повреждён или недокачан. Запустите игру ещё раз: лаунчер перепроверит файлы. Если ошибка осталась — удалите последний добавленный мод.",
                Excerpt(Lines(t, Corrupt, 3)));
        if (JavaCrash.IsMatch(t))
            return new("java-crash", "Ой, Java неожиданно упала",
                "Сама Java аварийно завершилась. Такое бывает из-за драйверов видеокарты, оверлеев (Discord, NVIDIA, MSI Afterburner) или повреждённой Java. Отключите оверлеи, обновите драйверы и повторите.",
                Excerpt(Lines(t, JavaCrash, 3)));

        return Unknown(exitCode, t);
    }

    /// <summary>Причина не распознана.</summary>
    public static CrashReport Unknown(int exitCode, string text)
    {
        var ex = ExceptionLines(text);
        bool evidence = ex.Length > 0;
        var details = evidence ? ex : Excerpt(LastLines(text, 12));
        return new("unknown", CrashReport.UnknownTitle,
            $"Игра закрылась с ошибкой (код {exitCode}), и лаунчер не смог понять причину. Подробности записаны в журнал — их можно скопировать кнопкой ниже и показать тому, кто поможет.",
            details, CrashFix.None, evidence);
    }

    /// <summary>Ошибка внутри самого лаунчера (не игры).</summary>
    public static CrashReport FromException(Exception e) =>
        new("unknown", CrashReport.UnknownTitle,
            "В лаунчере что-то пошло не так, но он продолжает работать. Подробности записаны в журнал.",
            Excerpt($"{e.GetType().Name}: {e.Message}"), CrashFix.None);

    // ------------------------------------------------------------------ готовые ответы

    static bool IsFabricApi(string dep) =>
        dep.Replace('_', '-').ToLowerInvariant() is "fabric-api" or "fabric";

    static CrashReport FabricApi(string? by, string evidence) => new("fabric-api", "Ой, Fabric API куда-то делся",
        (string.IsNullOrWhiteSpace(by) ? "Один из установленных модов" : $"Мод «{by}»") +
        " требует Fabric API, а в папке mods его нет. Откройте «Контент → Моды», найдите «Fabric API», установите его и запустите игру снова.",
        Excerpt(evidence.Trim()), CrashFix.OpenMods);

    static CrashReport MissingMod(string by, string dep, string evidence) => new("missing-mod",
        $"Ой, мод «{Pretty(dep)}» куда-то делся",
        $"Мод «{Pretty(by)}» не запустится без мода «{Pretty(dep)}», а его нет в папке mods. Установите его на вкладке «Контент → Моды» и запустите игру снова.",
        Excerpt(evidence), CrashFix.OpenMods);

    static CrashReport WrongVersion(string by, string dep, string have, string evidence)
    {
        var d = dep.Replace('_', '-').ToLowerInvariant();
        by = Pretty(by);
        if (d == "minecraft")
            return new("wrong-minecraft", "Ой, мод не для этой версии Minecraft",
                $"Мод «{by}» не поддерживает вашу версию игры ({have}). Найдите версию мода для неё на вкладке «Контент → Моды» или смените версию Minecraft у инстанса.",
                Excerpt(evidence), CrashFix.OpenMods);
        if (d == "java")
            return new("old-java", "Ой, Java староватая",
                $"Мод «{by}» требует более новую Java (сейчас {have}). Включите автозагрузку Java в настройках — лаунчер скачает подходящую.",
                Excerpt(evidence), CrashFix.OpenSettings);
        if (d == "fabricloader")
            return new("old-loader", "Ой, Fabric Loader староват",
                $"Мод «{by}» требует более новый Fabric Loader (сейчас {have}). Выберите свежую версию загрузчика в настройках инстанса.",
                Excerpt(evidence), CrashFix.OpenInstances);
        if (IsFabricApi(d))
            return new("fabric-api-version", "Ой, Fabric API не той версии",
                $"Мод «{by}» просит другую версию Fabric API (сейчас {have}). Обновите Fabric API на вкладке «Контент → Моды».",
                Excerpt(evidence), CrashFix.OpenMods);
        return new("wrong-version", $"Ой, мод «{Pretty(dep)}» не той версии",
            $"Мод «{by}» просит другую версию мода «{Pretty(dep)}» (сейчас стоит {have}). Обновите один из них на вкладке «Контент → Моды».",
            Excerpt(evidence), CrashFix.OpenMods);
    }

    static CrashReport OldJava(Match cv, string evidence)
    {
        var raw = cv.Groups["v"].Success ? cv.Groups["v"].Value : cv.Groups["v2"].Success ? cv.Groups["v2"].Value : cv.Groups["v3"].Value;
        var need = int.TryParse(raw, out var v) && v > 44 ? $"Java {v - 44} или новее" : "более новая Java";
        return new("old-java", "Ой, Java староватая",
            $"Для этой игры или мода нужна {need}, а запущена более старая. Включите автозагрузку Java в настройках или укажите подходящую Java вручную.",
            Excerpt(evidence), CrashFix.OpenSettings);
    }

    static CrashReport MixinCrash(string t)
    {
        var m = MixinMod.Match(t);
        var id = new[] { "id", "id2", "id3" }.Select(g => m.Groups[g].Value).FirstOrDefault(s => s.Length > 0);
        var who = id == null ? "Один из модов" : $"Мод «{id}»";
        return new("mixin", "Ой, моды не поделили код",
            $"{who} не смог внедриться в игру. Обычно так бывает при конфликте модов или если мод сделан не под вашу версию Minecraft. Уберите недавно добавленные моды или обновите их.",
            Excerpt(Lines(t, Mixin, 3)), CrashFix.OpenMods);
    }

    // ------------------------------------------------------------------ утилиты

    /// <summary>id вроде «fabric-language-kotlin» оставляем как есть — это то, что пользователь увидит в папке mods.</summary>
    static string Pretty(string s) => s.Trim();

    static string Line(string text, int index)
    {
        int start = text.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        int end = text.IndexOf('\n', index);
        return text[start..(end < 0 ? text.Length : end)].Trim();
    }

    static string Lines(string text, Regex rx, int max) =>
        string.Join("\n", rx.Matches(text).Cast<Match>().Take(max).Select(m => Line(text, m.Index)).Distinct());

    /// <summary>Строки вида «- Install X» из блока «A potential solution has been determined».</summary>
    static string SolutionLines(string t)
    {
        var lines = t.Split('\n').Select(l => l.TrimEnd()).ToList();
        int i = lines.FindIndex(l => l.Contains("potential solution", StringComparison.OrdinalIgnoreCase)
                                     || l.Contains("incompatible", StringComparison.OrdinalIgnoreCase));
        if (i < 0) return Lines(t, Incompatible, 2);
        return string.Join("\n", lines.Skip(i).Take(8).Where(l => l.Length > 0));
    }

    static string ExceptionLines(string t) =>
        Excerpt(string.Join("\n", t.Split('\n').Select(l => l.Trim()).Where(l => ExceptionLine.IsMatch(l)).Distinct().Take(6)));

    static string LastLines(string t, int n) =>
        string.Join("\n", t.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).TakeLast(n));

    static string Excerpt(string s, int max = 1800)
    {
        s = (s ?? "").Trim();
        return s.Length <= max ? s : s[..max] + "…";
    }
}
