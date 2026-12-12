namespace Lithium.Core.Minecraft;

public record JavaInfo(string Path, string Version) { public string Display => $"Java {Version} — {Path}"; }

public class JavaService
{
    // Официальный каталог Java-рантаймов Mojang (тот же, что использует оригинальный лаунчер).
    const string AllUrl = "https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";

    static string JavaExe(string dir) => Path.Combine(dir, "bin", OperatingSystem.IsWindows() ? "java.exe" : "java");

    static string Platform
    {
        get
        {
            bool arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
            if (OperatingSystem.IsWindows()) return arm ? "windows-arm64" : Environment.Is64BitOperatingSystem ? "windows-x64" : "windows-x86";
            if (OperatingSystem.IsMacOS()) return arm ? "mac-os-arm64" : "mac-os";
            return Environment.Is64BitOperatingSystem ? "linux" : "linux-i386";
        }
    }

    public async Task<string> ResolveFor(Settings s, Instance i, VersionJson v, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(i.JavaPath)) return Validate(i.JavaPath);
        if (!s.AutoJava && !string.IsNullOrWhiteSpace(s.JavaPath)) return Validate(s.JavaPath);
        return await EnsureRuntime(v.JavaVersion?.Component ?? "jre-legacy", pr, ct);
    }

    static string Validate(string p) =>
        File.Exists(p) ? p : throw new FileNotFoundException($"Java не найдена по пути: {p}");

    public async Task<string> EnsureRuntime(string component, IProgress<ProgressInfo>? pr, CancellationToken ct)
    {
        var dir = Path.Combine(AppPaths.Runtime, component);
        var marker = Path.Combine(dir, ".lithium-ok");
        var exe = JavaExe(dir);
        if (File.Exists(marker) && File.Exists(exe)) return exe;

        pr?.Report(new ProgressInfo($"Получение Java ({component})", -1));
        var all = JsonNode.Parse(await Http.GetString(AllUrl, ct))!;
        var arr = all[Platform]?[component]?.AsArray();
        if (arr == null || arr.Count == 0)
            throw new InvalidOperationException($"Mojang не предоставляет Java «{component}» для {Platform}. Укажите Java вручную в настройках.");
        var manifestUrl = arr[0]!["manifest"]!["url"]!.GetValue<string>();
        var files = JsonNode.Parse(await Http.GetString(manifestUrl, ct))!["files"]!.AsObject();

        var jobs = new List<DownloadJob>();
        var execs = new List<string>();
        foreach (var (rel, node) in files)
        {
            var type = node!["type"]!.GetValue<string>();
            var target = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (type == "directory") Directory.CreateDirectory(target);
            else if (type == "file")
            {
                var raw = node["downloads"]!["raw"]!;
                jobs.Add(new DownloadJob(raw["url"]!.GetValue<string>(), target, raw["sha1"]!.GetValue<string>(), raw["size"]!.GetValue<long>(), TrustSize: true));
                if (node["executable"]?.GetValue<bool>() == true) execs.Add(target);
            }
        }
        await Downloader.RunAll(jobs, "Загрузка Java", pr, ct, 8);
        if (!OperatingSystem.IsWindows())
            foreach (var f in execs)
                File.SetUnixFileMode(f, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        await File.WriteAllTextAsync(marker, "ok", ct);
        return exe;
    }

    public List<JavaInfo> Detect()
    {
        var cands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exe = OperatingSystem.IsWindows() ? "java.exe" : "java";
        void AddHome(string? d) { if (!string.IsNullOrEmpty(d)) { var p = Path.Combine(d, "bin", exe); if (File.Exists(p)) cands.Add(p); } }

        AddHome(Environment.GetEnvironmentVariable("JAVA_HOME"));
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (d.Length == 0) continue;
            try { var p = Path.Combine(d, exe); if (File.Exists(p)) cands.Add(p); } catch { /* папка недоступна: это не Java, идём дальше */ }
        }
        var roots = new List<string> { AppPaths.Runtime };
        if (OperatingSystem.IsWindows())
        {
            foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                foreach (var sub in new[] { "Java", "Eclipse Adoptium", "Microsoft", "Zulu", "BellSoft", "Amazon Corretto", "Semeru" })
                    roots.Add(Path.Combine(pf, sub));
        }
        else
        {
            roots.Add("/usr/lib/jvm");
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".sdkman/candidates/java"));
        }
        foreach (var r in roots)
            if (Directory.Exists(r))
                foreach (var d in Directory.GetDirectories(r)) AddHome(d);

        var res = new List<JavaInfo>();
        foreach (var p in cands)
        {
            var ver = Query(p);
            if (ver != null) res.Add(new JavaInfo(p, ver));
        }
        return res;
    }

    static string? Query(string java)
    {
        try
        {
            var psi = new ProcessStartInfo(java, "-version") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var text = p.StandardError.ReadToEnd() + p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            var m = Regex.Match(text, "version \"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch { return null; }
    }
}
