using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public ObservableCollection<ServerCardVm> ServerCards { get; } = new();

    [ObservableProperty] private string newServerName = "";
    [ObservableProperty] private string newServerAddress = "";
    [ObservableProperty] private bool serversEmpty = true;

    DateTime _lastServerRefresh = DateTime.MinValue;

    void LoadServers()
    {
        foreach (var e in Ctx.Servers.Items) ServerCards.Add(MakeServerCard(e));
        ServersEmpty = ServerCards.Count == 0;
    }

    ServerCardVm MakeServerCard(ServerEntry e) =>
        new ServerCardVm(e, c => LaunchGame(c.Address, c.Name), RemoveServer);

    [RelayCommand]
    private void AddServer()
    {
        var address = NewServerAddress.Trim();
        if (address.Length == 0) { Status = "Введите адрес сервера"; return; }
        var (host, _) = ServerAddress.Parse(address);
        if (host.Length == 0 || host.Contains(' ')) { Status = "Адрес указан неверно. Пример: play.example.com или 1.2.3.4:25566"; return; }

        var entry = new ServerEntry { Name = string.IsNullOrWhiteSpace(NewServerName) ? host : NewServerName.Trim(), Address = address };
        Ctx.Servers.Items.Add(entry);
        Ctx.Servers.Save();
        var card = MakeServerCard(entry);
        ServerCards.Add(card);
        ServersEmpty = false;
<<<<<<< HEAD
        AchMax("serversAdded", Ctx.Servers.Items.Count);
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        NewServerName = "";
        NewServerAddress = "";
        Status = $"Сервер «{entry.Name}» добавлен";
        _ = card.Refresh();
    }

    void RemoveServer(ServerCardVm card)
    {
        Ctx.Servers.Items.Remove(card.Entry);
        Ctx.Servers.Save();
        ServerCards.Remove(card);
        ServersEmpty = ServerCards.Count == 0;
        Status = $"Сервер «{card.Name}» удалён";
    }

    [RelayCommand]
    private async Task RefreshServers()
    {
        _lastServerRefresh = DateTime.UtcNow;
        await Task.WhenAll(ServerCards.ToList().Select(c => c.Refresh()));
    }

    /// <summary>Автообновление при открытии страницы — не чаще раза в 20 секунд.</summary>
    void AutoRefreshServers()
    {
        if (ServerCards.Count == 0 || (DateTime.UtcNow - _lastServerRefresh).TotalSeconds < 20) return;
        _ = RefreshServers();
    }
}
