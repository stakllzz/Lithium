using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public LauncherContext Ctx { get; } = new();
    public ObservableCollection<string> LogLines { get; } = new();
    public string VersionText => $"Lithium Launcher {AppInfo.Version}";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Section), nameof(SectionHasTabs))] private string page = "Play";
    [ObservableProperty] private string status = "Готов";
    [ObservableProperty] private double progressValue;
    [ObservableProperty] private bool progressIndeterminate;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HeroState))] private bool isBusy;

    public MainViewModel()
    {
        Skins = new SkinsViewModel(this, PickSkinFile, PickCapeFile);
        InitPackSections();
        Log.Line += s => Dispatcher.UIThread.Post(() =>
        {
            LogLines.Add(s);
            if (LogLines.Count > 1500) LogLines.RemoveAt(0);
        });

        foreach (var i in Ctx.Instances.Items) Instances.Add(i);
        foreach (var a in Ctx.Accounts.Store.Accounts) Accounts.Add(a);
        LoadSettingsForm();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == Ctx.Accounts.Store.SelectedId) ?? Accounts.FirstOrDefault();
        SelectedInstance = Instances.FirstOrDefault(i => i.Id == Ctx.Settings.LastInstanceId) ?? Instances.FirstOrDefault();
        _ = LoadVersions();

        InitAccent();
        InitFonts();
        InitSnow();
        InitBackground();
        InitBackups();
        InitUpdates();
        RefreshHeroSkin();
        InitSetup();
        InitAchievements();
        LoadServers();
        RefreshStats();
        _ = UpdateDiscord();
        if (Ctx.Settings.AutoLaunch && !ShowSetup) _ = AutoLaunch();
    }

    [RelayCommand] private void Go(string p) => Page = p;

    IProgress<ProgressInfo> MakeProgress() => new Progress<ProgressInfo>(p =>
    {
        Status = p.Stage;
        ProgressIndeterminate = p.Fraction < 0;
        ProgressValue = Math.Max(0, p.Fraction) * 100;
    });

    Task RunBusy(Func<Task> work, string errPrefix) => RunBusy(work, errPrefix, null);

    /// <summary>onError вызывается, если работа завершилась ошибкой (но не отменой).</summary>
    async Task RunBusy(Func<Task> work, string errPrefix, Action? onError)
    {
        if (IsBusy) return;
        IsBusy = true;
        try { await work(); }
        catch (OperationCanceledException) { Status = "Отменено"; }
        catch (Exception e) { Log.Error(errPrefix, e); Status = $"{errPrefix}: {e.Message}"; onError?.Invoke(); }
        finally { IsBusy = false; ProgressValue = 0; ProgressIndeterminate = false; }
    }

    [RelayCommand] private void OpenLogs() => Os.Open(AppPaths.Logs);
    [RelayCommand] private void OpenDataFolder() => Os.Open(AppPaths.Root);
}
