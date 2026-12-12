namespace Lithium.Core.Minecraft;

/// <summary>Полный цикл: проверка/установка файлов → загрузчик → Java → запуск процесса.</summary>
public class GameService(Settings settings, MinecraftInstaller installer, LoaderService loaders,
    JavaService java, AccountService accounts, InstanceStore store, SkinService skins)
{
    /// <summary>Последние строки вывода игры: по ним лаунчер понимает, почему игра упала.</summary>
    public OutputTail Tail { get; } = new(500);

    public async Task<Process> PrepareAndLaunch(Instance i, Account acc, IProgress<ProgressInfo> pr, CancellationToken ct,
        string? joinServer = null)
    {
        pr.Report(new ProgressInfo("Авторизация…", -1));
        var session = await accounts.GetSession(acc, ct);

        await installer.EnsureVanillaJson(i.McVersion, ct);
        var vanilla = MinecraftInstaller.Resolve(i.McVersion);
        var javaExe = await java.ResolveFor(settings, i, vanilla, pr, ct);
        await installer.Install(vanilla, pr, ct);

        var launchId = i.McVersion;
        if (i.Loader != LoaderType.Vanilla)
        {
            if (string.IsNullOrEmpty(i.InstalledVersionId) || !File.Exists(MinecraftInstaller.JsonPath(i.InstalledVersionId)))
            {
                i.InstalledVersionId = await loaders.Install(i, javaExe, pr, ct);
                store.Save();
                i.Touch();
            }
            launchId = i.InstalledVersionId;
        }

        var v = MinecraftInstaller.Resolve(launchId);
        if (launchId != i.McVersion) await installer.Install(v, pr, ct);
        javaExe = await java.ResolveFor(settings, i, v, pr, ct);

        pr.Report(new ProgressInfo("Запуск игры…", -1));
        var skinArgs = await skins.PrepareLaunch(acc, ct);
        try { GraphicsBackends.Apply(i); }
        catch (Exception e) { Log.Warn("Не удалось записать графический API в options.txt: " + e.Message); }
        var psi = BuildProcess(i, v, javaExe, session, joinServer, skinArgs);
        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        Tail.Clear();
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) { Tail.Add(e.Data); Log.Info("[game] " + e.Data); } };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) { Tail.Add(e.Data); Log.Info("[game] " + e.Data); } };
        if (!proc.Start()) throw new InvalidOperationException("Не удалось запустить процесс Java.");
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        Log.Info($"Игра запущена, PID {proc.Id}");
        return proc;
    }

    ProcessStartInfo BuildProcess(Instance i, VersionJson v, string javaExe, GameSession s, string? joinServer = null,
        IReadOnlyList<string>? extraJvm = null)
    {
        Directory.CreateDirectory(i.GameDir);
        var natives = MinecraftInstaller.NativesDir(v.Id);
        Directory.CreateDirectory(natives);

        var cp = Libs.Main(v).Select(f => f.Path).Where(File.Exists).Distinct().ToList();
        cp.Add(MinecraftInstaller.ClientJar(v.BaseId));
        var sep = Path.PathSeparator.ToString();

        var map = new Dictionary<string, string>
        {
            ["auth_player_name"] = s.Name, ["auth_uuid"] = s.Uuid, ["auth_access_token"] = s.AccessToken,
            ["auth_session"] = $"token:{s.AccessToken}:{s.Uuid}", ["clientid"] = "", ["auth_xuid"] = "", ["user_type"] = s.UserType,
            ["user_properties"] = "{}", ["version_name"] = v.Id, ["version_type"] = v.Type ?? "release",
            ["game_directory"] = i.GameDir, ["assets_root"] = AppPaths.Assets,
            ["assets_index_name"] = v.AssetIndex?.Id ?? v.Assets ?? "legacy", ["game_assets"] = MinecraftInstaller.GameAssetsDir(v),
            ["natives_directory"] = natives, ["launcher_name"] = "Lithium", ["launcher_version"] = AppInfo.Version,
            ["classpath"] = string.Join(sep, cp), ["classpath_separator"] = sep, ["library_directory"] = AppPaths.Libraries
        };

        var psi = new ProcessStartInfo(javaExe)
        {
            WorkingDirectory = i.GameDir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        int max = i.MaxRamMb > 0 ? i.MaxRamMb : settings.MaxRamMb;
        int min = Math.Min(settings.MinRamMb, max);
        if (i.LithiumMode)
        {
            max = Modding.LithiumMode.RamMb();
            min = 512;   // не забираем память заранее
        }
        psi.ArgumentList.Add($"-Xms{min}M");
        psi.ArgumentList.Add($"-Xmx{max}M");
        var userArgs = SplitArgs(settings.JvmArgs).Concat(SplitArgs(i.JvmArgs));
        if (i.LithiumMode) userArgs = Modding.LithiumMode.JvmArgs(userArgs);
        foreach (var a in userArgs) psi.ArgumentList.Add(a);
        if (extraJvm != null) foreach (var a in extraJvm) psi.ArgumentList.Add(a);

        var jvm = v.Arguments?.Jvm is { Count: > 0 } j
            ? Expand(j)
            : new List<string> { "-Djava.library.path=${natives_directory}", "-cp", "${classpath}" };
        foreach (var a in jvm) psi.ArgumentList.Add(Fill(a, map));

        var logArg = v.Logging?.Client;
        if (logArg?.File != null && logArg.Argument != null)
        {
            var lp = Path.Combine(AppPaths.Assets, "log_configs", logArg.File.Id);
            if (File.Exists(lp)) psi.ArgumentList.Add(logArg.Argument.Replace("${path}", lp));
        }

        psi.ArgumentList.Add(v.MainClass ?? throw new InvalidOperationException("В профиле версии нет mainClass."));
        var game = v.Arguments?.Game is { Count: > 0 } g ? Expand(g) : (v.MinecraftArguments ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var a in game) psi.ArgumentList.Add(Fill(a, map));
        if (!string.IsNullOrWhiteSpace(joinServer))
            foreach (var a in JoinArgs(i.McVersion, joinServer)) psi.ArgumentList.Add(a);

        var cmd = string.Join(" ", psi.ArgumentList);
        if (s.AccessToken.Length > 8) cmd = cmd.Replace(s.AccessToken, "***");
        Log.Info("Команда запуска: " + javaExe + " " + cmd);
        return psi;
    }

    /// <summary>Аргументы автоподключения: quickPlay (1.20+) или --server/--port для старых версий.</summary>
    public static List<string> JoinArgs(string mc, string address)
    {
        var (host, port) = ServerAddress.Parse(address);
        if (host.Length == 0) return new List<string>();
        return SupportsQuickPlay(mc)
            ? new List<string> { "--quickPlayMultiplayer", port == 25565 ? host : $"{host}:{port}" }
            : new List<string> { "--server", host, "--port", port.ToString() };
    }

    static bool SupportsQuickPlay(string mc)
    {
        mc ??= "";
        var rel = Regex.Match(mc, @"^1\.(\d+)");
        if (rel.Success) return int.Parse(rel.Groups[1].Value) >= 20;
        var snap = Regex.Match(mc, @"^(\d{2})w(\d{2})");
        if (snap.Success)
        {
            int y = int.Parse(snap.Groups[1].Value), w = int.Parse(snap.Groups[2].Value);
            return y > 23 || (y == 23 && w >= 14);
        }
        return Regex.IsMatch(mc, @"^\d{2}\.");   // новая схема версий (26.x)
    }

    static List<string> Expand(IEnumerable<JsonElement> items)
    {
        var res = new List<string>();
        foreach (var e in items)
        {
            if (e.ValueKind == JsonValueKind.String) { res.Add(e.GetString()!); continue; }
            if (e.ValueKind != JsonValueKind.Object) continue;
            var rules = e.TryGetProperty("rules", out var r) ? r.Deserialize<List<Rule>>(JsonStore.Opts) : null;
            if (!Rules.Allowed(rules)) continue;
            var val = e.GetProperty("value");
            if (val.ValueKind == JsonValueKind.String) res.Add(val.GetString()!);
            else foreach (var x in val.EnumerateArray()) res.Add(x.GetString()!);
        }
        return res;
    }

    static string Fill(string s, Dictionary<string, string> map) =>
        Regex.Replace(s, @"\$\{(\w+)\}", m => map.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    public static List<string> SplitArgs(string s)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        bool quote = false;
        foreach (var ch in s ?? "")
        {
            if (ch == '"') quote = !quote;
            else if (char.IsWhiteSpace(ch) && !quote) { if (sb.Length > 0) { res.Add(sb.ToString()); sb.Clear(); } }
            else sb.Append(ch);
        }
        if (sb.Length > 0) res.Add(sb.ToString());
        return res;
    }
}
