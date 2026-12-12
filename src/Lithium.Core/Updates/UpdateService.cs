using System.Net;
using System.Runtime.InteropServices;

namespace Lithium.Core.Updates;

public enum UpdateStatus { UpToDate, Available, NoReleases, Failed }

/// <param name="Version">Номер новой версии без «v».</param>
/// <param name="DownloadUrl">Прямая ссылка на архив для вашей системы или null, если подходящего файла нет.</param>
public record UpdateInfo(string Version, string Tag, string Title, string Notes, string PageUrl, string? DownloadUrl, DateTime? Published);

public record UpdateResult(UpdateStatus Status, UpdateInfo? Info = null, string? Error = null);

/// <summary>
/// Проверка обновлений по последнему релизу на GitHub. Лаунчер сам ничего не скачивает и не заменяет:
/// он только сообщает о новой версии и открывает страницу или прямую ссылку, поэтому подменить файлы здесь нечему.
/// </summary>
public class UpdateService(string repo = AppInfo.Repo, string apiBase = "https://api.github.com")
{
    const int MaxNotes = 1500;

    public async Task<UpdateResult> Check(string currentVersion, CancellationToken ct = default)
    {
        try
        {
            string body;
            try { body = await Http.GetString($"{apiBase}/repos/{repo}/releases/latest", ct, ("Accept", "application/vnd.github+json")); }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateResult(UpdateStatus.NoReleases);   // релизов ещё нет (или репозиторий закрыт)
            }

            var r = JsonNode.Parse(body) as JsonObject ?? throw new InvalidDataException("Неожиданный ответ GitHub.");
            if (r["draft"]?.GetValue<bool>() == true) return new UpdateResult(UpdateStatus.NoReleases);

            var tag = r["tag_name"]?.GetValue<string>() ?? "";
            if (!TryParseVersion(tag, out var latest))
                return new UpdateResult(UpdateStatus.Failed, Error: $"Не удалось разобрать номер версии «{tag}».");
            if (!TryParseVersion(currentVersion, out var current)) current = new Version(0, 0, 0);
            if (latest <= current) return new UpdateResult(UpdateStatus.UpToDate);

            var notes = (r["body"]?.GetValue<string>() ?? "").Trim();
            if (notes.Length > MaxNotes) notes = notes[..MaxNotes].TrimEnd() + "…";
            DateTime? published = DateTime.TryParse(r["published_at"]?.GetValue<string>(), out var d) ? d.ToLocalTime() : null;

            var info = new UpdateInfo(
                Version: latest.ToString(3),
                Tag: tag,
                Title: r["name"]?.GetValue<string>() is { Length: > 0 } n ? n : tag,
                Notes: notes,
                PageUrl: r["html_url"]?.GetValue<string>() is { Length: > 0 } u && IsGitHubUrl(u) ? u : $"https://github.com/{repo}/releases/latest",
                DownloadUrl: PickAsset(r["assets"] as JsonArray, OperatingSystem.IsWindows(), RuntimeInformation.ProcessArchitecture == Architecture.Arm64),
                Published: published);
            return new UpdateResult(UpdateStatus.Available, info);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            Log.Info("Проверка обновлений не удалась: " + e.Message);
            return new UpdateResult(UpdateStatus.Failed, Error: e.Message);
        }
    }

    /// <summary>«v1.2.3», «1.2», «1.2.3-beta.1» → Version. Всё после «-» и «+» отбрасывается; недостающие части дополняются нулями.</summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().TrimStart('v', 'V');
        int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) s = s[..cut];
        var parts = s.Split('.');
        if (parts.Length is < 1 or > 4 || parts.Any(p => !int.TryParse(p, out var n) || n < 0)) return false;
        var nums = parts.Select(int.Parse).ToList();
        while (nums.Count < 3) nums.Add(0);
        version = nums.Count == 3 ? new Version(nums[0], nums[1], nums[2]) : new Version(nums[0], nums[1], nums[2], nums[3]);
        return true;
    }

    /// <summary>Выбирает архив под систему: win-x64.zip, linux-x64.tar.gz, linux-arm64.tar.gz…</summary>
    public static string? PickAsset(JsonArray? assets, bool windows, bool arm64)
    {
        if (assets == null) return null;
        var items = assets.OfType<JsonObject>()
            .Select(a => (Name: a["name"]?.GetValue<string>() ?? "", Url: a["browser_download_url"]?.GetValue<string>() ?? ""))
            .Where(a => a.Name.Length > 0 && IsGitHubUrl(a.Url) && !a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
            .ToList();

        bool Os(string name) => windows
            ? name.Contains("win", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            : name.Contains("linux", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase);
        bool Arm(string name) => name.Contains("arm64", StringComparison.OrdinalIgnoreCase) || name.Contains("aarch64", StringComparison.OrdinalIgnoreCase);

        var forOs = items.Where(a => Os(a.Name)).ToList();
        var exact = forOs.FirstOrDefault(a => Arm(a.Name) == arm64);
        return (exact.Url is { Length: > 0 } ? exact : forOs.FirstOrDefault()).Url is { Length: > 0 } url ? url : null;
    }

    /// <summary>Ссылки из ответа GitHub открываем только если они ведут на github.com (или его CDN).</summary>
    static bool IsGitHubUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host == "github.com" || u.Host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase)
            || u.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));
}
