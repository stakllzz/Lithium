using CommunityToolkit.Mvvm.ComponentModel;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    readonly DateTimeOffset _launcherStart = DateTimeOffset.Now;

    Dictionary<string, string> PresenceVars(Instance? i, Account? a)
    {
        int mods = 0;
        try
        {
            if (i != null)
            {
                var dir = Path.Combine(i.GameDir, "mods");
                if (Directory.Exists(dir)) mods = Directory.EnumerateFiles(dir, "*.jar").Count();
            }
        }
        catch { /* счётчик модов — просто украшение */ }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["instance"] = i?.Name ?? "",
            ["version"] = i?.McVersion ?? "",
            ["loader"] = i?.Loader.ToString() ?? "",
            ["account"] = a?.Name ?? "",
            ["server"] = _sessionServer,
            ["mods"] = mods.ToString(),
            ["playtime"] = i == null ? "" : Fmt.Duration(i.PlayTimeSeconds)
        };
    }

    PresenceActivity BuildPresence(bool playing, Instance? i, Account? a)
    {
        var s = Ctx.Settings;
        var vars = PresenceVars(i, a);
        return new PresenceActivity(
            PresenceTemplate.Apply(playing ? s.DiscordDetails : s.DiscordIdleDetails, vars),
            PresenceTemplate.Apply(playing ? s.DiscordState : s.DiscordIdleState, vars),
            s.DiscordShowTimer ? (playing ? _sessionStart : _launcherStart) : null,
            s.DiscordLargeImage,
            PresenceTemplate.Apply(s.DiscordLargeText, vars),
            s.DiscordButtonLabel,
            s.DiscordButtonUrl);
    }

    /// <summary>Приводит Rich Presence в соответствие с текущим состоянием (в лаунчере / в игре).</summary>
    async Task UpdateDiscord()
    {
        var s = Ctx.Settings;
        if (!s.DiscordEnabled || string.IsNullOrWhiteSpace(s.DiscordAppId))
        {
            await Ctx.Discord.Shutdown();
            return;
        }
        await Ctx.Discord.Configure(s.DiscordAppId);
        await Ctx.Discord.SetActivity(BuildPresence(GameRunning, SelectedInstance, SelectedAccount));
    }

    async Task ApplyDiscordSettings()
    {
        var s = Ctx.Settings;
        if (!s.DiscordEnabled) { await UpdateDiscord(); return; }
        if (string.IsNullOrWhiteSpace(s.DiscordAppId)) { Status = "Настройки сохранены · для Discord укажите Application ID"; return; }
        await UpdateDiscord();
        Status = Ctx.Discord.Connected
            ? "Настройки сохранены · Discord подключён"
            : "Настройки сохранены · " + (Ctx.Discord.LastError ?? "Discord недоступен");
    }

    /// <summary>Пример того, что увидят друзья в Discord во время игры.</summary>
    public string DiscordPreview
    {
        get
        {
            var vars = PresenceVars(SelectedInstance, SelectedAccount);
            var lines = new[]
            {
                PresenceTemplate.Apply(SDiscordDetails, vars),
                PresenceTemplate.Apply(SDiscordState, vars)
            };
            var text = string.Join("\n", lines.Where(l => l.Length > 0));
            return text.Length > 0 ? text : "(пусто)";
        }
    }

    public void Shutdown()
    {
        Ctx.Discord.Dispose();
        Ctx.Skins.Stop();
    }
}
