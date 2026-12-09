using System.Collections.ObjectModel;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public ObservableCollection<AccentOption> AccentOptions { get; } = new();

    [ObservableProperty] private string accentInput = "";

    void InitAccent()
    {
        foreach (var (name, hex) in AccentTheme.Presets)
            AccentOptions.Add(new AccentOption(name, hex, h => ApplyAccent(h)));
        SyncAccent(Ctx.Settings.AccentColor);
    }

    void SyncAccent(string hex)
    {
        AccentInput = hex;
        foreach (var o in AccentOptions)
            o.IsSelected = string.Equals(o.Hex, hex, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Цвет применяется сразу и сразу сохраняется — кнопка «Сохранить» не нужна.</summary>
    [RelayCommand]
    private void ApplyAccent(string? hex)
    {
        if (!AccentTheme.TryParse(hex, out var color)) { Status = "Цвет не распознан. Пример: #FFFFFF"; return; }
        var normalized = AccentTheme.ToHex(color);
        if (Application.Current is { } app) AccentTheme.Apply(app, normalized);
        Ctx.Settings.AccentColor = normalized;
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Цвет акцента не сохранён: " + e.Message); }
        SyncAccent(normalized);
<<<<<<< HEAD
        AchMark("accentChanged");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        Status = $"Цвет акцента: {normalized}";
    }
}
