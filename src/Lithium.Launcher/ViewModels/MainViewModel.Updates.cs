using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>
/// Проверка обновлений лаунчера по последнему релизу на GitHub. Лаунчер ничего не скачивает и не подменяет сам:
/// он сообщает о новой версии, а скачивание открывается в браузере.
/// </summary>
public partial class MainViewModel
{
    [ObservableProperty] private bool updateChecking;
    [ObservableProperty] private bool updateAvailable;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UpdateBadgeText))] private string updateVersion = "";
    [ObservableProperty] private string updateTitle = "";
    [ObservableProperty] private string updateNotes = "";
    [ObservableProperty] private string updateStatusText = "";
    [ObservableProperty] private bool autoCheckUpdates = true;

    UpdateInfo? _update;
    bool _updatesReady;

    public string CurrentVersionText => $"Установлена версия {AppInfo.Version}";
    public string UpdateBadgeText => $"Доступна {UpdateVersion}";

    void InitUpdates()
    {
        AutoCheckUpdates = Ctx.Settings.CheckUpdates;
        UpdateStatusText = Ctx.Settings.LastUpdateCheck is { } t ? $"Последняя проверка: {t:dd.MM.yyyy HH:mm}" : "Обновления ещё не проверялись";
        _updatesReady = true;
        if (!AutoCheckUpdates) return;
        // Через несколько секунд после запуска, чтобы проверка не мешала загрузке интерфейса
        _ = Task.Delay(4000).ContinueWith(_ => Dispatcher.UIThread.Post(() => _ = CheckForUpdates(manual: false)));
    }

    partial void OnAutoCheckUpdatesChanged(bool value)
    {
        if (!_updatesReady) return;
        Ctx.Settings.CheckUpdates = value;
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Настройка обновлений не сохранена: " + e.Message); }
    }

    [RelayCommand] private Task CheckUpdatesNow() => CheckForUpdates(manual: true);

    async Task CheckForUpdates(bool manual)
    {
        if (UpdateChecking) return;
        UpdateChecking = true;
        if (manual) UpdateStatusText = "Проверяю…";
        try
        {
            var r = await Ctx.Updates.Check(AppInfo.Version);
            switch (r.Status)
            {
                case UpdateStatus.Available:
                    var info = r.Info!;
                    _update = info;
                    if (manual) Ctx.Settings.SkippedUpdate = "";   // явная проверка отменяет «пропустить»
                    bool show = Ctx.Settings.SkippedUpdate != info.Tag;
                    UpdateAvailable = show;
                    UpdateVersion = info.Version;
                    UpdateTitle = info.Title;
                    UpdateNotes = info.Notes;
                    UpdateStatusText = show ? $"Доступна новая версия: {info.Version}" : $"Версия {info.Version} пропущена по вашему выбору";
                    if (show && !manual)
                        ShowToast("Доступно обновление", $"Lithium Launcher {info.Version}", "Откройте «Настройки», чтобы скачать", "IconStar");
                    break;
                case UpdateStatus.UpToDate:
                    UpdateAvailable = false;
                    UpdateStatusText = $"У вас последняя версия ({AppInfo.Version})";
                    break;
                case UpdateStatus.NoReleases:
                    UpdateAvailable = false;
                    UpdateStatusText = "Релизов на GitHub пока нет";
                    break;
                default:
                    // Автоматическая проверка молчит: нет сети — не повод беспокоить
                    UpdateStatusText = manual ? $"Не удалось проверить обновления: {r.Error}" : UpdateStatusText;
                    return;
            }
            Ctx.Settings.LastUpdateCheck = DateTime.Now;
            try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Настройки не сохранены: " + e.Message); }
        }
        finally { UpdateChecking = false; }
    }

    /// <summary>Прямая ссылка на архив под вашу систему, а если её нет — страница релиза.</summary>
    [RelayCommand] private void DownloadUpdate() => Os.Open(_update?.DownloadUrl ?? _update?.PageUrl ?? AppInfo.RepoUrl + "/releases");
    [RelayCommand] private void OpenReleasePage() => Os.Open(_update?.PageUrl ?? AppInfo.RepoUrl + "/releases");

    [RelayCommand]
    private void SkipUpdate()
    {
        if (_update == null) return;
        Ctx.Settings.SkippedUpdate = _update.Tag;
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Настройки не сохранены: " + e.Message); }
        UpdateAvailable = false;
        UpdateStatusText = $"Версия {_update.Version} пропущена. «Проверить сейчас» покажет её снова";
    }
}
