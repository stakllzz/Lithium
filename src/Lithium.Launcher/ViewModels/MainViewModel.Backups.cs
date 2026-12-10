using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>Строка списка копий. Опасные кнопки работают в два нажатия: первое «заряжает», второе выполняет.</summary>
public sealed partial class BackupItemVm : ObservableObject
{
    public BackupInfo Info { get; }
    public string KindText { get; }
    public string TagText { get; }
    public string Details { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(RestoreLabel))] private bool restoreArmed;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DeleteLabel))] private bool deleteArmed;
    public string RestoreLabel => RestoreArmed ? "Точно восстановить?" : "Восстановить";
    public string DeleteLabel => DeleteArmed ? "Точно удалить?" : "Удалить";

    public IRelayCommand RestoreCommand { get; }
    public IRelayCommand DeleteCommand { get; }

    public BackupItemVm(BackupInfo info, Action<BackupItemVm> restore, Action<BackupItemVm> delete)
    {
        Info = info;
        KindText = info.Kind switch { BackupKind.Worlds => "Миры", BackupKind.Config => "Настройки", _ => "Весь инстанс" };
        TagText = info.Tag switch { BackupTag.Auto => "авто", BackupTag.Safety => "перед восстановлением", _ => "вручную" };
        Details = $"{info.Created:dd.MM.yyyy HH:mm} · {Fmt.Size(info.Size)}";
        RestoreCommand = new RelayCommand(() => restore(this));
        DeleteCommand = new RelayCommand(() => delete(this));
    }

    public void Disarm() { RestoreArmed = false; DeleteArmed = false; }
}

/// <summary>Резервные копии миров и настроек инстанса (вкладка «Копии и конфиги» → «Резервные копии»).</summary>
public partial class MainViewModel
{
    [ObservableProperty] private string filesTab = "Backups";
    [ObservableProperty] private bool backupsEmpty = true;
    [ObservableProperty] private bool autoBackupWorlds;
    [ObservableProperty] private double autoBackupKeep = 5;

    public ObservableCollection<BackupItemVm> BackupItems { get; } = new();

    bool _backupReady;
    DispatcherTimer? _backupSaveTimer, _disarmTimer;

    void InitBackups()
    {
        AutoBackupWorlds = Ctx.Settings.AutoBackupWorlds;
        AutoBackupKeep = Math.Clamp(Ctx.Settings.AutoBackupKeep, 1, 20);
        _backupReady = true;
    }

    partial void OnAutoBackupWorldsChanged(bool value) { if (_backupReady) SaveBackupSettingsSoon(); }
    partial void OnAutoBackupKeepChanged(double value) { if (_backupReady) SaveBackupSettingsSoon(); }

    /// <summary>Ползунок шлёт много значений подряд, поэтому запись в настройки — с небольшой задержкой.</summary>
    void SaveBackupSettingsSoon()
    {
        if (_backupSaveTimer == null)
        {
            _backupSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _backupSaveTimer.Tick += (_, _) =>
            {
                _backupSaveTimer!.Stop();
                Ctx.Settings.AutoBackupWorlds = AutoBackupWorlds;
                Ctx.Settings.AutoBackupKeep = (int)Math.Round(AutoBackupKeep);
                try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Настройки копий не сохранены: " + e.Message); }
            };
        }
        _backupSaveTimer.Stop();
        _backupSaveTimer.Start();
    }

    [RelayCommand]
    private void SetFilesTab(string tab)
    {
        FilesTab = tab;
        if (tab == "Configs") RefreshConfigs(); else RefreshBackups();
    }

    /// <summary>Обновляет обе вкладки: при входе на страницу и при смене инстанса.</summary>
    void RefreshFiles() { RefreshBackups(); RefreshConfigs(); }

    void RefreshBackups()
    {
        BackupItems.Clear();
        if (SelectedInstance is { } inst)
            foreach (var b in Ctx.Backups.List(inst)) BackupItems.Add(new BackupItemVm(b, RestoreBackup, DeleteBackup));
        BackupsEmpty = BackupItems.Count == 0;
    }

    [RelayCommand]
    private async Task CreateBackup(string kind)
    {
        if (SelectedInstance is not { } inst) { Status = "Выберите инстанс"; return; }
        var k = kind switch { "worlds" => BackupKind.Worlds, "config" => BackupKind.Config, _ => BackupKind.Full };
        if (GameRunning && k != BackupKind.Config)
        {
            Status = "Закройте игру: во время игры файлы миров меняются, и копия получилась бы неполной";
            return;
        }
        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            var b = await Ctx.Backups.Create(inst, k, BackupTag.Manual, MakeProgress(), _cts.Token);
            RefreshBackups();
            Status = $"Копия создана ({Fmt.Size(b.Size)})";
        }, "Не удалось создать копию");
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        if (SelectedInstance is not { } inst) return;
        var dir = Ctx.Backups.DirFor(inst);
        Directory.CreateDirectory(dir);
        Os.Open(dir);
    }

    // ------------------------------------------------------------------ восстановление и удаление (в два нажатия)

    void Arm(BackupItemVm item, bool restore)
    {
        foreach (var other in BackupItems) other.Disarm();
        if (restore) item.RestoreArmed = true; else item.DeleteArmed = true;
        // Если второго нажатия нет, кнопка возвращается в обычное состояние
        if (_disarmTimer == null)
        {
            _disarmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _disarmTimer.Tick += (_, _) => { _disarmTimer!.Stop(); foreach (var b in BackupItems) b.Disarm(); };
        }
        _disarmTimer.Stop();
        _disarmTimer.Start();
    }

    void RestoreBackup(BackupItemVm item)
    {
        if (!item.RestoreArmed)
        {
            Arm(item, restore: true);
            Status = "Нажмите ещё раз, чтобы восстановить. Перед заменой лаунчер сделает страховочную копию текущего состояния";
            return;
        }
        item.Disarm();
        _ = DoRestore(item);
    }

    async Task DoRestore(BackupItemVm item)
    {
        if (SelectedInstance is not { } inst) return;
        if (GameRunning)
        {
            Status = "Закройте игру перед восстановлением копии";
            return;
        }
        _cts = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            int n = await Ctx.Backups.Restore(inst, item.Info, MakeProgress(), _cts.Token);
            RefreshBackups();
            RefreshConfigs();
            Status = $"Восстановлено файлов: {n}";
        }, "Не удалось восстановить копию");
    }

    void DeleteBackup(BackupItemVm item)
    {
        if (!item.DeleteArmed)
        {
            Arm(item, restore: false);
            Status = "Нажмите ещё раз, чтобы удалить копию безвозвратно";
            return;
        }
        try
        {
            Ctx.Backups.Delete(item.Info);
            RefreshBackups();
            Status = "Копия удалена";
        }
        catch (Exception e) { Status = $"Не удалось удалить копию: {e.Message}"; }
    }

    // ------------------------------------------------------------------ автокопия перед запуском

    /// <summary>Копия миров перед запуском игры (если включена). Любая ошибка только пишется в журнал и запуску не мешает.</summary>
    async Task AutoBackupBeforeLaunch(Instance inst)
    {
        if (!Ctx.Settings.AutoBackupWorlds) return;
        try
        {
            // Не чаще раза в полчаса: быстрые перезапуски не должны копировать миры снова и снова
            var last = Ctx.Backups.List(inst).FirstOrDefault(b => b.Tag == BackupTag.Auto);
            if (last != null && DateTime.Now - last.Created < TimeSpan.FromMinutes(30)) return;
            Status = "Резервная копия миров перед запуском…";
            await Ctx.Backups.Create(inst, BackupKind.Worlds, BackupTag.Auto, MakeProgress(), _cts.Token);
            Ctx.Backups.Prune(inst, BackupTag.Auto, Ctx.Settings.AutoBackupKeep);
        }
        catch (InvalidOperationException) { /* миров ещё нет — копировать нечего */ }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { Log.Warn("Автокопия миров не удалась: " + e.Message); }
    }
}
