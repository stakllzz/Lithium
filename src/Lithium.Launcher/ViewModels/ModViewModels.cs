using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

public record ModSortOption(string Key, string Label);

/// <summary>Загрузка и кэш иконок модов (не более 4 запросов одновременно).</summary>
public static class IconLoader
{
    const int MaxCached = 250;   // дальше самые старые иконки выбрасываются (при повторном показе загрузятся снова)
    static readonly Dictionary<string, Bitmap?> Cache = new();
    static readonly Queue<string> Order = new();

    static void Put(string url, Bitmap? bmp)
    {
        if (!Cache.ContainsKey(url)) Order.Enqueue(url);
        Cache[url] = bmp;
        while (Order.Count > MaxCached && Order.TryDequeue(out var old)) Cache.Remove(old);
    }
    static readonly SemaphoreSlim Gate = new(4);

    public static async Task<Bitmap?> Load(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (Cache.TryGetValue(url, out var cached)) return cached;
        await Gate.WaitAsync();
        try
        {
            if (Cache.TryGetValue(url, out cached)) return cached;
            var bytes = await Http.Client.GetByteArrayAsync(url);
            using var ms = new MemoryStream(bytes);
            var bmp = Bitmap.DecodeToWidth(ms, 112);
            Put(url, bmp);
            return bmp;
        }
        catch { Put(url, null); return null; }   // svg и битые иконки — остаётся плитка с буквой
        finally { Gate.Release(); }
    }
}

public partial class ModCardVm : ObservableObject
{
    public ModEntry Entry { get; }
    public string Title => Entry.Title;
    public string Source => Entry.Source;
    public string Description => Entry.Description;
    public string Meta => Entry.Meta;
    /// <summary>Похоже на X-ray текстурпак (нечестное преимущество) — перед установкой нужно предупредить.</summary>
    public bool IsXray => ContentGuard.IsXray(Entry);
    public string Initial => Entry.Title.Length > 0 ? Entry.Title[..1].ToUpperInvariant() : "?";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanInstall)), NotifyPropertyChangedFor(nameof(ButtonText))] private bool installed;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanInstall)), NotifyPropertyChangedFor(nameof(ButtonText))] private bool installing;
    [ObservableProperty] private Bitmap? icon;

    public bool CanInstall => !Installed && !Installing;
    public string ButtonText => Installed ? "✓  Установлен" : Installing ? "Установка…" : "Установить";
    public IAsyncRelayCommand InstallCommand { get; }

    public ModCardVm(ModEntry e, Func<ModCardVm, Task> install)
    {
        Entry = e;
        InstallCommand = new AsyncRelayCommand(() => install(this));
        _ = LoadIcon();
    }

    async Task LoadIcon() => Icon = await IconLoader.Load(Entry.IconUrl);
}

public partial class InstalledModVm : ObservableObject
{
    public InstalledMod Mod { get; }
    public string Title => Mod.Title;
    public string FileName => Mod.FileName;
    public string Initial => Mod.Title.Length > 0 ? Mod.Title[..1].ToUpperInvariant() : "?";
    public string SourceText => Mod.Source == "local" ? "локальный файл" : Mod.Source;
    public bool HasUpdate => Mod.HasUpdate;
    public string StatusText => Mod.Disabled ? "Выключен" : Mod.HasUpdate ? "Есть обновление" : Mod.Source == "local" ? "Вручную" : "Актуален";
    public string ToggleText => Mod.Disabled ? "Включить" : "Выключить";
    public double CardOpacity => Mod.Disabled ? 0.55 : 1;

    public IAsyncRelayCommand UpdateCommand { get; }
    public IRelayCommand ToggleCommand { get; }
    public IRelayCommand RemoveCommand { get; }

    public InstalledModVm(InstalledMod m, Func<InstalledModVm, Task> update, Action<InstalledModVm> toggle, Action<InstalledModVm> remove)
    {
        Mod = m;
        UpdateCommand = new AsyncRelayCommand(() => update(this));
        ToggleCommand = new RelayCommand(() => toggle(this));
        RemoveCommand = new RelayCommand(() => remove(this));
    }
}
