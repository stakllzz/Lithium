using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;
using Lithium.Launcher.ViewModels;

namespace Lithium.Launcher;

public partial class MainWindow : Window
{
    // Порядок совпадает с порядком кнопок в верхней панели
    static readonly string[] NavSections = { "Play", "Library", "Content", "Profile", "Settings" };
    double _navX = -1;

    public MainWindow()
    {
        InitializeComponent();
        LogoBadge.PointerPressed += OnLogoPressed;
        TopBar.PointerPressed += OnTopBarPressed;
        NavBar.LayoutUpdated += (_, _) => { if (DataContext is MainViewModel vm) MoveNavIndicator(vm.Section); };
        // Любое действие пользователя в окне сбрасывает отсчёт бездействия персонажа (после долгой паузы он начинает Idle)
        AddHandler(PointerMovedEvent, new EventHandler<PointerEventArgs>((s, e) => NoteActivity()), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, new EventHandler<PointerPressedEventArgs>((s, e) => NoteActivity()), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, new EventHandler<PointerWheelEventArgs>((s, e) => NoteActivity()), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, new EventHandler<KeyEventArgs>((s, e) => NoteActivity()), RoutingStrategies.Tunnel, handledEventsToo: true);
        MemoryTrimmer.Attach(this);
        Closed += (_, _) => (DataContext as MainViewModel)?.Shutdown();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;

            vm.PropertyChanged += OnViewModelPropertyChanged;
            MoveNavIndicator(vm.Section);
        };
    }

    /// <summary>
    /// Верхняя панель работает как заголовок окна: за свободное место окно перетаскивается, двойной клик разворачивает.
    /// Нажатия на кнопки и логотип сюда не доходят — они сами помечают событие обработанным.
    /// </summary>
    void OnTopBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            BeginMoveDrag(e);
        e.Handled = true;
    }

    void NoteActivity() => (DataContext as MainViewModel)?.Character.NotifyActivity();

    /// <summary>Пасхалка: клик по логотипу открывает таблицу Менделеева (найти в ней литий — см. PeriodicTableWindow).</summary>
    void OnLogoPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(LogoBadge).Properties.IsLeftButtonPressed || DataContext is not MainViewModel vm) return;
        var settings = vm.Ctx.Settings;
        new PeriodicTableWindow(
            alreadyFound: settings.LithiumFound,
            animations: vm.SAnimations,
            onFound: () =>
            {
                settings.LithiumFound = true;
                vm.AchMark("periodic");
                try { settings.Save(); } catch (Exception ex) { Log.Warn("Не удалось сохранить настройки: " + ex.Message); }
            },
            applyAccent: hex => vm.ApplyAccentCommand.Execute(hex)).Show(this);
        e.Handled = true;
    }

    void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Section) && sender is MainViewModel vm)
            MoveNavIndicator(vm.Section);
    }

    void MoveNavIndicator(string section)
    {
        int i = Array.IndexOf(NavSections, section);
        if (i < 0 || i >= NavBar.Children.Count) return;
        var button = NavBar.Children[i].Bounds;
        var x = button.X + (button.Width - NavIndicator.Width) / 2;
        if (button.Width <= 0 || Math.Abs(x - _navX) < 0.5) return;   // ещё не разложено или уже на месте
        _navX = x;
        NavIndicator.RenderTransform = TransformOperations.Parse($"translateX({x.ToString(CultureInfo.InvariantCulture)}px)");
    }
}
