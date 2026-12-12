using CommunityToolkit.Mvvm.ComponentModel;

namespace Lithium.Launcher.ViewModels;

/// <summary>Персонаж на главном экране: скин выбранного профиля и его реакции на события лаунчера.</summary>
public partial class MainViewModel
{
    [ObservableProperty] private SkinTexture? heroSkin;
    int _heroReq;

    /// <summary>
    /// Анимации персонажа. События лаунчера (вход, запуск игры, загрузка, ошибка) сообщаются сюда,
    /// а какая анимация и когда сыграет — решает сам аниматор по приоритетам; рисует их тот же SkinViewport, что и раньше.
    /// </summary>
    public CharacterAnimator Character { get; } = new();

    /// <summary>Анимации интерфейса выключены — персонаж стоит спокойно.</summary>
    partial void OnSAnimationsChanged(bool value) => Character.Enabled = value;

    public void RefreshHeroSkin() => _ = LoadHeroSkin();

    async Task LoadHeroSkin()
    {
        int my = ++_heroReq;
        var acc = SelectedAccount;
        HeroSkin = Ctx.Skins.LocalTexture(acc);   // сразу то, что есть без сети
        if (acc == null || acc.IsOffline) return;
        try
        {
            var fresh = await MojangSkin.Fetch(acc.Id, default);
            if (my == _heroReq && fresh != null) HeroSkin = fresh;
        }
        catch (Exception e) { Log.Warn("Не удалось получить скин аккаунта: " + e.Message); }
    }
}
