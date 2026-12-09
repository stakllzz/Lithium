using System.Collections.ObjectModel;
using Avalonia;

namespace Lithium.Launcher.ViewModels;

/// <summary>Выбор шрифта интерфейса (Настройки → Шрифт интерфейса).</summary>
public partial class MainViewModel
{
    public ObservableCollection<FontOption> FontOptions { get; } = new();

    void InitFonts()
    {
        foreach (var c in FontTheme.All) FontOptions.Add(new FontOption(c, ApplyFont));
        SyncFonts(FontTheme.Find(Ctx.Settings.UiFont).Key);
    }

    void SyncFonts(string key)
    {
        foreach (var o in FontOptions) o.IsSelected = o.Key == key;
    }

    /// <summary>Шрифт применяется сразу и сразу сохраняется.</summary>
    void ApplyFont(string key)
    {
        var choice = FontTheme.Find(key);
        if (Application.Current is { } app) FontTheme.Apply(app, choice.Key);
        Ctx.Settings.UiFont = choice.Key;
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Шрифт не сохранён: " + e.Message); }
        SyncFonts(choice.Key);
<<<<<<< HEAD
        AchMark("fontChanged");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        Status = $"Шрифт интерфейса: {choice.Name}";
    }
}
