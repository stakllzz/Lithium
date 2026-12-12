using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>Тексты раздела: у шейдеров и датапаков устройство одно, различаются только слова.</summary>
/// <param name="AfterInstall">Шаблон сообщения после установки: {0} — название, {1} — мир (для датапаков).</param>
public sealed record PackLabels(string Plural, string Search, string InstalledEmpty, string Folder, string AfterInstall,
    string NoInstanceText, string NoWorldText);

/// <summary>То, что разделу нужно от главного окна. Всё через делегаты, чтобы раздел не знал про MainViewModel.</summary>
public sealed record PackHost(
    Func<Instance?> GetInstance,
    Func<Func<Task>, string, Task> RunBusy,
    Func<IProgress<ProgressInfo>> Progress,
    Func<CancellationToken> NewToken,
    Action<string> SetStatus,
    Func<bool> IsOpen,
    Action<string> Go,
    ModSortOption[] Sorts);

/// <summary>
/// Раздел каталога и установленного для контента, который кладётся просто в папку: шейдеры и датапаки.
/// Раньше под каждый вид контента копировался целый файл с командами и кусок разметки; здесь один класс и один шаблон
/// (PackSectionTemplate в App.axaml). Для датапаков (needsWorld) добавляется выбор мира: у каждого мира своя папка datapacks.
/// </summary>
public sealed partial class PackSectionViewModel : ObservableObject
{
    readonly ModService _svc;
    readonly PackHost _host;
    readonly bool _needsWorld;
    List<InstalledMod> _all = new();
    int _offset, _req;
    bool _worldSync;   // идёт обновление списка миров: смену выбранного мира сейчас обрабатывать не нужно

    public PackLabels Labels { get; }
    public bool NeedsWorld => _needsWorld;
    public string[] Sources { get; } = { "Modrinth", "CurseForge" };
    public ModSortOption[] SortOptions => _host.Sorts;
    public ObservableCollection<ModCardVm> Results { get; } = new();
    public ObservableCollection<InstalledModVm> InstalledItems { get; } = new();
    public ObservableCollection<string> Worlds { get; } = new();

    [ObservableProperty] private string tab = "Browse";
    [ObservableProperty] private string source = "Modrinth";
    [ObservableProperty] private string query = "";
    [ObservableProperty] private ModSortOption? selectedSort;
    [ObservableProperty] private string installedFilter = "";
    [ObservableProperty] private bool hasMore;
    [ObservableProperty] private string browseHint = "";
    [ObservableProperty] private string installedHint = "";
    [ObservableProperty] private string installedTabText = "Установлено";
    [ObservableProperty] private string updateAllText = "Обновить все";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Usable))] private string? selectedWorld;

    public PackSectionViewModel(ModService svc, PackLabels labels, PackHost host, bool needsWorld)
    {
        _svc = svc;
        Labels = labels;
        _host = host;
        _needsWorld = needsWorld;
        SelectedSort = host.Sorts[0];
    }

    /// <summary>Есть инстанс (и мир, если он нужен), с которыми можно работать.</summary>
    public bool Usable => _host.GetInstance() != null && (!_needsWorld || !string.IsNullOrEmpty(SelectedWorld));
    public string UnusableTitle => _host.GetInstance() == null ? "Сначала выберите инстанс" : "В инстансе нет миров";
    public string UnusableText => _host.GetInstance() == null ? Labels.NoInstanceText : Labels.NoWorldText;

    partial void OnInstalledFilterChanged(string value) => ApplyFilter();
    partial void OnSourceChanged(string value) { if (_host.IsOpen() && Usable) _ = Search(); }
    partial void OnSelectedSortChanged(ModSortOption? value) { if (_host.IsOpen() && Usable && value != null) _ = Search(); }

    partial void OnSelectedWorldChanged(string? value)
    {
        if (_worldSync) return;
        _svc.World = value;
        ClearResults();
        if (_host.IsOpen() && Usable) Enter();
    }

    /// <summary>Раздел открыт: обновляем миры и список установленного, при первом показе грузим каталог.</summary>
    public void Enter()
    {
        if (_needsWorld && RefreshWorlds()) ClearResults();
        RefreshInstalled();
        if (Usable && Results.Count == 0 && BrowseHint == "") _ = Search();
    }

    /// <summary>Сменили или сохранили инстанс: результаты и установленное относятся к другой версии.</summary>
    public void Reset()
    {
        ClearResults();
        if (_needsWorld) RefreshWorlds();
        OnPropertyChanged(nameof(Usable));
        OnPropertyChanged(nameof(UnusableTitle));
        OnPropertyChanged(nameof(UnusableText));
        if (_host.IsOpen()) Enter();
    }

    void ClearResults()
    {
        _req++;
        Results.Clear();
        InstalledItems.Clear();
        _all = new List<InstalledMod>();
        _offset = 0;
        HasMore = false;
        BrowseHint = "";
        InstalledHint = "";
    }

    /// <summary>Перечитывает миры инстанса. Возвращает true, если выбранный мир при этом сменился.</summary>
    bool RefreshWorlds()
    {
        var before = SelectedWorld;
        _worldSync = true;
        try
        {
            Worlds.Clear();
            if (_host.GetInstance() is { } i) foreach (var w in ModService.ListWorlds(i)) Worlds.Add(w);
            SelectedWorld = before != null && Worlds.Contains(before) ? before : Worlds.FirstOrDefault();
            _svc.World = SelectedWorld;
        }
        finally { _worldSync = false; }
        OnPropertyChanged(nameof(Usable));
        OnPropertyChanged(nameof(UnusableTitle));
        OnPropertyChanged(nameof(UnusableText));
        return before != SelectedWorld;
    }

    [RelayCommand] private void SetTab(string t) { Tab = t; if (t == "Installed") RefreshInstalled(); }
    [RelayCommand] private void GoInstances() => _host.Go("Instances");

    // ---------------- Каталог ----------------
    [RelayCommand]
    private async Task Search()
    {
        _offset = 0;
        Results.Clear();
        HasMore = false;
        await LoadPage();
    }

    [RelayCommand] private async Task LoadMore() => await LoadPage();

    async Task LoadPage()
    {
        if (!Usable) return;
        var i = _host.GetInstance()!;
        var my = ++_req;
        try
        {
            BrowseHint = "Загрузка…";
            var res = await _svc.Search(Source, Query.Trim(), i, _offset, SelectedSort?.Key ?? "relevance", default);
            if (my != _req) return;
            foreach (var e in res) Results.Add(new ModCardVm(e, InstallCard) { Installed = IsInstalled(e) });
            _offset += res.Count;
            HasMore = res.Count >= 20;
            BrowseHint = Results.Count == 0 ? $"Ничего не найдено для Minecraft {i.McVersion}" : "";
        }
        catch (Exception e)
        {
            if (my != _req) return;
            Log.Error("Поиск: " + Labels.Plural, e);
            BrowseHint = "Ошибка: " + e.Message;
        }
    }

    bool IsInstalled(ModEntry e) => _all.Any(m => m.Source == e.Source && m.ProjectId == e.ProjectId);

    async Task InstallCard(ModCardVm c)
    {
        if (!Usable) return;
        var i = _host.GetInstance()!;
        var world = SelectedWorld ?? "";
        await _host.RunBusy(async () =>
        {
            c.Installing = true;
            try
            {
                await _svc.Install(i, c.Entry, _host.Progress(), _host.NewToken());
                RefreshInstalled();
                _host.SetStatus(string.Format(Labels.AfterInstall, c.Title, world));
            }
            finally { c.Installing = false; }
        }, "Ошибка установки");
    }

    // ---------------- Установленное ----------------
    public void RefreshInstalled()
    {
        _all = new List<InstalledMod>();
        if (Usable && _host.GetInstance() is { } i)
        {
            try { _all = _svc.ListInstalled(i); }
            catch (Exception e) { Log.Error("Список: " + Labels.Plural, e); }
        }
        ApplyFilter();
        foreach (var c in Results) c.Installed = IsInstalled(c.Entry);
    }

    void ApplyFilter()
    {
        var q = InstalledFilter.Trim();
        InstalledItems.Clear();
        foreach (var m in _all.Where(m => q.Length == 0 ||
                     m.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || m.FileName.Contains(q, StringComparison.OrdinalIgnoreCase)))
            InstalledItems.Add(new InstalledModVm(m, UpdateOne, ToggleOne, RemoveOne));
        var n = _all.Count(m => m.HasUpdate);
        InstalledTabText = $"Установлено ({_all.Count})";
        UpdateAllText = n > 0 ? $"Обновить все ({n})" : "Обновить все";
        InstalledHint = _all.Count == 0 ? Labels.InstalledEmpty : InstalledItems.Count == 0 ? "Ничего не найдено" : "";
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (!Usable) return;
        var i = _host.GetInstance()!;
        await _host.RunBusy(async () =>
        {
            _host.SetStatus("Проверка обновлений…");
            await _svc.CheckUpdates(i, default);
            RefreshInstalled();
            var n = _all.Count(m => m.HasUpdate);
            _host.SetStatus(n == 0 ? "Всё актуально" : $"Доступно обновлений: {n}");
        }, "Ошибка проверки");
    }

    [RelayCommand]
    private async Task UpdateAll()
    {
        if (!Usable) return;
        var i = _host.GetInstance()!;
        await _host.RunBusy(async () =>
        {
            var token = _host.NewToken();
            await _svc.CheckUpdates(i, token);
            var list = _svc.ListInstalled(i).Where(m => m.HasUpdate && !m.Disabled).ToList();
            foreach (var m in list) await _svc.Update(i, m, _host.Progress(), token);
            RefreshInstalled();
            _host.SetStatus(list.Count == 0 ? "Всё актуально" : $"Обновлено: {list.Count}");
        }, "Ошибка обновления");
    }

    async Task UpdateOne(InstalledModVm vm)
    {
        if (!Usable) return;
        var i = _host.GetInstance()!;
        await _host.RunBusy(async () =>
        {
            await _svc.Update(i, vm.Mod, _host.Progress(), _host.NewToken());
            RefreshInstalled();
            _host.SetStatus($"«{vm.Title}» обновлён");
        }, "Ошибка обновления");
    }

    void ToggleOne(InstalledModVm vm)
    {
        if (!Usable || _host.GetInstance() is not { } i) return;
        try
        {
            _svc.SetEnabled(i, vm.Mod, vm.Mod.Disabled);
            RefreshInstalled();
            _host.SetStatus(vm.Mod.Disabled ? $"«{vm.Title}» выключен" : $"«{vm.Title}» включён");
        }
        catch (Exception e) { Log.Error("Переключение: " + Labels.Plural, e); _host.SetStatus("Не удалось: " + e.Message); }
    }

    void RemoveOne(InstalledModVm vm)
    {
        if (!Usable || _host.GetInstance() is not { } i) return;
        try { _svc.Remove(i, vm.Mod); RefreshInstalled(); _host.SetStatus($"«{vm.Title}» удалён"); }
        catch (Exception e) { Log.Error("Удаление: " + Labels.Plural, e); _host.SetStatus("Не удалось удалить: " + e.Message); }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (!Usable || _host.GetInstance() is not { } i) return;
        var dir = _svc.Dir(i);
        Directory.CreateDirectory(dir);
        Os.Open(dir);
    }
}
