namespace Lithium.Core.Modding;

/// <summary>Именованный набор включённых модов инстанса: «Лёгкая сборка», «Со всем», «Для сервера»…</summary>
public class ModProfile
{
    public string Name { get; set; } = "";
    /// <summary>Ключи включённых модов (см. <see cref="ModProfileService.KeyOf"/>).</summary>
    public List<string> Keys { get; set; } = new();
    public DateTime Saved { get; set; } = DateTime.Now;

    [JsonIgnore] public string Summary =>
        $"{Keys.Count} {Fmt.Plural(Keys.Count, "мод", "мода", "модов")} · {Fmt.Ago(Saved)}";
}

public class ModProfileStore { public List<ModProfile> Profiles { get; set; } = new(); }

/// <param name="Enabled">Сколько модов включено.</param>
/// <param name="Disabled">Сколько модов выключено.</param>
/// <param name="Missing">Сколько модов из профиля сейчас нет в папке (их удалили или переименовали).</param>
public record ProfileApplyResult(int Enabled, int Disabled, int Missing);

/// <summary>
/// Профили модов: снимок того, какие моды включены, и переключение между снимками одним действием.
/// Файлы не удаляются и не скачиваются: профиль только включает и выключает (*.jar ↔ *.jar.disabled).
/// Хранится в lithium-modprofiles.json в папке инстанса.
/// </summary>
public class ModProfileService(ModService mods)
{
    public const int MaxNameLength = 40;

    static string PathOf(Instance i) => Path.Combine(i.GameDir, "lithium-modprofiles.json");
    static ModProfileStore Load(Instance i) => JsonStore.Load<ModProfileStore>(PathOf(i));
    static void Save(Instance i, ModProfileStore s) => JsonStore.Save(PathOf(i), s);

    /// <summary>
    /// Мод из каталога узнаётся по проекту (переживает обновление: у нового файла другое имя),
    /// вручную добавленный — по имени файла.
    /// </summary>
    public static string KeyOf(InstalledMod m) =>
        m.Source != "local" && m.ProjectId != "" ? m.Source + ":" + m.ProjectId : "file:" + m.FileName;

    static string CleanName(string name)
    {
        var n = (name ?? "").Trim();
        if (n.Length > MaxNameLength) n = n[..MaxNameLength].TrimEnd();
        return n;
    }

    public List<ModProfile> List(Instance i) =>
        Load(i).Profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Сохраняет текущий набор включённых модов; профиль с таким именем заменяется.</summary>
    public ModProfile SaveCurrent(Instance i, string name)
    {
        EnsureMods();
        name = CleanName(name);
        if (name.Length == 0) throw new InvalidOperationException("Введите название профиля.");

        var profile = new ModProfile
        {
            Name = name,
            Keys = mods.ListInstalled(i).Where(m => !m.Disabled).Select(KeyOf).Distinct().ToList(),
            Saved = DateTime.Now
        };
        var store = Load(i);
        store.Profiles.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        store.Profiles.Add(profile);
        Save(i, store);
        Log.Info($"Профиль модов «{name}» сохранён: {profile.Keys.Count}");
        return profile;
    }

    /// <summary>Включает моды профиля и выключает все остальные.</summary>
    public ProfileApplyResult Apply(Instance i, string name)
    {
        EnsureMods();
        var profile = Load(i).Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Профиль «{name}» не найден.");

        var want = profile.Keys.ToHashSet();
        var present = new HashSet<string>();
        int on = 0, off = 0;
        foreach (var m in mods.ListInstalled(i))
        {
            var key = KeyOf(m);
            present.Add(key);
            var shouldBeOn = want.Contains(key);
            if (shouldBeOn && m.Disabled) { mods.SetEnabled(i, m, true); on++; }
            else if (!shouldBeOn && !m.Disabled) { mods.SetEnabled(i, m, false); off++; }
        }
        var missing = want.Count(k => !present.Contains(k));
        Log.Info($"Профиль модов «{profile.Name}» применён: включено {on}, выключено {off}, не найдено {missing}");
        return new ProfileApplyResult(on, off, missing);
    }

    public void Delete(Instance i, string name)
    {
        var store = Load(i);
        if (store.Profiles.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) > 0) Save(i, store);
    }

    void EnsureMods()
    {
        if (mods.Kind != ContentKind.Mod) throw new InvalidOperationException("Профили есть только у модов.");
    }
}
