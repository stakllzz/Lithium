using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Lithium.Launcher.ViewModels;

public partial class MainViewModel
{
    public ObservableCollection<InstanceStatRow> StatRows { get; } = new();

    [ObservableProperty] private string statsTotalTime = "—";
    [ObservableProperty] private string statsLaunches = "0";
    [ObservableProperty] private string statsFavorite = "—";
    [ObservableProperty] private string statsLast = "—";
    [ObservableProperty] private bool statsEmpty = true;

    void RefreshStats()
    {
        var items = Instances.ToList();
        long total = items.Sum(i => i.PlayTimeSeconds);
        int launches = items.Sum(i => i.LaunchCount);
        long max = items.Count == 0 ? 0 : items.Max(i => i.PlayTimeSeconds);

        StatRows.Clear();
        foreach (var i in items.OrderByDescending(i => i.PlayTimeSeconds).ThenByDescending(i => i.LastPlayed))
            StatRows.Add(new InstanceStatRow(i, max > 0 ? i.PlayTimeSeconds * 100.0 / max : 0));

        StatsEmpty = items.Count == 0;
        StatsTotalTime = total > 0 ? Fmt.Duration(total) : "—";
        StatsLaunches = launches.ToString();

        var favorite = items.OrderByDescending(i => i.PlayTimeSeconds).FirstOrDefault();
        StatsFavorite = favorite is { PlayTimeSeconds: > 0 } ? favorite.Name : "—";

        var last = items.Where(i => i.LastPlayed != null).OrderByDescending(i => i.LastPlayed).FirstOrDefault();
        StatsLast = last?.LastPlayed is { } d ? Fmt.Ago(d) : "—";
    }
}
