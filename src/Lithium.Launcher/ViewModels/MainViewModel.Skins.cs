using Avalonia.Platform.Storage;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public SkinsViewModel Skins { get; }

    async Task<string?> PickSkinFile()
    {
        if (MainWin is not { } window) return null;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите PNG-текстуру скина",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Текстура скина (PNG)") { Patterns = new[] { "*.png" } } }
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }
}
