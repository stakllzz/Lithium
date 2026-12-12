using Avalonia.Platform.Storage;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public SkinsViewModel Skins { get; }

    Task<string?> PickSkinFile() => PickPng("Выберите PNG-текстуру скина", "Текстура скина (PNG)");

    Task<string?> PickCapeFile() => PickPng("Выберите PNG-текстуру плаща", "Текстура плаща (PNG)");

    async Task<string?> PickPng(string title, string filterName)
    {
        if (MainWin is not { } window) return null;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(filterName) { Patterns = new[] { "*.png" } } }
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }
}
