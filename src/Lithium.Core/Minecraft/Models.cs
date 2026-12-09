namespace Lithium.Core.Minecraft;

public class ManifestEntry
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Sha1 { get; set; }
    public DateTime ReleaseTime { get; set; }
    [JsonIgnore] public string Display => $"{Id}    {TypeRu}    {ReleaseTime:yyyy-MM-dd}";
    [JsonIgnore] public string TypeRu => Type switch
    {
        "release" => "релиз", "snapshot" => "снапшот", "old_beta" => "бета", "old_alpha" => "альфа", _ => Type
    };
}
public class VersionManifest { public List<ManifestEntry> Versions { get; set; } = new(); }

public class VersionJson
{
    public string Id { get; set; } = "";
    public string? InheritsFrom { get; set; }
    public string? Type { get; set; }
    public string? MainClass { get; set; }
    public string? MinecraftArguments { get; set; }
    public ArgumentsJson? Arguments { get; set; }
    public List<Library> Libraries { get; set; } = new();
    public AssetIndexRef? AssetIndex { get; set; }
    public string? Assets { get; set; }
    public DownloadsJson? Downloads { get; set; }
    public JavaVersionJson? JavaVersion { get; set; }
    public LoggingJson? Logging { get; set; }
    [JsonIgnore] public string BaseId { get; set; } = "";   // vanilla-версия, чей client.jar используется
}
public class ArgumentsJson
{
    public List<JsonElement> Game { get; set; } = new();
    public List<JsonElement> Jvm { get; set; } = new();
}
public class Library
{
    public string Name { get; set; } = "";
    public string? Url { get; set; }
    public LibDownloads? Downloads { get; set; }
    public List<Rule>? Rules { get; set; }
    public Dictionary<string, string>? Natives { get; set; }
    public ExtractRule? Extract { get; set; }
}
public class ExtractRule { public List<string>? Exclude { get; set; } }
public class LibDownloads
{
    public Artifact? Artifact { get; set; }
    public Dictionary<string, Artifact>? Classifiers { get; set; }
}
public class Artifact
{
    public string? Path { get; set; }
    public string? Sha1 { get; set; }
    public long Size { get; set; }
    public string? Url { get; set; }
}
public class Rule
{
    public string Action { get; set; } = "allow";
    public OsRule? Os { get; set; }
    public Dictionary<string, bool>? Features { get; set; }
}
public class OsRule { public string? Name { get; set; } public string? Arch { get; set; } public string? Version { get; set; } }
public class AssetIndexRef
{
    public string Id { get; set; } = "";
    public string? Sha1 { get; set; }
    public long Size { get; set; }
    public string? Url { get; set; }
}
public class DownloadsJson { public Artifact? Client { get; set; } }
public class JavaVersionJson { public string Component { get; set; } = "jre-legacy"; public int MajorVersion { get; set; } = 8; }
public class LoggingJson { public LoggingClient? Client { get; set; } }
public class LoggingClient { public string? Argument { get; set; } public LogFile? File { get; set; } }
public class LogFile { public string Id { get; set; } = ""; public string? Sha1 { get; set; } public long Size { get; set; } public string? Url { get; set; } }
