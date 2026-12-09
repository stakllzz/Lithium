using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public ObservableCollection<ModCardVm> PackResults { get; } = new();

    [ObservableProperty] private string packQuery = "";
    [ObservableProperty] private ModSortOption selectedPackSort = Sorts[0];
    [ObservableProperty] private bool hasMorePacks;
    [ObservableProperty] private string packHint = "";

    int _packOffset, _packReq;

    partial void OnSelectedPackSortChanged(ModSortOption value)
    {
        if (OnTab("Packs") && value != null) _ = SearchPacks();
    }

    void EnterPacks()
    {
        if (PackResults.Count == 0 && PackHint == "") _ = SearchPacks();
    }

    // ---------------- Каталог сборок Modrinth ----------------

    [RelayCommand]
    private async Task SearchPacks()
    {
        _packOffset = 0;
        PackResults.Clear();
        HasMorePacks = false;
        await LoadPacksPage();
    }

    [RelayCommand] private async Task LoadMorePacks() => await LoadPacksPage();

    async Task LoadPacksPage()
    {
        var my = ++_packReq;
        try
        {
            PackHint = "Загрузка…";
            var res = await ModpackService.SearchPacks(PackQuery.Trim(), _packOffset, SelectedPackSort?.Key ?? "relevance", default);
            if (my != _packReq) return;
            foreach (var e in res) PackResults.Add(new ModCardVm(e, InstallPackCard));
            _packOffset += res.Count;
            HasMorePacks = res.Count >= 20;
            PackHint = PackResults.Count == 0 ? "Ничего не найдено" : "";
        }
        catch (Exception e)
        {
            if (my != _packReq) return;
            Log.Error("Поиск сборок", e);
            PackHint = "Ошибка: " + e.Message;
        }
    }

    async Task InstallPackCard(ModCardVm card)
    {
        if (IsBusy) { Status = "Дождитесь завершения текущей операции"; return; }
        card.Installing = true;
        try
        {
            _cts = new CancellationTokenSource();
            var progress = MakeProgress();           // создаётся в потоке интерфейса — отчёты вернутся в него же
            var token = _cts.Token;
            await RunBusy(async () =>
            {
                var inst = await Task.Run(() => Ctx.Modpacks.InstallFromModrinth(card.Entry, progress, token));
                card.Installed = true;
                FinishPackImport(inst);
            }, "Не удалось установить сборку");
        }
        finally { card.Installing = false; }
    }

    // ---------------- Импорт из файла ----------------

    [RelayCommand]
    private async Task ImportPackFile()
    {
        if (MainWin is not { } window) return;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
<<<<<<< HEAD
            Title = "Выберите сборку (.mrpack или .zip)",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Сборки (.mrpack, .zip)") { Patterns = new[] { "*.mrpack", "*.zip" } } }
=======
<<<<<<< HEAD
            Title = "Выберите сборку (.mrpack или .zip)",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Сборки (.mrpack, .zip)") { Patterns = new[] { "*.mrpack", "*.zip" } } }
=======
            Title = "Выберите сборку Modrinth (.mrpack)",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Сборки Modrinth") { Patterns = new[] { "*.mrpack" } } }
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        _cts = new CancellationTokenSource();
        var progress = MakeProgress();
        var token = _cts.Token;
        await RunBusy(async () =>
        {
            // Распаковка и копирование файлов — в фоновом потоке, чтобы окно не зависало
<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            var res = await Task.Run(() => Ctx.Modpacks.Import(path, progress, token));
            FinishPackImport(res.Instance, res.Skipped);
        }, "Не удалось установить сборку");
    }

    void FinishPackImport(Instance inst, List<string>? skipped = null)
<<<<<<< HEAD
    {
        Instances.Add(inst);
        SelectedInstance = inst;
        AchAdd("packsImported");
        AchSync();
        RefreshStats();
        Status = skipped is { Count: > 0 }
            ? $"Сборка «{inst.Name}» установлена, но файлов для ручной загрузки: {skipped.Count}. Список — в lithium-manual-downloads.txt в папке игры"
            : $"Сборка «{inst.Name}» установлена ({inst.Summary}). Первый запуск докачает Minecraft и загрузчик";
=======
=======
            var inst = await Task.Run(() => Ctx.Modpacks.Import(path, progress, token));
            FinishPackImport(inst);
        }, "Не удалось установить сборку");
    }

    void FinishPackImport(Instance inst)
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
    {
        Instances.Add(inst);
        SelectedInstance = inst;
        RefreshStats();
<<<<<<< HEAD
        Status = skipped is { Count: > 0 }
            ? $"Сборка «{inst.Name}» установлена, но файлов для ручной загрузки: {skipped.Count}. Список — в lithium-manual-downloads.txt в папке игры"
            : $"Сборка «{inst.Name}» установлена ({inst.Summary}). Первый запуск докачает Minecraft и загрузчик";
=======
        Status = $"Сборка «{inst.Name}» установлена ({inst.Summary}). Первый запуск докачает Minecraft и загрузчик";
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        Page = "Play";
    }

    // ---------------- Экспорт ----------------

    [RelayCommand]
    private async Task ExportPack()
    {
        if (SelectedInstance is not { } inst) { Status = "Выберите инстанс для экспорта"; return; }
        if (MainWin is not { } window) return;

        var invalid = Path.GetInvalidFileNameChars();
        var suggested = new string(inst.Name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт инстанса в сборку .mrpack",
            SuggestedFileName = (suggested.Length > 0 ? suggested : "Сборка") + ".mrpack",
            DefaultExtension = "mrpack",
            FileTypeChoices = new[] { new FilePickerFileType("Сборка Modrinth") { Patterns = new[] { "*.mrpack" } } }
        });
        var path = file?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        _cts = new CancellationTokenSource();
        var progress = MakeProgress();
        var token = _cts.Token;
        await RunBusy(async () =>
        {
            var r = await Task.Run(() => Ctx.Modpacks.Export(inst, path, progress, token));
<<<<<<< HEAD
            AchAdd("packsExported");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            Status = $"Сборка сохранена: модов по ссылкам Modrinth — {r.Linked}, внутри архива — {r.Bundled}, файлов настроек — {r.Overrides}";
            Os.Open(Path.GetDirectoryName(r.Path)!);
        }, "Не удалось экспортировать сборку");
    }
}
