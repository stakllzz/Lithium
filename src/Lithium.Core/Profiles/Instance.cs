using System.ComponentModel;
namespace Lithium.Core.Profiles;

[JsonConverter(typeof(JsonStringEnumConverter))]
<<<<<<< HEAD
// В instances.json загрузчик хранится строкой, поэтому порядок значений ни на что не влияет; он же задаёт порядок в списках выбора
public enum LoaderType { Vanilla, Fabric, Quilt, Forge, NeoForge }
=======
<<<<<<< HEAD
// В instances.json загрузчик хранится строкой, поэтому порядок значений ни на что не влияет; он же задаёт порядок в списках выбора
public enum LoaderType { Vanilla, Fabric, Quilt, Forge, NeoForge }
=======
public enum LoaderType { Vanilla, Fabric, Forge, NeoForge }
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047

public class Instance : INotifyPropertyChanged
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Новый инстанс";
    public string McVersion { get; set; } = "";
    public LoaderType Loader { get; set; } = LoaderType.Vanilla;
    public string LoaderVersion { get; set; } = "";
    public string InstalledVersionId { get; set; } = "";   // id профиля загрузчика в versions/
    public string JavaPath { get; set; } = "";
    public int MaxRamMb { get; set; }                       // 0 = глобальная настройка
    public string JvmArgs { get; set; } = "";
    public string GraphicsBackend { get; set; } = "";       // "" — не вмешиваться, "opengl" или "vulkan" (26.2+)
    public DateTime? LastPlayed { get; set; }
    public long PlayTimeSeconds { get; set; }               // суммарное время в игре
    public int LaunchCount { get; set; }

    [JsonIgnore] public string GameDir => Path.Combine(AppPaths.Instances, Id);
    [JsonIgnore] public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
    [JsonIgnore] public string Summary => $"{McVersion} · {Loader}" +
        (Loader != LoaderType.Vanilla && LoaderVersion != "" ? " " + LoaderVersion : "");

    [JsonIgnore] public string StatsLine => LaunchCount == 0
        ? "Ещё не запускался"
        : $"{Fmt.Duration(PlayTimeSeconds)} в игре · {LaunchCount} {Fmt.Plural(LaunchCount, "запуск", "запуска", "запусков")} · {(LastPlayed is { } d ? Fmt.Ago(d) : "—")}";

    public event PropertyChangedEventHandler? PropertyChanged;
    public void Touch() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

public class InstanceFile { public List<Instance> Items { get; set; } = new(); }

public class InstanceStore
{
    readonly InstanceFile _file = JsonStore.Load<InstanceFile>(AppPaths.InstancesFile);
    public List<Instance> Items => _file.Items;
    public void Add(Instance i) { _file.Items.Add(i); Directory.CreateDirectory(i.GameDir); Save(); }
    public void Save() => JsonStore.Save(AppPaths.InstancesFile, _file);

    public void Remove(Instance i, bool deleteFiles)
    {
        _file.Items.Remove(i);
        Save();
        if (deleteFiles)
        {
            try { if (Directory.Exists(i.GameDir)) Directory.Delete(i.GameDir, true); }
            catch (Exception e) { Log.Error("Не удалось удалить папку инстанса", e); }
        }
    }
}
