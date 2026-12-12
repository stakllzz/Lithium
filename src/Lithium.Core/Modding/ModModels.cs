namespace Lithium.Core.Modding;

/// <summary>
/// Что именно ищем и ставим: моды (.jar в mods), текстурпаки (.zip в resourcepacks), шейдеры (.zip в shaderpacks)
/// или датапаки (.zip в saves/&lt;мир&gt;/datapacks).
/// </summary>
public enum ContentKind { Mod, ResourcePack, ShaderPack, DataPack }

public record ModEntry(string Source, string ProjectId, string Title, string Description = "", string Author = "",
    long Downloads = 0, string IconUrl = "")
{
    public string Meta => $"{(Author == "" ? "—" : Author)}  ·  ↓ {Fmt(Downloads)}";
    static string Fmt(long n) => n >= 1_000_000 ? $"{n / 1_000_000.0:0.#}M" : n >= 1_000 ? $"{n / 1_000.0:0.#}K" : n.ToString();
}
public record ModFile(string VersionId, string FileName, string? Url, string? Hash, string HashAlg, List<string> RequiredDeps);

public class InstalledMod
{
    public string Source { get; set; } = "local";
    public string ProjectId { get; set; } = "";
    public string Title { get; set; } = "";
    public string FileName { get; set; } = "";
    public string VersionId { get; set; } = "";
    public string? LatestVersionId { get; set; }

    [JsonIgnore] public bool Disabled { get; set; }
    [JsonIgnore] public bool HasUpdate => Source != "local" && LatestVersionId != null && LatestVersionId != VersionId;
    [JsonIgnore] public string Status => Disabled ? "выключен" : Source == "local" ? "добавлен вручную" : HasUpdate ? "доступно обновление" : "актуально";
    [JsonIgnore] public string Subtitle => $"{FileName} · {Source} · {Status}";
}
public class ModIndex { public List<InstalledMod> Mods { get; set; } = new(); }

public interface IModProvider
{
    string Name { get; }
    // Для всего, кроме модов (текстурпаки, шейдеры, датапаки), загрузчик не учитывается: фильтр идёт только по версии Minecraft.
    Task<List<ModEntry>> Search(string query, string mc, LoaderType loader, int offset, string sort, CancellationToken ct, ContentKind kind = ContentKind.Mod);
    Task<ModFile?> GetLatest(string projectId, string mc, LoaderType loader, CancellationToken ct, ContentKind kind = ContentKind.Mod);
    Task<ModEntry?> GetProject(string projectId, CancellationToken ct);
}
