using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Lithium.Launcher.ViewModels;

namespace Lithium.Launcher;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        var settings = JsonStore.Load<Settings>(AppPaths.SettingsFile);
        // Язык и перехват текстов — до создания окон, чтобы первые же тексты уже были переведены
        Loc.Init(settings.Language);
        Loc.Install();
        // Акцентная палитра строится из сохранённого цвета до создания окна
        AccentTheme.Apply(this, settings.AccentColor);
        FontTheme.LoadSaved(settings);   // свой шрифт должен быть зарегистрирован до Apply
        FontTheme.Apply(this, settings.UiFont);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow { DataContext = new MainViewModel() };
            Dispatcher.UIThread.UnhandledException += (_, e) => OnUiException(desktop, e);
        }
        base.OnFrameworkInitializationCompleted();
    }

    static bool _errorShown;

    /// <summary>
    /// Ошибка на UI-потоке не должна закрывать лаунчер (раньше так он «вылетал» вместе с закрытием игры):
    /// пишем её в журнал и показываем окно «Произошла неизвестная ошибка».
    /// </summary>
    static void OnUiException(IClassicDesktopStyleApplicationLifetime desktop, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Необработанное исключение интерфейса", e.Exception);
        if (desktop.MainWindow is not { IsVisible: true } owner) return;   // окна ещё нет — поведение прежнее
        e.Handled = true;
        if (_errorShown) return;   // не заваливаем пользователя окнами, если ошибка повторяется
        _errorShown = true;
        try
        {
            var win = new CrashWindow(CrashAnalyzer.FromException(e.Exception), null, null, () => Os.Open(AppPaths.Logs));
            win.Closed += (_, _) => _errorShown = false;
            win.Show(owner);
        }
        catch (Exception ex)
        {
            _errorShown = false;
            Log.Error("Не удалось показать окно ошибки", ex);
        }
    }
}
