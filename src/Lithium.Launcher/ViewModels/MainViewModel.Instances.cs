using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public LoaderType[] LoaderTypes { get; } = Enum.GetValues<LoaderType>();
    public ObservableCollection<string> McChoices { get; } = new();
    public ObservableCollection<string> LoaderVersionChoices { get; } = new();
    public double RamLimit { get; } = Math.Max(4096, Math.Floor(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024.0 / 1024.0 / 256) * 256);

    [ObservableProperty] private string formName = "";
    [ObservableProperty] private string formMc = "";
    [ObservableProperty] private LoaderType formLoader = LoaderType.Vanilla;
    [ObservableProperty] private string formLoaderVersion = "";
    [ObservableProperty] private double formRam;
    [ObservableProperty] private string formJvm = "";
    [ObservableProperty] private string formJava = "";
    [ObservableProperty] private bool formSnapshots;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(GraphicsHint))] private bool formVulkan;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(GraphicsHint))] private bool graphicsSupported;
    [ObservableProperty] private bool deleteArmed;

    bool _loadingForm;
    bool _graphicsTouched;   // пользователь сам трогал переключатель API: только тогда пишем выбор в инстанс
    int _loaderReq;

    partial void OnFormSnapshotsChanged(bool value) => RebuildMcChoices();
    partial void OnFormMcChanged(string value)
    {
        if (_graphicsTouched) GraphicsSupported = GraphicsBackends.IsSupported(value);
        else SyncGraphicsToggle(SelectedInstance);
        if (!_loadingForm) _ = RefreshLoaderVersions();
    }

    partial void OnFormVulkanChanged(bool value)
    {
        if (_loadingForm) return;
        _graphicsTouched = true;
        OnPropertyChanged(nameof(GraphicsHint));
    }

    /// <summary>Пояснение под переключателем OpenGL / Vulkan.</summary>
    public string GraphicsHint =>
        !GraphicsSupported ? "Vulkan доступен в Minecraft 26.2 и новее — для этой версии используется OpenGL."
        : !_graphicsTouched && string.IsNullOrEmpty(SelectedInstance?.GraphicsBackend) ? "Пока вы не переключали, лаунчер не вмешивается: графический API выбирает сама игра."
        : FormVulkan ? "Игра будет запущена с Vulkan. Если она не стартует, переключите на OpenGL."
        : "Игра будет запущена с OpenGL — самый совместимый вариант.";

    /// <summary>Ставит переключатель по сохранённому выбору инстанса (или по тому, что выбрала бы сама игра).</summary>
    void SyncGraphicsToggle(Instance? i)
    {
        var wasLoading = _loadingForm;
        _loadingForm = true;   // это не действие пользователя
        FormVulkan = i?.GraphicsBackend switch
        {
            GraphicsBackends.Vulkan => true,
            GraphicsBackends.OpenGL => false,
            _ => GraphicsBackends.DefaultIsVulkan(FormMc)
        };
        _loadingForm = wasLoading;
        GraphicsSupported = GraphicsBackends.IsSupported(FormMc);
        OnPropertyChanged(nameof(GraphicsHint));
    }
    partial void OnFormLoaderChanged(LoaderType value) { if (!_loadingForm) _ = RefreshLoaderVersions(); }

    void RebuildMcChoices()
    {
        var keep = FormMc;
        McChoices.Clear();
        foreach (var v in _all.Where(v => v.Type == "release" || (FormSnapshots && v.Type == "snapshot"))) McChoices.Add(v.Id);
        if (!string.IsNullOrEmpty(keep) && !McChoices.Contains(keep)) McChoices.Insert(0, keep);
        FormMc = keep;
    }

    void LoadForm(Instance? i)
    {
        DeleteArmed = false;
        if (i == null) return;
        _loadingForm = true;
        FormName = i.Name;
        FormMc = i.McVersion;
        FormLoader = i.Loader;
        FormLoaderVersion = i.LoaderVersion;
        FormRam = i.MaxRamMb;
        FormJvm = i.JvmArgs;
        FormJava = i.JavaPath;
        _graphicsTouched = false;
        SyncGraphicsToggle(i);
        _loadingForm = false;
        if (!McChoices.Contains(i.McVersion)) McChoices.Insert(0, i.McVersion);
        _ = RefreshLoaderVersions();
    }

    async Task RefreshLoaderVersions()
    {
        var my = ++_loaderReq;
        var keep = FormLoaderVersion;
        var mc = FormMc;
        var loader = FormLoader;
        if (loader == LoaderType.Vanilla || string.IsNullOrWhiteSpace(mc))
        {
            LoaderVersionChoices.Clear();
            FormLoaderVersion = "";
            return;
        }
        try
        {
            var list = await Ctx.Loaders.GetVersions(loader, mc, default);
            if (my != _loaderReq) return;
            LoaderVersionChoices.Clear();
            foreach (var s in list) LoaderVersionChoices.Add(s);
            FormLoaderVersion = list.Contains(keep) ? keep : list.FirstOrDefault() ?? "";
            if (list.Count == 0) Status = $"Для Minecraft {mc} нет версий {loader}";
        }
        catch (Exception e)
        {
            if (my != _loaderReq) return;
            Log.Error("Версии загрузчика", e);
            Status = "Не удалось получить версии загрузчика: " + e.Message;
        }
    }

    [RelayCommand]
    private void CreateInstance()
    {
        if (string.IsNullOrWhiteSpace(FormMc)) { Status = "Выберите версию Minecraft"; return; }
        var i = new Instance
        {
            Name = string.IsNullOrWhiteSpace(FormName) ? $"{FormMc} {FormLoader}" : FormName.Trim(),
            McVersion = FormMc, Loader = FormLoader,
            LoaderVersion = FormLoader == LoaderType.Vanilla ? "" : FormLoaderVersion,
            MaxRamMb = (int)FormRam, JvmArgs = FormJvm.Trim(), JavaPath = FormJava.Trim(),
            GraphicsBackend = _graphicsTouched && GraphicsSupported ? (FormVulkan ? GraphicsBackends.Vulkan : GraphicsBackends.OpenGL) : ""
        };
        Ctx.Instances.Add(i);
        Instances.Add(i);
        SelectedInstance = i;
<<<<<<< HEAD
        AchSync();
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        Status = $"Инстанс «{i.Name}» создан";
    }

    [RelayCommand]
    private void SaveInstance()
    {
        if (SelectedInstance is not { } i) { Status = "Выберите инстанс"; return; }
        bool changed = i.McVersion != FormMc || i.Loader != FormLoader || (FormLoader != LoaderType.Vanilla && i.LoaderVersion != FormLoaderVersion);
        i.Name = string.IsNullOrWhiteSpace(FormName) ? i.Name : FormName.Trim();
        i.McVersion = FormMc;
        i.Loader = FormLoader;
        i.LoaderVersion = FormLoader == LoaderType.Vanilla ? "" : FormLoaderVersion;
        i.MaxRamMb = (int)FormRam;
        i.JvmArgs = FormJvm.Trim();
        i.JavaPath = FormJava.Trim();
        if (_graphicsTouched && GraphicsSupported) i.GraphicsBackend = FormVulkan ? GraphicsBackends.Vulkan : GraphicsBackends.OpenGL;
        _graphicsTouched = false;
        OnPropertyChanged(nameof(GraphicsHint));
        if (changed) i.InstalledVersionId = "";   // загрузчик будет переустановлен при запуске
        Ctx.Instances.Save();
        i.Touch();
        ResetModBrowse();
<<<<<<< HEAD
        AchSync();
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        Status = changed ? "Сохранено. Загрузчик будет установлен при следующем запуске; проверьте совместимость модов" : "Сохранено";
    }

    [RelayCommand]
    private void DeleteInstance()
    {
        if (SelectedInstance is not { } i) return;
        if (!DeleteArmed) { DeleteArmed = true; Status = "Нажмите «Удалить» ещё раз — будут удалены и все файлы инстанса (миры, моды)"; return; }
        Ctx.Instances.Remove(i, true);
        Instances.Remove(i);
        SelectedInstance = Instances.FirstOrDefault();
        DeleteArmed = false;
        Status = "Инстанс удалён";
    }

    [RelayCommand] private void OpenInstanceFolder() { if (SelectedInstance is { } i) { Directory.CreateDirectory(i.GameDir); Os.Open(i.GameDir); } }
}
