namespace Lithium.Core.Infra;

public static class Log
{
    static readonly object Gate = new();
    static string? _file;
    public static event Action<string>? Line;

    public static void Init()
    {
        Directory.CreateDirectory(AppPaths.Logs);
        _file = Path.Combine(AppPaths.Logs, $"launcher-{DateTime.Now:yyyy-MM-dd}.log");
        Info($"=== Lithium Launcher запущен ({RuntimeInformation.OSDescription}) ===");
    }

    public static void Info(string m) => Write("INFO", m);
    public static void Warn(string m) => Write("WARN", m);
    public static void Error(string m, Exception? e = null) => Write("ERROR", e == null ? m : $"{m}\n{e}");

    static void Write(string level, string m)
    {
        var s = $"[{DateTime.Now:HH:mm:ss}] [{level}] {m}";
        lock (Gate)
        {
            try { if (_file != null) File.AppendAllText(_file, s + Environment.NewLine); } catch { /* лог не должен ронять лаунчер */ }
        }
        Line?.Invoke(s);
    }
}
