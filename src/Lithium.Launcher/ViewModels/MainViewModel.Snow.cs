using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>Снег на интерфейсе: включается и выключается в один клик (кнопка у версии в боковой панели и «Настройки → Интерфейс»).</summary>
public partial class MainViewModel
{
    [ObservableProperty] private bool snowOn = true;
    [ObservableProperty] private double snowDensity = 40;

    public string SnowButtonTip => SnowOn ? "Выключить снег" : "Включить снег";

    bool _snowReady;
    DispatcherTimer? _snowSaveTimer;

    void InitSnow()
    {
        SnowOn = Ctx.Settings.Snow;
        SnowDensity = Math.Clamp(Ctx.Settings.SnowDensity, 0, 100);
        _snowReady = true;
    }

    [RelayCommand] private void ToggleSnow() => SnowOn = !SnowOn;

    partial void OnSnowOnChanged(bool value)
    {
        OnPropertyChanged(nameof(SnowButtonTip));
        if (_snowReady) SaveSnowSoon();
    }

    partial void OnSnowDensityChanged(double value)
    {
        if (_snowReady) SaveSnowSoon();
    }

    /// <summary>Ползунок густоты шлёт десятки значений в секунду, поэтому в файл настройки пишутся с небольшой задержкой.</summary>
    void SaveSnowSoon()
    {
        if (_snowSaveTimer == null)
        {
            _snowSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _snowSaveTimer.Tick += (_, _) =>
            {
                _snowSaveTimer!.Stop();
                Ctx.Settings.Snow = SnowOn;
                Ctx.Settings.SnowDensity = (int)Math.Round(SnowDensity);
                try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Настройки снега не сохранены: " + e.Message); }
            };
        }
        _snowSaveTimer.Stop();
        _snowSaveTimer.Start();
    }
}
