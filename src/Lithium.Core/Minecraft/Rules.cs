namespace Lithium.Core.Minecraft;

public record LibFile(string Path, string? Url, string? Sha1, long Size);

public static class Rules
{
    public static string OsName => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";

    public static bool Allowed(IEnumerable<Rule>? rules, ISet<string>? features = null)
    {
        if (rules == null || !rules.Any()) return true;
        bool allowed = false;
        foreach (var r in rules)
            if (Matches(r, features)) allowed = r.Action == "allow";
        return allowed;
    }

    static bool Matches(Rule r, ISet<string>? features)
    {
        if (r.Os != null)
        {
            if (r.Os.Name != null && r.Os.Name != OsName) return false;
            if (r.Os.Arch != null)
            {
                bool is32 = !Environment.Is64BitOperatingSystem;
                if (r.Os.Arch == "x86" ? !is32 : !string.Equals(RuntimeInformation.OSArchitecture.ToString(), r.Os.Arch, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            if (r.Os.Version != null && !Regex.IsMatch(Environment.OSVersion.Version.ToString(), r.Os.Version)) return false;
        }
        if (r.Features != null)
            foreach (var f in r.Features)
                if ((features?.Contains(f.Key) == true) != f.Value) return false;
        return true;
    }
}

public static class Libs
{
    public static string MavenPath(string name)
    {
        var ext = "jar";
        var at = name.IndexOf('@');
        if (at >= 0) { ext = name[(at + 1)..]; name = name[..at]; }
        var p = name.Split(':');
        var file = $"{p[1]}-{p[2]}" + (p.Length > 3 ? "-" + p[3] : "") + "." + ext;
        return $"{p[0].Replace('.', '/')}/{p[1]}/{p[2]}/{file}";
    }

    static string Local(string rel) => System.IO.Path.Combine(AppPaths.Libraries, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>Обычные библиотеки для classpath.</summary>
    public static IEnumerable<LibFile> Main(VersionJson v)
    {
        foreach (var l in v.Libraries)
        {
            if (!Rules.Allowed(l.Rules)) continue;
            var a = l.Downloads?.Artifact;
            if (a != null)
            {
                var rel = string.IsNullOrEmpty(a.Path) ? MavenPath(l.Name) : a.Path;
                yield return new LibFile(Local(rel), string.IsNullOrEmpty(a.Url) ? null : a.Url, a.Sha1, a.Size);
            }
            else if (l.Downloads == null && l.Natives == null)
            {
                var rel = MavenPath(l.Name);
                yield return new LibFile(Local(rel), (l.Url ?? "https://libraries.minecraft.net/") + rel, null, 0);
            }
        }
    }

    /// <summary>Нативные библиотеки старых версий (classifiers), которые нужно распаковать.</summary>
    public static IEnumerable<(LibFile File, Library Lib)> Natives(VersionJson v)
    {
        foreach (var l in v.Libraries)
        {
            if (!Rules.Allowed(l.Rules) || l.Natives == null || !l.Natives.TryGetValue(Rules.OsName, out var cls)) continue;
            cls = cls.Replace("${arch}", Environment.Is64BitOperatingSystem ? "64" : "32");
            if (l.Downloads?.Classifiers == null || !l.Downloads.Classifiers.TryGetValue(cls, out var a)) continue;
            var rel = string.IsNullOrEmpty(a.Path) ? MavenPath(l.Name + ":" + cls) : a.Path;
            yield return (new LibFile(Local(rel), string.IsNullOrEmpty(a.Url) ? null : a.Url, a.Sha1, a.Size), l);
        }
    }
}
