using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>
/// Раздел «Контент»: шейдеры, датапаки (общий PackSectionViewModel), а у модов — профили и проверка совместимости.
/// </summary>
public partial class MainViewModel
{
    // ---------------- Шейдеры и датапаки ----------------
    public PackSectionViewModel? Shaders { get; private set; }
    public PackSectionViewModel? DataPacks { get; private set; }

    PackHost MakeHost(string tab) => new(
        () => SelectedInstance,
        RunBusy,
        MakeProgress,
        () => { _cts = new CancellationTokenSource(); return _cts.Token; },
        s => Status = s,
        () => OnTab(tab),
        p => Page = p,
        Sorts);

    void InitPackSections()
    {
        Shaders = new PackSectionViewModel(Ctx.Shaders, new PackLabels(
            "шейдеры",
            "Поиск шейдеров…",
            "Пока нет шейдеров. Установите из каталога или положите .zip в папку шейдеров.",
            "Папка шейдеров",
            "Шейдер «{0}» установлен. Включите его в игре: Настройки видео → Шейдеры (нужен мод Iris или OptiFine)",
            "Шейдеры устанавливаются в папку выбранного инстанса. Создайте инстанс или выберите существующий.",
            ""), MakeHost("Shaders"), needsWorld: false);

        DataPacks = new PackSectionViewModel(Ctx.DataPacks, new PackLabels(
            "датапаки",
            "Поиск датапаков…",
            "В этом мире пока нет датапаков. Установите из каталога или положите .zip в папку датапаков.",
            "Папка датапаков",
            "Датапак «{0}» установлен в мир «{1}». В игре введите /reload или перезайдите в мир",
            "Датапаки устанавливаются в мир выбранного инстанса. Создайте инстанс или выберите существующий.",
            "Датапаки ставятся в конкретный мир. Создайте мир в игре, и он появится здесь."), MakeHost("DataPacks"), needsWorld: true);
    }

    partial void OnIsBusyChanged(bool value)
    {
        if (Shaders != null) Shaders.IsBusy = value;
        if (DataPacks != null) DataPacks.IsBusy = value;
    }

    /// <summary>Сменили инстанс: профили и отчёт совместимости относятся к прежнему.</summary>
    void ResetModExtras()
    {
        Shaders?.Reset();
        DataPacks?.Reset();
        CompatItems.Clear();
        CompatSummary = "";
        CompatHint = "";
        CompatMc = SelectedInstance?.McVersion;
        CompatLoader = SelectedInstance is { } i && i.Loader != LoaderType.Vanilla ? i.Loader.ToString() : CompatLoaders[0];
        RebuildCompatChoices();
        if (OnTab("Mods") && ModsTab == "Profiles") RefreshModProfiles();
        else ModProfileList.Clear();
    }

    // ---------------- Профили модов ----------------
    public ObservableCollection<ModProfileVm> ModProfileList { get; } = new();
    [ObservableProperty] private string newProfileName = "";
    [ObservableProperty] private string profilesHint = "";

    void RefreshModProfiles()
    {
        ModProfileList.Clear();
        if (SelectedInstance is not { } i || !ModsUsable) { ProfilesHint = ""; return; }
        try
        {
            foreach (var p in Ctx.ModProfiles.List(i)) ModProfileList.Add(new ModProfileVm(p, ApplyModProfile, DeleteModProfile));
            ProfilesHint = ModProfileList.Count == 0
                ? "Профилей пока нет. Включите нужные моды на вкладке «Установлено», введите название и сохраните набор."
                : "";
        }
        catch (Exception e) { Log.Error("Профили модов", e); ProfilesHint = "Ошибка: " + e.Message; }
    }

    [RelayCommand]
    private void SaveModProfile()
    {
        if (SelectedInstance is not { } i || !ModsUsable) return;
        try
        {
            var name = NewProfileName.Trim();
            if (name.Length == 0) name = $"Профиль {ModProfileList.Count + 1}";
            var p = Ctx.ModProfiles.SaveCurrent(i, name);
            NewProfileName = "";
            RefreshModProfiles();
            Status = $"Профиль «{p.Name}» сохранён: модов {p.Keys.Count}";
        }
        catch (Exception e) { Log.Error("Сохранение профиля модов", e); Status = "Не удалось сохранить профиль: " + e.Message; }
    }

    void ApplyModProfile(ModProfileVm vm)
    {
        if (SelectedInstance is not { } i) return;
        try
        {
            var r = Ctx.ModProfiles.Apply(i, vm.Name);
            RefreshInstalledMods();
            Status = $"Профиль «{vm.Name}» применён: включено {r.Enabled}, выключено {r.Disabled}"
                     + (r.Missing > 0 ? $", не найдено модов: {r.Missing}" : "");
        }
        catch (Exception e) { Log.Error("Применение профиля модов", e); Status = "Не удалось применить профиль: " + e.Message; }
    }

    void DeleteModProfile(ModProfileVm vm)
    {
        if (SelectedInstance is not { } i) return;
        try { Ctx.ModProfiles.Delete(i, vm.Name); RefreshModProfiles(); Status = $"Профиль «{vm.Name}» удалён"; }
        catch (Exception e) { Log.Error("Удаление профиля модов", e); Status = "Не удалось удалить профиль: " + e.Message; }
    }

    // ---------------- Проверка совместимости ----------------
    public ObservableCollection<CompatItemVm> CompatItems { get; } = new();
    public ObservableCollection<string> CompatMcChoices { get; } = new();
    public string[] CompatLoaders { get; } = Enum.GetNames<LoaderType>().Where(n => n != nameof(LoaderType.Vanilla)).ToArray();

    [ObservableProperty] private string? compatMc;
    [ObservableProperty] private string? compatLoader;
    [ObservableProperty] private string compatSummary = "";
    [ObservableProperty] private string compatHint = "";

    /// <summary>Версии для проверки: релизы из манифеста Mojang плюс версия самого инстанса, даже если её там нет.</summary>
    void RebuildCompatChoices()
    {
        var keep = string.IsNullOrWhiteSpace(CompatMc) ? SelectedInstance?.McVersion : CompatMc;
        CompatMcChoices.Clear();
        foreach (var v in _all.Where(v => v.Type == "release")) CompatMcChoices.Add(v.Id);
        if (!string.IsNullOrEmpty(keep) && !CompatMcChoices.Contains(keep)) CompatMcChoices.Insert(0, keep);
        CompatMc = keep;
    }

    [RelayCommand]
    private async Task RunCompat()
    {
        if (SelectedInstance is not { } i || !ModsUsable) return;
        var mc = string.IsNullOrWhiteSpace(CompatMc) ? i.McVersion : CompatMc;
        var loader = Enum.TryParse<LoaderType>(CompatLoader, out var l) && l != LoaderType.Vanilla ? l : i.Loader;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        await RunBusy(async () =>
        {
            CompatItems.Clear();
            CompatSummary = "";
            CompatHint = "Проверка…";
            var report = await Ctx.Compat.Check(i, mc, loader, MakeProgress(), token);
            if (!ReferenceEquals(SelectedInstance, i)) return;   // пока шла проверка, инстанс сменили
            foreach (var it in report.Items) CompatItems.Add(new CompatItemVm(it));

            var parts = new List<string>
            {
                $"Готовы: {report.Count(CompatState.Ready)}",
                $"Нет сборки: {report.Count(CompatState.NoBuild)}",
                $"Вручную: {report.Count(CompatState.Unknown)}"
            };
            if (report.Count(CompatState.Error) > 0) parts.Add($"Ошибки: {report.Count(CompatState.Error)}");
            if (report.WithMissingDeps > 0) parts.Add($"Без зависимостей: {report.WithMissingDeps}");
            CompatSummary = $"{report.Mc} · {report.Loader}  —  " + string.Join(" · ", parts);
            CompatHint = report.Items.Count == 0 ? "В инстансе пока нет модов." : "";
            Status = report.AllReady
                ? $"Все моды готовы к {report.Mc} / {report.Loader}"
                : $"Проверка завершена: проблемных модов {report.Items.Count(x => x.State == CompatState.NoBuild || x.MissingDeps.Count > 0)}";
        }, "Ошибка проверки совместимости");
    }
}
