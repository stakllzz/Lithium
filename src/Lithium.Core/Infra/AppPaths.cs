namespace Lithium.Core.Infra;

public static class AppPaths
{
    public static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LithiumLauncher");
    public static string Versions => Path.Combine(Root, "versions");
    public static string Libraries => Path.Combine(Root, "libraries");
    public static string Assets => Path.Combine(Root, "assets");
    public static string Runtime => Path.Combine(Root, "runtime");
    public static string Instances => Path.Combine(Root, "instances");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Cache => Path.Combine(Root, "cache");
    public static string Skins => Path.Combine(Root, "skins");
    public static string Capes => Path.Combine(Root, "capes");
    public static string Fonts => Path.Combine(Root, "fonts");   // свой шрифт интерфейса (копия выбранного файла)
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string AccountsFile => Path.Combine(Root, "accounts.json");
    public static string InstancesFile => Path.Combine(Root, "instances.json");
    public static string ServersFile => Path.Combine(Root, "servers.json");
    public static string AchievementsFile => Path.Combine(Root, "achievements.json");
    public static string SkinsFile => Path.Combine(Root, "skins.json");
    public static string ManifestCache => Path.Combine(Cache, "version_manifest.json");

    public static void EnsureAll()
    {
        foreach (var d in new[] { Root, Versions, Libraries, Assets, Runtime, Instances, Logs, Cache, Skins, Capes, Fonts })
            Directory.CreateDirectory(d);
    }
}

public record ProgressInfo(string Stage, double Fraction);   // Fraction < 0 = неопределённый прогресс

public static class Os
{
    public static void Open(string target)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", target);
            else Process.Start("xdg-open", target);
        }
        catch (Exception e) { Log.Error("Не удалось открыть " + target, e); }
    }
}
