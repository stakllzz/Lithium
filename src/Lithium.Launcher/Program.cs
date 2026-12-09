using Avalonia;

namespace Lithium.Launcher;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppPaths.EnsureAll();
        Log.Init();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Необработанное исключение", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Необработанное исключение задачи", e.Exception); e.SetObserved(); };
        try { BuildAvaloniaApp().StartWithClassicDesktopLifetime(args); }
        catch (Exception e) { Log.Error("Фатальная ошибка", e); throw; }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
