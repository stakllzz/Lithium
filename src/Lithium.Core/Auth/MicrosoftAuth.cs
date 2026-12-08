namespace Lithium.Core.Auth;

public class AuthException(string message) : Exception(message);
public record DeviceCode(string DeviceCodeValue, string UserCode, string VerificationUri, int ExpiresIn, int Interval);
public record MsToken(string Access, string Refresh);
public record GameSession(string Name, string Uuid, string AccessToken, string UserType = "msa");

/// <summary>
/// Microsoft OAuth 2.0 Device Code Flow → Xbox Live → XSTS → Minecraft Services.
/// Пароль пользователя лаунчеру недоступен: вход выполняется на странице Microsoft.
/// </summary>
public static class MicrosoftAuth
{
    const string Scope = "XboxLive.signin offline_access";
    const string Base = "https://login.microsoftonline.com/consumers/oauth2/v2.0";

    static FormUrlEncodedContent Form(params (string, string)[] kv) =>
        new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)));

    static string Err(JsonNode j, string fallback) =>
        j["error_description"]?.GetValue<string>() ?? j["error"]?.GetValue<string>() ?? fallback;

    public static async Task<DeviceCode> Begin(string clientId, CancellationToken ct)
    {
        var (st, body) = await Http.Post($"{Base}/devicecode", Form(("client_id", clientId), ("scope", Scope)), ct);
        var j = JsonNode.Parse(body)!;
        if ((int)st >= 400) throw new AuthException(Err(j, body));
        return new DeviceCode(j["device_code"]!.GetValue<string>(), j["user_code"]!.GetValue<string>(),
            j["verification_uri"]!.GetValue<string>(), j["expires_in"]!.GetValue<int>(), j["interval"]?.GetValue<int>() ?? 5);
    }

    public static async Task<MsToken> Poll(string clientId, DeviceCode dc, CancellationToken ct)
    {
        var until = DateTime.UtcNow.AddSeconds(dc.ExpiresIn);
        int interval = Math.Max(dc.Interval, 2);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(interval * 1000, ct);
            var (st, body) = await Http.Post($"{Base}/token", Form(
                ("grant_type", "urn:ietf:params:oauth:grant-type:device_code"),
                ("client_id", clientId), ("device_code", dc.DeviceCodeValue)), ct);
            var j = JsonNode.Parse(body)!;
            if (st == HttpStatusCode.OK)
                return new MsToken(j["access_token"]!.GetValue<string>(), j["refresh_token"]!.GetValue<string>());
            var err = j["error"]?.GetValue<string>();
            if (err == "authorization_pending") continue;
            if (err == "slow_down") { interval += 5; continue; }
            throw new AuthException(Err(j, "Ошибка входа"));
        }
        throw new AuthException("Время ожидания входа истекло. Попробуйте ещё раз.");
    }

    public static async Task<MsToken> Refresh(string clientId, string refreshToken, CancellationToken ct)
    {
        var (st, body) = await Http.Post($"{Base}/token", Form(("grant_type", "refresh_token"),
            ("client_id", clientId), ("refresh_token", refreshToken), ("scope", Scope)), ct);
        var j = JsonNode.Parse(body)!;
        if (st != HttpStatusCode.OK) throw new AuthException("Сессия истекла — войдите в аккаунт заново. " + Err(j, ""));
        return new MsToken(j["access_token"]!.GetValue<string>(), j["refresh_token"]?.GetValue<string>() ?? refreshToken);
    }

    public static async Task<(string Name, string Uuid, string Token)> LoginMinecraft(string msToken, CancellationToken ct)
    {
        // 1. Xbox Live
        var (s1, b1) = await Http.PostJson("https://user.auth.xboxlive.com/user/authenticate",
            $$"""{"Properties":{"AuthMethod":"RPS","SiteName":"user.auth.xboxlive.com","RpsTicket":"d={{msToken}}"},"RelyingParty":"http://auth.xboxlive.com","TokenType":"JWT"}""", ct);
        if ((int)s1 >= 400) throw new AuthException($"Xbox Live отклонил вход (HTTP {(int)s1}).");
        var j1 = JsonNode.Parse(b1)!;
        var xbl = j1["Token"]!.GetValue<string>();

        // 2. XSTS
        var (s2, b2) = await Http.PostJson("https://xsts.auth.xboxlive.com/xsts/authorize",
            $$"""{"Properties":{"SandboxId":"RETAIL","UserTokens":["{{xbl}}"]},"RelyingParty":"rp://api.minecraftservices.com/","TokenType":"JWT"}""", ct);
        var j2 = JsonNode.Parse(b2)!;
        if ((int)s2 >= 400)
        {
            var code = j2["XErr"]?.ToString();
            throw new AuthException(code switch
            {
                "2148916233" => "У этой учётной записи Microsoft нет профиля Xbox. Создайте его на xbox.com.",
                "2148916238" => "Детская учётная запись: добавьте её в семейную группу и разрешите онлайн-игру.",
                "2148916235" => "Xbox Live недоступен в вашей стране.",
                _ => $"XSTS отклонил вход (код {code ?? s2.ToString()})."
            });
        }
        var xsts = j2["Token"]!.GetValue<string>();
        var uhs = j2["DisplayClaims"]!["xui"]![0]!["uhs"]!.GetValue<string>();

        // 3. Minecraft Services
        var (s3, b3) = await Http.PostJson("https://api.minecraftservices.com/authentication/login_with_xbox",
            $$"""{"identityToken":"XBL3.0 x={{uhs}};{{xsts}}"}""", ct);
        if (s3 == HttpStatusCode.Forbidden)
            throw new AuthException("Minecraft Services отклонил приложение (403). Ваш Azure-приложение должно быть одобрено Mojang: https://aka.ms/AppRegInfo");
        if ((int)s3 >= 400) throw new AuthException($"Minecraft Services: HTTP {(int)s3}.");
        var mcToken = JsonNode.Parse(b3)!["access_token"]!.GetValue<string>();

        // 4. Профиль (заодно проверяет наличие лицензии Java Edition)
        var (s4, b4) = await Http.Send(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile", null, ct,
            ("Authorization", "Bearer " + mcToken));
        if (s4 == HttpStatusCode.NotFound)
            throw new AuthException("На этой учётной записи нет Minecraft: Java Edition.");
        if ((int)s4 >= 400) throw new AuthException($"Не удалось получить профиль (HTTP {(int)s4}).");
        var p = JsonNode.Parse(b4)!;
        return (p["name"]!.GetValue<string>(), p["id"]!.GetValue<string>(), mcToken);
    }
}
