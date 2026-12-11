namespace Lithium.Core.Infra;

public static class JsonStore
{
    public static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Opts) ?? new T();
        }
        catch (Exception e) { Log.Error($"Не удалось прочитать {path}", e); }
        return new T();
    }

    static readonly object SaveLock = new();

    /// <summary>
    /// Атомарно записывает JSON (через временный файл). С <paramref name="restrictAccess"/> на Linux и macOS
    /// файл создаётся сразу с правами 0600, чтобы секреты ни на миг не были доступны другим пользователям.
    /// </summary>
    public static void Save<T>(string path, T value, bool restrictAccess = false)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            var json = JsonSerializer.Serialize(value, Opts);
            lock (SaveLock)
            {
                if (restrictAccess && !OperatingSystem.IsWindows())
                {
                    File.Delete(tmp); // права действуют только на новый файл
                    var opts = new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                        UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                    };
                    using (var fs = new FileStream(tmp, opts))
                    using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
                        w.Write(json);
                }
                else File.WriteAllText(tmp, json);
                File.Move(tmp, path, true);
            }
        }
        catch (Exception e) { Log.Error($"Не удалось сохранить {path}", e); throw; }
    }
}
