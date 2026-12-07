namespace Lithium.Core.Servers;

public class ServerEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
}

public class ServerFile { public List<ServerEntry> Items { get; set; } = new(); }

public class ServerStore
{
    readonly ServerFile _file = JsonStore.Load<ServerFile>(AppPaths.ServersFile);
    public List<ServerEntry> Items => _file.Items;
    public void Save() => JsonStore.Save(AppPaths.ServersFile, _file);
}

public static class ServerAddress
{
    /// <summary>«host», «host:port» или «[ipv6]:port». Порт по умолчанию — 25565.</summary>
    public static (string Host, int Port) Parse(string? address)
    {
        var s = (address ?? "").Trim();
        if (s.StartsWith('['))
        {
            var end = s.IndexOf(']');
            if (end > 0)
            {
                var host6 = s[1..end];
                var rest = s[(end + 1)..];
                int p6 = 25565;
                if (rest.StartsWith(':') && int.TryParse(rest[1..], out var pp) && pp is > 0 and <= 65535) p6 = pp;
                return (host6, p6);
            }
        }
        var idx = s.LastIndexOf(':');
        if (idx > 0 && s.IndexOf(':') == idx && int.TryParse(s[(idx + 1)..], out var port) && port is > 0 and <= 65535)
            return (s[..idx], port);
        return (s, 25565);
    }
}
