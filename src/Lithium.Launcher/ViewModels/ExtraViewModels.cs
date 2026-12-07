using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Lithium.Launcher.ViewModels;

/// <summary>Карточка сервера в списке: адрес, состояние, онлайн, пинг, иконка.</summary>
public partial class ServerCardVm : ObservableObject
{
    public ServerEntry Entry { get; }
    public string Name => Entry.Name;
    public string Address => Entry.Address;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsChecking)), NotifyPropertyChangedFor(nameof(IsOnline)), NotifyPropertyChangedFor(nameof(IsOffline))]
    private int state;   // 0 — проверка, 1 — онлайн, 2 — недоступен

    [ObservableProperty] private string motd = "Проверка…";
    [ObservableProperty] private string playersText = "";
    [ObservableProperty] private string pingText = "";
    [ObservableProperty] private string versionText = "";
    [ObservableProperty] private Bitmap? icon;

    public bool IsChecking => State == 0;
    public bool IsOnline => State == 1;
    public bool IsOffline => State == 2;

    public IAsyncRelayCommand PlayCommand { get; }
    public IRelayCommand RemoveCommand { get; }

    public ServerCardVm(ServerEntry entry, Func<ServerCardVm, Task> play, Action<ServerCardVm> remove)
    {
        Entry = entry;
        PlayCommand = new AsyncRelayCommand(() => play(this));
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public async Task Refresh()
    {
        State = 0;
        Motd = "Проверка…";
        var r = await ServerPinger.Ping(Entry.Address);
        if (r.Online)
        {
            State = 1;
            Motd = r.Motd;
            PlayersText = $"{r.Players} / {r.MaxPlayers}";
            PingText = $"{r.LatencyMs} мс";
            VersionText = r.Version;
            Icon = Decode(r.Favicon) ?? Icon;
        }
        else
        {
            State = 2;
            Motd = r.Error ?? "Нет ответа";
            PlayersText = "";
            PingText = "";
            VersionText = "";
        }
    }

    static Bitmap? Decode(string? data)
    {
        if (string.IsNullOrEmpty(data)) return null;
        try
        {
            var comma = data.IndexOf(',');
            var b64 = comma >= 0 ? data[(comma + 1)..] : data;
            using var ms = new MemoryStream(Convert.FromBase64String(b64));
            return new Bitmap(ms);
        }
        catch { return null; }
    }
}

/// <summary>Строка страницы «Статистика».</summary>
public class InstanceStatRow
{
    public string Name { get; }
    public string Initial { get; }
    public string Detail { get; }
    public double Percent { get; }

    public InstanceStatRow(Instance i, double percent)
    {
        Name = i.Name;
        Initial = i.Initial;
        Percent = percent;
        Detail = i.LaunchCount == 0
            ? $"{i.Summary} · ещё не запускался"
            : $"{Fmt.Duration(i.PlayTimeSeconds)} · {i.LaunchCount} {Fmt.Plural(i.LaunchCount, "запуск", "запуска", "запусков")} · {(i.LastPlayed is { } d ? Fmt.Ago(d) : "—")}";
    }
}

/// <summary>Цвет-пресет на странице настроек.</summary>
public partial class AccentOption : ObservableObject
{
    public string Name { get; }
    public string Hex { get; }
    public IBrush Brush { get; }
    [ObservableProperty] private bool isSelected;
    public IRelayCommand ApplyCommand { get; }

    public AccentOption(string name, string hex, Action<string> apply)
    {
        Name = name;
        Hex = hex;
        Brush = AccentTheme.TryParse(hex, out var c) ? new SolidColorBrush(c) : Brushes.Gray;
        ApplyCommand = new RelayCommand(() => apply(Hex));
    }
}

/// <summary>Шрифт в списке выбора: сам рисует пример своим начертанием.</summary>
public partial class FontOption : ObservableObject
{
    public string Key { get; }
    public string Name { get; }
    public string Description { get; }
    public FontFamily Family { get; }
    [ObservableProperty] private bool isSelected;
    public IRelayCommand ApplyCommand { get; }

    public FontOption(FontChoice choice, Action<string> apply)
    {
        Key = choice.Key;
        Name = choice.Name;
        Description = choice.Description;
        Family = FontTheme.Build(choice);
        ApplyCommand = new RelayCommand(() => apply(Key));
    }
}
