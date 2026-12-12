using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>
/// Единая вкладка «Контент»: моды, сборки, текстурпаки, шейдеры и датапаки. Разделы живут в своих файлах
/// (Mods / Packs / Textures / ModExtras), здесь — только переключение между ними.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Mods, Packs, Textures, Shaders или DataPacks.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ContentSubtitle)), NotifyPropertyChangedFor(nameof(ContentNeedsInstance))]
    private string contentTab = "Mods";

    /// <summary>Сборка создаёт собственный инстанс, поэтому выбор инстанса нужен только модам и текстурпакам.</summary>
    public bool ContentNeedsInstance => ContentTab != "Packs";

    public string ContentSubtitle => ContentTab == "Packs"
        ? "Готовые сборки: каталог Modrinth и импорт файлов .mrpack и .zip (CurseForge, Prism / MultiMC)"
        : SelectedInstance?.Summary ?? "Выберите инстанс";

    /// <summary>Открыта ли сейчас вкладка «Контент» на указанном разделе.</summary>
    bool OnTab(string tab) => Page == "Content" && ContentTab == tab;

    [RelayCommand] private void SetContentTab(string tab) => ContentTab = tab;

    partial void OnContentTabChanged(string value) { ResolveXray(false); if (Page == "Content") EnterContent(); }

    void EnterContent()
    {
        switch (ContentTab)
        {
            case "Mods": EnterMods(); break;
            case "Packs": EnterPacks(); break;
            case "Textures": EnterTextures(); break;
            case "Shaders": Shaders?.Enter(); break;
            case "DataPacks": DataPacks?.Enter(); break;
        }
    }
}
