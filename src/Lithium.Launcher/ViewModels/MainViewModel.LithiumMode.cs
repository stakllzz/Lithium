using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private bool lithiumShaders;
    [ObservableProperty] private bool lithiumTuneOptions;

    public bool LithiumOn => SelectedInstance?.LithiumMode == true;
    public string LithiumButton => LithiumOn ? "Выключить режим" : "Включить режим";
    public string LithiumHint => LithiumOn
        ? $"Режим включён: при запуске игре выделяется {LithiumMode.RamMb()} МБ, вместо настройки памяти инстанса."
        : "Ставит моды оптимизации и настраивает память и сборщик мусора. Выключается без потери ваших настроек.";

    void RefreshLithium()
    {
        OnPropertyChanged(nameof(LithiumOn));
        OnPropertyChanged(nameof(LithiumButton));
        OnPropertyChanged(nameof(LithiumHint));
    }

    [RelayCommand]
    private async Task ToggleLithium()
    {
        if (SelectedInstance is not { } i) { Status = "Выберите инстанс"; return; }
        if (GameRunning) { Status = "Сначала закройте игру"; return; }

        await RunBusy(async () =>
        {
            try
            {
                if (i.LithiumMode)
                {
                    LithiumMode.Disable(i, Ctx.Mods);
                    Status = "Режим \"Lithium\" выключен";
                    return;
                }
                var r = await LithiumMode.Enable(i, Ctx.Mods, LithiumShaders, LithiumTuneOptions, MakeProgress(), default);
                Status = r.ModsSkipped ? "Режим включён без модов: для них нужен инстанс с Fabric, Quilt, Forge или NeoForge"
                    : r.Failed.Count > 0 ? $"Режим включён. Не удалось поставить: {string.Join(", ", r.Failed)}"
                    : "Режим \"Lithium\" включён";
            }
            finally
            {
                // Даже после ошибки сохраняем то, что уже успело поставиться
                Ctx.Instances.Save();
                RefreshLithium();
                ResetModBrowse();
            }
        }, "Режим \"Lithium\"");
    }
}
