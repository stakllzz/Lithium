using System.ComponentModel;
namespace Lithium.Core.Auth;

/// <summary>
/// Хранение refresh-токена Microsoft.
/// Windows: DPAPI (шифрование ключом текущего пользователя).
/// Linux: связка ключей через libsecret (утилита <c>secret-tool</c>); в accounts.json остаётся только метка «keyring:».
/// Если связки ключей нет (сервер без D-Bus, утилита не установлена), токен лежит в accounts.json в Base64
/// и защищён только правами 0600. Старые записи автоматически переезжают в связку ключей при ближайшем обновлении токена.
/// </summary>
public static class SecretStore
{
    const string KeyringMarker = "keyring:v1";
    const string Service = "lithium-launcher";
    static readonly Regex IdRx = new("^[A-Za-z0-9_-]{1,64}$");
    static readonly int ToolTimeoutMs = 20_000;
    static bool _keyringBroken;

    /// <summary>Имя исполняемого файла secret-tool. Менять нужно только в проверках.</summary>
    public static string SecretToolPath { get; set; } = "secret-tool";

    /// <summary>Сбрасывает запомненный сбой связки ключей (для проверок).</summary>
    public static void ResetState() => _keyringBroken = false;

    static bool KeyringUsable(string accountId) =>
        OperatingSystem.IsLinux() && !_keyringBroken && IdRx.IsMatch(accountId);

    /// <summary>Возвращает то, что нужно записать в Account.RefreshToken.</summary>
    public static string Protect(string accountId, string token)
    {
        if (OperatingSystem.IsWindows())
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
        if (KeyringUsable(accountId) && TryStore(accountId, token)) return KeyringMarker;
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(token));
    }

    /// <summary>Восстанавливает токен по значению из Account.RefreshToken.</summary>
    public static string Unprotect(string accountId, string stored)
    {
        if (stored == KeyringMarker)
        {
            if (!OperatingSystem.IsLinux() || !IdRx.IsMatch(accountId) || !TryLookup(accountId, out var t))
                throw new AuthException("Токен не найден в связке ключей. Войдите в аккаунт заново.");
            return t;
        }
        var b = Convert.FromBase64String(stored);
        if (OperatingSystem.IsWindows()) b = ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(b);
    }

    /// <summary>Удаляет токен аккаунта из связки ключей (при удалении аккаунта).</summary>
    public static void Remove(string accountId)
    {
        if (KeyringUsable(accountId))
            Run(["clear", "service", Service, "account", accountId], null);
    }

    static bool TryStore(string id, string token)
    {
        var (ok, _) = Run(["store", "--label=Lithium Launcher", "service", Service, "account", id], token);
        if (!ok)
        {
            _keyringBroken = true;
            Log.Warn("Связка ключей недоступна: токен сохранён в accounts.json (права 0600).");
        }
        return ok;
    }

    static bool TryLookup(string id, out string token)
    {
        var (ok, output) = Run(["lookup", "service", Service, "account", id], null);
        token = output;
        return ok && token.Length > 0;
    }

    static (bool Ok, string Output) Run(string[] args, string? stdin)
    {
        try
        {
            var psi = new ProcessStartInfo(SecretToolPath)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false)
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("secret-tool не запустился");
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (stdin != null) p.StandardInput.Write(stdin);
            p.StandardInput.Close();
            if (!p.WaitForExit(ToolTimeoutMs))
            {
                try { p.Kill(true); } catch (Exception e) { Log.Warn("Не удалось остановить secret-tool: " + e.Message); }
                _keyringBroken = true;
                Log.Warn("secret-tool не ответил за 20 секунд.");
                return (false, "");
            }
            p.WaitForExit();
            return (p.ExitCode == 0, output.Result);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            _keyringBroken = true;
            Log.Info("secret-tool недоступен, связка ключей не используется: " + e.Message);
            return (false, "");
        }
    }
}
