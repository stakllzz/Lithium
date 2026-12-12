using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>Выбор шрифта интерфейса (Настройки → Шрифт интерфейса), включая свой .ttf / .otf.</summary>
public partial class MainViewModel
{
    public ObservableCollection<FontOption> FontOptions { get; } = new();

    [ObservableProperty] private bool hasCustomFont;

    void InitFonts()
    {
        foreach (var c in FontTheme.All) FontOptions.Add(new FontOption(c, ApplyFont));
        RefreshCustomFont();
        SyncFonts(FontTheme.Find(Ctx.Settings.UiFont).Key);
    }

    void SyncFonts(string key)
    {
        foreach (var o in FontOptions) o.IsSelected = o.Key == key;
    }

    /// <summary>Своя карточка в конце списка: есть, только пока свой шрифт загружен.</summary>
    void RefreshCustomFont()
    {
        var old = FontOptions.FirstOrDefault(o => o.Key == FontTheme.CustomKey);
        if (old != null) FontOptions.Remove(old);
        if (FontTheme.Custom is { } c) FontOptions.Add(new FontOption(c, ApplyFont));
        HasCustomFont = FontTheme.Custom != null;
    }

    void SaveSettingsQuiet()
    {
        try { Ctx.Settings.Save(); } catch (Exception e) { Log.Warn("Шрифт не сохранён: " + e.Message); }
    }

    /// <summary>Шрифт применяется сразу и сразу сохраняется.</summary>
    void ApplyFont(string key)
    {
        var choice = FontTheme.Find(key);
        if (Application.Current is { } app) FontTheme.Apply(app, choice.Key);
        Ctx.Settings.UiFont = choice.Key;
        SaveSettingsQuiet();
        SyncFonts(choice.Key);
        AchMark("fontChanged");
        Status = $"Шрифт интерфейса: {choice.Name}";
    }

    [RelayCommand]
    private async Task PickCustomFont()
    {
        if (MainWin is not { } window) return;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите файл шрифта (.ttf, .otf)",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Шрифты (.ttf, .otf)") { Patterns = new[] { "*.ttf", "*.otf" } } }
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        // Сначала проверяем, что файл вообще шрифт, и только потом трогаем сохранённое
        if (!FontTheme.LoadCustom(path, out var error))
        {
            Status = $"Не удалось загрузить шрифт: {error}";
            return;
        }

        try
        {
            // Копия в папку данных: шрифт не пропадёт, если исходный файл переместят или удалят
            Directory.CreateDirectory(AppPaths.Fonts);
            var name = Path.GetFileName(path);
            var target = Path.Combine(AppPaths.Fonts, name);
            if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                File.Copy(path, target, true);

            var previous = Ctx.Settings.CustomFont;
            if (!string.IsNullOrEmpty(previous) && !string.Equals(previous, name, StringComparison.OrdinalIgnoreCase))
                try { File.Delete(Path.Combine(AppPaths.Fonts, Path.GetFileName(previous))); } catch { /* не критично */ }
            Ctx.Settings.CustomFont = name;
        }
        catch (Exception e)
        {
            Log.Warn("Свой шрифт не скопирован: " + e.Message);
            Status = $"Не удалось загрузить шрифт: {e.Message}";
            FontTheme.ClearCustom();
            RefreshCustomFont();
            return;
        }

        RefreshCustomFont();
        ApplyFont(FontTheme.CustomKey);
    }

    [RelayCommand]
    private void RemoveCustomFont()
    {
        var wasActive = Ctx.Settings.UiFont == FontTheme.CustomKey;
        var file = Ctx.Settings.CustomFont;
        FontTheme.ClearCustom();
        Ctx.Settings.CustomFont = "";
        if (!string.IsNullOrEmpty(file))
            try { File.Delete(Path.Combine(AppPaths.Fonts, Path.GetFileName(file))); } catch (Exception e) { Log.Warn("Свой шрифт не удалён: " + e.Message); }

        RefreshCustomFont();
        if (wasActive) ApplyFont(FontTheme.DefaultKey);
        else SaveSettingsQuiet();
    }
}
