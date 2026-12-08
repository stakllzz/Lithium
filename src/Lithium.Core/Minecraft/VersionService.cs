namespace Lithium.Core.Minecraft;

/// <summary>Официальный манифест версий Mojang (releases + snapshots + old).</summary>
public class VersionService
{
    const string ManifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json";

    public async Task<List<ManifestEntry>> GetManifest(CancellationToken ct = default)
    {
        try
        {
            var json = await Http.GetString(ManifestUrl, ct);
            Directory.CreateDirectory(AppPaths.Cache);
            await File.WriteAllTextAsync(AppPaths.ManifestCache, json, ct);
            return JsonSerializer.Deserialize<VersionManifest>(json, JsonStore.Opts)!.Versions;
        }
        catch (Exception e) when (e is not OperationCanceledException && File.Exists(AppPaths.ManifestCache))
        {
            Log.Warn("Манифест недоступен, использую кэш: " + e.Message);
            return JsonSerializer.Deserialize<VersionManifest>(File.ReadAllText(AppPaths.ManifestCache), JsonStore.Opts)!.Versions;
        }
    }
}
