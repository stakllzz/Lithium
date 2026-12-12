using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public ObservableCollection<JavaInfo> JavaCandidates { get; } = new();

    [ObservableProperty] private string sClientId = "";
    [ObservableProperty] private string sCurseKey = "";
    [ObservableProperty] private bool sAutoJava = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BgAnimated))] private bool sAnimations = true;
    [ObservableProperty] private int sOnLaunch;
    [ObservableProperty] private int sOnExit = 1;
    [ObservableProperty] private int sLanguage;   // 0 — русский, 1 — English
    [ObservableProperty] private bool sAutoLaunch;
    [ObservableProperty] private bool sDiscordEnabled;
    [ObservableProperty] private string sDiscordAppId = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DiscordPreview))] private string sDiscordDetails = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DiscordPreview))] private string sDiscordState = "";
    [ObservableProperty] private string sDiscordIdleDetails = "";
    [ObservableProperty] private string sDiscordIdleState = "";
    [ObservableProperty] private bool sDiscordShowTimer = true;
    [ObservableProperty] private string sDiscordLargeImage = "";
    [ObservableProperty] private string sDiscordLargeText = "";
    [ObservableProperty] private string sDiscordButtonLabel = "";
    [ObservableProperty] private string sDiscordButtonUrl = "";
    [ObservableProperty] private string sJavaPath = "";
    [ObservableProperty] private string sJvmArgs = "";
    [ObservableProperty] private double sMinRam = 1024;
    [ObservableProperty] private double sMaxRam = 4096;
    [ObservableProperty] private JavaInfo? selectedJava;

    /// <summary>Язык меняется сразу, без кнопки «Сохранить»: так видно результат и не нужен перезапуск.</summary>
    partial void OnSLanguageChanged(int value)
    {
        var lang = value == 1 ? "en" : "ru";
        Loc.SetLanguage(lang);
        if (Ctx.Settings.Language == lang) return;
        Ctx.Settings.Language = lang;
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить язык: " + e.Message); }
    }

    partial void OnSelectedJavaChanged(JavaInfo? value) { if (value != null) SJavaPath = value.Path; }

    void LoadSettingsForm()
    {
        var s = Ctx.Settings;
        SClientId = s.MsClientId; SCurseKey = s.CurseForgeKey; SAutoJava = s.AutoJava; SJavaPath = s.JavaPath;
        SJvmArgs = s.JvmArgs; SMinRam = s.MinRamMb; SMaxRam = s.MaxRamMb; SAnimations = s.Animations;
        SOnLaunch = s.OnLaunch; SOnExit = s.OnExit; SAutoLaunch = s.AutoLaunch;
        SLanguage = Loc.IsEnglish ? 1 : 0;
        SDiscordEnabled = s.DiscordEnabled; SDiscordAppId = s.DiscordAppId;
        SDiscordDetails = s.DiscordDetails; SDiscordState = s.DiscordState;
        SDiscordIdleDetails = s.DiscordIdleDetails; SDiscordIdleState = s.DiscordIdleState;
        SDiscordShowTimer = s.DiscordShowTimer; SDiscordLargeImage = s.DiscordLargeImage; SDiscordLargeText = s.DiscordLargeText;
        SDiscordButtonLabel = s.DiscordButtonLabel; SDiscordButtonUrl = s.DiscordButtonUrl;
    }

    [RelayCommand]
    private void SaveSettings()
    {
        var s = Ctx.Settings;
        s.MsClientId = SClientId.Trim(); s.CurseForgeKey = SCurseKey.Trim(); s.AutoJava = SAutoJava;
        s.JavaPath = SJavaPath.Trim(); s.JvmArgs = SJvmArgs.Trim(); s.Animations = SAnimations;
        s.OnLaunch = SOnLaunch; s.OnExit = SOnExit; s.AutoLaunch = SAutoLaunch;
        s.DiscordEnabled = SDiscordEnabled; s.DiscordAppId = SDiscordAppId.Trim();
        s.DiscordDetails = SDiscordDetails; s.DiscordState = SDiscordState;
        s.DiscordIdleDetails = SDiscordIdleDetails; s.DiscordIdleState = SDiscordIdleState;
        s.DiscordShowTimer = SDiscordShowTimer; s.DiscordLargeImage = SDiscordLargeImage.Trim(); s.DiscordLargeText = SDiscordLargeText;
        s.DiscordButtonLabel = SDiscordButtonLabel.Trim(); s.DiscordButtonUrl = SDiscordButtonUrl.Trim();
        s.MaxRamMb = (int)SMaxRam; s.MinRamMb = (int)Math.Min(SMinRam, SMaxRam);
        try { s.Save(); Status = "Настройки сохранены"; _ = ApplyDiscordSettings(); }
        catch (Exception e) { Status = "Не удалось сохранить настройки: " + e.Message; }
    }

    [RelayCommand]
    private async Task DetectJava()
    {
        Status = "Поиск Java…";
        var list = await Task.Run(() => Ctx.Java.Detect());
        JavaCandidates.Clear();
        foreach (var j in list) JavaCandidates.Add(j);
        Status = list.Count == 0 ? "Java не найдена — включите автоматическую загрузку" : $"Найдено установок Java: {list.Count}";
    }
}
