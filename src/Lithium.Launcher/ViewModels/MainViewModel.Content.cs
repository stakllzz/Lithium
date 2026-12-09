using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>
/// Единая вкладка «Контент»: моды, сборки и текстурпаки. Разделы живут в своих файлах
/// (Mods / Packs / Textures), здесь — только переключение между ними.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Mods, Packs или Textures.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ContentSubtitle)), NotifyPropertyChangedFor(nameof(ContentNeedsInstance))]
    private string contentTab = "Mods";

    /// <summary>Сборка создаёт собственный инстанс, поэтому выбор инстанса нужен только модам и текстурпакам.</summary>
    public bool ContentNeedsInstance => ContentTab != "Packs";

    public string ContentSubtitle => ContentTab == "Packs"
<<<<<<< HEAD
        ? "Готовые сборки: каталог Modrinth и импорт файлов .mrpack и .zip (CurseForge, Prism / MultiMC)"
=======
<<<<<<< HEAD
        ? "Готовые сборки: каталог Modrinth и импорт файлов .mrpack и .zip (CurseForge, Prism / MultiMC)"
=======
        ? "Готовые сборки Modrinth (.mrpack): моды, настройки и нужный загрузчик ставятся сами"
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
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
        }
    }
}
