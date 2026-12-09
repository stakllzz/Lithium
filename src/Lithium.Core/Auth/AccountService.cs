using System.Security.Cryptography;
namespace Lithium.Core.Auth;

public class Account
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Provider { get; set; } = "microsoft";
    public string RefreshToken { get; set; } = "";     // защищён DPAPI (Windows) / права 0600 (Linux)
    [JsonIgnore] public bool IsOffline => Provider == "offline";
    [JsonIgnore] public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
    [JsonIgnore] public string Badge => IsOffline ? "Офлайн" : "Microsoft";
    [JsonIgnore] public string DisplayName => IsOffline ? $"{Name} · офлайн" : Name;
    [JsonIgnore] public string Subtitle => IsOffline
        ? "Вход без Microsoft · только серверы в offline-режиме"
        : $"Microsoft · {(Id.Length >= 8 ? Id[..8] : Id)}…";
}
public class AccountStore
{
    public List<Account> Accounts { get; set; } = new();
    public string? SelectedId { get; set; }
}

static class Secret
{
    public static string Protect(string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        if (OperatingSystem.IsWindows()) b = ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(b);
    }
    public static string Unprotect(string s)
    {
        var b = Convert.FromBase64String(s);
        if (OperatingSystem.IsWindows()) b = ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(b);
    }
}

public class AccountService(Settings settings)
{
    public AccountStore Store { get; } = JsonStore.Load<AccountStore>(AppPaths.AccountsFile);

    public string ClientId => !string.IsNullOrWhiteSpace(settings.MsClientId) ? settings.MsClientId.Trim()
        : Environment.GetEnvironmentVariable("LITHIUM_MS_CLIENT_ID") ?? "";

    public void Save() => JsonStore.Save(AppPaths.AccountsFile, Store);

    public Task<DeviceCode> BeginLogin(CancellationToken ct) => MicrosoftAuth.Begin(ClientId, ct);

    public async Task<Account> CompleteLogin(DeviceCode dc, CancellationToken ct)
    {
        var tok = await MicrosoftAuth.Poll(ClientId, dc, ct);
        var s = await MicrosoftAuth.LoginMinecraft(tok.Access, ct);
        var acc = Store.Accounts.FirstOrDefault(a => a.Id == s.Uuid);
        if (acc == null) { acc = new Account { Id = s.Uuid }; Store.Accounts.Add(acc); }
        acc.Name = s.Name;
        acc.RefreshToken = Secret.Protect(tok.Refresh);
        Store.SelectedId = acc.Id;
        Save();
        Log.Info($"Выполнен вход: {acc.Name}");
        return acc;
    }

    static readonly Regex NickRx = new("^[A-Za-z0-9_]{3,16}$");

    /// <summary>Офлайн-профиль: только ник, без Microsoft. UUID считается как в самой игре (OfflinePlayer:ник).</summary>
    public Account AddOffline(string nick)
    {
        nick = (nick ?? "").Trim();
        if (!NickRx.IsMatch(nick)) throw new AuthException("Ник: 3–16 символов, только латиница, цифры и «_».");
        var b = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + nick));
        b[6] = (byte)((b[6] & 0x0f) | 0x30);
        b[8] = (byte)((b[8] & 0x3f) | 0x80);
        var id = Convert.ToHexString(b).ToLowerInvariant();
        var acc = Store.Accounts.FirstOrDefault(a => a.Id == id);
        if (acc == null) { acc = new Account { Id = id }; Store.Accounts.Add(acc); }
        acc.Name = nick; acc.Provider = "offline"; acc.RefreshToken = "";
        Store.SelectedId = id;
        Save();
        Log.Info($"Создан офлайн-профиль: {nick}");
        return acc;
    }

    public async Task<GameSession> GetSession(Account a, CancellationToken ct)
    {
        if (a.IsOffline) return new GameSession(a.Name, a.Id, "0", "legacy");
        if (ClientId == "") throw new AuthException("Не задан Azure Client ID (Настройки).");
        var tok = await MicrosoftAuth.Refresh(ClientId, Secret.Unprotect(a.RefreshToken), ct);
        a.RefreshToken = Secret.Protect(tok.Refresh);
        Save();
        var s = await MicrosoftAuth.LoginMinecraft(tok.Access, ct);
        a.Name = s.Name;
        return new GameSession(s.Name, s.Uuid, s.Token);
    }

    public void Remove(Account a)
    {
        Store.Accounts.Remove(a);
        if (Store.SelectedId == a.Id) Store.SelectedId = Store.Accounts.FirstOrDefault()?.Id;
        Save();
    }
}
