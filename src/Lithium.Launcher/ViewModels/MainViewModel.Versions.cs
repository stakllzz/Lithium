using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    List<ManifestEntry> _all = new();
    public ObservableCollection<ManifestEntry> Versions { get; } = new();

    [ObservableProperty] private bool showReleases = true;
    [ObservableProperty] private bool showSnapshots;
    [ObservableProperty] private bool showOld;
    [ObservableProperty] private string versionSearch = "";
    [ObservableProperty] private ManifestEntry? selectedVersion;

    partial void OnShowReleasesChanged(bool value) => ApplyVersionFilter();
    partial void OnShowSnapshotsChanged(bool value) => ApplyVersionFilter();
    partial void OnShowOldChanged(bool value) => ApplyVersionFilter();
    partial void OnVersionSearchChanged(string value) => ApplyVersionFilter();

    [RelayCommand]
    private async Task LoadVersions()
    {
        try
        {
            Status = "Загрузка списка версий…";
            _all = await Ctx.Versions.GetManifest();
            ApplyVersionFilter();
            RebuildMcChoices();
            if (string.IsNullOrEmpty(FormMc)) FormMc = _all.FirstOrDefault(v => v.Type == "release")?.Id ?? "";
            Status = $"Версий: {_all.Count}";
        }
        catch (Exception e) { Log.Error("Не удалось загрузить версии", e); Status = "Нет связи с серверами Mojang"; }
    }

    void ApplyVersionFilter()
    {
        var q = VersionSearch.Trim();
        var list = _all.Where(v =>
            (ShowReleases && v.Type == "release") || (ShowSnapshots && v.Type == "snapshot") ||
            (ShowOld && (v.Type == "old_beta" || v.Type == "old_alpha")))
            .Where(v => q.Length == 0 || v.Id.Contains(q, StringComparison.OrdinalIgnoreCase));
        Versions.Clear();
        foreach (var v in list) Versions.Add(v);
    }

    [RelayCommand]
    private async Task InstallVersion()
    {
        if (SelectedVersion is not { } v) { Status = "Выберите версию в списке"; return; }
        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            var pr = MakeProgress();
            await Ctx.Installer.EnsureVanillaJson(v.Id, _cts.Token);
            var rv = MinecraftInstaller.Resolve(v.Id);
            await Ctx.Installer.Install(rv, pr, _cts.Token);
<<<<<<< HEAD
            AchAdd("versionsInstalled");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            Status = $"Minecraft {v.Id} установлен";
        }, "Ошибка установки");
    }

    [RelayCommand]
    private void CreateInstanceFromVersion()
    {
        if (SelectedVersion is not { } v) { Status = "Выберите версию в списке"; return; }
        var i = new Instance { Name = $"Minecraft {v.Id}", McVersion = v.Id, Loader = LoaderType.Vanilla };
        Ctx.Instances.Add(i);
        Instances.Add(i);
        SelectedInstance = i;
<<<<<<< HEAD
        AchSync();
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        Status = $"Создан инстанс «{i.Name}»";
        Page = "Play";
    }
}
