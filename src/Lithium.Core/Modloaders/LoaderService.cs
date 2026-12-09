namespace Lithium.Core.Modloaders;

<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
/// <summary>Fabric (meta.fabricmc.net), Quilt (meta.quiltmc.org), Forge (maven.minecraftforge.net), NeoForge (maven.neoforged.net).</summary>
public class LoaderService
{
    const string FabricMeta = "https://meta.fabricmc.net/v2";
    const string QuiltMeta = "https://meta.quiltmc.org/v3";   // тот же формат ответов, что у Fabric
<<<<<<< HEAD
=======
=======
/// <summary>Fabric (meta.fabricmc.net), Forge (maven.minecraftforge.net), NeoForge (maven.neoforged.net).</summary>
public class LoaderService
{
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    const string ForgeMeta = "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml";
    const string NeoMeta = "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml";

    public async Task<List<string>> GetVersions(LoaderType t, string mc, CancellationToken ct)
    {
        switch (t)
        {
            case LoaderType.Fabric:
<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
                return await MetaVersions(FabricMeta, mc, ct);
            case LoaderType.Quilt:
                // Список идёт от новых к старым, и первыми там бывают беta-сборки загрузчика. Стабильные выносим вперёд
                // (сортировка устойчивая, порядок внутри групп сохраняется), чтобы по умолчанию ставилась стабильная.
                return (await MetaVersions(QuiltMeta, mc, ct)).OrderBy(v => v.Contains('-') ? 1 : 0).ToList();
<<<<<<< HEAD
=======
=======
                var arr = JsonNode.Parse(await Http.GetString($"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mc)}", ct))!.AsArray();
                return arr.Select(x => x!["loader"]!["version"]!.GetValue<string>()).ToList();
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            case LoaderType.Forge:
                return (await MavenVersions(ForgeMeta, ct)).Where(x => x.StartsWith(mc + "-")).Reverse().ToList();
            case LoaderType.NeoForge:
                return (await MavenVersions(NeoMeta, ct)).Where(x => NeoToMc(x) == mc).Reverse().ToList();
            default:
                return new List<string>();
        }
    }

<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    static async Task<List<string>> MetaVersions(string meta, string mc, CancellationToken ct)
    {
        var arr = JsonNode.Parse(await Http.GetString($"{meta}/versions/loader/{Uri.EscapeDataString(mc)}", ct))!.AsArray();
        return arr.Select(x => x!["loader"]!["version"]!.GetValue<string>()).ToList();
    }

<<<<<<< HEAD
=======
=======
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    static async Task<List<string>> MavenVersions(string url, CancellationToken ct) =>
        XDocument.Parse(await Http.GetString(url, ct)).Descendants("version").Select(x => x.Value).ToList();

    /// <summary>NeoForge 21.1.77 → Minecraft 1.21.1; 21.0.x → 1.21.</summary>
    static string NeoToMc(string v)
    {
        var p = v.Split('-')[0].Split('.');
        if (p.Length < 2) return "";
        return p[1] == "0" ? $"1.{p[0]}" : $"1.{p[0]}.{p[1]}";
    }

    public async Task<string> Install(Instance i, string javaExe, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(i.LoaderVersion))
        {
            var list = await GetVersions(i.Loader, i.McVersion, ct);
            i.LoaderVersion = list.FirstOrDefault() ?? throw new InvalidOperationException($"Для {i.McVersion} нет версий {i.Loader}.");
        }
        var lv = i.LoaderVersion;
        pr?.Report(new ProgressInfo($"Установка {i.Loader} {lv}…", -1));
        return i.Loader switch
        {
<<<<<<< HEAD
            LoaderType.Fabric => await InstallFromMeta(FabricMeta, i.McVersion, lv, ct),
            LoaderType.Quilt => await InstallFromMeta(QuiltMeta, i.McVersion, lv, ct),
=======
<<<<<<< HEAD
            LoaderType.Fabric => await InstallFromMeta(FabricMeta, i.McVersion, lv, ct),
            LoaderType.Quilt => await InstallFromMeta(QuiltMeta, i.McVersion, lv, ct),
=======
            LoaderType.Fabric => await InstallFabric(i.McVersion, lv, ct),
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
            LoaderType.Forge => await RunInstaller($"https://maven.minecraftforge.net/net/minecraftforge/forge/{lv}/forge-{lv}-installer.jar", $"forge-{lv}", javaExe, ct),
            LoaderType.NeoForge => await RunInstaller($"https://maven.neoforged.net/releases/net/neoforged/neoforge/{lv}/neoforge-{lv}-installer.jar", $"neoforge-{lv}", javaExe, ct),
            _ => throw new InvalidOperationException("Vanilla не требует загрузчика.")
        };
    }

<<<<<<< HEAD
=======
<<<<<<< HEAD
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    /// <summary>Fabric и Quilt отдают готовый профиль версии: сохраняем его, остальное (библиотеки) скачает установщик игры.</summary>
    static async Task<string> InstallFromMeta(string meta, string mc, string lv, CancellationToken ct)
    {
        var json = await Http.GetString($"{meta}/versions/loader/{Uri.EscapeDataString(mc)}/{Uri.EscapeDataString(lv)}/profile/json", ct);
<<<<<<< HEAD
=======
=======
    static async Task<string> InstallFabric(string mc, string lv, CancellationToken ct)
    {
        var json = await Http.GetString($"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mc)}/{Uri.EscapeDataString(lv)}/profile/json", ct);
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
        var id = JsonNode.Parse(json)!["id"]!.GetValue<string>();
        var path = MinecraftInstaller.JsonPath(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json, ct);
        return id;
    }

    /// <summary>Запускает официальный установщик Forge/NeoForge в режиме --installClient.</summary>
    static async Task<string> RunInstaller(string url, string name, string javaExe, CancellationToken ct)
    {
        var jar = Path.Combine(AppPaths.Cache, name + "-installer.jar");
        await Http.Download(url, jar, null, 0, "SHA1", ct);
        var profiles = Path.Combine(AppPaths.Root, "launcher_profiles.json");
        if (!File.Exists(profiles)) await File.WriteAllTextAsync(profiles, "{\"profiles\":{},\"version\":3}", ct);

        var start = DateTime.UtcNow.AddSeconds(-3);
        var psi = new ProcessStartInfo(javaExe)
        {
            WorkingDirectory = AppPaths.Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in new[] { "-jar", jar, "--installClient", AppPaths.Root }) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Log.Info("[installer] " + e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Log.Info("[installer] " + e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException($"Установщик завершился с кодом {p.ExitCode}. Подробности — в журнале.");

        var best = Directory.GetDirectories(AppPaths.Versions)
            .Select(d => (Dir: d, Json: Path.Combine(d, Path.GetFileName(d) + ".json")))
            .Where(x => File.Exists(x.Json) && File.GetLastWriteTimeUtc(x.Json) >= start)
            .OrderByDescending(x => File.GetLastWriteTimeUtc(x.Json))
            .FirstOrDefault();
        if (best.Dir == null) throw new InvalidOperationException("Установщик не создал профиль версии.");
        return Path.GetFileName(best.Dir);
    }
}
