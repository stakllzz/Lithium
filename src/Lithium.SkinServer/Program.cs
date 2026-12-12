using Lithium.Core.Skins;

// Общий сервер скинов Lithium. Пример:
//   LithiumSkinServer --listen "http://*:8080/" --public https://skins.example.com --data ./skins-data
// За обратным прокси с HTTPS (nginx, Caddy) слушайте http://127.0.0.1:8080/, а в --public укажите внешний адрес.

static string? Opt(string[] a, string name)
{
    int i = Array.IndexOf(a, name);
    return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
}

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("Использование: LithiumSkinServer [--listen URL] [--public URL] [--data ПАПКА] [--max-profiles N]");
    Console.WriteLine("  --listen        где слушать (по умолчанию http://127.0.0.1:8080/)");
    Console.WriteLine("  --public        адрес, по которому сервер виден игрокам (обязателен, если --listen содержит * или +)");
    Console.WriteLine("  --data          папка с профилями и текстурами (по умолчанию ./skins-data)");
    Console.WriteLine("  --max-profiles  предел числа ников (по умолчанию 5000)");
    return 0;
}

var listen = Opt(args, "--listen") ?? "http://127.0.0.1:8080/";
var pub = Opt(args, "--public");
var data = Opt(args, "--data") ?? "skins-data";
var max = int.TryParse(Opt(args, "--max-profiles"), out var m) && m > 0 ? m : 5000;

if (pub == null)
{
    if (listen.Contains('*') || listen.Contains('+')) { Console.Error.WriteLine("Укажите --public: внешний адрес сервера."); return 1; }
    pub = listen;
}

var dir = new FileSkinDirectory(data, max);
var key = SkinServer.LoadOrCreateKey(Path.Combine(data, "server-key.pem"));
using var server = new SkinServer(dir, key, listen, pub) { Log = s => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {s}") };
server.Upload = dir.Upload;
server.CapeUpload = dir.UploadCape;
server.CapeDelete = dir.DeleteCape;
server.Start();
Console.WriteLine($"Данные: {Path.GetFullPath(data)}");
Console.WriteLine("Остановка — Ctrl+C. Адрес для лаунчера (Скины → Общий сервер): " + pub.TrimEnd('/'));

using var stop = new ManualResetEventSlim();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };
stop.Wait();
return 0;
