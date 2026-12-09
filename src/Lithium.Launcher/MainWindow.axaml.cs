using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Transformation;
using Lithium.Launcher.ViewModels;

namespace Lithium.Launcher;

public partial class MainWindow : Window
{
    // Порядок совпадает с порядком кнопок в боковой панели
<<<<<<< HEAD
    static readonly string[] NavPages = { "Play", "Servers", "Versions", "Instances", "Content", "Accounts", "Skins", "Stats", "Achievements", "Settings" };
=======
    static readonly string[] NavPages = { "Play", "Servers", "Versions", "Instances", "Content", "Accounts", "Skins", "Stats", "Settings" };
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    const double NavStep = 38; // высота кнопки (36) + интервал (2)

    public MainWindow()
    {
        InitializeComponent();
        LogoBadge.PointerPressed += OnLogoPressed;
        Closed += (_, _) => (DataContext as MainViewModel)?.Shutdown();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;

            vm.PropertyChanged += OnViewModelPropertyChanged;
            MoveNavIndicator(vm.Page);
        };
    }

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
<<<<<<< HEAD
                vm.AchMark("periodic");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
                try { settings.Save(); } catch (Exception ex) { Log.Warn("Не удалось сохранить настройки: " + ex.Message); }
            },
            applyAccent: hex => vm.ApplyAccentCommand.Execute(hex)).Show(this);
        e.Handled = true;
    }

    void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Page) && sender is MainViewModel vm)
            MoveNavIndicator(vm.Page);
    }

    void MoveNavIndicator(string page)
    {
        int i = Array.IndexOf(NavPages, page);
        if (i < 0) return;
        var y = (i * NavStep).ToString(CultureInfo.InvariantCulture);
        NavIndicator.RenderTransform = TransformOperations.Parse($"translateY({y}px)");
    }
}
