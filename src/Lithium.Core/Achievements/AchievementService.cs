namespace Lithium.Core.Achievements;

/// <summary>Описание достижения. Открывается, когда счётчик Counter достигает Target.</summary>
/// <param name="Icon">Ключ значка в ресурсах приложения (IconPlay, IconTrophy и т. п.).</param>
/// <param name="Unit">"time" — счётчик в секундах, прогресс показывается как длительность.</param>
public record Achievement(string Id, string Group, string Title, string Description, string Icon,
    string Counter, long Target, bool Secret = false, string Unit = "");

/// <summary>
/// Достижения лаунчера. Состояние — это набор счётчиков и список открытого (achievements.json).
/// Места, где что-то происходит, зовут Add / Max / Mark; сервис сам открывает достижения и сообщает об этом событием.
/// Счётчики только растут (Max), поэтому удаление аккаунтов или инстансов открытого не отнимает.
/// </summary>
public class AchievementService
{
    public const string PlatinumId = "platinum";
    const string UnlockedCounter = "unlocked";

    class Data
    {
        public Dictionary<string, DateTime> Unlocked { get; set; } = new();
        public Dictionary<string, long> Counters { get; set; } = new();
    }

    public static readonly string[] Groups = { "Начало", "Игра", "Контент", "Инстансы", "Оформление", "Секретные" };

    public static IReadOnlyList<Achievement> All { get; } = Build();

    readonly object _lock = new();
    readonly Data _d;
    readonly string _path;
    int _quiet;

    /// <summary>Вызывается при каждом новом достижении (кроме тихой синхронизации по истории).</summary>
    public event Action<Achievement>? Unlocked;

    public AchievementService(string? path = null)
    {
        _path = path ?? AppPaths.AchievementsFile;
        _d = JsonStore.Load<Data>(_path);
    }

    // ------------------------------------------------------------------ чтение

    public long Get(string counter) { lock (_lock) return _d.Counters.TryGetValue(counter, out var v) ? v : 0; }
    public bool IsUnlocked(string id) { lock (_lock) return _d.Unlocked.ContainsKey(id); }
    public DateTime? UnlockedAt(string id) { lock (_lock) return _d.Unlocked.TryGetValue(id, out var t) ? t : null; }
    public int UnlockedCount { get { lock (_lock) return _d.Unlocked.Count; } }

    /// <summary>Текущий прогресс, не больше цели.</summary>
    public long Progress(Achievement a) => Math.Min(Get(a.Counter), a.Target);

    /// <summary>Текст прогресса вроде «3 / 10» или «1 ч 5 мин / 10 ч»; для одноразовых достижений пусто.</summary>
    public string ProgressText(Achievement a)
    {
        if (a.Target <= 1) return "";
        var cur = Progress(a);
        return a.Unit == "time" ? $"{Fmt.Duration(cur)} / {Fmt.Duration(a.Target)}" : $"{cur} / {a.Target}";
    }

    // ------------------------------------------------------------------ события

    /// <summary>Увеличивает счётчик (установки, запуски…).</summary>
    public IReadOnlyList<Achievement> Add(string counter, long delta = 1) => Update(counter, v => v + delta);

    /// <summary>Поднимает счётчик до значения, если оно больше (суммы по инстансам, рекорды).</summary>
    public IReadOnlyList<Achievement> Max(string counter, long value) => Update(counter, v => Math.Max(v, value));

    /// <summary>Одноразовое событие.</summary>
    public IReadOnlyList<Achievement> Mark(string flag) => Max(flag, 1);

    /// <summary>
    /// Выполняет синхронизацию по уже накопленной истории без уведомлений о каждом достижении.
    /// Возвращает, сколько достижений открылось.
    /// </summary>
    public int RunQuiet(Action work)
    {
        int before = UnlockedCount;
        Interlocked.Increment(ref _quiet);
        try { work(); }
        finally { Interlocked.Decrement(ref _quiet); }
        return UnlockedCount - before;
    }

    IReadOnlyList<Achievement> Update(string counter, Func<long, long> next)
    {
        List<Achievement> fresh;
        lock (_lock)
        {
            long old = _d.Counters.TryGetValue(counter, out var o) ? o : 0;
            long nv = next(old);
            bool changed = nv != old;
            if (changed) _d.Counters[counter] = nv;

            fresh = Evaluate(counter, nv);
            if (fresh.Count > 0)
            {
                // «Платина» — все остальные достижения
                long others = _d.Unlocked.Keys.Count(k => k != PlatinumId);
                _d.Counters[UnlockedCounter] = others;
                fresh.AddRange(Evaluate(UnlockedCounter, others));
                changed = true;
            }
            if (changed) Save();
        }
        if (_quiet == 0)
            foreach (var a in fresh)
            {
                try { Unlocked?.Invoke(a); }
                catch (Exception e) { Log.Warn("Обработчик достижения: " + e.Message); }
            }
        return fresh;
    }

    List<Achievement> Evaluate(string counter, long value)
    {
        var fresh = new List<Achievement>();
        foreach (var a in All)
        {
            if (a.Counter != counter || value < a.Target || _d.Unlocked.ContainsKey(a.Id)) continue;
            _d.Unlocked[a.Id] = DateTime.Now;
            fresh.Add(a);
            Log.Info($"Достижение открыто: {a.Title}");
        }
        return fresh;
    }

    void Save()
    {
        try { JsonStore.Save(_path, _d); }
        catch (Exception e) { Log.Warn("Достижения не сохранены: " + e.Message); }   // игре это мешать не должно
    }

    // ------------------------------------------------------------------ список

    static List<Achievement> Build()
    {
        var l = new List<Achievement>();
        void A(string id, string group, string title, string desc, string icon, string counter, long target, bool secret = false, string unit = "") =>
            l.Add(new Achievement(id, group, title, desc, icon, counter, target, secret, unit));
        const long H = 3600;

        A("profile", "Начало", "Это я", "Добавьте первый профиль", "IconUser", "accounts", 1);
        A("setup", "Начало", "Всё по уму", "Пройдите мастер первого запуска", "IconSettings", "setupDone", 1);
        A("microsoft", "Начало", "Лицензионный", "Войдите через аккаунт Microsoft", "IconStar", "msLogin", 1);

        A("first-launch", "Игра", "Поехали!", "Запустите игру из лаунчера", "IconPlay", "launches", 1);
        A("launches-10", "Игра", "Постоянный игрок", "Запустите игру 10 раз", "IconPlay", "launches", 10);
        A("launches-50", "Игра", "Завсегдатай", "Запустите игру 50 раз", "IconPlay", "launches", 50);
        A("launches-100", "Игра", "Сотый запуск", "Запустите игру 100 раз", "IconPlay", "launches", 100);
        A("time-1h", "Игра", "Разогрев", "Проведите в игре 1 час", "IconClock", "playSeconds", H, unit: "time");
        A("time-10h", "Игра", "Втянулся", "Проведите в игре 10 часов", "IconClock", "playSeconds", 10 * H, unit: "time");
        A("time-50h", "Игра", "Не оторвать", "Проведите в игре 50 часов", "IconClock", "playSeconds", 50 * H, unit: "time");
        A("time-100h", "Игра", "Житель мира", "Проведите в игре 100 часов", "IconClock", "playSeconds", 100 * H, unit: "time");
        A("marathon", "Игра", "Марафонец", "Сыграйте 3 часа подряд за одну сессию", "IconClock", "longestSession", 3 * H, unit: "time");
        A("night", "Игра", "Ночная сова", "Запустите игру между полуночью и пятью утра", "IconClock", "nightLaunch", 1);
        A("server", "Игра", "Сетевой игрок", "Зайдите на сервер прямо из лаунчера", "IconServer", "serverLaunch", 1);
        A("crash", "Игра", "Бывает", "Переживите вылет игры: лаунчер разберёт причину", "IconWarning", "crashes", 1);

        A("mod-1", "Контент", "Модник", "Установите первый мод", "IconMods", "modsInstalled", 1);
        A("mod-10", "Контент", "Коллекционер", "Установите 10 модов", "IconMods", "modsInstalled", 10);
        A("mod-25", "Контент", "Мододел", "Установите 25 модов", "IconMods", "modsInstalled", 25);
        A("mod-update", "Контент", "Свежачок", "Обновите мод", "IconRefresh", "modsUpdated", 1);
        A("texture", "Контент", "Новая кожа", "Установите текстурпак", "IconContent", "texturesInstalled", 1);
        A("pack-import", "Контент", "Готовая сборка", "Установите или импортируйте сборку", "IconPacks", "packsImported", 1);
        A("pack-export", "Контент", "Поделиться", "Экспортируйте инстанс в сборку", "IconPacks", "packsExported", 1);

        A("instances-3", "Инстансы", "Три мира", "Заведите 3 инстанса", "IconFolder", "instances", 3);
        A("instances-10", "Инстансы", "Архитектор", "Заведите 10 инстансов", "IconFolder", "instances", 10);
        A("loaders-3", "Инстансы", "Мультиверс", "Заведите инстансы с тремя разными загрузчиками", "IconFolder", "loaderKinds", 3);
        A("loaders-all", "Инстансы", "Полный комплект", "По инстансу на Vanilla, Fabric, Quilt, Forge и NeoForge", "IconFolder", "loaderKinds", 5);
        A("old-school", "Инстансы", "Олдскул", "Заведите инстанс с Minecraft 1.12.2 или старше", "IconVersions", "oldInstance", 1);
        A("version", "Инстансы", "Библиотекарь", "Установите версию Minecraft на странице «Версии»", "IconVersions", "versionsInstalled", 1);

        A("accent", "Оформление", "Свой цвет", "Смените цвет акцента", "IconStar", "accentChanged", 1);
        A("font", "Оформление", "Шрифтоман", "Выберите другой шрифт интерфейса", "IconStar", "fontChanged", 1);
        A("skin-import", "Оформление", "Скинолог", "Добавьте свой скин", "IconSkin", "skinsImported", 1);
        A("skin-wear", "Оформление", "Новый образ", "Наденьте скин на профиль", "IconSkin", "skinsWorn", 1);
        A("servers-3", "Оформление", "Адресная книга", "Добавьте 3 сервера в список", "IconServer", "serversAdded", 3);

        A("chemist", "Секретные", "Химик", "Найдите литий в таблице Менделеева", "IconStar", "periodic", 1, secret: true);
        A(PlatinumId, "Секретные", "Платина", "Откройте все остальные достижения", "IconTrophy", UnlockedCounter, l.Count);
        return l;
    }
}
