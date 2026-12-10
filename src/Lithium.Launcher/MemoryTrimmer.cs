using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Lithium.Launcher;

/// <summary>
/// Возвращает память системе, пока лаунчер не нужен на переднем плане: окно свёрнуто или потеряло фокус
/// (например, пока идёт игра). Один раз сворачивается и сразу после старта. Внешний вид и работа
/// лаунчера не меняются; при возврате в окно нужные страницы памяти подгружаются сами.
/// </summary>
static class MemoryTrimmer
{
    static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(4);
    static readonly TimeSpan RepeatDelay = TimeSpan.FromMinutes(2);

    static DispatcherTimer? _timer;
    static bool _active = true;

    public static void Attach(Window window)
    {
        _timer = new DispatcherTimer { Interval = FirstDelay };
        _timer.Tick += (_, _) =>
        {
            _timer!.Interval = RepeatDelay;   // пока окно в фоне — повторяем редко
            Trim();
        };

        window.Activated += (_, _) => { _active = true; StopTimer(); };
        window.Deactivated += (_, _) => { _active = false; StartTimer(); };
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property != Window.WindowStateProperty) return;
            if (window.WindowState == WindowState.Minimized) StartTimer();
            else if (_active) StopTimer();
        };
        // После запуска: тяжёлая инициализация позади, лишнее можно отдать
        DispatcherTimer.RunOnce(Trim, TimeSpan.FromSeconds(12));
    }

    static void StartTimer()
    {
        if (_timer == null) return;
        _timer.Stop();
        _timer.Interval = FirstDelay;
        _timer.Start();
    }

    static void StopTimer()
    {
        _timer?.Stop();
        if (_timer != null) _timer.Interval = FirstDelay;
    }

    static void Trim() => Task.Run(() =>
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);

            if (OperatingSystem.IsWindows())
                SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
            else if (OperatingSystem.IsLinux())
                malloc_trim(0);
        }
        catch { /* оптимизация не должна влиять на работу лаунчера */ }
    });

    [DllImport("kernel32.dll")]
    static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

    [DllImport("libc", EntryPoint = "malloc_trim")]
    static extern int malloc_trim(nint pad);
}
