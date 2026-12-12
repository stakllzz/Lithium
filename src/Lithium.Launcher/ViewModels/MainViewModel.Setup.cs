using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>Одна полоска индикатора шагов мастера.</summary>
public partial class SetupDot : ObservableObject
{
    [ObservableProperty] private bool isOn;
    [ObservableProperty] private bool isCurrent;
}

/// <summary>
/// Мастер первого запуска: приветствие и язык → профиль → первый инстанс и память → внешний вид → итог.
/// Показывается один раз (Settings.SetupDone) и повторно запускается из «Настройки → Интерфейс».
/// Всё, что делает мастер, — это уже существующие команды лаунчера: отдельной логики настройки здесь нет.
/// </summary>
public partial class MainViewModel
{
    static readonly string[] SetupPages = { "Welcome", "Profile", "Game", "Look", "Done" };

    public ObservableCollection<SetupDot> SetupDots { get; } = new();

    [ObservableProperty] private bool showSetup;
    [ObservableProperty] private string setupPage = "Welcome";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SetupCanBack), nameof(SetupCanSkip), nameof(SetupNextLabel), nameof(SetupStepText))]
    private int setupIndex;
    [ObservableProperty] private bool setupCreateInstance = true;
    [ObservableProperty] private string setupMsNote = "";
    [ObservableProperty] private string setupSummaryAccount = "";
    [ObservableProperty] private string setupSummaryInstance = "";

    public string SetupStepText => $"{SetupIndex + 1} / {SetupPages.Length}";
    public bool SetupIsLast => SetupIndex == SetupPages.Length - 1;
    public bool SetupCanBack => SetupIndex > 0 && !SetupIsLast;
    public bool SetupCanSkip => !SetupIsLast;
    public string SetupNextLabel => SetupIndex == 0 ? "Начать" : SetupIsLast ? "Открыть лаунчер" : "Далее";

    partial void OnSetupIndexChanged(int value)
    {
        SetupPage = SetupPages[value];
        for (int i = 0; i < SetupDots.Count; i++) { SetupDots[i].IsOn = i <= value; SetupDots[i].IsCurrent = i == value; }
        if (SetupPages[value] == "Done") BuildSetupSummary();
    }

    /// <summary>Вызывается при создании окна: решает, нужен ли мастер.</summary>
    void InitSetup()
    {
        var s = Ctx.Settings;
        if (s.SetupDone) return;
        if (Accounts.Count > 0 || Instances.Count > 0)
        {
            // Обновление со старой версии: лаунчер уже настроен, мастер только мешал бы
            s.SetupDone = true;
            try { s.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить настройки: " + e.Message); }
            return;
        }
        BeginSetup(firstRun: true);
    }

    void BeginSetup(bool firstRun)
    {
        SetupDots.Clear();
        for (int i = 0; i < SetupPages.Length; i++) SetupDots.Add(new SetupDot { IsOn = i == 0, IsCurrent = i == 0 });
        SetupCreateInstance = Instances.Count == 0;
        SetupMsNote = "";
        // Разумная память по умолчанию: половина доступной, от 2 до 8 ГБ (повторный запуск мастера значения не трогает)
        if (firstRun)
            SMaxRam = Math.Clamp(Math.Floor(RamLimit / 2 / 256) * 256, 2048, Math.Min(8192, RamLimit));
        SetupIndex = 0;
        SetupPage = SetupPages[0];
        ShowSetup = true;
    }

    [RelayCommand] private void RunSetupAgain() => BeginSetup(firstRun: false);

    [RelayCommand]
    private void SetupNext()
    {
        var current = SetupPages[SetupIndex];
        if (current == "Profile" && LoginActive)
        {
            Status = "Завершите вход через Microsoft или нажмите «Отмена».";
            return;
        }
        if (current == "Game" && !CommitSetupInstance()) return;
        if (SetupIsLast) { FinishSetup(); return; }
        SetupIndex++;
    }

    [RelayCommand] private void SetupBack() { if (SetupCanBack) SetupIndex--; }

    /// <summary>Пропуск: ничего не сохраняем, форму возвращаем к сохранённым настройкам.</summary>
    [RelayCommand]
    private void SetupSkip()
    {
        _loginCts?.Cancel();
        LoadSettingsForm();
        Ctx.Settings.SetupDone = true;
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить настройки: " + e.Message); }
        ShowSetup = false;
        Page = "Play";
        Status = "Готов";
    }

    [RelayCommand]
    private async Task SetupMicrosoft()
    {
        if (Ctx.Accounts.ClientId == "")
        {
            // Обычная команда в этом случае переходит в «Настройки» — мастер этим бы прервался
            SetupMsNote = "Для входа через Microsoft нужен Azure Client ID. Укажите его позже в «Настройки» (инструкция — в README), а пока можно играть с офлайн-профилем.";
            return;
        }
        SetupMsNote = "";
        await AddAccount();
    }

    bool CommitSetupInstance()
    {
        if (!SetupCreateInstance) return true;
        if (string.IsNullOrWhiteSpace(FormMc))
        {
            Status = "Список версий ещё не загружен. Проверьте интернет или снимите галочку и создайте инстанс позже.";
            return false;
        }
        FormName = FormLoader == LoaderType.Vanilla ? $"Minecraft {FormMc}" : $"Minecraft {FormMc} {FormLoader}";
        FormRam = SMaxRam;
        CreateInstance();
        SetupCreateInstance = false;   // «Назад» → «Далее» не создаст дубль
        return true;
    }

    void BuildSetupSummary()
    {
        SetupSummaryAccount = SelectedAccount?.DisplayName ?? "Не выбран — добавить можно позже";
        SetupSummaryInstance = SelectedInstance?.Summary ?? "Не создан — создать можно на странице «Инстансы»";
    }

    void FinishSetup()
    {
        SaveSettings();   // память, автозагрузка Java, анимации
        AchMark("setupDone");
        Ctx.Settings.SetupDone = true;
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить настройки: " + e.Message); }
        ShowSetup = false;
        Page = "Play";
        Status = "Готово — нажмите «Играть»";
    }
}
