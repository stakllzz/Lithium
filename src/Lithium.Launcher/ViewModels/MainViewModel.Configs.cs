using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public sealed class ConfigFileVm
{
    public string Rel { get; }
    public string Details { get; }
    public ConfigFileVm(ConfigFile f)
    {
        Rel = f.Rel;
        Details = $"{Fmt.Size(f.Size)} · {f.Modified:dd.MM.yyyy HH:mm}";
    }
}

/// <summary>Редактор конфигов инстанса (вкладка «Копии и конфиги» → «Конфиги»).</summary>
public partial class MainViewModel
{
    public ObservableCollection<ConfigFileVm> ConfigFiles { get; } = new();

    [ObservableProperty] private string configFilter = "";
    [ObservableProperty] private ConfigFileVm? selectedConfig;
    [ObservableProperty] private string configText = "";
    [ObservableProperty] private bool configDirty;
    [ObservableProperty] private bool configEditable;
    [ObservableProperty] private bool hasConfig;          // файл выбран (открыт или показана причина, почему не открыт)
    [ObservableProperty] private bool configsEmpty = true;
    [ObservableProperty] private string configInfo = "";
    [ObservableProperty] private string configMessage = "";
    [ObservableProperty] private string configStatus = "";
    [ObservableProperty] private bool configStatusIsError;

    List<ConfigFile> _allConfigs = new();
    ConfigDocument? _doc;
    string _configOriginal = "";
    bool _forceSave, _confirmBroken, _selecting;
    DispatcherTimer? _validateTimer;

    void RefreshConfigs()
    {
        if (ConfigDirty) Status = "Несохранённые правки конфига отброшены";
        ClearEditor();
        _allConfigs = SelectedInstance is { } inst ? ConfigService.List(inst.GameDir) : new List<ConfigFile>();
        ConfigsEmpty = _allConfigs.Count == 0;
        ApplyConfigFilter();
    }

    void ClearEditor()
    {
        _doc = null;
        _configOriginal = "";
        _forceSave = _confirmBroken = false;
        ConfigText = "";
        ConfigDirty = false;
        ConfigEditable = false;
        HasConfig = false;
        ConfigInfo = ConfigMessage = ConfigStatus = "";
        ConfigStatusIsError = false;
        _selecting = true;
        SelectedConfig = null;
        _selecting = false;
    }

    partial void OnConfigFilterChanged(string value) => ApplyConfigFilter();

    void ApplyConfigFilter()
    {
        var keep = _doc?.Rel;
        _selecting = true;   // пересборка списка не должна открывать и закрывать файлы
        ConfigFiles.Clear();
        foreach (var f in _allConfigs.Where(f => string.IsNullOrWhiteSpace(ConfigFilter) || f.Rel.Contains(ConfigFilter.Trim(), StringComparison.OrdinalIgnoreCase)))
            ConfigFiles.Add(new ConfigFileVm(f));
        SelectedConfig = keep == null ? null : ConfigFiles.FirstOrDefault(f => f.Rel == keep);
        _selecting = false;
    }

    partial void OnSelectedConfigChanged(ConfigFileVm? value)
    {
        if (_selecting || value == null) return;
        if (ConfigDirty && _doc != null && value.Rel != _doc.Rel)
        {
            // Не теряем правки молча: возвращаем выбор на прежний файл
            Status = "Есть несохранённые изменения: сохраните их или нажмите «Отменить правки»";
            _selecting = true;
            SelectedConfig = ConfigFiles.FirstOrDefault(f => f.Rel == _doc.Rel);
            _selecting = false;
            return;
        }
        OpenConfig(value.Rel);
    }

    void OpenConfig(string rel)
    {
        if (SelectedInstance is not { } inst) return;
        HasConfig = true;
        _forceSave = _confirmBroken = false;
        try
        {
            var doc = ConfigService.Read(inst.GameDir, rel);
            _doc = doc;
            _configOriginal = doc.Text;
            ConfigText = doc.Text;
            ConfigDirty = false;
            ConfigEditable = true;
            ConfigMessage = "";
            ConfigInfo = $"{rel} · {Fmt.Size(doc.Size)} · изменён {doc.ModifiedUtc.ToLocalTime():dd.MM.yyyy HH:mm}";
            ValidateConfig();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Бинарный, не UTF-8 или слишком большой файл: показываем причину и не даём править
            _doc = null;
            _configOriginal = "";
            ConfigText = "";
            ConfigDirty = false;
            ConfigEditable = false;
            ConfigInfo = rel;
            ConfigMessage = e.Message;
            ConfigStatus = "";
            ConfigStatusIsError = false;
        }
    }

    partial void OnConfigTextChanged(string value)
    {
        ConfigDirty = _doc != null && value != _configOriginal;
        _confirmBroken = false;
        // Проверка синтаксиса с задержкой, чтобы не разбирать большой файл на каждую букву
        if (_validateTimer == null)
        {
            _validateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _validateTimer.Tick += (_, _) => { _validateTimer!.Stop(); ValidateConfig(); };
        }
        _validateTimer.Stop();
        _validateTimer.Start();
    }

    void ValidateConfig()
    {
        if (_doc == null) { ConfigStatus = ""; ConfigStatusIsError = false; return; }
        var c = ConfigService.Validate(_doc.Rel, ConfigText);
        ConfigStatus = c.Supported ? c.Message : "";
        ConfigStatusIsError = c.Supported && !c.Ok;
    }

    [RelayCommand]
    private void SaveConfig()
    {
        if (_doc == null) return;
        if (!ConfigDirty) { Status = "Изменений нет"; return; }

        var check = ConfigService.Validate(_doc.Rel, ConfigText);
        if (check.Supported && !check.Ok && !_confirmBroken)
        {
            // Сломанный конфиг может не дать игре запуститься, поэтому спрашиваем ещё раз
            _confirmBroken = true;
            Status = $"{check.Message}. Нажмите «Сохранить» ещё раз, чтобы сохранить как есть";
            return;
        }

        try
        {
            _doc = Ctx.Configs.Save(_doc, ConfigText, _forceSave);
            _forceSave = _confirmBroken = false;
            _configOriginal = _doc.Text;
            ConfigDirty = ConfigText != _configOriginal;
            ConfigInfo = $"{_doc.Rel} · {Fmt.Size(_doc.Size)} · изменён {_doc.ModifiedUtc.ToLocalTime():dd.MM.yyyy HH:mm}";
            Status = GameRunning ? "Сохранено. Игра запущена: изменения вступят в силу после её перезапуска" : $"Сохранено: {_doc.Rel}";
            RefreshConfigListKeepingSelection();
        }
        catch (ConfigConflictException e)
        {
            _forceSave = true;
            Status = $"{e.Message} Нажмите «Сохранить» ещё раз, чтобы перезаписать: прежняя версия останется в истории";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = $"Не удалось сохранить: {e.Message}";
        }
    }

    void RefreshConfigListKeepingSelection()
    {
        if (SelectedInstance is { } inst) _allConfigs = ConfigService.List(inst.GameDir);
        ApplyConfigFilter();
    }

    /// <summary>Отбрасывает правки и заново читает файл с диска.</summary>
    [RelayCommand]
    private void ReloadConfig()
    {
        if (_doc == null) return;
        OpenConfig(_doc.Rel);
        Status = "Правки отменены";
    }

    /// <summary>Возвращает предыдущую сохранённую версию; повторное нажатие вернёт отменённую.</summary>
    [RelayCommand]
    private void RevertConfig()
    {
        if (_doc == null) return;
        try
        {
            Ctx.Configs.RevertToPrevious(_doc);
            OpenConfig(_doc.Rel);
            Status = "Возвращена предыдущая версия. Нажмите ещё раз, чтобы вернуть изменения";
        }
        catch (InvalidOperationException e) { Status = e.Message; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = $"Не удалось откатить файл: {e.Message}"; }
    }

    [RelayCommand] private void OpenConfigExternal() { if (_doc != null) Os.Open(_doc.FullPath); }

    [RelayCommand]
    private void OpenConfigFolder()
    {
        if (SelectedInstance is not { } inst) return;
        var dir = _doc != null ? Path.GetDirectoryName(_doc.FullPath)! : Path.Combine(inst.GameDir, "config");
        Directory.CreateDirectory(dir);
        Os.Open(dir);
    }
}
