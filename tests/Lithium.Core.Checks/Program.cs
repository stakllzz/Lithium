using Lithium.Core;
using Lithium.Core.Auth;
using Lithium.Core.Infra;
using Lithium.Core.Modding;
using Lithium.Core.Profiles;
using Lithium.Core.Achievements;
using Lithium.Core.Effects;
using Lithium.Core.Backups;
using Lithium.Core.Configs;
using Lithium.Core.Updates;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

// Тесты работают в изолированной папке данных
var data = Path.Combine(Path.GetTempPath(), "lithium-test-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(data);
Environment.SetEnvironmentVariable("XDG_DATA_HOME", data);
Environment.SetEnvironmentVariable("HOME", data);

int pass = 0, fail = 0;
void Check(bool ok, string what, string? extra = null)
{
    if (ok) { pass++; Console.WriteLine("  ok   " + what); }
    else { fail++; Console.WriteLine("  FAIL " + what + (extra != null ? "  → " + extra : "")); }
}
void Title(string t) => Console.WriteLine("\n== " + t);

string Zip(string name, params (string Name, string Text)[] entries)
{
    var path = Path.Combine(data, name);
    using var fs = File.Create(path);
    using var z = new ZipArchive(fs, ZipArchiveMode.Create);
    foreach (var (n, t) in entries)
    {
        var e = z.CreateEntry(n);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(t);
    }
    return path;
}

// ---------- локальный сервер, имитирующий CurseForge и Modrinth ----------
var listener = new HttpListener();
int port = 18700 + Random.Shared.Next(200);
listener.Prefixes.Add($"http://127.0.0.1:{port}/");
listener.Start();
var seen = new List<string>();
string cfFilesJson = "{\"data\":[]}", cfModsJson = "{\"data\":[]}", ghJson = "{}";
_ = Task.Run(async () =>
{
    while (listener.IsListening)
    {
        HttpListenerContext c;
        try { c = await listener.GetContextAsync(); } catch { break; }
        var url = c.Request.Url!.PathAndQuery;
        lock (seen) seen.Add(url);
        string body = "{}"; int code = 200;
        if (url.StartsWith("/cf/mods/files")) { if (c.Request.Headers["x-api-key"] != "KEY") { code = 403; body = "forbidden"; } else body = cfFilesJson; }
        else if (url.StartsWith("/gh/")) { if (url.Contains("/none/")) { code = 404; body = "{}"; } else if (url.Contains("/boom/")) { code = 500; body = "oops"; } else body = ghJson; }
        else if (url.StartsWith("/cf/mods/search")) body = "{\"data\":[]}";
        else if (url.StartsWith("/cf/mods")) body = cfModsJson;
        else if (url.StartsWith("/mr/search")) body = "{\"hits\":[]}";
        else if (url.StartsWith("/mr/project")) body = "[]";
        var bytes = Encoding.UTF8.GetBytes(body);
        c.Response.StatusCode = code; c.Response.ContentType = "application/json";
        await c.Response.OutputStream.WriteAsync(bytes); c.Response.Close();
    }
});
string Api(string p) => $"http://127.0.0.1:{port}{p}";

var store = new InstanceStore();
string? key = "KEY";
var svc = new ModpackService(store, () => key ?? "", Api("/cf"));
var ct = CancellationToken.None;

// ---------- Prism / MultiMC ----------
Title("Prism: Fabric, файлы в корне архива");
{
    var zip = Zip("p1.zip",
        ("mmc-pack.json", "{\"formatVersion\":1,\"components\":[{\"uid\":\"net.minecraft\",\"version\":\"1.20.1\"},{\"uid\":\"net.fabricmc.intermediary\",\"version\":\"1.20.1\"},{\"uid\":\"net.fabricmc.fabric-loader\",\"version\":\"0.15.7\"}]}"),
        ("instance.cfg", "InstanceType=OneSix\nname=My Prism Pack\nOverrideMemory=true\nMaxMemAlloc=6144\n"),
        (".minecraft/mods/a.jar", "JAR"), (".minecraft/config/x.toml", "x=1"), (".minecraft/logs/latest.log", "log"),
        (".minecraft/crash-reports/c.txt", "crash"), (".minecraft/options.txt", "o"));
    var r = await svc.Import(zip, null, ct);
    var i = r.Instance;
    Check(r.Format == "Prism / MultiMC", "формат определён как Prism", r.Format);
    Check(i.Name == "My Prism Pack", "название из instance.cfg", i.Name);
    Check(i.McVersion == "1.20.1" && i.Loader == LoaderType.Fabric && i.LoaderVersion == "0.15.7", "версия и загрузчик Fabric", i.Summary);
    Check(i.MaxRamMb == 6144, "память из instance.cfg", i.MaxRamMb.ToString());
    Check(File.Exists(Path.Combine(i.GameDir, "mods/a.jar")) && File.Exists(Path.Combine(i.GameDir, "config/x.toml")) && File.Exists(Path.Combine(i.GameDir, "options.txt")), "моды и настройки извлечены");
    Check(!Directory.Exists(Path.Combine(i.GameDir, "logs")) && !Directory.Exists(Path.Combine(i.GameDir, "crash-reports")), "logs и crash-reports пропущены");
    Check(store.Items.Contains(i), "инстанс добавлен в список");
}
Title("Prism: Forge, архив с папкой верхнего уровня и minecraft/ без точки");
{
    var zip = Zip("p2.zip",
        ("Pack/mmc-pack.json", "{\"components\":[{\"uid\":\"net.minecraft\",\"version\":\"1.20.1\"},{\"uid\":\"net.minecraftforge\",\"version\":\"47.1.0\"}]}"),
        ("Pack/instance.cfg", "name=Forge Pack"), ("Pack/minecraft/mods/m.jar", "J"), ("Pack/minecraft/saves/w/level.dat", "L"));
    var i = (await svc.Import(zip, null, ct)).Instance;
    Check(i.Loader == LoaderType.Forge && i.LoaderVersion == "1.20.1-47.1.0", "Forge → «1.20.1-47.1.0»", i.Summary);
    Check(File.Exists(Path.Combine(i.GameDir, "mods/m.jar")) && File.Exists(Path.Combine(i.GameDir, "saves/w/level.dat")), "файлы из minecraft/ извлечены");
}
Title("Prism: Quilt и NeoForge");
{
    var q = (await svc.Import(Zip("p3.zip", ("mmc-pack.json", "{\"components\":[{\"uid\":\"net.minecraft\",\"version\":\"1.21.1\"},{\"uid\":\"org.quiltmc.quilt-loader\",\"version\":\"0.26.0\"}]}"), (".minecraft/mods/q.jar", "J")), null, ct)).Instance;
    Check(q.Loader == LoaderType.Quilt && q.LoaderVersion == "0.26.0" && q.Name == "p3", "Quilt 0.26.0, имя по файлу", q.Summary + " / " + q.Name);
    var n = (await svc.Import(Zip("p4.zip", ("mmc-pack.json", "{\"components\":[{\"uid\":\"net.minecraft\",\"version\":\"1.21.1\"},{\"uid\":\"net.neoforged\",\"version\":\"21.1.77\"}]}"), (".minecraft/a.txt", "a")), null, ct)).Instance;
    Check(n.Loader == LoaderType.NeoForge && n.LoaderVersion == "21.1.77", "NeoForge 21.1.77", n.Summary);
}
Title("Prism: защита от выхода за пределы папки (zip-slip)");
{
    int before = store.Items.Count;
    var zip = Zip("slip.zip", ("mmc-pack.json", "{\"components\":[{\"uid\":\"net.minecraft\",\"version\":\"1.20.1\"}]}"), (".minecraft/../../evil.txt", "x"));
    try { await svc.Import(zip, null, ct); Check(false, "должно быть исключение"); }
    catch (InvalidDataException e) { Check(true, "отклонено: " + e.Message); }
    Check(store.Items.Count == before, "инстанс не остался после ошибки");
    Check(!File.Exists(Path.Combine(data, "evil.txt")) && !File.Exists(Path.Combine(Path.GetDirectoryName(data)!, "evil.txt")), "файл за пределы не записан");
}

// ---------- CurseForge ----------
Title("CurseForge: загрузчики и overrides (без файлов, API не нужен)");
async Task<Instance> Cf(string name, string loadersJson, string mc = "1.20.1", string overrides = "overrides")
{
    var man = $"{{\"minecraft\":{{\"version\":\"{mc}\",\"modLoaders\":{loadersJson}}},\"manifestType\":\"minecraftModpack\",\"name\":\"{name}\",\"files\":[],\"overrides\":\"{overrides}\"}}";
    return (await svc.Import(Zip(name + ".zip", ("manifest.json", man), (overrides + "/config/c.cfg", "1"), (overrides + "/mods/local.jar", "J")), null, ct)).Instance;
}
{
    var f = await Cf("cf-forge", "[{\"id\":\"forge-47.1.0\",\"primary\":true}]");
    Check(f.Loader == LoaderType.Forge && f.LoaderVersion == "1.20.1-47.1.0", "forge-47.1.0 → «1.20.1-47.1.0»", f.Summary);
    Check(File.Exists(Path.Combine(f.GameDir, "config/c.cfg")) && File.Exists(Path.Combine(f.GameDir, "mods/local.jar")), "overrides извлечены");
    var fa = await Cf("cf-fabric", "[{\"id\":\"fabric-0.15.7\",\"primary\":true}]");
    Check(fa.Loader == LoaderType.Fabric && fa.LoaderVersion == "0.15.7", "fabric-0.15.7", fa.Summary);
    var qu = await Cf("cf-quilt", "[{\"id\":\"quilt-0.26.0\",\"primary\":true}]", "1.21.1");
    Check(qu.Loader == LoaderType.Quilt && qu.LoaderVersion == "0.26.0", "quilt-0.26.0", qu.Summary);
    var ne = await Cf("cf-neo", "[{\"id\":\"neoforge-21.1.77\",\"primary\":true}]", "1.21.1");
    Check(ne.Loader == LoaderType.NeoForge && ne.LoaderVersion == "21.1.77", "neoforge-21.1.77", ne.Summary);
    var va = await Cf("cf-vanilla", "[]");
    Check(va.Loader == LoaderType.Vanilla, "нет загрузчиков → Vanilla", va.Summary);
    var pr = await Cf("cf-primary", "[{\"id\":\"forge-47.1.0\",\"primary\":false},{\"id\":\"fabric-0.15.7\",\"primary\":true}]");
    Check(pr.Loader == LoaderType.Fabric, "выбирается primary-загрузчик", pr.Summary);
    var cu = await Cf("cf-custom", "[{\"id\":\"fabric-0.15.7\",\"primary\":true}]", overrides: "my-overrides");
    Check(File.Exists(Path.Combine(cu.GameDir, "config/c.cfg")), "нестандартное имя папки overrides");
    try { await Cf("cf-lite", "[{\"id\":\"liteloader-1.0\",\"primary\":true}]"); Check(false, "неизвестный загрузчик должен отклоняться"); }
    catch (NotSupportedException e) { Check(true, "неизвестный загрузчик отклонён: " + e.Message); }
}
Title("CurseForge: ключ и ответы API");
string CfManifest(string name, string files) =>
    $"{{\"minecraft\":{{\"version\":\"1.20.1\",\"modLoaders\":[{{\"id\":\"fabric-0.15.7\",\"primary\":true}}]}},\"name\":\"{name}\",\"files\":{files},\"overrides\":\"overrides\"}}";
{
    int before = store.Items.Count;
    key = "";
    try { await svc.Import(Zip("nokey.zip", ("manifest.json", CfManifest("NoKey", "[{\"projectID\":1,\"fileID\":101,\"required\":true}]"))), null, ct); Check(false, "без ключа должно быть исключение"); }
    catch (InvalidOperationException e) { Check(e.Message.Contains("ключ CurseForge API"), "без ключа — понятная ошибка"); }
    Check(store.Items.Count == before, "без ключа инстанс не создаётся");

    key = "WRONG";
    try { await svc.Import(Zip("badkey.zip", ("manifest.json", CfManifest("BadKey", "[{\"projectID\":1,\"fileID\":101,\"required\":true}]"))), null, ct); Check(false, "неверный ключ"); }
    catch (InvalidOperationException e) { Check(e.Message.Contains("отклонил"), "403 → «ключ отклонён»", e.Message); }
    Check(store.Items.Count == before, "при неверном ключе инстанс не создаётся");
    key = "KEY";
}
{
    cfFilesJson = "{\"data\":[" +
        "{\"id\":101,\"fileName\":\"restricted.jar\",\"downloadUrl\":null,\"hashes\":[]}," +
        "{\"id\":104,\"fileName\":\"evil.jar\",\"downloadUrl\":\"https://evil.example.com/evil.jar\",\"hashes\":[]}," +
        "{\"id\":102,\"fileName\":\"good.jar\",\"downloadUrl\":\"https://edge.forgecdn.net/files/1/2/good.jar\",\"hashes\":[{\"algo\":1,\"value\":\"abc\"}]}]}";
    cfModsJson = "{\"data\":[{\"id\":1,\"name\":\"Restricted Mod\",\"classId\":6,\"links\":{\"websiteUrl\":\"https://www.curseforge.com/minecraft/mc-mods/restricted\"}}," +
                 "{\"id\":4,\"name\":\"Evil Mod\",\"classId\":6},{\"id\":2,\"name\":\"Good Mod\",\"classId\":6}]}";
    var files = "[{\"projectID\":1,\"fileID\":101,\"required\":true},{\"projectID\":3,\"fileID\":103,\"required\":true},{\"projectID\":4,\"fileID\":104,\"required\":true}]";
    var r = await svc.Import(Zip("skipped.zip", ("manifest.json", CfManifest("Skipped", files)), ("overrides/config/s.cfg", "1")), null, ct);
    Check(r.Format == "CurseForge", "формат CurseForge");
    Check(r.Skipped.Count == 3, "3 файла пропущено (запрет, не найден, чужой адрес)", r.Skipped.Count.ToString());
    Check(r.Skipped.Any(s => s.Contains("Restricted Mod") && s.Contains("запретил") && s.Contains("restricted/files/101")), "запрет автора: имя и ссылка на страницу файла");
    Check(r.Skipped.Any(s => s.Contains("103") && s.Contains("не найден")), "несуществующий файл отмечен");
    Check(r.Skipped.Any(s => s.Contains("Evil Mod") && s.Contains("недоверенный")), "адрес вне CurseForge не скачивается");
    var list = Path.Combine(r.Instance.GameDir, "lithium-manual-downloads.txt");
    Check(File.Exists(list) && File.ReadAllLines(list).Length >= 5, "список для ручной загрузки записан в папку игры");
    Check(File.Exists(Path.Combine(r.Instance.GameDir, "config/s.cfg")), "overrides всё равно извлечены");

    // файл с доверенного CDN: загрузки нет (нет сети) → откат без остатков
    int before = store.Items.Count;
    var sw = System.Diagnostics.Stopwatch.StartNew();
    try { await svc.Import(Zip("dl.zip", ("manifest.json", CfManifest("DL", "[{\"projectID\":2,\"fileID\":102,\"required\":true}]"))), null, ct); Check(false, "загрузка без сети должна падать"); }
    catch (Exception e) { Check(e is IOException or HttpRequestException, "ошибка загрузки передана наверх: " + e.GetType().Name); }
    Check(store.Items.Count == before, "после неудачной загрузки инстанс удалён");
    Console.WriteLine($"       (откат занял {sw.Elapsed.TotalSeconds:0.0} c)");
}

// ---------- Modrinth (.mrpack) с Quilt ----------
Title("Modrinth .mrpack: Quilt, экспорт и повторный импорт");
{
    var idx = "{\"formatVersion\":1,\"game\":\"minecraft\",\"name\":\"QPack\",\"files\":[],\"dependencies\":{\"minecraft\":\"1.21.1\",\"quilt-loader\":\"0.26.0\"}}";
    var r = await svc.Import(Zip("q.mrpack", ("modrinth.index.json", idx), ("overrides/config/a.txt", "a"), ("client-overrides/config/b.txt", "b"), ("server-overrides/config/c.txt", "c")), null, ct);
    var i = r.Instance;
    Check(r.Format == "Modrinth" && i.Loader == LoaderType.Quilt && i.LoaderVersion == "0.26.0", "quilt-loader читается из .mrpack", i.Summary);
    Check(File.Exists(Path.Combine(i.GameDir, "config/a.txt")) && File.Exists(Path.Combine(i.GameDir, "config/b.txt")) && !File.Exists(Path.Combine(i.GameDir, "config/c.txt")), "overrides и client-overrides есть, server-overrides нет");

    var dest = Path.Combine(data, "out.mrpack");
    var res = await svc.Export(i, dest, null, ct);
    using var z = ZipFile.OpenRead(dest);
    var written = JsonNode.Parse(new StreamReader(z.GetEntry("modrinth.index.json")!.Open()).ReadToEnd())!;
    Check(written["dependencies"]!["quilt-loader"]?.GetValue<string>() == "0.26.0", "экспорт пишет quilt-loader");
    var again = (await svc.Import(dest, null, ct)).Instance;
    Check(again.Loader == LoaderType.Quilt && again.LoaderVersion == "0.26.0", "экспорт → импорт сохраняет Quilt", again.Summary);
}

// ---------- ошибки формата ----------
Title("Неподдерживаемые и повреждённые файлы");
{
    try { await svc.Import(Zip("unknown.zip", ("readme.txt", "hi")), null, ct); Check(false, "неизвестный формат"); }
    catch (InvalidDataException e) { Check(e.Message.Contains("Не удалось определить формат"), "неизвестный zip → подсказка о поддерживаемых форматах"); }
    var notZip = Path.Combine(data, "bad.zip"); File.WriteAllText(notZip, "это не архив");
    try { await svc.Import(notZip, null, ct); Check(false, "не zip"); }
    catch (InvalidDataException e) { Check(e.Message.Contains("не zip"), "не архив → понятное сообщение", e.Message); }
}

// ---------- каталоги модов ----------
Title("Каталоги: Quilt ищет и среди модов Fabric");
{
    var mr = new ModrinthProvider(Api("/mr"));
    await mr.Search("sodium", "1.21.1", LoaderType.Quilt, 0, "downloads", ct);
    await mr.GetLatest("abc", "1.21.1", LoaderType.Quilt, ct);
    await mr.Search("sodium", "1.21.1", LoaderType.Forge, 0, "downloads", ct);
    var cf = new CurseForgeProvider(() => "KEY", Api("/cf"));
    await cf.Search("x", "1.21.1", LoaderType.Quilt, 0, "downloads", ct);
    List<string> s; lock (seen) s = seen.Select(Uri.UnescapeDataString).ToList();
    var search = s.First(u => u.StartsWith("/mr/search") && u.Contains("quilt"));
    Check(search.Contains("categories:quilt") && search.Contains("categories:fabric"), "поиск Modrinth для Quilt: категории quilt и fabric");
    var latest = s.First(u => u.StartsWith("/mr/project/abc/version"));
    Check(latest.Contains("loaders=[\"quilt\",\"fabric\"]"), "версии Modrinth для Quilt: loaders=[quilt, fabric]", latest);
    var forge = s.First(u => u.StartsWith("/mr/search") && u.Contains("forge"));
    Check(forge.Contains("categories:forge") && !forge.Contains("categories:fabric"), "для Forge поиск не изменился");
    Check(s.Any(u => u.StartsWith("/cf/mods/search") && u.Contains("modLoaderType=4")), "CurseForge: Quilt ищется как Fabric (modLoaderType=4)");
}
Title("Enum и хранение");
{
    Check(Enum.GetNames<LoaderType>().SequenceEqual(new[] { "Vanilla", "Fabric", "Quilt", "Forge", "NeoForge" }), "порядок загрузчиков для списков выбора");
    var json = System.Text.Json.JsonSerializer.Serialize(new Instance { Loader = LoaderType.Quilt }, JsonStore.Opts);
    Check(json.Contains("\"Quilt\""), "в instances.json загрузчик хранится строкой");
    var back = System.Text.Json.JsonSerializer.Deserialize<Instance>(json, JsonStore.Opts)!;
    Check(back.Loader == LoaderType.Quilt, "Quilt читается обратно");
}

// ---------- достижения ----------
Title("Достижения: список");
{
    var all = AchievementService.All;
    Check(all.Select(a => a.Id).Distinct().Count() == all.Count, "идентификаторы уникальны");
    Check(all.All(a => a.Target > 0 && a.Title.Length > 0 && a.Description.Length > 0), "у каждого есть название, описание и цель");
    Check(all.All(a => AchievementService.Groups.Contains(a.Group)), "каждое достижение относится к известной группе");
    var icons = new[] { "IconPlay", "IconServer", "IconVersions", "IconFolder", "IconMods", "IconPacks", "IconContent", "IconUser", "IconSkin", "IconSettings", "IconRefresh", "IconStar", "IconTrophy", "IconClock", "IconWarning" };
    Check(all.All(a => icons.Contains(a.Icon)), "все значки есть в ресурсах приложения", string.Join(",", all.Where(a => !icons.Contains(a.Icon)).Select(a => a.Icon)));
    Check(all.Single(a => a.Id == AchievementService.PlatinumId).Target == all.Count - 1, "«Платина» требует все остальные", all.Count.ToString());
    Console.WriteLine($"       (всего достижений: {all.Count})");
}
Title("Достижения: открытие и счётчики");
{
    var file = Path.Combine(data, "ach1.json");
    var svc2 = new AchievementService(file);
    var events = new List<string>();
    svc2.Unlocked += a => events.Add(a.Id);

    svc2.Mark("accounts");
    Check(svc2.IsUnlocked("profile") && events.SequenceEqual(new[] { "profile" }), "флаг открывает достижение и вызывает событие");
    svc2.Mark("accounts");
    Check(events.Count == 1, "повторное событие ничего не открывает заново");

    for (int n = 0; n < 9; n++) svc2.Add("modsInstalled");
    Check(svc2.IsUnlocked("mod-1") && !svc2.IsUnlocked("mod-10"), "1 мод открыл «Модник», 10-го ещё нет");
    Check(svc2.ProgressText(AchievementService.All.Single(a => a.Id == "mod-10")) == "9 / 10", "текст прогресса «9 / 10»", svc2.ProgressText(AchievementService.All.Single(a => a.Id == "mod-10")));
    svc2.Add("modsInstalled");
    Check(svc2.IsUnlocked("mod-10"), "10 модов открыли «Коллекционер»");

    svc2.Max("launches", 5); svc2.Max("launches", 3);
    Check(svc2.Get("launches") == 5, "Max не уменьшает счётчик");
    Check(svc2.IsUnlocked("first-launch") && !svc2.IsUnlocked("launches-10"), "5 запусков: первый есть, десятого нет");

    svc2.Max("playSeconds", 3 * 3600 + 5);
    Check(svc2.IsUnlocked("time-1h") && !svc2.IsUnlocked("time-10h"), "3 часа в игре: «Разогрев» есть, «Втянулся» нет");
    Check(svc2.ProgressText(AchievementService.All.Single(a => a.Id == "time-10h")).EndsWith("/ 10 ч"), "прогресс времени показан длительностью", svc2.ProgressText(AchievementService.All.Single(a => a.Id == "time-10h")));
    Check(svc2.ProgressText(AchievementService.All.Single(a => a.Id == "profile")) == "", "у одноразовых достижений прогресса нет");

    Check(svc2.UnlockedAt("profile") is { } t && (DateTime.Now - t).TotalMinutes < 1, "время открытия записано");
    var reload = new AchievementService(file);
    Check(reload.IsUnlocked("mod-10") && reload.Get("modsInstalled") == 10 && reload.Get("launches") == 5, "состояние сохраняется между запусками");
    Check(reload.Add("modsInstalled").Count == 0, "после перезагрузки открытое не открывается второй раз");
}
Title("Достижения: тихая синхронизация и «Платина»");
{
    var svc3 = new AchievementService(Path.Combine(data, "ach2.json"));
    int raised = 0;
    svc3.Unlocked += _ => raised++;
    int n = svc3.RunQuiet(() => { svc3.Max("accounts", 2); svc3.Max("launches", 12); svc3.Max("instances", 4); });
    Check(n == 4 && raised == 0, "история открывает достижения без уведомлений", $"открыто {n}, событий {raised}");
    Check(svc3.IsUnlocked("launches-10") && svc3.IsUnlocked("instances-3"), "порог «10 запусков» и «3 инстанса» учтены");
    svc3.Mark("setupDone");
    Check(raised == 1, "после тихого режима события снова приходят");

    // открываем всё, кроме платины: платина должна открыться сама
    foreach (var a in AchievementService.All.Where(a => a.Id != AchievementService.PlatinumId))
        svc3.Max(a.Counter, a.Target);
    Check(svc3.IsUnlocked(AchievementService.PlatinumId), "«Платина» открывается, когда открыто всё остальное");
    Check(svc3.UnlockedCount == AchievementService.All.Count, "открыто все достижения");
    Check(svc3.Get("launches") == 100, "счётчики остались на своих значениях");
}
Title("Достижения: битый файл не ломает лаунчер");
{
    var bad = Path.Combine(data, "ach3.json"); File.WriteAllText(bad, "{ это не json");
    var svc4 = new AchievementService(bad);
    Check(svc4.UnlockedCount == 0, "повреждённый файл → чистое состояние");
    svc4.Mark("accounts");
    Check(svc4.IsUnlocked("profile"), "и достижения снова работают");
    var ro = new AchievementService(Path.Combine(data, "no-such-dir", "deep", "a.json"));
    try { ro.Mark("accounts"); Check(ro.IsUnlocked("profile"), "недоступный путь не бросает исключение"); }
    catch (Exception e) { Check(false, "недоступный путь не должен бросать исключение", e.Message); }
}

// ---------- снег ----------
Title("Снег: число снежинок");
{
    Check(SnowField.CountFor(1200, 760, 0) == 0, "густота 0 — снега нет");
    Check(SnowField.CountFor(0, 700, 50) == 0 && SnowField.CountFor(800, 0, 50) == 0, "окно нулевого размера — снега нет");
    int lo = SnowField.CountFor(1200, 760, 10), mid = SnowField.CountFor(1200, 760, 40), hi = SnowField.CountFor(1200, 760, 100);
    Check(lo < mid && mid < hi, $"чем гуще, тем больше снежинок ({lo} < {mid} < {hi})");
    Check(hi <= 200, "даже при максимуме снежинок немного, чтобы не мешать", hi.ToString());
    Check(SnowField.CountFor(2600, 1500, 40) > SnowField.CountFor(1000, 700, 40), "в большом окне снега больше");
    Check(SnowField.CountFor(5000, 3000, 100) <= (int)Math.Round(110 * 1.6), "число ограничено сверху для огромных мониторов");
    Check(SnowField.CountFor(1200, 760, 500) == SnowField.CountFor(1200, 760, 100), "густота выше 100 приравнивается к 100");
}
Title("Снег: читаемость текста (размер, прозрачность, скорость)");
{
    var f = new SnowField(7);
    f.Configure(1200, 760, 100);
    float maxR = 0, maxA = 0, maxS = 0, minA = 1;
    for (int i = 0; i < f.Count; i++) { maxR = Math.Max(maxR, f[i].Radius); maxA = Math.Max(maxA, f[i].Alpha); minA = Math.Min(minA, f[i].Alpha); maxS = Math.Max(maxS, f[i].Speed); }
    Check(maxR <= 2.61f, $"снежинки мелкие: радиус не больше 2,6 px (максимум {maxR:0.00})");
    Check(maxA <= 0.5f + 1e-4 && minA >= 0.16f - 1e-4, $"прозрачность от 16 % до 50 % ({minA:0.00}…{maxA:0.00})");
    Check(maxS <= 40.01f, $"снег медленный: до 40 px/с ({maxS:0.0})");
    // дальних, едва заметных снежинок должно быть больше, чем ближних
    int far = Enumerable.Range(0, f.Count).Count(i => f[i].Radius < 1.75f);
    Check(far > f.Count / 2, $"большинство снежинок дальние и тусклые ({far} из {f.Count})");
}
Title("Снег: движение");
{
    var f = new SnowField(3);
    f.Configure(1000, 700, 60);
    bool ok = true, finite = true; int respawns = 0;
    var prevY = Enumerable.Range(0, f.Count).Select(i => f[i].Y).ToArray();
    for (int step = 0; step < 30 * 600; step++)   // десять минут по 30 кадров в секунду
    {
        f.Step(1 / 30.0);
        for (int i = 0; i < f.Count; i++)
        {
            var s = f[i];
            if (float.IsNaN(s.X) || float.IsNaN(s.Y) || float.IsInfinity(s.X) || float.IsInfinity(s.Y)) finite = false;
            if (s.X < -s.Radius - 1 || s.X > 1000 + s.Radius + 1 || s.Y < -s.Radius - 30 || s.Y > 700 + s.Radius + 1) ok = false;
            if (s.Y < prevY[i]) respawns++;
            prevY[i] = s.Y;
        }
    }
    Check(finite, "за 10 минут нет NaN и бесконечностей");
    Check(ok, "все снежинки всё время остаются в пределах окна");
    Check(respawns > f.Count * 5, $"долетевшие до низа снежинки появляются сверху снова (возвращений: {respawns})");

    var g = new SnowField(5); g.Configure(800, 600, 50);
    float y0 = g[0].Y; g.Step(0.05);
    Check(g[0].Y > y0 || g[0].Y < 0, "за шаг снежинка опускается вниз");
    var h = new SnowField(5); h.Configure(800, 600, 50); float hy = h[0].Y; h.Step(30);   // «пауза» в 30 с
    Check(Math.Abs(h[0].Y - hy) < 5 || h[0].Y < 0, "после долгой паузы снег не «прыгает» (шаг ограничен 0,1 с)", (h[0].Y - hy).ToString("0.0"));
}
Title("Снег: смена размера окна и густоты");
{
    var f = new SnowField(11);
    f.Configure(1600, 900, 80);
    int before = f.Count;
    f.Configure(500, 400, 80);
    bool inside = Enumerable.Range(0, f.Count).All(i => f[i].X <= 500 && f[i].Y <= 400);
    Check(f.Count < before && inside, "окно уменьшили: снежинок меньше, все внутри", $"{before} → {f.Count}");
    f.Configure(1600, 900, 80);
    Check(f.Count == before, "окно вернули: число снежинок тоже");
    f.Configure(1600, 900, 0);
    Check(f.Count == 0, "густота 0 убирает весь снег");
    try { f.Step(0.033); f.Configure(1600, 900, 30); f.Step(0.033); Check(f.Count > 0, "после нуля снег возвращается"); }
    catch (Exception e) { Check(false, "шаг при нуле снежинок не должен падать", e.Message); }
    var kept = new SnowField(2); kept.Configure(1000, 700, 40); var x0 = kept[0].X; kept.Configure(1000, 700, 70);
    Check(Math.Abs(kept[0].X - x0) < 1e-6, "при росте густоты прежние снежинки остаются на местах");
}

// ---------- обновления ----------
Title("Обновления: номера версий");
{
    bool P(string t, string expect) { var ok = UpdateService.TryParseVersion(t, out var v); return ok && v.ToString(3) == expect; }
    Check(P("v1.2.3", "1.2.3") && P("1.2", "1.2.0") && P("V2", "2.0.0") && P("1.2.3-beta.1", "1.2.3") && P("1.4.0+build5", "1.4.0"), "v1.2.3, 1.2, V2, 1.2.3-beta.1, 1.4.0+build5 разбираются");
    Check(!UpdateService.TryParseVersion("release-5", out _) && !UpdateService.TryParseVersion("1.x", out _) && !UpdateService.TryParseVersion("", out _) && !UpdateService.TryParseVersion(null, out _), "мусор и пустое значение отклоняются");
    UpdateService.TryParseVersion("1.10.0", out var a); UpdateService.TryParseVersion("1.9.9", out var b);
    Check(a > b, "1.10.0 новее 1.9.9 (сравнение по числам, не по тексту)");
}
Title("Обновления: ответ GitHub");
{
    string Rel(string tag, string extra = "") =>
        "{\"tag_name\":\"" + tag + "\",\"name\":\"Lithium " + tag + "\",\"html_url\":\"https://github.com/o/r/releases/tag/" + tag + "\",\"published_at\":\"2026-12-01T10:00:00Z\"," +
        "\"body\":\"Что нового\\n- снег\\n- достижения\",\"assets\":[" +
        "{\"name\":\"LithiumLauncher-win-x64.zip\",\"browser_download_url\":\"https://github.com/o/r/releases/download/" + tag + "/LithiumLauncher-win-x64.zip\"}," +
        "{\"name\":\"LithiumLauncher-linux-x64.tar.gz\",\"browser_download_url\":\"https://github.com/o/r/releases/download/" + tag + "/LithiumLauncher-linux-x64.tar.gz\"}," +
        "{\"name\":\"LithiumLauncher-linux-arm64.tar.gz\",\"browser_download_url\":\"https://github.com/o/r/releases/download/" + tag + "/LithiumLauncher-linux-arm64.tar.gz\"}," +
        "{\"name\":\"LithiumLauncher-linux-x64.tar.gz.sha256\",\"browser_download_url\":\"https://github.com/o/r/releases/download/" + tag + "/x.sha256\"}," +
        "{\"name\":\"evil-win-x64.zip\",\"browser_download_url\":\"https://evil.example.com/evil-win-x64.zip\"}]" + extra + "}";
    var up = new UpdateService("o/r", Api("/gh"));

    ghJson = Rel("v1.2.0");
    var r = await up.Check("1.0.0");
    Check(r.Status == UpdateStatus.Available && r.Info!.Version == "1.2.0" && r.Info.Tag == "v1.2.0", "новая версия найдена", r.Status + " " + r.Info?.Version);
    Check(r.Info!.PageUrl == "https://github.com/o/r/releases/tag/v1.2.0" && r.Info.Notes.Contains("снег") && r.Info.Published is not null, "страница релиза, описание и дата");
    ghJson = Rel("v1.0.0"); Check((await up.Check("1.0.0")).Status == UpdateStatus.UpToDate, "та же версия — обновлений нет");
    ghJson = Rel("v0.9.0"); Check((await up.Check("1.0.0")).Status == UpdateStatus.UpToDate, "релиз старее установленной версии — обновлений нет");
    ghJson = Rel("v1.2.0"); Check((await up.Check("1.2.0")).Status == UpdateStatus.UpToDate, "после обновления напоминание пропадает");
    ghJson = "{\"tag_name\":\"nightly\",\"assets\":[]}"; var bad = await up.Check("1.0.0");
    Check(bad.Status == UpdateStatus.Failed && bad.Error!.Contains("nightly"), "тег без номера версии — понятная ошибка");
    ghJson = "{\"tag_name\":\"v2.0.0\",\"draft\":true}"; Check((await up.Check("1.0.0")).Status == UpdateStatus.NoReleases, "черновик релиза игнорируется");

    Check((await new UpdateService("none/x", Api("/gh")).Check("1.0.0")).Status == UpdateStatus.NoReleases, "404 (релизов нет) — не ошибка");
    var boom = await new UpdateService("boom/x", Api("/gh")).Check("1.0.0");
    Check(boom.Status == UpdateStatus.Failed && boom.Error!.Contains("500"), "сбой сервера — Failed с причиной", boom.Error);
    var dead = await new UpdateService("o/r", "http://127.0.0.1:1").Check("1.0.0");
    Check(dead.Status == UpdateStatus.Failed, "нет сети — Failed без исключения");

    ghJson = Rel("v1.3.0").Replace("\"html_url\":\"https://github.com/o/r/releases/tag/v1.3.0\"", "\"html_url\":\"https://evil.example.com/x\"");
    var ev = await up.Check("1.0.0");
    Check(ev.Info!.PageUrl == "https://github.com/o/r/releases/latest", "чужая ссылка на страницу заменяется ссылкой на релизы репозитория");
    ghJson = Rel("v1.3.0").Replace("Что нового", new string('x', 3000));
    Check((await up.Check("1.0.0")).Info!.Notes.Length <= 1501, "длинное описание обрезается");

    var assets = System.Text.Json.Nodes.JsonNode.Parse(Rel("v1")) !["assets"]!.AsArray();
    Check(UpdateService.PickAsset(assets, true, false)!.EndsWith("win-x64.zip") && !UpdateService.PickAsset(assets, true, false)!.Contains("evil"), "Windows: win-x64.zip, чужой хост не берётся");
    Check(UpdateService.PickAsset(assets, false, false)!.EndsWith("linux-x64.tar.gz"), "Linux x64: linux-x64.tar.gz (не .sha256)");
    Check(UpdateService.PickAsset(assets, false, true)!.EndsWith("linux-arm64.tar.gz"), "Linux ARM64: linux-arm64.tar.gz");
    Check(UpdateService.PickAsset(null, true, false) == null && UpdateService.PickAsset(new System.Text.Json.Nodes.JsonArray(), false, false) == null, "нет файлов — null");
}

// ---------- резервные копии ----------
Instance NewInstance(string name)
{
    var i = new Instance { Name = name, McVersion = "1.20.1" };
    Directory.CreateDirectory(i.GameDir);
    return i;
}
void Put(Instance i, string rel, string text) { var p = Path.Combine(i.GameDir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); }
string[] Entries(string zip) { using var z = ZipFile.OpenRead(zip); return z.Entries.Select(e => e.FullName).OrderBy(x => x).ToArray(); }
var backupRoot = Path.Combine(data, "backups-test");
var bk = new BackupService(backupRoot);

Title("Копии: что попадает в архив");
{
    var inst = NewInstance("bk1");
    Put(inst, "saves/World1/level.dat", "L1"); Put(inst, "saves/World1/region/r.0.0.mca", "R"); Put(inst, "saves/World1/session.lock", "lock");
    Put(inst, "saves/World2/level.dat", "L2");
    Put(inst, "config/a.toml", "x=1"); Put(inst, "options.txt", "fov:70"); Put(inst, "servers.dat", "S");
    Put(inst, "mods/m.jar", "J"); Put(inst, "logs/latest.log", "log"); Put(inst, "crash-reports/c.txt", "c"); Put(inst, ".cache/x", "x"); Put(inst, "resourcepacks/p.zip", "P");

    var w = await bk.Create(inst, BackupKind.Worlds, BackupTag.Manual);
    var we = Entries(w.Path);
    Check(we.SequenceEqual(new[] { "saves/World1/level.dat", "saves/World1/region/r.0.0.mca", "saves/World2/level.dat" }), "миры: только saves, без session.lock", string.Join(", ", we));
    var c = await bk.Create(inst, BackupKind.Config, BackupTag.Manual);
    var ce = Entries(c.Path);
    Check(ce.SequenceEqual(new[] { "config/a.toml", "options.txt", "servers.dat" }), "настройки: config, options.txt, servers.dat", string.Join(", ", ce));
    var f = await bk.Create(inst, BackupKind.Full, BackupTag.Manual);
    var fe = Entries(f.Path);
    Check(fe.Contains("mods/m.jar") && fe.Contains("resourcepacks/p.zip") && fe.Contains("saves/World1/level.dat"), "полная копия включает моды, ресурспаки и миры");
    Check(!fe.Any(e => e.StartsWith("logs/") || e.StartsWith("crash-reports/") || e.StartsWith(".cache/") || e.EndsWith("session.lock")), "полная копия без логов, отчётов о крашах, кеша и замков");

    var list = bk.List(inst);
    Check(list.Count == 3 && list.All(b => b.Tag == BackupTag.Manual) && list.Select(b => b.Kind).Distinct().Count() == 3, "список содержит три копии разных типов");
    Check(list.SequenceEqual(list.OrderByDescending(b => b.Created).ThenByDescending(b => b.FileName)), "новые копии первыми");
    Check(list.All(b => b.Size > 0 && File.Exists(b.Path)), "размеры заполнены");
    Check(!Directory.EnumerateFiles(bk.DirFor(inst), "*.part").Any(), "временных .part-файлов не осталось");
    Check(!w.Path.StartsWith(inst.GameDir), "копии лежат вне папки инстанса");
}
Title("Копии: пустой инстанс, отмена, занятые файлы, прогресс");
{
    var empty = NewInstance("bk-empty");
    try { await bk.Create(empty, BackupKind.Worlds, BackupTag.Manual); Check(false, "должно быть исключение"); }
    catch (InvalidOperationException e) { Check(e.Message.Contains("нет миров"), "нет миров — понятное сообщение"); }
    Check(bk.List(empty).Count == 0, "пустая копия не создаётся");

    var inst = NewInstance("bk-cancel");
    Put(inst, "saves/W/level.dat", new string('a', 5000));
    var cts = new CancellationTokenSource(); cts.Cancel();
    try { await bk.Create(inst, BackupKind.Worlds, BackupTag.Manual, null, cts.Token); Check(false, "отмена должна прерывать"); }
    catch (OperationCanceledException) { Check(true, "отмена прерывает создание"); }
    Check(!Directory.Exists(bk.DirFor(inst)) || !Directory.EnumerateFiles(bk.DirFor(inst)).Any(), "после отмены нет ни копии, ни .part");

    var seen2 = new List<double>();
    var big = NewInstance("bk-progress");
    File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(big.GameDir, "saves", "W")).FullName, "big.bin"), new byte[3_000_000]);
    await bk.Create(big, BackupKind.Worlds, BackupTag.Manual, new Progress<ProgressInfo>(p => { lock (seen2) seen2.Add(p.Fraction); }));
    await Task.Delay(150);
    Check(seen2.Count > 0 && seen2.Max() >= 0.99, "прогресс доходит до 100 %", seen2.Count.ToString());

    var busy = NewInstance("bk-busy");
    Put(busy, "saves/W/ok.dat", "ok");
    var lockedPath = Path.Combine(busy.GameDir, "saves", "W", "busy.dat"); File.WriteAllText(lockedPath, "busy");
    using (var held = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        try { var info = await bk.Create(busy, BackupKind.Worlds, BackupTag.Manual); Check(Entries(info.Path).Contains("saves/W/ok.dat"), "занятый файл не срывает копию остальных"); }
        catch (Exception e) { Check(false, "занятый файл не должен срывать копию", e.Message); }
    }
}
Title("Копии: восстановление");
{
    var inst = NewInstance("bk-restore");
    Put(inst, "saves/World1/level.dat", "ORIGINAL"); Put(inst, "saves/World1/data/keep.dat", "KEEP"); Put(inst, "saves/World2/level.dat", "W2");
    Put(inst, "config/a.toml", "x=1"); Put(inst, "options.txt", "fov:70");
    var worlds = await bk.Create(inst, BackupKind.Worlds, BackupTag.Manual);
    var config = await bk.Create(inst, BackupKind.Config, BackupTag.Manual);

    // «Беда»: испортили мир, удалили файл, добавили лишний
    Put(inst, "saves/World1/level.dat", "BROKEN"); File.Delete(Path.Combine(inst.GameDir, "saves/World1/data/keep.dat")); Put(inst, "saves/World1/extra.txt", "extra");
    Put(inst, "saves/World3/level.dat", "NEW WORLD");
    int n = await bk.Restore(inst, worlds);
    string Read(string rel) => File.ReadAllText(Path.Combine(inst.GameDir, rel));
    Check(n == 3 && Read("saves/World1/level.dat") == "ORIGINAL" && Read("saves/World1/data/keep.dat") == "KEEP", "мир восстановлен до состояния копии", n.ToString());
    Check(!File.Exists(Path.Combine(inst.GameDir, "saves/World1/extra.txt")), "лишний файл из испорченного мира убран (мир заменяется целиком)");
    Check(Read("saves/World3/level.dat") == "NEW WORLD", "мир, которого нет в копии, не тронут");
    var safety = bk.List(inst).Where(b => b.Tag == BackupTag.Safety).ToList();
    Check(safety.Count == 1 && safety[0].Kind == BackupKind.Worlds && Entries(safety[0].Path).Contains("saves/World1/extra.txt"), "перед восстановлением сделана страховочная копия с испорченным состоянием");

    Put(inst, "config/a.toml", "x=999"); Put(inst, "config/new.toml", "added");
    await bk.Restore(inst, config);
    Check(Read("config/a.toml") == "x=1" && Read("config/new.toml") == "added", "настройки перезаписаны, новые файлы остались");
}
Title("Копии: защита от вредоносных архивов");
{
    var inst = NewInstance("bk-slip");
    Put(inst, "saves/W/level.dat", "SAFE");
    var dir = bk.DirFor(inst); Directory.CreateDirectory(dir);
    var evil = Path.Combine(dir, "20260101-120000_worlds_manual.zip");
    using (var fs = File.Create(evil)) using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
    {
        var e1 = z.CreateEntry("saves/W/level.dat"); using (var w = new StreamWriter(e1.Open())) w.Write("EVIL");
        var e2 = z.CreateEntry("saves/../../escaped.txt"); using (var w = new StreamWriter(e2.Open())) w.Write("x");
    }
    var info = bk.List(inst).Single();
    try { await bk.Restore(inst, info); Check(false, "должно быть исключение"); }
    catch (InvalidDataException e) { Check(true, "недопустимый путь отклонён: " + e.Message); }
    Check(File.ReadAllText(Path.Combine(inst.GameDir, "saves/W/level.dat")) == "SAFE", "ничего не изменено, потому что архив проверяется до замены файлов");
    Check(!bk.List(inst).Any(b => b.Tag == BackupTag.Safety), "страховочная копия не создавалась (ошибка раньше)");
    Check(!File.Exists(Path.Combine(inst.GameDir, "..", "..", "escaped.txt")) && !File.Exists(Path.Combine(data, "escaped.txt")), "за пределы инстанса ничего не записано");
}
Title("Копии: очистка и удаление");
{
    var inst = NewInstance("bk-prune");
    Put(inst, "saves/W/level.dat", "x");
    for (int i = 0; i < 4; i++) await bk.Create(inst, BackupKind.Worlds, BackupTag.Auto);
    var manual = await bk.Create(inst, BackupKind.Worlds, BackupTag.Manual);
    Check(bk.List(inst).Count(b => b.Tag == BackupTag.Auto) == 4, "создано 4 автокопии (в одну секунду имена не совпадают)");
    int removed = bk.Prune(inst, BackupTag.Auto, 2);
    var left = bk.List(inst);
    Check(removed == 2 && left.Count(b => b.Tag == BackupTag.Auto) == 2 && left.Any(b => b.Path == manual.Path), "остаются 2 последние автокопии, ручная не тронута");
    File.WriteAllText(Path.Combine(bk.DirFor(inst), "чужой файл.zip"), "not a backup");
    Check(bk.List(inst).Count == 3, "посторонние файлы в папке копий игнорируются");
    foreach (var b in bk.List(inst)) bk.Delete(b);
    File.Delete(Path.Combine(bk.DirFor(inst), "чужой файл.zip"));
    Check(bk.List(inst).Count == 0, "копии удалены");
}

// ---------- конфиги ----------
Title("Конфиги: список и чтение");
var cfgSvc = new ConfigService(Path.Combine(data, "cfg-history"));
{
    var inst = NewInstance("cfg1");
    Put(inst, "config/a.toml", "x = 1\ny = 2\n");
    File.WriteAllBytes(Path.Combine(inst.GameDir, "config", "b.json"), new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("{\r\n  \"k\": \"значение\"\r\n}\r\n")).ToArray());
    Put(inst, "config/sub/d.properties", "a=b"); Put(inst, "config/readme.TXT", "hi"); Put(inst, "options.txt", "fov:70");
    File.WriteAllBytes(Path.Combine(inst.GameDir, "config", "img.png"), new byte[] { 1, 2, 3 });
    File.WriteAllBytes(Path.Combine(inst.GameDir, "config", "bin.json"), new byte[] { (byte)'{', 0, (byte)'}' });
    File.WriteAllBytes(Path.Combine(inst.GameDir, "config", "latin.cfg"), new byte[] { 0x63, 0x3D, 0xE9 });   // «c=é» в Latin-1
    File.WriteAllBytes(Path.Combine(inst.GameDir, "config", "huge.json"), new byte[3_000_000].Select(_ => (byte)'a').ToArray());

    var list = ConfigService.List(inst.GameDir).Select(f => f.Rel).ToList();
    Check(list.Contains("config/a.toml") && list.Contains("config/b.json") && list.Contains("config/sub/d.properties") && list.Contains("options.txt") && list.Contains("config/readme.TXT"), "найдены конфиги, вложенные папки и options.txt");
    Check(!list.Contains("config/img.png"), "картинки и прочие не текстовые типы не показываются");
    Check(list.SequenceEqual(list.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)), "список отсортирован");

    var a = ConfigService.Read(inst.GameDir, "config/a.toml");
    Check(a.Text == "x = 1\ny = 2\n" && !a.Bom && !a.Crlf, "обычный файл: LF, без BOM");
    var b = ConfigService.Read(inst.GameDir, "config/b.json");
    Check(b.Bom && b.Crlf && !b.Text.Contains('\r') && b.Text.Contains("значение"), "BOM и CRLF определены, текст приведён к LF, кириллица цела");
    foreach (var (rel, why) in new[] { ("config/bin.json", "бинарный"), ("config/latin.cfg", "не UTF-8"), ("config/huge.json", "слишком большой"), ("../outside.txt", "выход за пределы") })
    {
        try { ConfigService.Read(inst.GameDir, rel); Check(false, why + ": должно быть исключение"); }
        catch (Exception e) when (e is InvalidDataException or FileNotFoundException) { Check(true, $"{why} файл не открывается: {e.Message}"); }
    }
}
Title("Конфиги: сохранение, история, конфликты");
{
    var inst = NewInstance("cfg2");
    File.WriteAllBytes(Path.Combine(inst.GameDir, "config", "keep.json") is var kp && Directory.CreateDirectory(Path.GetDirectoryName(kp)!) != null ? kp : kp,
        new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("{\r\n  \"v\": 1\r\n}\r\n")).ToArray());
    var doc = ConfigService.Read(inst.GameDir, "config/keep.json");

    var v2 = cfgSvc.Save(doc, doc.Text.Replace("1", "2"));
    var raw = File.ReadAllBytes(v2.FullPath);
    Check(raw.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }) && Encoding.UTF8.GetString(raw).Contains("\r\n") && !Encoding.UTF8.GetString(raw).Replace("\r\n", "").Contains('\n'), "BOM и CRLF после сохранения сохранились");
    Check(v2.Text.Contains("\"v\": 2"), "новое содержимое записано");
    Check(cfgSvc.History(v2).Count == 1, "прежняя версия попала в историю");
    Check(!Directory.EnumerateFiles(Path.GetDirectoryName(v2.FullPath)!, "*.lithium-tmp").Any(), "временный файл не остался");

    var same = cfgSvc.Save(v2, v2.Text);
    Check(cfgSvc.History(same).Count == 1, "сохранение без изменений не плодит версии");

    var v3 = cfgSvc.Save(v2, v2.Text.Replace("2", "3"));
    Check(cfgSvc.History(v3).Count == 2 && v3.Text.Contains("3"), "каждое изменение добавляет версию");

    // откат переключается между двумя последними версиями
    var back = cfgSvc.RevertToPrevious(v3);
    Check(back.Text.Contains("\"v\": 2"), "откат возвращает предыдущую версию");
    var fwd = cfgSvc.RevertToPrevious(back);
    Check(fwd.Text.Contains("\"v\": 3"), "повторный откат возвращает отменённую версию");

    // внешнее изменение
    var stale = fwd;
    File.WriteAllText(stale.FullPath, "{\"changed\":\"by game\"}");
    File.SetLastWriteTimeUtc(stale.FullPath, DateTime.UtcNow.AddSeconds(3));
    try { cfgSvc.Save(stale, "{}"); Check(false, "ожидался конфликт"); }
    catch (ConfigConflictException e) { Check(true, "изменение файла игрой обнаружено: " + e.Message); }
    Check(File.ReadAllText(stale.FullPath).Contains("by game"), "при конфликте файл не тронут");
    var forced = cfgSvc.Save(stale, "{\"mine\":true}", force: true);
    Check(forced.Text == "{\"mine\":true}" && cfgSvc.History(forced).Any(h => File.ReadAllText(h.Path).Contains("by game")), "перезапись по подтверждению сохраняет чужую версию в истории");

    // лимит истории
    var d = forced;
    for (int i = 0; i < 15; i++) d = cfgSvc.Save(d, "{\"n\":" + i + "}");
    Check(cfgSvc.History(d).Count == 10, "хранится не больше 10 версий", cfgSvc.History(d).Count.ToString());

    var fresh = NewInstance("cfg3"); Put(fresh, "config/new.toml", "a=1");
    var nd = ConfigService.Read(fresh.GameDir, "config/new.toml");
    try { cfgSvc.RevertToPrevious(nd); Check(false, "без истории откат невозможен"); }
    catch (InvalidOperationException e) { Check(true, "откат без истории: " + e.Message); }
}
Title("Конфиги: проверка синтаксиса");
{
    Check(ConfigService.Validate("a.json", "{ // комментарий\n \"a\": [1, 2,], }").Ok, "JSON с комментариями и лишними запятыми допустим");
    var bad = ConfigService.Validate("a.json", "{\n \"a\": ,\n}");
    Check(bad is { Supported: true, Ok: false, Line: 2 } && bad.Message.Contains("строка 2"), "ошибка JSON указывает строку", bad.Message);
    Check(ConfigService.Validate("pack.mcmeta", "{\"pack\":{}}").Ok, ".mcmeta проверяется как JSON");
    Check(ConfigService.Validate("a.xml", "<a><b/></a>").Ok, "корректный XML");
    var bx = ConfigService.Validate("a.xml", "<a><b></a>");
    Check(bx is { Supported: true, Ok: false } && bx.Line >= 1, "ошибка XML с позицией", bx.Message);
    var xxe = ConfigService.Validate("a.xml", "<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a>&x;</a>");
    Check(xxe.Supported && !xxe.Message.Contains("root:"), "внешние сущности XML не подгружаются");
    Check(!ConfigService.Validate("a.toml", "что угодно").Supported && ConfigService.Validate("a.toml", "x").Ok, "для остальных типов проверка не делается и не мешает");
}

Title("Фон: растровый узор");
{
    var h = new HalftoneField();
    h.Configure(120, 80);
    var a = (byte[])h.Compute(5).Clone();
    Check(a.Length == 120 * 80 && h.Cols == 120 && h.Rows == 80, "уровни считаются для каждой ячейки сетки");
    Check(a.All(l => l <= HalftoneField.Levels), "ступени яркости не выходят за 0…Levels");
    double lit = a.Count(l => l > 0) / (double)a.Length;
    Check(lit is > 0.10 and < 0.60, "точками занята разумная доля поля, текст поверх не тонет", $"{lit:P0}");

    var h2 = new HalftoneField();
    h2.Configure(120, 80);
    Check(a.SequenceEqual(h2.Compute(5)), "один и тот же момент даёт одну и ту же картинку");
    Check(a.SequenceEqual(h.Compute(5 + HalftoneField.Period)), "переливание замыкается в цикл без скачка");

    var b = h.Compute(11);
    double moved = a.Zip(b).Count(p => p.First != p.Second) / (double)a.Length;
    Check(moved > 0.05, "за несколько секунд узор заметно меняется", $"{moved:P0}");
    var c = (byte[])h.Compute(5).Clone();
    double step = c.Zip(h.Compute(5.05)).Count(p => p.First != p.Second) / (double)c.Length;
    Check(step < 0.10, "между соседними кадрами узор меняется плавно, без мерцания", $"{step:P1}");

    Check(Enumerable.Range(0, 40).All(i => h.Compute(i * 0.9 - 7).All(l => l <= HalftoneField.Levels)), "отрицательное и большое время не ломает расчёт");
    var tiny = new HalftoneField();
    tiny.Configure(1, 1);
    Check(tiny.Compute(3).Length == 1, "сетка из одной ячейки считается");
    tiny.Configure(0, -5);
    Check(tiny.Cols == 1 && tiny.Rows == 1, "нулевой и отрицательный размер приводятся к одной ячейке");
    Check(new HalftoneField().Compute(1).Length == 0, "до Configure считать нечего, но и падать незачем");

    var s0 = new Settings();
    var old = System.Text.Json.JsonSerializer.Deserialize<Settings>("{\"Snow\": false}", JsonStore.Opts)!;
    Check(s0.BgPattern && s0.BgShimmer, "по умолчанию фон и переливание включены");
    Check(old.BgPattern && old.BgShimmer && !old.Snow, "в старом settings.json нет полей фона — остаются значения по умолчанию");
}

// ---------- безопасность загрузок и хранение токенов ----------
async Task<T?> Thrown<T>(Func<Task> f) where T : Exception
{
    try { await f(); return null; }
    catch (T e) { return e; }
}

Title("Http.EnsureHttps: схемы и адреса");
{
    Check(Http.EnsureHttps("https://a.example/x") == "https://a.example/x", "https остаётся как есть");
    Check(Http.EnsureHttps("http://a.example/x?y=1") == "https://a.example/x?y=1", "http заменяется на https вместе с путём и параметрами");
    Check(Http.EnsureHttps("http://a.example:8080/x") == "https://a.example:8080/x", "явный порт сохраняется");
    Check(Http.EnsureHttps("http://127.0.0.1:1234/x") == "http://127.0.0.1:1234/x", "локальный адрес не трогаем (нужен проверкам)");
    Check(await Thrown<InvalidDataException>(() => { Http.EnsureHttps("ftp://a.example/x"); return Task.CompletedTask; }) != null, "ftp отвергается");
    Check(await Thrown<InvalidDataException>(() => { Http.EnsureHttps("не адрес"); return Task.CompletedTask; }) != null, "мусор вместо адреса отвергается");
}

Title("Http.Download: хеш, размер, существующие файлы");
{
    var dl = new HttpListener();
    int dport = 19000 + Random.Shared.Next(500);
    dl.Prefixes.Add($"http://127.0.0.1:{dport}/");
    dl.Start();
    var hits = new List<string>();
    var okBytes = Encoding.UTF8.GetBytes("hello world");
    var bigBytes = new byte[5000]; Array.Fill(bigBytes, (byte)'x');
    _ = Task.Run(async () =>
    {
        while (dl.IsListening)
        {
            HttpListenerContext c;
            try { c = await dl.GetContextAsync(); } catch { break; }
            var path = c.Request.Url!.AbsolutePath;
            lock (hits) hits.Add(path);
            var b = path == "/big" ? bigBytes : okBytes;
            c.Response.ContentLength64 = b.Length;
            await c.Response.OutputStream.WriteAsync(b);
            c.Response.Close();
        }
    });
    int Hits(string p) { lock (hits) return hits.Count(x => x == p); }
    var dir = Path.Combine(data, "dl"); Directory.CreateDirectory(dir);
    string U(string p) => $"http://127.0.0.1:{dport}{p}";
    var good = Convert.ToHexString(SHA1.HashData(okBytes)).ToLowerInvariant();

    var f1 = Path.Combine(dir, "ok.bin");
    await Http.Download(U("/ok"), f1, good, 11);
    Check(File.ReadAllText(f1) == "hello world", "файл с верным хешем и размером скачан");
    Check(!Directory.GetFiles(dir, "*.part").Any(), "временных .part-файлов не осталось");

    var f2 = Path.Combine(dir, "bad.bin");
    var e2 = await Thrown<IOException>(() => Http.Download(U("/ok"), f2, new string('0', 40), 0));
    Check(e2 != null && !File.Exists(f2), "неверный хеш: файл не создан, загрузка завершилась ошибкой");
    Check(Hits("/ok") >= 4, "неверный хеш повторяется три раза", "запросов: " + Hits("/ok"));
    Check(!Directory.GetFiles(dir, "*.part").Any(), "после ошибки хеша .part-файлов нет");

    int before = Hits("/big");
    var f3 = Path.Combine(dir, "big.bin");
    var e3 = await Thrown<DownloadTooLargeException>(() => Http.Download(U("/big"), f3, null, 100));
    Check(e3 != null && !File.Exists(f3), "ответ больше заявленного размера отвергается");
    Check(Hits("/big") - before == 1, "слишком большой ответ не повторяется", "запросов: " + (Hits("/big") - before));

    var f4 = Path.Combine(dir, "size.bin");
    var e4 = await Thrown<IOException>(() => Http.Download(U("/ok"), f4, null, 50));
    Check(e4 != null && !File.Exists(f4), "размер меньше заявленного отвергается");

    var f5 = Path.Combine(dir, "exist.bin");
    File.WriteAllText(f5, "HELLO WORLD"); // тот же размер, другое содержимое
    await Http.Download(U("/ok"), f5, good, 11);
    Check(File.ReadAllText(f5) == "hello world", "файл с совпавшим размером, но чужим содержимым скачивается заново");
    File.WriteAllText(f5, "HELLO WORLD");
    int h = Hits("/ok");
    await Http.Download(U("/ok"), f5, good, 11, "SHA1", default, trustSize: true);
    Check(File.ReadAllText(f5) == "HELLO WORLD" && Hits("/ok") == h, "с trustSize совпавший размер принимается без пересчёта хеша");
    h = Hits("/ok");
    File.WriteAllText(f5, "hello world");
    await Http.Download(U("/ok"), f5, good, 11);
    Check(Hits("/ok") == h, "корректный существующий файл не скачивается повторно");

    var f6 = Path.Combine(dir, "nohash.bin");
    File.WriteAllText(f6, "anything");
    h = Hits("/ok");
    await Http.Download(U("/ok"), f6);
    Check(Hits("/ok") == h, "без хеша и размера существующий файл остаётся");

    dl.Stop();
}

Title("JsonStore: права на файл с секретами");
if (OperatingSystem.IsWindows()) Console.WriteLine("  (пропущено: только для Linux и macOS)");
else
{
    var pf = Path.Combine(data, "priv", "secret.json");
    JsonStore.Save(pf, new Settings(), restrictAccess: true);
    var mode = File.GetUnixFileMode(pf);
    Check(mode == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "restrictAccess даёт права 0600", mode.ToString());
    JsonStore.Save(pf, new Settings(), restrictAccess: true);
    Check(File.GetUnixFileMode(pf) == (UnixFileMode.UserRead | UnixFileMode.UserWrite) && !File.Exists(pf + ".tmp"), "перезапись сохраняет 0600 и не оставляет .tmp");
    var pf2 = Path.Combine(data, "priv", "plain.json");
    JsonStore.Save(pf2, new Settings());
    Check((File.GetUnixFileMode(pf2) & UnixFileMode.UserRead) != 0 && File.Exists(pf2), "обычное сохранение работает как раньше");
    var acc = Path.Combine(data, "priv", "accounts.json");
    JsonStore.Save(acc, new Settings());
    Check((File.GetUnixFileMode(acc) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) != 0, "права больше не зависят от имени файла");
}

Title("SecretStore: связка ключей (secret-tool) и запасной вариант");
if (!OperatingSystem.IsLinux()) Console.WriteLine("  (пропущено: только для Linux)");
else
{
    var keyDir = Path.Combine(data, "keyring"); Directory.CreateDirectory(keyDir);
    var tool = Path.Combine(data, "fake-secret-tool.sh");
    File.WriteAllText(tool, "#!/usr/bin/env bash\n" +
        "cmd=$1; shift\n[[ $cmd == store ]] && shift\n" +
        "id=\"\"; while [[ $# -gt 0 ]]; do [[ $1 == account ]] && id=$2; shift; done\n" +
        $"f=\"{keyDir}/$id\"\n" +
        "case $cmd in store) cat > \"$f\";; lookup) [[ -f $f ]] && cat \"$f\" || exit 1;; clear) rm -f \"$f\";; esac\n");
    File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    SecretStore.SecretToolPath = tool; SecretStore.ResetState();
    var mark = SecretStore.Protect("acc-1", "refresh.token!123");
    Check(mark == "keyring:v1" && !mark.Contains("refresh"), "токен уходит в связку ключей, в файле остаётся только метка");
    Check(File.ReadAllText(Path.Combine(keyDir, "acc-1")) == "refresh.token!123", "в связку ключей записан ровно токен, без перевода строки");
    Check(SecretStore.Unprotect("acc-1", mark) == "refresh.token!123", "токен читается обратно");
    Check(SecretStore.Unprotect("acc-2", Convert.ToBase64String(Encoding.UTF8.GetBytes("old-token"))) == "old-token", "старая запись в Base64 по-прежнему читается (миграция)");
    var lost = await Thrown<AuthException>(() => { SecretStore.Unprotect("acc-9", "keyring:v1"); return Task.CompletedTask; });
    Check(lost != null, "метка есть, а токена в связке нет: понятная ошибка «войдите заново»");
    SecretStore.Remove("acc-1");
    Check(!File.Exists(Path.Combine(keyDir, "acc-1")), "удаление аккаунта чистит связку ключей");
    var weird = SecretStore.Protect("../evil id", "t");
    Check(weird != "keyring:v1" && Directory.GetFiles(keyDir).Length == 0, "подозрительный идентификатор в связку не передаётся");

    SecretStore.SecretToolPath = Path.Combine(data, "no-such-tool"); SecretStore.ResetState();
    var fb = SecretStore.Protect("acc-3", "plain-token");
    Check(fb != "keyring:v1" && SecretStore.Unprotect("acc-3", fb) == "plain-token", "без secret-tool токен хранится в файле и читается обратно");
    SecretStore.SecretToolPath = "secret-tool"; SecretStore.ResetState();
}

listener.Stop();
Console.WriteLine($"\nИтог: {pass} успешно, {fail} с ошибкой");
try { Directory.Delete(data, true); } catch { }
return fail == 0 ? 0 : 1;
