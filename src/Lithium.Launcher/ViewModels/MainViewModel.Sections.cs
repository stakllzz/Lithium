using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>
/// Разделы бокового меню. Страницы (Page) остались прежними, а меню слева показывает только пять разделов:
/// Играть · Библиотека (инстансы, версии, серверы) · Контент (моды, сборки, текстурпаки — вкладки самой страницы) ·
/// Профиль (аккаунты, скины, статистика, достижения) · Настройки (настройки, копии и конфиги).
/// Внутри раздела страницы переключаются вкладками вверху. Всё, что раньше открывало страницу по имени, работает как работало.
/// </summary>
public partial class MainViewModel
{
    static readonly Dictionary<string, string> SectionByPage = new()
    {
        ["Play"] = "Play",
        ["Instances"] = "Library", ["Versions"] = "Library", ["Servers"] = "Library",
        ["Content"] = "Content",
        ["Accounts"] = "Profile", ["Skins"] = "Profile", ["Stats"] = "Profile", ["Achievements"] = "Profile",
        ["Settings"] = "Settings", ["Files"] = "Settings",
    };

    /// <summary>Страница, которую открывает пункт меню, пока в разделе ещё ничего не открывали.</summary>
    static readonly Dictionary<string, string> FirstPageOfSection = new()
    {
        ["Play"] = "Play", ["Library"] = "Instances", ["Content"] = "Content", ["Profile"] = "Accounts", ["Settings"] = "Settings",
    };

    /// <summary>Последняя открытая страница каждого раздела: пункт меню возвращает туда, где вы были.</summary>
    readonly Dictionary<string, string> _lastPageInSection = new();

    public static string SectionOf(string page) => SectionByPage.GetValueOrDefault(page, "Play");

    public string Section => SectionOf(Page);

    /// <summary>В разделах с несколькими страницами вверху показываются вкладки.</summary>
    public bool SectionHasTabs => Section is "Library" or "Profile" or "Settings";

    void RememberPage(string page) => _lastPageInSection[SectionOf(page)] = page;

    [RelayCommand]
    private void GoSection(string section)
    {
        if (Section == section) return;   // повторное нажатие на текущий раздел ничего не меняет
        Page = _lastPageInSection.GetValueOrDefault(section) ?? FirstPageOfSection.GetValueOrDefault(section, "Play");
    }
}
