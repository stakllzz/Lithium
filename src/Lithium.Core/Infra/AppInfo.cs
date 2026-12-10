namespace Lithium.Core.Infra;

/// <summary>Версия лаунчера и адрес репозитория. При выпуске новой версии меняется здесь и в теге релиза на GitHub (v1.1.0).</summary>
public static class AppInfo
{
    public const string Version = "1.2.0";
    public const string Repo = "stakllzz/Lithium";
    public static string RepoUrl => $"https://github.com/{Repo}";
}
