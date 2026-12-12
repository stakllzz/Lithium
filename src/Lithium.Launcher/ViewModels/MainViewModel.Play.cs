using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public ObservableCollection<Instance> Instances { get; } = new();
    public ObservableCollection<Account> Accounts { get; } = new();

    [ObservableProperty] private Instance? selectedInstance;
    [ObservableProperty] private Account? selectedAccount;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HeroState))] private bool gameRunning;

    public string HeroState => GameRunning
        ? $"Игра запущена · {Fmt.Clock(DateTimeOffset.Now - _sessionStart)}"
        : IsBusy ? "Подготовка…" : "Готов к запуску";

    Process? _game;
    CancellationTokenSource? _cts;
    DispatcherTimer? _sessionTimer;
    DateTimeOffset _sessionStart;
    string _sessionServer = "";
    WindowState _stateBeforeLaunch = WindowState.Normal;
    bool _stopRequested;   // игру остановил сам пользователь — это не краш

    static Window? MainWin =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    partial void OnSelectedInstanceChanged(Instance? value)
    {
        LoadForm(value);
        RefreshLithium();
        Ctx.Settings.LastInstanceId = value?.Id;
        try { Ctx.Settings.Save(); } catch { /* причина уже записана в журнал в JsonStore.Save */ }
        ResetModBrowse();
        OnPropertyChanged(nameof(DiscordPreview));
        if (Page == "Files") RefreshFiles();
    }

    partial void OnSelectedAccountChanged(Account? value)
    {
        Skins?.RefreshWorn();
        if (value == null) return;
        Ctx.Accounts.Store.SelectedId = value.Id;
        Ctx.Accounts.Save();
    }

    [RelayCommand]
    private Task Play() => LaunchGame(null, null);

    /// <summary>Запуск игры; если указан сервер — Minecraft сразу подключится к нему.</summary>
    async Task LaunchGame(string? serverAddress, string? serverName)
    {
        if (SelectedInstance is not { } inst) { Status = "Создайте или выберите инстанс"; Page = "Instances"; return; }
        if (SelectedAccount is not { } acc) { Status = "Сначала добавьте аккаунт — можно войти через Microsoft или создать офлайн-профиль"; Page = "Accounts"; return; }
        if (GameRunning) { Status = "Игра уже запущена"; return; }

        // Персонаж радуется запуску и ждёт, пока идёт подготовка; если лаунчер занят другим делом, RunBusy ничего не запустит
        bool starting = !IsBusy;
        if (starting)
        {
            Character.OnLaunchRequested();
            Character.BeginLoading();
        }

        _cts = new CancellationTokenSource();
        _stopRequested = false;
        await RunBusy(async () =>
        {
            await AutoBackupBeforeLaunch(inst);
            var proc = await Ctx.Game.PrepareAndLaunch(inst, acc, MakeProgress(), _cts.Token, serverAddress);
            _game = proc;
            _sessionStart = DateTimeOffset.Now;
            _sessionServer = serverName ?? serverAddress ?? "";

            // Время старта нужно, чтобы отличить свежий отчёт о краше от старых
            var launchedAt = DateTime.Now.AddSeconds(-30);
            try { launchedAt = proc.StartTime; } catch { /* процесс уже завершился — остаётся запас по времени */ }

            // Игра могла упасть ещё до подписки на Exited, поэтому после неё проверяем HasExited;
            // флаг не даёт обработать выход дважды.
            int exitHandled = 0;
            void OnExited()
            {
                if (Interlocked.Exchange(ref exitHandled, 1) != 0) return;
                Dispatcher.UIThread.Post(async () => await HandleGameExit(proc, inst, launchedAt));
            }
            proc.Exited += (_, _) => OnExited();
            if (proc.HasExited) OnExited();

            GameRunning = true;
            Character.OnLoadingCompleted();
            Status = serverAddress == null ? "Игра запущена" : $"Игра запущена · {_sessionServer}";
            inst.LastPlayed = DateTime.Now;
            inst.LaunchCount++;
            Ctx.Instances.Save();
            inst.Touch();
            AchSync();   // запуски
            if (DateTime.Now.Hour < 5) AchMark("nightLaunch");
            if (serverAddress != null) AchMark("serverLaunch");

            StartSessionTimer();
            ApplyLaunchBehavior();
            _ = UpdateDiscord();
        }, "Ошибка запуска", () => Character.OnLaunchFailed());
        if (starting) Character.EndLoading();   // и после успеха, и после ошибки, и после отмены ожидание закончилось
    }

    /// <summary>
    /// Игра закрылась. Любая ошибка здесь только пишется в журнал: исключение в обработчике на UI-потоке
    /// раньше могло уронить сам лаунчер вместе с закрытием Minecraft.
    /// </summary>
    async Task HandleGameExit(Process proc, Instance inst, DateTime launchedAt)
    {
        try
        {
            GameRunning = false;
            StopSessionTimer();

            int code = -1;
            try { code = proc.ExitCode; } catch (Exception e) { Log.Warn("Код выхода игры недоступен, остаётся -1: " + e.Message); }
            var seconds = (long)Math.Max(0, (DateTimeOffset.Now - _sessionStart).TotalSeconds);
            inst.PlayTimeSeconds += seconds;
            try { Ctx.Instances.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить время игры: " + e.Message); }
            inst.Touch();
            RefreshStats();
            AchSync();   // время в игре
            AchMax("longestSession", seconds);

            _sessionServer = "";
            Log.Info($"Игра завершилась, код {code}, время сессии {seconds} с");

            CrashReport? crash = null;
            if (code != 0 && !_stopRequested)
            {
                var output = Ctx.Game.Tail.Text();
                CrashReport report;
                try { report = await Task.Run(() => CrashAnalyzer.Analyze(code, output, CrashAnalyzer.CollectText(inst, launchedAt))); }
                catch (Exception e)
                {
                    Log.Error("Разбор краша не удался", e);
                    report = CrashAnalyzer.Unknown(code, output);
                }
                Log.Info($"Разбор краша: {report.Kind}, улики: {report.Evidence}");

                // Неопознанный код выхода без единой улики после долгой игры — скорее всего обычное закрытие,
                // поэтому окно ошибки показываем только при распознанной причине, уликах или быстром вылете.
                if (!report.IsUnknown || report.Evidence || seconds < 90) crash = report;
            }

            if (crash != null) { AchAdd("crashes"); Character.OnLaunchFailed(); }

            Status = crash != null ? $"Игра упала: {crash.Title}"
                : _stopRequested ? "Игра остановлена"
                : code == 0 ? "Игра закрыта"
                : $"Игра завершилась с кодом {code} — смотрите журнал";

            _ = UpdateDiscord();
            // Лаунчер закрывается сам только после чистого выхода: игра закрыта штатно (код 0) и не остановлена кнопкой.
            // После краша, неожиданного кода или «Остановить» окно остаётся, чтобы пользователь увидел, что произошло.
            bool cleanExit = code == 0 && !_stopRequested && crash == null;
            ApplyExitBehavior(keepOpen: !cleanExit);
            if (crash != null) ShowCrash(crash, inst, code);
        }
        catch (Exception e) { Log.Error("Обработка завершения игры", e); }
    }

    // ---- Окно ошибки ----

    void ShowCrash(CrashReport report, Instance inst, int code)
    {
        if (MainWin is not { } w) return;
        var context = $"{inst.Name} · {inst.Summary} · код выхода {code}";
        new CrashWindow(report, context, fix => ApplyCrashFix(fix, inst), OpenLogs).Show(w);
    }

    /// <summary>Главная кнопка окна ошибки: переводит на нужную страницу лаунчера.</summary>
    void ApplyCrashFix(CrashFix fix, Instance inst)
    {
        switch (fix)
        {
            case CrashFix.UseOpenGL:
                inst.GraphicsBackend = GraphicsBackends.OpenGL;
                try { Ctx.Instances.Save(); } catch (Exception e) { Log.Warn("Не удалось сохранить инстанс: " + e.Message); }
                inst.Touch();
                if (SelectedInstance == inst) LoadForm(inst);
                Status = $"Для «{inst.Name}» выбран OpenGL — запустите игру снова";
                break;
            case CrashFix.OpenMods: ContentTab = "Mods"; Page = "Content"; break;
            case CrashFix.OpenInstances: Page = "Instances"; break;
            case CrashFix.OpenAccounts: Page = "Accounts"; break;
            case CrashFix.OpenSettings: Page = "Settings"; break;
        }
        MainWin?.Activate();
    }

    // ---- Поведение окна ----

    void ApplyLaunchBehavior()
    {
        if (Ctx.Settings.OnLaunch != 1 || MainWin is not { } w) return;
        if (w.WindowState != WindowState.Minimized) _stateBeforeLaunch = w.WindowState;
        w.WindowState = WindowState.Minimized;
    }

    void ApplyExitBehavior(bool keepOpen = false)
    {
        if (MainWin is not { } w) return;
        var mode = Ctx.Settings.OnExit;
        if (mode == 2 && keepOpen)
        {
            Log.Info("Лаунчер не закрыт после выхода из игры: выход был нештатным (выбрано «Закрыть лаунчер»)");
            mode = 1;   // после краша лаунчер не закрываем: пользователь должен увидеть ошибку
        }
        switch (mode)
        {
            case 1:
                if (w.WindowState == WindowState.Minimized) w.WindowState = _stateBeforeLaunch;
                w.Activate();
                break;
            case 2:
                Log.Info("Закрываю лаунчер после выхода из игры: так выбрано в «Настройки → После выхода из игры»");
                w.Close();
                break;
        }
    }

    async Task AutoLaunch()
    {
        await Task.Delay(1200);
        if (SelectedInstance == null || SelectedAccount == null || GameRunning || IsBusy) return;
        Status = $"Автозапуск: {SelectedInstance.Name}";
        await LaunchGame(null, null);
    }

    // ---- Таймер сессии (обновляет надпись «Игра запущена · 12:34») ----

    void StartSessionTimer()
    {
        _sessionTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _sessionTimer.Tick -= OnSessionTick;
        _sessionTimer.Tick += OnSessionTick;
        _sessionTimer.Start();
    }

    void StopSessionTimer()
    {
        _sessionTimer?.Stop();
        OnPropertyChanged(nameof(HeroState));
    }

    void OnSessionTick(object? sender, EventArgs e) => OnPropertyChanged(nameof(HeroState));

    [RelayCommand]
    private void Stop()
    {
        _stopRequested = true;
        _cts?.Cancel();
        try { if (_game is { HasExited: false }) _game.Kill(true); } catch (Exception e) { Log.Warn("Stop: " + e.Message); }
    }

    [RelayCommand] private void ClearLog() => LogLines.Clear();
}
