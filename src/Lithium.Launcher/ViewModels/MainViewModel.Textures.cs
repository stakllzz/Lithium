using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>Раздел «Текстурпаки»: поиск на Modrinth / CurseForge и управление папкой resourcepacks выбранного инстанса.</summary>
public partial class MainViewModel
{
    public ObservableCollection<ModCardVm> TextureResults { get; } = new();
    public ObservableCollection<InstalledModVm> InstalledTextures { get; } = new();
    List<InstalledMod> _texturesAll = new();

    [ObservableProperty] private string texturesTab = "Browse";
    [ObservableProperty] private string textureSource = "Modrinth";
    [ObservableProperty] private string textureQuery = "";
    [ObservableProperty] private ModSortOption selectedTextureSort = Sorts[0];
    [ObservableProperty] private string textureInstalledFilter = "";
    [ObservableProperty] private bool hasMoreTextures;
    [ObservableProperty] private string textureBrowseHint = "";
    [ObservableProperty] private string textureInstalledHint = "";
    [ObservableProperty] private string textureInstalledTabText = "Установлено";
    [ObservableProperty] private string textureUpdateAllText = "Обновить все";

    /// <summary>Текстурпаки не зависят от загрузчика — достаточно выбранного инстанса.</summary>
    public bool TexturesUsable => SelectedInstance != null;
    int _texOffset, _texReq;

    partial void OnTextureInstalledFilterChanged(string value) => ApplyTextureFilter();
    partial void OnTextureSourceChanged(string value) { if (OnTab("Textures") && TexturesUsable) _ = SearchTextures(); }
    partial void OnSelectedTextureSortChanged(ModSortOption value) { if (OnTab("Textures") && TexturesUsable && value != null) _ = SearchTextures(); }

    void EnterTextures()
    {
        RefreshInstalledTextures();
        if (TexturesUsable && TextureResults.Count == 0 && TextureBrowseHint == "") _ = SearchTextures();
    }

    /// <summary>Вызывается при смене инстанса: результаты поиска и список установленного относятся к другой версии.</summary>
    void ResetTextureBrowse()
    {
        _texReq++;
        ResolveXray(false);                           // вопрос относился к карточке старого инстанса
        TextureResults.Clear();
        InstalledTextures.Clear();
        _texturesAll = new List<InstalledMod>();
        _texOffset = 0;
        HasMoreTextures = false;
        TextureBrowseHint = "";
        OnPropertyChanged(nameof(TexturesUsable));
        if (OnTab("Textures")) EnterTextures();      // на диск лезем только если раздел открыт
    }

    [RelayCommand] private void SetTexturesTab(string tab) { TexturesTab = tab; if (tab == "Installed") RefreshInstalledTextures(); }

    // ---------------- Каталог ----------------
    [RelayCommand]
    private async Task SearchTextures()
    {
        _texOffset = 0;
        TextureResults.Clear();
        HasMoreTextures = false;
        await LoadTexturesPage();
    }

    [RelayCommand] private async Task LoadMoreTextures() => await LoadTexturesPage();

    async Task LoadTexturesPage()
    {
        if (!TexturesUsable) return;
        var i = SelectedInstance!;
        var my = ++_texReq;
        try
        {
            TextureBrowseHint = "Загрузка…";
            var res = await Ctx.Textures.Search(TextureSource, TextureQuery.Trim(), i, _texOffset, SelectedTextureSort?.Key ?? "relevance", default);
            if (my != _texReq) return;
            foreach (var e in res) TextureResults.Add(new ModCardVm(e, InstallTextureCard) { Installed = IsTextureInstalled(e) });
            _texOffset += res.Count;
            HasMoreTextures = res.Count >= 20;
            TextureBrowseHint = TextureResults.Count == 0 ? $"Ничего не найдено для Minecraft {i.McVersion}" : "";
        }
        catch (Exception e)
        {
            if (my != _texReq) return;
            Log.Error("Поиск текстурпаков", e);
            TextureBrowseHint = "Ошибка: " + e.Message;
        }
    }

    bool IsTextureInstalled(ModEntry e) => _texturesAll.Any(m => m.Source == e.Source && m.ProjectId == e.ProjectId);

    async Task InstallTextureCard(ModCardVm c)
    {
        if (!TexturesUsable || _xrayAnswer != null) return;      // вопрос уже открыт — повторные клики игнорируем
        var i = SelectedInstance!;

        // X-ray даёт нечестное преимущество: сначала спрашиваем, и только потом что-либо скачиваем.
        if (c.IsXray && !await AskXrayConfirmation(c.Title))
        {
            Status = $"Установка «{c.Title}» отменена";
            return;
        }
        if (!ReferenceEquals(SelectedInstance, i)) return;        // пока висел вопрос, инстанс сменили

        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            c.Installing = true;
            try
            {
                await Ctx.Textures.Install(i, c.Entry, MakeProgress(), _cts.Token);
<<<<<<< HEAD
                AchAdd("texturesInstalled");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
                RefreshInstalledTextures();
                Status = $"Текстурпак «{c.Title}» установлен. Включите его в игре: Настройки → Ресурспаки";
            }
            finally { c.Installing = false; }
        }, "Ошибка установки текстурпака");
    }

    // ---------------- Предупреждение об X-ray ----------------
    [ObservableProperty] private bool isXrayWarningOpen;
    [ObservableProperty] private string xrayWarningText = "";
    TaskCompletionSource<bool>? _xrayAnswer;

    Task<bool> AskXrayConfirmation(string title)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _xrayAnswer = tcs;
        XrayWarningText = ContentGuard.XrayWarning(title);
        IsXrayWarningOpen = true;
        return tcs.Task;
    }

    /// <summary>Закрывает вопрос. Безопасно вызывать, когда вопроса нет (например, при смене страницы или инстанса).</summary>
    void ResolveXray(bool accepted)
    {
        var t = _xrayAnswer;
        _xrayAnswer = null;
        IsXrayWarningOpen = false;
        t?.TrySetResult(accepted);
    }

    [RelayCommand] private void AcceptXrayWarning() => ResolveXray(true);
    [RelayCommand] private void DeclineXrayWarning() => ResolveXray(false);

    // ---------------- Установленные ----------------
    void RefreshInstalledTextures()
    {
        _texturesAll = new List<InstalledMod>();
        if (SelectedInstance is { } i)
        {
            try { _texturesAll = Ctx.Textures.ListInstalled(i); }
            catch (Exception e) { Log.Error("Список текстурпаков", e); }
        }
        ApplyTextureFilter();
        foreach (var c in TextureResults) c.Installed = IsTextureInstalled(c.Entry);
    }

    void ApplyTextureFilter()
    {
        var q = TextureInstalledFilter.Trim();
        InstalledTextures.Clear();
        foreach (var m in _texturesAll.Where(m => q.Length == 0 ||
                     m.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || m.FileName.Contains(q, StringComparison.OrdinalIgnoreCase)))
            InstalledTextures.Add(new InstalledModVm(m, UpdateTexture, ToggleTexture, RemoveTexture));
        var n = _texturesAll.Count(m => m.HasUpdate);
        TextureInstalledTabText = $"Установлено ({_texturesAll.Count})";
        TextureUpdateAllText = n > 0 ? $"Обновить все ({n})" : "Обновить все";
        TextureInstalledHint = _texturesAll.Count == 0 ? "Пока нет текстурпаков. Установите из каталога или положите .zip в папку текстурпаков."
                             : InstalledTextures.Count == 0 ? "Ничего не найдено" : "";
    }

    [RelayCommand]
    private async Task CheckTextureUpdates()
    {
        if (!TexturesUsable) return;
        var i = SelectedInstance!;
        await RunBusy(async () =>
        {
            Status = "Проверка обновлений…";
            await Ctx.Textures.CheckUpdates(i, default);
            RefreshInstalledTextures();
            var n = _texturesAll.Count(m => m.HasUpdate);
            Status = n == 0 ? "Все текстурпаки актуальны" : $"Доступно обновлений: {n}";
        }, "Ошибка проверки");
    }

    [RelayCommand]
    private async Task UpdateAllTextures()
    {
        if (!TexturesUsable) return;
        var i = SelectedInstance!;
        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            await Ctx.Textures.CheckUpdates(i, _cts.Token);
            var list = Ctx.Textures.ListInstalled(i).Where(m => m.HasUpdate && !m.Disabled).ToList();
            foreach (var m in list) await Ctx.Textures.Update(i, m, MakeProgress(), _cts.Token);
            RefreshInstalledTextures();
            Status = list.Count == 0 ? "Все текстурпаки актуальны" : $"Обновлено текстурпаков: {list.Count}";
        }, "Ошибка обновления");
    }

    async Task UpdateTexture(InstalledModVm vm)
    {
        if (SelectedInstance is not { } i) return;
        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            await Ctx.Textures.Update(i, vm.Mod, MakeProgress(), _cts.Token);
            RefreshInstalledTextures();
            Status = $"«{vm.Title}» обновлён";
        }, "Ошибка обновления");
    }

    void ToggleTexture(InstalledModVm vm)
    {
        if (SelectedInstance is not { } i) return;
        try
        {
            Ctx.Textures.SetEnabled(i, vm.Mod, vm.Mod.Disabled);
            RefreshInstalledTextures();
            Status = vm.Mod.Disabled ? $"«{vm.Title}» выключен" : $"«{vm.Title}» включён";
        }
        catch (Exception e) { Log.Error("Переключение текстурпака", e); Status = "Не удалось: " + e.Message; }
    }

    void RemoveTexture(InstalledModVm vm)
    {
        if (SelectedInstance is not { } i) return;
        try { Ctx.Textures.Remove(i, vm.Mod); RefreshInstalledTextures(); Status = $"«{vm.Title}» удалён"; }
        catch (Exception e) { Log.Error("Удаление текстурпака", e); Status = "Не удалось удалить: " + e.Message; }
    }

    [RelayCommand]
    private void OpenTexturesFolder()
    {
        if (SelectedInstance is not { } i) return;
        Directory.CreateDirectory(ModService.ResourcePacksDir(i));
        Os.Open(ModService.ResourcePacksDir(i));
    }
}
