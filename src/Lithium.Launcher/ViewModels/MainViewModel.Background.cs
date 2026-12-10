using CommunityToolkit.Mvvm.ComponentModel;

namespace Lithium.Launcher.ViewModels;

/// <summary>
/// Чёрно-белый растровый фон («Настройки → Интерфейс → Фон»). Узор и переливание выключаются по отдельности;
/// переливание, кроме того, останавливается общим выключателем «Анимации интерфейса».
/// Значения применяются сразу, без кнопки «Сохранить».
/// </summary>
public partial class MainViewModel
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BgAnimated))] private bool bgOn = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BgAnimated))] private bool bgShimmer = true;

    /// <summary>Узор должен переливаться: включён сам узор, его переливание и анимации интерфейса.</summary>
    public bool BgAnimated => BgOn && BgShimmer && SAnimations;

    bool _bgReady;

    void InitBackground()
    {
        BgOn = Ctx.Settings.BgPattern;
        BgShimmer = Ctx.Settings.BgShimmer;
        _bgReady = true;
    }

    partial void OnBgOnChanged(bool value) => SaveBackground();
    partial void OnBgShimmerChanged(bool value) => SaveBackground();

    void SaveBackground()
    {
        if (!_bgReady) return;
        Ctx.Settings.BgPattern = BgOn;
        Ctx.Settings.BgShimmer = BgShimmer;
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Настройки фона не сохранены: " + e.Message); }
    }
}
