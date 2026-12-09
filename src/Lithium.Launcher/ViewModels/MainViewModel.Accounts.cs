using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private string deviceCode = "";
    [ObservableProperty] private string deviceUrl = "";
    [ObservableProperty] private bool loginActive;
    CancellationTokenSource? _loginCts;
    [ObservableProperty] private string offlineNick = "";

    [RelayCommand]
    private void AddOfflineAccount()
    {
        try
        {
            var acc = Ctx.Accounts.AddOffline(OfflineNick);
            if (!Accounts.Any(a => a.Id == acc.Id)) Accounts.Add(acc);
            SelectedAccount = acc;
<<<<<<< HEAD
            AchMax("accounts", Accounts.Count);
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            OfflineNick = "";
            Status = $"Профиль «{acc.Name}» готов — можно играть";
        }
        catch (Exception e) { Status = e.Message; }
    }

    [RelayCommand]
    private async Task AddAccount()
    {
        if (Ctx.Accounts.ClientId == "")
        {
            Status = "Сначала укажите Azure Client ID в настройках (см. README)";
            Page = "Settings";
            return;
        }
        if (LoginActive) return;
        _loginCts = new CancellationTokenSource();
        LoginActive = true;
        try
        {
            var dc = await Ctx.Accounts.BeginLogin(_loginCts.Token);
            DeviceCode = dc.UserCode;
            DeviceUrl = dc.VerificationUri;
            Os.Open(dc.VerificationUri);
            Status = "Введите код на странице Microsoft и подтвердите вход…";
            var acc = await Ctx.Accounts.CompleteLogin(dc, _loginCts.Token);
            var existing = Accounts.FirstOrDefault(a => a.Id == acc.Id);
            if (existing == null) Accounts.Add(acc);
            SelectedAccount = acc;
<<<<<<< HEAD
            AchMax("accounts", Accounts.Count);
            AchMark("msLogin");
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            Status = $"Вход выполнен: {acc.Name}";
        }
        catch (OperationCanceledException) { Status = "Вход отменён"; }
        catch (Exception e) { Log.Error("Вход Microsoft", e); Status = "Ошибка входа: " + e.Message; }
        finally { LoginActive = false; DeviceCode = ""; DeviceUrl = ""; }
    }

    [RelayCommand] private void CancelLogin() => _loginCts?.Cancel();
    [RelayCommand] private void OpenLoginPage() { if (DeviceUrl != "") Os.Open(DeviceUrl); }

    [RelayCommand]
    private void RemoveAccount()
    {
        if (SelectedAccount is not { } a) { Status = "Выберите аккаунт"; return; }
        Ctx.Accounts.Remove(a);
        Accounts.Remove(a);
        SelectedAccount = Accounts.FirstOrDefault();
        Status = $"Аккаунт {a.Name} удалён из лаунчера";
    }

    [RelayCommand]
    private async Task CheckAccount()
    {
        if (SelectedAccount is not { } a) { Status = "Выберите аккаунт"; return; }
        await RunBusy(async () =>
        {
            Status = "Проверка сессии…";
            var s = await Ctx.Accounts.GetSession(a, default);
            Status = $"Сессия действительна: {s.Name}";
        }, "Сессия недействительна");
    }
}
