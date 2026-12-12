using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>Профиль модов в списке: применить или удалить.</summary>
public sealed class ModProfileVm
{
    public string Name { get; }
    public string Summary { get; }
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    public IRelayCommand ApplyCommand { get; }
    public IRelayCommand DeleteCommand { get; }

    public ModProfileVm(ModProfile p, Action<ModProfileVm> apply, Action<ModProfileVm> delete)
    {
        Name = p.Name;
        Summary = p.Summary;
        ApplyCommand = new RelayCommand(() => apply(this));
        DeleteCommand = new RelayCommand(() => delete(this));
    }
}

/// <summary>Строка отчёта о совместимости.</summary>
public sealed class CompatItemVm
{
    public CompatItem Item { get; }
    public string Title => Item.Mod.Title;
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "?";
    public string Detail => Item.Detail;
    public bool HasMissing => Item.MissingDeps.Count > 0;
    public string MissingText => "Нужна зависимость: " + string.Join(", ", Item.MissingDeps);
    public bool IsProblem => Item.State is CompatState.NoBuild or CompatState.Error;
    public double CardOpacity => Item.Mod.Disabled ? 0.55 : 1;

    public string StateText => Item.State switch
    {
        CompatState.Ready => "Готов",
        CompatState.NoBuild => "Нет сборки",
        CompatState.Unknown => "Неизвестно",
        _ => "Ошибка"
    };

    public CompatItemVm(CompatItem item) => Item = item;
}
