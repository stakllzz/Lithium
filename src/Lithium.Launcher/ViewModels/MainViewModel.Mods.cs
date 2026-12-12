using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    static readonly ModSortOption[] Sorts =
    {
        new("relevance", "По релевантности"), new("downloads", "По загрузкам"), new("follows", "По подписчикам"),
        new("newest", "Новые"), new("updated", "Недавно обновлённые")
    };

    public string[] ModSources { get; } = { "Modrinth", "CurseForge" };
    public ModSortOption[] ModSorts => Sorts;
    public ObservableCollection<ModCardVm> ModResults { get; } = new();
    public ObservableCollection<InstalledModVm> InstalledMods { get; } = new();
    List<InstalledMod> _installedAll = new();

    [ObservableProperty] private string modsTab = "Browse";
    [ObservableProperty] private string modSource = "Modrinth";
    [ObservableProperty] private string modQuery = "";
    [ObservableProperty] private ModSortOption selectedModSort = Sorts[0];
    [ObservableProperty] private string installedFilter = "";
    [ObservableProperty] private bool hasMoreMods;
    [ObservableProperty] private string browseHint = "";
    [ObservableProperty] private string installedHint = "";
    [ObservableProperty] private string installedTabText = "Установлено";
    [ObservableProperty] private string updateAllText = "Обновить все";

    public bool ModsUsable => SelectedInstance is { } i && i.Loader != LoaderType.Vanilla;
    int _modOffset, _modReq;

    partial void OnPageChanged(string value)
    {
        RememberPage(value);
        ResolveXray(false);                           // открытый вопрос об X-ray не должен «переезжать» на другую страницу
        if (value == "Content") EnterContent();
        else if (value == "Servers") AutoRefreshServers();
        else if (value == "Stats") RefreshStats();
        else if (value == "Skins") Skins.RefreshWorn();
        else if (value == "Achievements") RefreshAchievements();
        else if (value == "Files") RefreshFiles();
    }
    partial void OnInstalledFilterChanged(string value) => ApplyInstalledFilter();
    partial void OnModSourceChanged(string value) { if (OnTab("Mods") && ModsUsable) _ = SearchMods(); }
    partial void OnSelectedModSortChanged(ModSortOption value) { if (OnTab("Mods") && ModsUsable && value != null) _ = SearchMods(); }

    void EnterMods()
    {
        RefreshInstalledMods();
        if (ModsUsable && ModResults.Count == 0 && BrowseHint == "") _ = SearchMods();
    }

    /// <summary>Вызывается при смене/сохранении инстанса: результаты каталога относятся к другой версии.</summary>
    void ResetModBrowse()
    {
        _modReq++;
        ModResults.Clear();
        _modOffset = 0;
        HasMoreMods = false;
        BrowseHint = "";
        RefreshInstalledMods();
        OnPropertyChanged(nameof(ModsUsable));
        OnPropertyChanged(nameof(ContentSubtitle));
        ResetTextureBrowse();
        ResetModExtras();
        if (OnTab("Mods")) EnterMods();
    }

    [RelayCommand]
    private void SetModsTab(string tab)
    {
        ModsTab = tab;
        if (tab == "Installed") RefreshInstalledMods();
        else if (tab == "Profiles") RefreshModProfiles();
        else if (tab == "Compat") RebuildCompatChoices();
    }

    // ---------------- Каталог ----------------
    [RelayCommand]
    private async Task SearchMods()
    {
        _modOffset = 0;
        ModResults.Clear();
        HasMoreMods = false;
        await LoadModsPage();
    }

    [RelayCommand] private async Task LoadMoreMods() => await LoadModsPage();

    async Task LoadModsPage()
    {
        if (!ModsUsable) return;
        var i = SelectedInstance!;
        var my = ++_modReq;
        try
        {
            BrowseHint = "Загрузка…";
            var res = await Ctx.Mods.Get(ModSource).Search(ModQuery.Trim(), i.McVersion, i.Loader, _modOffset, SelectedModSort?.Key ?? "relevance", default);
            if (my != _modReq) return;
            foreach (var e in res) ModResults.Add(new ModCardVm(e, InstallCard) { Installed = IsInstalled(e) });
            _modOffset += res.Count;
            HasMoreMods = res.Count >= 20;
            BrowseHint = ModResults.Count == 0 ? "Ничего не найдено для этой версии и загрузчика" : "";
        }
        catch (Exception e)
        {
            if (my != _modReq) return;
            Log.Error("Поиск модов", e);
            BrowseHint = "Ошибка: " + e.Message;
        }
    }

    bool IsInstalled(ModEntry e) => _installedAll.Any(m => m.Source == e.Source && m.ProjectId == e.ProjectId);

    async Task InstallCard(ModCardVm c)
    {
        if (!ModsUsable) return;
        var i = SelectedInstance!;
        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            c.Installing = true;
            try
            {
                await Ctx.Mods.Install(i, c.Entry, MakeProgress(), _cts.Token);
                AchAdd("modsInstalled");
                RefreshInstalledMods();
                Status = $"Мод «{c.Title}» установлен";
            }
            finally { c.Installing = false; }
        }, "Ошибка установки мода");
    }

    // ---------------- Установленные ----------------
    void RefreshInstalledMods()
    {
        _installedAll = new List<InstalledMod>();
        if (SelectedInstance is { } i)
        {
            try { _installedAll = Ctx.Mods.ListInstalled(i); }
            catch (Exception e) { Log.Error("Список модов", e); }
        }
        ApplyInstalledFilter();
        foreach (var c in ModResults) c.Installed = IsInstalled(c.Entry);
    }

    void ApplyInstalledFilter()
    {
        var q = InstalledFilter.Trim();
        InstalledMods.Clear();
        foreach (var m in _installedAll.Where(m => q.Length == 0 ||
                     m.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || m.FileName.Contains(q, StringComparison.OrdinalIgnoreCase)))
            InstalledMods.Add(new InstalledModVm(m, UpdateMod, ToggleMod, RemoveMod));
        var n = _installedAll.Count(m => m.HasUpdate);
        InstalledTabText = $"Установлено ({_installedAll.Count})";
        UpdateAllText = n > 0 ? $"Обновить все ({n})" : "Обновить все";
        InstalledHint = _installedAll.Count == 0 ? "Пока нет модов. Установите из каталога или положите .jar в папку модов."
                      : InstalledMods.Count == 0 ? "Ничего не найдено" : "";
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (!ModsUsable) return;
        var i = SelectedInstance!;
        await RunBusy(async () =>
        {
            Status = "Проверка обновлений…";
            await Ctx.Mods.CheckUpdates(i, default);
            RefreshInstalledMods();
            var n = _installedAll.Count(m => m.HasUpdate);
            Status = n == 0 ? "Все моды актуальны" : $"Доступно обновлений: {n}";
        }, "Ошибка проверки");
    }

    [RelayCommand]
    private async Task UpdateAll()
    {
        if (!ModsUsable) return;
        var i = SelectedInstance!;
        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            await Ctx.Mods.CheckUpdates(i, _cts.Token);
            var list = Ctx.Mods.ListInstalled(i).Where(m => m.HasUpdate && !m.Disabled).ToList();
            foreach (var m in list) await Ctx.Mods.Update(i, m, MakeProgress(), _cts.Token);
            RefreshInstalledMods();
            Status = list.Count == 0 ? "Все моды актуальны" : $"Обновлено модов: {list.Count}";
        }, "Ошибка обновления");
    }

    async Task UpdateMod(InstalledModVm vm)
    {
        if (SelectedInstance is not { } i) return;
        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            await Ctx.Mods.Update(i, vm.Mod, MakeProgress(), _cts.Token);
            AchAdd("modsUpdated");
            RefreshInstalledMods();
            Status = $"«{vm.Title}» обновлён";
        }, "Ошибка обновления");
    }

    void ToggleMod(InstalledModVm vm)
    {
        if (SelectedInstance is not { } i) return;
        try
        {
            Ctx.Mods.SetEnabled(i, vm.Mod, vm.Mod.Disabled);
            RefreshInstalledMods();
            Status = vm.Mod.Disabled ? $"«{vm.Title}» выключен" : $"«{vm.Title}» включён";
        }
        catch (Exception e) { Log.Error("Переключение мода", e); Status = "Не удалось: " + e.Message; }
    }

    void RemoveMod(InstalledModVm vm)
    {
        if (SelectedInstance is not { } i) return;
        try { Ctx.Mods.Remove(i, vm.Mod); RefreshInstalledMods(); Status = $"«{vm.Title}» удалён"; }
        catch (Exception e) { Log.Error("Удаление мода", e); Status = "Не удалось удалить: " + e.Message; }
    }

    [RelayCommand]
    private void OpenModsFolder()
    {
        if (SelectedInstance is not { } i) return;
        Directory.CreateDirectory(ModService.ModsDir(i));
        Os.Open(ModService.ModsDir(i));
    }
}
