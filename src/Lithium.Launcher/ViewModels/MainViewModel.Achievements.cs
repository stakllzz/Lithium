using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Lithium.Launcher.ViewModels;

/// <summary>Карточка достижения на странице «Достижения». Список пересоздаётся при каждом обновлении, поэтому поля неизменяемые.</summary>
public sealed class AchievementVm
{
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public Geometry? Icon { get; init; }
    public bool IsUnlocked { get; init; }
    public bool ShowProgress { get; init; }
    public string ProgressText { get; init; } = "";
    public double Percent { get; init; }
    public string UnlockedText { get; init; } = "";
    /// <summary>Закрытые достижения приглушены.</summary>
    public double CardOpacity => IsUnlocked ? 1.0 : 0.62;
}

public sealed class AchievementGroupVm
{
    public string Title { get; init; } = "";
    public string Counter { get; init; } = "";
    public List<AchievementVm> Items { get; init; } = new();
}

/// <summary>
/// Достижения: страница, уведомление об открытии и места, где лаунчер сообщает сервису о событиях (AchAdd / AchMark / AchSync).
/// Сами счётчики и условия — в Lithium.Core.Achievements.
/// </summary>
public partial class MainViewModel
{
    public ObservableCollection<AchievementGroupVm> AchGroups { get; } = new();
    [ObservableProperty] private string achSummary = "";
    [ObservableProperty] private double achPercent;

    [ObservableProperty] private bool toastVisible;
    [ObservableProperty] private string toastHeader = "";
    [ObservableProperty] private string toastTitle = "";
    [ObservableProperty] private string toastText = "";
    [ObservableProperty] private Geometry? toastIcon;

    readonly Queue<(string Header, string Title, string Text, string Icon)> _toasts = new();
    DispatcherTimer? _toastTimer;

    // ------------------------------------------------------------------ запуск

    void InitAchievements()
    {
        var svc = Ctx.Achievements;
        svc.Unlocked += OnAchievementUnlocked;

        // Достижения за уже накопленную историю открываются тихо, одним уведомлением
        int n = svc.RunQuiet(() => { try { SyncAchievementCounters(); } catch (Exception e) { Log.Warn("Синхронизация достижений: " + e.Message); } });
        RefreshAchievements();
        if (n > 0)
            _ = Task.Delay(1500).ContinueWith(_ => Dispatcher.UIThread.Post(() =>
                ShowToast("Достижения", $"Уже открыто по вашей истории: {n}", "Загляните на страницу «Достижения»", "IconTrophy")));   // окно к этому моменту уже показано
    }

    /// <summary>Счётчики, которые вычисляются из текущего состояния лаунчера (суммы по инстансам и т. п.).</summary>
    void SyncAchievementCounters()
    {
        var a = Ctx.Achievements;
        a.Max("accounts", Accounts.Count);
        if (Accounts.Any(x => !x.IsOffline)) a.Mark("msLogin");
        a.Max("launches", Instances.Sum(i => (long)i.LaunchCount));
        a.Max("playSeconds", Instances.Sum(i => i.PlayTimeSeconds));
        a.Max("instances", Instances.Count);
        a.Max("loaderKinds", Instances.Select(i => i.Loader).Distinct().Count());
        if (Instances.Any(i => IsOldMinecraft(i.McVersion))) a.Mark("oldInstance");
        a.Max("serversAdded", Ctx.Servers.Items.Count);
        if (Ctx.Settings.LithiumFound) a.Mark("periodic");
    }

    /// <summary>«1.12.2» и старше. Снапшоты вроде 24w10a и альфы под это не подпадают.</summary>
    static bool IsOldMinecraft(string mc)
    {
        var p = (mc ?? "").Split('.');
        return p.Length >= 2 && p[0] == "1" && int.TryParse(p[1], out var minor) && minor <= 12;
    }

    // ------------------------------------------------------------------ сообщения от остального лаунчера
    // Достижения — украшение, поэтому любая их ошибка только пишется в журнал и ничего не ломает.

    public void AchAdd(string counter, long delta = 1) { try { Ctx.Achievements.Add(counter, delta); } catch (Exception e) { Log.Warn("Достижения: " + e.Message); } }
    public void AchMark(string flag) { try { Ctx.Achievements.Mark(flag); } catch (Exception e) { Log.Warn("Достижения: " + e.Message); } }
    public void AchMax(string counter, long value) { try { Ctx.Achievements.Max(counter, value); } catch (Exception e) { Log.Warn("Достижения: " + e.Message); } }

    /// <summary>Пересчитывает счётчики по текущему состоянию (после создания инстанса, запуска игры и т. п.).</summary>
    public void AchSync() { try { SyncAchievementCounters(); } catch (Exception e) { Log.Warn("Достижения: " + e.Message); } }

    // ------------------------------------------------------------------ страница и уведомление

    void OnAchievementUnlocked(Achievement a)
    {
        // События приходят из мест, где лаунчер работает с файлами; интерфейс трогаем только в его потоке
        Dispatcher.UIThread.Post(() =>
        {
            RefreshAchievements();
            ShowToast("Достижение открыто", a.Title, a.Description, a.Icon);
        });
    }

    public void RefreshAchievements()
    {
        var svc = Ctx.Achievements;
        AchGroups.Clear();
        foreach (var g in AchievementService.Groups)
        {
            var items = new List<AchievementVm>();
            int open = 0;
            foreach (var a in AchievementService.All.Where(x => x.Group == g))
            {
                bool done = svc.IsUnlocked(a.Id);
                if (done) open++;
                bool hidden = a.Secret && !done;
                items.Add(new AchievementVm
                {
                    Title = hidden ? "???" : a.Title,
                    Description = hidden ? "Секретное достижение. Намёк: у логотипа есть тайна" : a.Description,
                    Icon = ResolveIcon(a.Icon),
                    IsUnlocked = done,
                    ShowProgress = !done && !hidden && a.Target > 1,
                    ProgressText = svc.ProgressText(a),
                    Percent = done ? 100 : Math.Min(100.0, 100.0 * svc.Progress(a) / a.Target),
                    UnlockedText = done && svc.UnlockedAt(a.Id) is { } t ? $"Открыто {t:dd.MM.yyyy}" : ""
                });
            }
            AchGroups.Add(new AchievementGroupVm { Title = g, Counter = $"{open} / {items.Count}", Items = items });
        }
        int total = AchievementService.All.Count, got = svc.UnlockedCount;
        AchSummary = $"Открыто {got} из {total}";
        AchPercent = total == 0 ? 0 : 100.0 * got / total;
    }

    static Geometry? ResolveIcon(string key) =>
        Application.Current is { } app && app.Resources.TryGetValue(key, out var v) && v is Geometry g ? g : null;

    void ShowToast(string header, string title, string text, string icon)
    {
        _toasts.Enqueue((header, title, text, icon));
        if (!ToastVisible) NextToast();
    }

    void NextToast()
    {
        if (!_toasts.TryDequeue(out var t)) { ToastVisible = false; return; }
        ToastHeader = t.Header; ToastTitle = t.Title; ToastText = t.Text; ToastIcon = ResolveIcon(t.Icon);
        ToastVisible = true;
        if (_toastTimer == null)
        {
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
            _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); NextToast(); };
        }
        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
