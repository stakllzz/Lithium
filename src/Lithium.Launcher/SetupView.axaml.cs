using Avalonia.Controls;
using Avalonia.Input;

namespace Lithium.Launcher;

/// <summary>Мастер первого запуска. Вся логика — в MainViewModel.Setup.cs; здесь только перетаскивание окна за шапку.</summary>
public partial class SetupView : UserControl
{
    public SetupView()
    {
        InitializeComponent();
        // Мастер закрывает системную область заголовка, поэтому окно нужно уметь двигать за его шапку
        Header.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(Header).Properties.IsLeftButtonPressed && TopLevel.GetTopLevel(this) is Window w)
                w.BeginMoveDrag(e);
        };
    }
}
