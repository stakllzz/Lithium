using Lithium.Core;
using Lithium.Core.Auth;
using Lithium.Core.Infra;
using Lithium.Core.Modding;
using Lithium.Core.Profiles;
using Lithium.Core.Skins;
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

// ---------- плащи ----------
RawImage CpPaint(int w, int h, bool withEdge = true)
{
    // как настоящий плащ: снаружи (1,1)-(11,17) красный, изнутри (12,1)-(22,17) синий, остальное прозрачно
    int k = Math.Max(1, w / (w == 22 || w == 46 ? 22 : 64));
    var px = new byte[w * h * 4];
    void Rect(int x, int y, int rw, int rh, byte r, byte g, byte b)
    {
        for (int j = y * k; j < (y + rh) * k && j < h; j++)
            for (int i = x * k; i < (x + rw) * k && i < w; i++)
            { int o = (j * w + i) * 4; px[o] = r; px[o + 1] = g; px[o + 2] = b; px[o + 3] = 255; }
    }
    Rect(1, 1, 10, 16, 220, 30, 30);
    Rect(12, 1, 10, 16, 30, 30, 220);
    if (withEdge) Rect(0, 1, 1, 16, 10, 200, 10);
    return new RawImage(w, h, px);
}
byte[] CpPng(int w, int h) => PngWriter.Encode(CpPaint(w, h));

Title("Плащи: допустимые размеры");
{
    foreach (var (w, h) in new[] { (64, 32), (128, 64), (1024, 512), (22, 17), (46, 22) })
    {
        bool ok; try { CapeImage.Inspect(CpPng(w, h)); ok = true; } catch (SkinException) { ok = false; }
        Check(ok, $"{w}×{h} принимается");
    }
    foreach (var (w, h) in new[] { (64, 64), (32, 16), (100, 50), (2048, 1024), (23, 17), (63, 32), (64, 33) })
    {
        bool bad; try { CapeImage.Inspect(CpPng(w, h)); bad = false; } catch (SkinException) { bad = true; }
        Check(bad, $"{w}×{h} отклоняется");
    }
    bool notPng; try { CapeImage.Inspect(Encoding.ASCII.GetBytes("это точно не картинка, просто текст, чтобы хватило длины файла")); notPng = false; }
    catch (SkinException e) { notPng = e.Message.Contains("PNG"); }
    Check(notPng, "не-PNG отклоняется с понятным сообщением");
    bool skinOk; try { SkinImage.Inspect(CpPng(64, 64)); skinOk = true; } catch (SkinException) { skinOk = false; }
    Check(skinOk, "проверка скинов по-прежнему принимает 64×64");
    bool skinNoCape; try { SkinImage.Inspect(CpPng(22, 17)); skinNoCape = false; } catch (SkinException) { skinNoCape = true; }
    Check(skinNoCape, "а 22×17 как скин по-прежнему отклоняется");
}

Title("Плащи: PNG-кодировщик и приведение старых размеров");
{
    var src = CpPaint(64, 32);
    var back = CapeImage.Decode(PngWriter.Encode(src));
    Check(back.Width == 64 && back.Height == 32 && back.Rgba.SequenceEqual(src.Rgba), "запись и чтение PNG возвращают те же пиксели");

    var old = CapeImage.Decode(CpPng(22, 17));
    Check(old.Width == 64 && old.Height == 32, "22×17 приводится к холсту 64×32");
    Check(old.Rgba[(1 * 64 + 1) * 4] == 220 && old.Rgba[(1 * 64 + 1) * 4 + 3] == 255, "рисунок остаётся на месте (внешняя сторона в (1,1))");
    Check(old.Rgba[(5 * 64 + 40) * 4 + 3] == 0, "поле за пределами плаща прозрачное");
    var norm = CapeImage.Normalize(CpPng(22, 17));
    var normInfo = CapeImage.Inspect(norm);
    Check(normInfo == (64, 32), "Normalize переписывает 22×17 в PNG 64×32");
    var hd = CpPng(128, 64);
    Check(ReferenceEquals(CapeImage.Normalize(hd), hd), "HD-плащ хранится как есть");
    Check(CapeImage.Decode(CpPng(46, 22)).Height == 32, "46×22 тоже приводится к 64×32");

    var prep = CapeImage.PrepareForRender(new RawImage(64, 32, new byte[64 * 32 * 4]));
    Check(prep.Rgba.All(v => v == 0), "пустая текстура остаётся пустой");
    var two = new byte[64 * 32 * 4];
    two[0] = 9; two[1] = 9; two[2] = 9; two[3] = 10;        // почти прозрачный — игра отбросит
    two[4] = 50; two[5] = 60; two[6] = 70; two[7] = 128;    // полупрозрачный — станет непрозрачным
    var prep2 = CapeImage.PrepareForRender(new RawImage(64, 32, two));
    Check(prep2.Rgba[3] == 0 && prep2.Rgba[0] == 0, "пиксель с альфой ниже порога убирается");
    Check(prep2.Rgba[7] == 255 && prep2.Rgba[4] == 50, "полупрозрачный пиксель рисуется сплошным, цвет не меняется");

    var face = CapeImage.RenderFront(CapeImage.PrepareForRender(CapeImage.Decode(CpPng(64, 32))), 3);
    Check(face.Length == 30 * 48 * 4, "значок плаща: (10·k)×(16·k) пикселей");
    Check(face[2] == 220 && face[0] == 30 && face[3] == 255, "значок показывает внешнюю сторону (BGRA)");
    var faceHd = CapeImage.RenderFront(CapeImage.PrepareForRender(CapeImage.Decode(CpPng(256, 128))), 2);
    Check(faceHd.Length == 20 * 32 * 4 && faceHd[2] == 220, "значок HD-плаща берёт ту же область");
}

Title("Плащи: 3D-модель");
{
    var skinTex = DefaultSkin.Texture;
    var cape = CapeImage.PrepareForRender(CapeImage.Decode(CpPng(64, 32)));
    const int W = 200, H = 300;
    (int R, int G, int B, int A) Px(byte[] buf, int x, int y) { int o = (y * W + x) * 4; return (buf[o + 2], buf[o + 1], buf[o], buf[o + 3]); }
    byte[] Draw(SkinRenderer r, float yaw) { var buf = new byte[W * H * 4]; r.Render(buf, W, H, yaw, 0f, 1f, 1); return buf; }

    var plain = new SkinRenderer(skinTex.Image, false);
    var caped = new SkinRenderer(skinTex.Image, false, cape);
    var back = Px(Draw(caped, 180), W / 2, H / 2);
    Check(back.R == 220 && back.G == 30 && back.B == 30 && back.A == 255, "со спины в центре видна внешняя сторона плаща", back.ToString());
    var backPlain = Px(Draw(plain, 180), W / 2, H / 2);
    Check(backPlain != back, "без плаща со спины там спина куртки, а не плащ", backPlain.ToString());
    Check(Px(Draw(caped, 0), W / 2, H / 2) == Px(Draw(plain, 0), W / 2, H / 2), "спереди плащ не виден: картинка та же, что без него");
    var side = Draw(caped, 90);
    var sidePlain = Draw(plain, 90);
    Check(!side.SequenceEqual(sidePlain), "сбоку плащ заметен");
    // край плаща (x=0..1 в текстуре) попадает на боковую грань: зелёный пиксель где-то есть
    bool anyEdge = false;
    for (int i = 0; i < side.Length; i += 4) if (side[i + 1] == 200 && side[i + 3] == 255) { anyEdge = true; break; }
    Check(anyEdge, "боковая грань плаща берёт пиксели из левой полоски текстуры");

    var holes = new byte[64 * 32 * 4];   // плащ без единого пикселя
    var empty = Draw(new SkinRenderer(skinTex.Image, false, new RawImage(64, 32, holes)), 180);
    Check(empty.SequenceEqual(Draw(plain, 180)), "полностью прозрачный плащ ничего не рисует");

    var hdCape = CapeImage.PrepareForRender(CapeImage.Decode(CpPng(256, 128)));
    var backHd = Px(Draw(new SkinRenderer(skinTex.Image, false, hdCape), 180), W / 2, H / 2);
    Check(backHd.R == 220 && backHd.B == 30, "HD-плащ ложится на ту же модель", backHd.ToString());
    Check(new SkinTexture(skinTex.Image, false).Cape == null && (skinTex with { Cape = cape }).Cape == cape, "SkinTexture: плащ необязателен");
}

Title("Плащи: библиотека лаунчера");
{
    var cpSettings = new Settings();
    var cpAcc = new AccountService(cpSettings);
    var cpSvc = new SkinService(cpSettings, cpAcc);
    var offline = new Account { Id = "00112233445566778899aabbccddeeff", Name = "Steve_1", Provider = "offline" };
    var ms = new Account { Id = "ffeeddccbbaa99887766554433221100", Name = "Real", Provider = "microsoft" };

    Check(cpSvc.Lib.Capes.Count == 0 && cpSvc.WornCape(offline.Id) == null, "в новой библиотеке плащей нет");
    var oldLib = System.Text.Json.JsonSerializer.Deserialize<SkinLibrary>("{\"Skins\":[],\"Worn\":{},\"UploadKey\":\"abc\"}", JsonStore.Opts)!;
    Check(oldLib.Capes != null && oldLib.WornCapes != null && oldLib.CapeSent != null, "в старом skins.json полей плащей нет — это не ломает чтение");

    var f1 = Path.Combine(data, "Мой плащ.png");
    File.WriteAllBytes(f1, CpPng(64, 32));
    var c1 = cpSvc.ImportCape(f1);
    Check(c1.Name == "Мой плащ" && File.Exists(c1.FullPath) && c1.Hash.Length == 64, "плащ добавлен: имя из файла, копия в папке capes");
    Check(cpSvc.Lib.Capes.Count == 1, "плащ в библиотеке");
    Check(JsonStore.Load<SkinLibrary>(AppPaths.SkinsFile).Capes.Count == 1, "библиотека сохранена в skins.json");

    var f2 = Path.Combine(data, "old.png");
    File.WriteAllBytes(f2, CpPng(22, 17));
    var c2 = cpSvc.ImportCape(f2);
    Check(CapeImage.Inspect(cpSvc.ReadCapePng(c2)) == (64, 32), "плащ 22×17 сохранён как 64×32");

    Check(Throws(() => cpSvc.ImportCape(Path.Combine(data, "нет.png"))), "несуществующий файл — понятная ошибка");
    var f3 = Path.Combine(data, "skin64.png");
    File.WriteAllBytes(f3, CpPng(64, 64));
    Check(Throws(() => cpSvc.ImportCape(f3)), "скин 64×64 как плащ не принимается");
    var f4 = Path.Combine(data, "big.png");
    File.WriteAllBytes(f4, new byte[CapeImage.MaxFileBytes + 1]);
    Check(Throws(() => cpSvc.ImportCape(f4)), "слишком большой файл отклоняется");
    Check(cpSvc.Lib.Capes.Count == 2, "неудачные попытки ничего не добавляют");

    bool Throws(Action a) { try { a(); return false; } catch (SkinException) { return true; } }

    Check(cpSvc.LocalTexture(offline).Cape == null, "до надевания плаща на модели его нет");
    cpSvc.WearCape(offline.Id, c1);
    Check(cpSvc.WornCape(offline.Id)?.Id == c1.Id, "плащ надет на профиль");
    var tex = cpSvc.LocalTexture(offline);
    Check(tex.Cape != null && tex.Cape.Rgba[(1 * 64 + 1) * 4] == 220, "модель профиля получает плащ");
    Check(ReferenceEquals(tex.Image, DefaultSkin.Texture.Image), "без своего скина плащ надевается на стандартный");
    Check(cpSvc.LocalTexture(ms).Cape == null, "Microsoft-профиль плащ Lithium не получает");
    Check(cpSvc.Lib.WornCapes.Count == 1, "в библиотеке запомнено, кто что носит");

    var cpSvc2 = new SkinService(cpSettings, cpAcc);
    Check(cpSvc2.WornCape(offline.Id)?.Id == c1.Id, "надетый плащ переживает перезапуск");

    cpSvc.WearCape(offline.Id, null);
    Check(cpSvc.WornCape(offline.Id) == null && cpSvc.LocalTexture(offline).Cape == null, "плащ снят");
    cpSvc.WearCape(offline.Id, c1);
    cpSvc.DeleteCape(c1);
    Check(!File.Exists(c1.FullPath) && cpSvc.Lib.Capes.Count == 1, "удаление убирает запись и файл");
    Check(cpSvc.WornCape(offline.Id) == null && cpSvc.Lib.WornCapes.Count == 0, "удалённый плащ снимается с профиля");
    Check(cpSvc.LocalTexture(offline).Cape == null, "после удаления модель без плаща");

    File.WriteAllBytes(c2.FullPath, new byte[] { 1, 2, 3 });
    cpSvc.WearCape(offline.Id, c2);
    Check(cpSvc.LocalTexture(offline).Cape == null, "повреждённый файл плаща не ломает показ модели");
}

Title("Плащи: каталог общего сервера");
{
    var cpDir = Path.Combine(data, "shared-" + Guid.NewGuid().ToString("N")[..6]);
    var cpKey = "0123456789abcdef0123";
    var cpKey2 = "ffffffffffffffffffff";
    var dir = new FileSkinDirectory(cpDir);
    var cape = CpPng(64, 32);
    var capeHash = Convert.ToHexString(SHA256.HashData(cape)).ToLowerInvariant();

    Check(dir.UploadCape("Alex_77", cpKey, cape).Status == 200, "плащ загружается без скина");
    var p = dir.ByName("Alex_77");
    Check(p != null && p.CapeHash == capeHash && p.Hash == "", "профиль есть: плащ — да, скина — нет");
    Check(dir.ByUuid(SkinIds.OfflineUuid("Alex_77"))?.CapeHash == capeHash, "профиль находится и по UUID");
    Check(dir.Texture(capeHash) != null, "текстура плаща отдаётся по хешу");
    Check(dir.UploadCape("Alex_77", cpKey2, cape).Status == 403, "чужой ключ не может подменить плащ");
    Check(dir.UploadCape("ab", cpKey, cape).Status == 400, "короткий ник отклоняется");
    Check(dir.UploadCape("Alex_77", "short", cape).Status == 403, "короткий ключ отклоняется");
    Check(dir.UploadCape("Alex_77", cpKey, CpPng(64, 64)).Status == 400, "картинка не того размера отклоняется");
    Check(dir.UploadCape("Alex_77", cpKey, new byte[40]).Status == 400, "не-PNG отклоняется");

    var legacyImg = CpPaint(22, 17);
    legacyImg.Rgba[(8 * 22 + 5) * 4 + 1] = 99;   // чуть иной рисунок, чем у 64×32, иначе хеши совпадут
    Check(dir.UploadCape("Alex_77", cpKey, PngWriter.Encode(legacyImg)).Status == 200, "старый формат 22×17 принимается и меняет плащ");
    var p2 = dir.ByName("Alex_77")!;
    Check(p2.CapeHash != capeHash && CapeImage.Inspect(dir.Texture(p2.CapeHash)!) == (64, 32), "на сервере он хранится как 64×32");
    Check(dir.Texture(capeHash) == null, "старый файл плаща никому не нужен и удалён");

    var skin = CpPng(64, 64);
    Check(dir.Upload("Alex_77", SkinVariant.Slim, cpKey, skin).Status == 200, "скин к тому же нику добавляется");
    var p3 = dir.ByName("Alex_77")!;
    Check(p3.Hash != "" && p3.CapeHash == p2.CapeHash && p3.Variant == SkinVariant.Slim, "у профиля и скин, и плащ");

    Check(dir.DeleteCape("Alex_77", cpKey2).Status == 403, "чужой ключ не может убрать плащ");
    Check(dir.DeleteCape("Nobody_1", cpKey).Status == 404, "у неизвестного ника убирать нечего");
    Check(dir.DeleteCape("Alex_77", cpKey).Status == 200, "владелец убирает плащ");
    var p4 = dir.ByName("Alex_77")!;
    Check(p4.CapeHash == null && p4.Hash == p3.Hash, "скин остался, плаща нет");
    Check(dir.Texture(p2.CapeHash) == null && dir.Texture(p3.Hash) != null, "файл плаща удалён, файл скина цел");
    Check(dir.DeleteCape("Alex_77", cpKey).Status == 404, "повторное удаление — 404");

    Check(dir.UploadCape("Cape_only", cpKey, cape).Status == 200 && dir.DeleteCape("Cape_only", cpKey).Status == 200, "ник только с плащом");
    Check(dir.ByName("Cape_only") == null, "без скина и плаща профиль не выдаётся");
    Check(dir.UploadCape("Cape_only", cpKey2, cape).Status == 403, "но ник остаётся за владельцем ключа");

    // один и тот же файл как плащ у двоих: удаление у одного не ломает другого
    dir.UploadCape("Twin_a", cpKey, cape);
    dir.UploadCape("Twin_b", cpKey2, cape);
    dir.DeleteCape("Twin_a", cpKey);
    Check(dir.Texture(capeHash) != null && dir.ByName("Twin_b")?.CapeHash == capeHash, "общая текстура остаётся, пока она нужна кому-то");

    var reload = new FileSkinDirectory(cpDir);
    Check(reload.ByName("Twin_b")?.CapeHash == capeHash && reload.ByName("Alex_77")?.Hash == p3.Hash, "плащи и скины читаются после перезапуска");
    Check(reload.UploadCape("Twin_b", cpKey, cape).Status == 403, "владелец ника помнится и после перезапуска");

    var legacyDir = Path.Combine(data, "legacy-" + Guid.NewGuid().ToString("N")[..6]);
    Directory.CreateDirectory(legacyDir);
    var legacyKeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cpKey))).ToLowerInvariant();
    File.WriteAllText(Path.Combine(legacyDir, "profiles.json"),
        "{\"Old_one\":{\"Hash\":\"" + new string('a', 64) + "\",\"Variant\":\"slim\",\"KeyHash\":\"" + legacyKeyHash + "\"}}");
    var legacy = new FileSkinDirectory(legacyDir);
    var lp = legacy.ByName("Old_one");
    Check(lp != null && lp.Variant == SkinVariant.Slim && lp.CapeHash == null, "profiles.json без поля плаща читается");
    Check(legacy.UploadCape("Old_one", cpKey, cape).Status == 200 && legacy.ByName("Old_one")?.Hash == new string('a', 64), "плащ добавляется к старой записи, скин не трогается");
}

Title("Плащи: сервер скинов по HTTP");
{
    var cpDir = Path.Combine(data, "http-" + Guid.NewGuid().ToString("N")[..6]);
    var dir = new FileSkinDirectory(cpDir);
    int cpPort = 19300 + Random.Shared.Next(400);
    var rsaKey = SkinServer.LoadOrCreateKey(Path.Combine(cpDir, "key.pem"));
    using var server = new SkinServer(dir, rsaKey, $"http://127.0.0.1:{cpPort}/", $"http://127.0.0.1:{cpPort}");
    server.Upload = dir.Upload;
    server.CapeUpload = dir.UploadCape;
    server.CapeDelete = dir.DeleteCape;
    server.Start();
    using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{cpPort}") };
    var cpHttpKey = "0123456789abcdef0123";
    var uuid = SkinIds.OfflineUuid("Http_Cape");

    async Task<HttpResponseMessage> Send(HttpMethod m, string url, byte[]? body, string? k = null)
    {
        var req = new HttpRequestMessage(m, url);
        if (body != null) req.Content = new ByteArrayContent(body);
        if (k != null) req.Headers.Add("X-Lithium-Key", k);
        return await http.SendAsync(req);
    }
    async Task<JsonObject?> Textures()
    {
        var r = await http.GetAsync($"/sessionserver/session/minecraft/profile/{uuid}?unsigned=false");
        if (r.StatusCode == HttpStatusCode.NoContent) return null;
        var prof = JsonNode.Parse(await r.Content.ReadAsStringAsync())!;
        var val = prof["properties"]![0]!["value"]!.GetValue<string>();
        return JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(val)))!["textures"]!.AsObject();
    }

    Check((await Textures()) == null, "пока у ника ничего нет, профиль не выдаётся (204)");
    var up = await Send(HttpMethod.Put, "/lithium/cape/Http_Cape", CpPng(64, 32), cpHttpKey);
    Check(up.StatusCode == HttpStatusCode.OK, "PUT /lithium/cape принимает плащ", up.StatusCode.ToString());
    var tex = await Textures();
    Check(tex != null && tex["CAPE"] != null && tex["SKIN"] == null, "профиль содержит CAPE и не содержит SKIN");
    var capeUrl = tex!["CAPE"]!["url"]!.GetValue<string>();
    Check(capeUrl.StartsWith($"http://127.0.0.1:{cpPort}/textures/"), "адрес плаща — на этом же сервере (домен разрешён authlib-injector)");
    var img = await http.GetAsync(new Uri(capeUrl).AbsolutePath);
    var imgBytes = await img.Content.ReadAsByteArrayAsync();
    Check(img.StatusCode == HttpStatusCode.OK && img.Content.Headers.ContentType?.MediaType == "image/png" && CapeImage.Inspect(imgBytes) == (64, 32), "по адресу лежит PNG плаща");

    var up2 = await Send(HttpMethod.Put, "/lithium/skin/Http_Cape?variant=slim", CpPng(64, 64), cpHttpKey);
    Check(up2.StatusCode == HttpStatusCode.OK, "загрузка скина работает как раньше");
    var tex2 = await Textures();
    Check(tex2!["SKIN"]!["metadata"]!["model"]!.GetValue<string>() == "slim" && tex2["CAPE"] != null, "теперь в профиле и SKIN (slim), и CAPE");

    var bad = await Send(HttpMethod.Put, "/lithium/cape/Http_Cape", CpPng(64, 32), "ffffffffffffffffffff");
    Check(bad.StatusCode == HttpStatusCode.Forbidden, "чужой ключ — 403");
    var wrongSize = await Send(HttpMethod.Put, "/lithium/cape/Http_Cape", CpPng(64, 64), cpHttpKey);
    Check(wrongSize.StatusCode == HttpStatusCode.BadRequest, "не тот размер — 400");
    var huge = await Send(HttpMethod.Put, "/lithium/cape/Http_Cape", new byte[CapeImage.MaxFileBytes + 10], cpHttpKey);
    Check(huge.StatusCode == HttpStatusCode.RequestEntityTooLarge, "слишком большой файл — 413");
    var delBad = await Send(HttpMethod.Delete, "/lithium/cape/Http_Cape", null, "ffffffffffffffffffff");
    Check(delBad.StatusCode == HttpStatusCode.Forbidden, "DELETE с чужим ключом — 403");

    var del = await Send(HttpMethod.Delete, "/lithium/cape/Http_Cape", null, cpHttpKey);
    Check(del.StatusCode == HttpStatusCode.OK, "DELETE убирает плащ");
    var tex3 = await Textures();
    Check(tex3 != null && tex3["CAPE"] == null && tex3["SKIN"] != null, "в профиле остался только скин");
    var gone = await http.GetAsync(new Uri(capeUrl).AbsolutePath);
    Check(gone.StatusCode == HttpStatusCode.NotFound, "файл плаща больше не отдаётся");
    var del2 = await Send(HttpMethod.Delete, "/lithium/cape/Http_Cape", null, cpHttpKey);
    Check(del2.StatusCode == HttpStatusCode.NotFound, "повторный DELETE — 404");

    // сервер без обработчиков плащей их не принимает
    var cpDir2 = Path.Combine(data, "http2-" + Guid.NewGuid().ToString("N")[..6]);
    int cpPort2 = cpPort + 500;
    using var bare = new SkinServer(new FileSkinDirectory(cpDir2), rsaKey, $"http://127.0.0.1:{cpPort2}/", $"http://127.0.0.1:{cpPort2}");
    bare.Upload = null;
    bare.Start();
    using var http2 = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{cpPort2}") };
    var nope = await http2.PutAsync("/lithium/cape/Http_Cape", new ByteArrayContent(CpPng(64, 32)));
    Check(nope.StatusCode == HttpStatusCode.NotFound, "без CapeUpload загрузка плащей отключена");
}

// ---------- анимации персонажа ----------
Title("Анимации: описание поз");
{
    var all = Enum.GetValues<CharacterAnimation>();
    Check(all.Length == 7, "семь анимаций: Idle, IdleSecondary, Wave, Jump, LookAround, Happy, Surprised");

    bool finite = true;
    foreach (var a in all)
        for (double t = 0; t <= CharacterAnimations.Duration(a); t += 0.01)
        {
            var q = CharacterAnimations.Sample(a, t);
            if (CharacterPose.MaxDelta(q, default) is var m && (float.IsNaN(m) || float.IsInfinity(m) || m > 200)) finite = false;
        }
    Check(finite, "поза всегда конечна и в разумных пределах");

    foreach (var a in all.Where(x => !CharacterAnimations.CanLoop(x)))
    {
        var d = CharacterAnimations.Duration(a);
        Check(CharacterPose.MaxDelta(CharacterAnimations.Sample(a, 0), default) < 0.5f, $"{a}: начинается из обычной стойки");
        Check(CharacterPose.MaxDelta(CharacterAnimations.Sample(a, d), default) < 0.5f, $"{a}: заканчивается в обычной стойке");
        Check(CharacterAnimations.Sample(a, d + 1).IsNeutral(1e-6f), $"{a}: после конца — стойка");
    }
    foreach (var a in all.Where(CharacterAnimations.CanLoop))
        Check(CharacterPose.MaxDelta(CharacterAnimations.Sample(a, 0), CharacterAnimations.Sample(a, CharacterAnimations.Duration(a))) < 0.01f,
            $"{a}: цикл замыкается без скачка");

    // самый резкий шаг каждой анимации за кадр 30 к/с — отсутствие рывков внутри самой анимации
    foreach (var a in all)
    {
        float worst = 0;
        var prev = CharacterAnimations.Sample(a, 0);
        for (double t = 1.0 / 30; t <= CharacterAnimations.Duration(a); t += 1.0 / 30)
        {
            var cur = CharacterAnimations.Sample(a, t);
            worst = MathF.Max(worst, CharacterPose.MaxDelta(cur, prev));
            prev = cur;
        }
        Check(worst < 22f, $"{a}: нет скачков между кадрами", $"{worst:F1}°");
    }

    CharacterPose[] Frames(CharacterAnimation a) =>
        Enumerable.Range(0, 400).Select(i => CharacterAnimations.Sample(a, CharacterAnimations.Duration(a) * i / 399.0)).ToArray();

    var wave = Frames(CharacterAnimation.Wave);
    Check(wave.Max(f => f.RArmRoll) > 120 && wave.Max(f => f.LArmRoll) < 10, "Wave: поднята только правая рука");
    Check(wave.Max(f => f.RArmRoll) - wave.Min(f => f.RArmRoll) > 130 && wave.Select(f => f.RArmRoll).Skip(120).Take(160).Max() - wave.Select(f => f.RArmRoll).Skip(120).Take(160).Min() > 20, "Wave: рука машет в поднятом положении");
    var jump = Frames(CharacterAnimation.Jump);
    Check(jump.Max(f => f.RootY) is > 2.5f and < 3.2f, "Jump: высота подъёма небольшая (в кадре остаётся запас над головой)");
    Check(jump.Min(f => f.BodyY) <= -0.9f && jump.All(f => f.RootY >= -0.001f), "Jump: присед перед прыжком, под пол не уходит");
    var happy = Frames(CharacterAnimation.Happy);
    Check(happy.Max(f => MathF.Min(f.RArmRoll, f.LArmRoll)) > 100 && happy.Max(f => f.RootY) > 1.0f, "Happy: обе руки вверх и подпрыгивания");
    var surp = Frames(CharacterAnimation.Surprised);
    Check(surp.Min(f => f.BodyPitch) < -9 && surp.Min(f => f.HeadPitch) < -12 && surp.Max(f => f.RArmRoll) > 30, "Surprised: откидывается назад, голова вверх, руки в стороны");
    var look = Frames(CharacterAnimation.LookAround);
    Check(look.Min(f => f.HeadYaw) < -30 && look.Max(f => f.HeadYaw) > 30, "LookAround: голова поворачивается в обе стороны");
    var idle2 = Frames(CharacterAnimation.IdleSecondary);
    Check(idle2.Max(f => MathF.Abs(f.HeadYaw)) < 25 && idle2.Max(f => f.HeadYaw) - idle2.Min(f => f.HeadYaw) > 10, "IdleSecondary: голова двигается, но слегка");
    Check(idle2.Max(f => MathF.Abs(f.BodyRoll)) < 3 && idle2.Max(f => f.RootY) == 0, "IdleSecondary: лёгкое покачивание, без прыжков");
    var idle = Frames(CharacterAnimation.Idle);
    Check(idle.Max(f => CharacterPose.MaxDelta(f, default)) < 4f, "Idle: основной — спокойное дыхание, все углы в пределах нескольких градусов");
    Check(idle.Max(f => f.HeadYaw) - idle.Min(f => f.HeadYaw) > 3 && idle.Max(f => f.BodyY) - idle.Min(f => f.BodyY) > 0.15f, "Idle: при этом персонаж заметно «живой»: дышит и чуть поворачивает голову");
    Check(idle.Max(f => f.RootY) == 0 && idle.Max(f => MathF.Abs(f.RArmRoll - f.LArmRoll)) < 0.01f, "Idle: без прыжков, руки симметричны");
    Check(idle.Max(f => MathF.Abs(f.HeadYaw)) < idle2.Max(f => MathF.Abs(f.HeadYaw)), "основной Idle спокойнее второстепенного");

    Check(CharacterAnimations.DefaultPriority(CharacterAnimation.Surprised) > CharacterAnimations.DefaultPriority(CharacterAnimation.Wave)
          && CharacterAnimations.DefaultPriority(CharacterAnimation.Wave) > CharacterAnimations.DefaultPriority(CharacterAnimation.LookAround)
          && CharacterAnimations.DefaultPriority(CharacterAnimation.LookAround) > CharacterAnimations.DefaultPriority(CharacterAnimation.IdleSecondary)
          && CharacterAnimations.DefaultPriority(CharacterAnimation.IdleSecondary) > CharacterAnimations.DefaultPriority(CharacterAnimation.Idle),
        "важность: ошибка > реакция > ожидание > второстепенный Idle > основной Idle");

    var l1 = CharacterPose.Lerp(new CharacterPose { HeadYaw = 10, RootY = 2 }, new CharacterPose { HeadYaw = 30, RootY = 0 }, 0.25f);
    Check(MathF.Abs(l1.HeadYaw - 15) < 1e-4 && MathF.Abs(l1.RootY - 1.5f) < 1e-4, "Lerp смешивает все поля");
    Check(default(CharacterPose).IsNeutral() && !new CharacterPose { CapeSwing = 1 }.IsNeutral(), "IsNeutral");
}

Title("Анимации: рендер поз");
{
    var skinTex = DefaultSkin.Texture;
    const int W = 200, H = 300;
    // 40 единиц модели по высоте на 300 пикселей — около 7,5 px на единицу
    byte[] Draw(CharacterPose? pose, float yaw = 0, RawImage? cape = null)
    {
        var r = new SkinRenderer(skinTex.Image, false, cape);
        var buf = new byte[W * H * 4];
        r.Render(buf, W, H, yaw, 0f, 1f, 1, pose);
        return buf;
    }
    int Count(byte[] b, Func<int, int, bool> region)
    {
        int n = 0;
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (b[(y * W + x) * 4 + 3] > 0 && region(x, y)) n++;
        return n;
    }
    int Top(byte[] b) { for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (b[(y * W + x) * 4 + 3] > 0) return y; return -1; }
    double CentroidX(byte[] b, int fromY, int toY)
    {
        double sx = 0; int n = 0;
        for (int y = fromY; y < toY; y++) for (int x = 0; x < W; x++) if (b[(y * W + x) * 4 + 3] > 0) { sx += x; n++; }
        return n == 0 ? double.NaN : sx / n;
    }

    var plain = Draw(null);
    Check(Draw(default(CharacterPose)).SequenceEqual(plain), "обычная стойка рисуется ровно так же, как без позы");

    // Правая рука — слева на экране. Область над плечом и вне головы
    bool LeftAbove(int x, int y) => x < W / 2 - 38 && y < 80;
    bool RightAbove(int x, int y) => x > W / 2 + 38 && y < 80;
    Check(Count(plain, LeftAbove) == 0 && Count(plain, RightAbove) == 0, "в обычной стойке над плечами по бокам пусто");
    var rUp = Draw(new CharacterPose { RArmRoll = 135 });
    Check(Count(rUp, LeftAbove) > 150 && Count(rUp, RightAbove) == 0, "правая рука поднимается наружу — слева на экране, а не через тело");
    var lUp = Draw(new CharacterPose { LArmRoll = 135 });
    Check(Count(lUp, RightAbove) > 150 && Count(lUp, LeftAbove) == 0, "левая рука поднимается наружу — справа на экране");

    // вид сбоку (yaw 90): вперёд (+Z) — вправо на экране
    bool Fwd(int x, int y) => x > W / 2 + 40 && y > 70 && y < 200;
    bool Back(int x, int y) => x < W / 2 - 40 && y > 70 && y < 200;
    var armFwd = Draw(new CharacterPose { RArmPitch = 80 }, 90);
    var armBack = Draw(new CharacterPose { RArmPitch = -80 }, 90);
    Check(Count(armFwd, Fwd) > 150 && Count(armFwd, Back) == 0, "положительный Pitch руки — взмах вперёд");
    Check(Count(armBack, Back) > 150 && Count(armBack, Fwd) == 0, "отрицательный Pitch руки — назад");
    bool LegFwd(int x, int y) => x > W / 2 + 25 && y > 190;
    var legFwd = Draw(new CharacterPose { LLegPitch = 55 }, 90);
    var plainSide = Draw(null, 90);
    Check(Count(legFwd, LegFwd) > 80 && Count(plainSide, LegFwd) == 0, "положительный Pitch ноги — шаг вперёд");

    // подъём всей модели
    int top0 = Top(plain), top1 = Top(Draw(new CharacterPose { RootY = 3 }));
    Check(top0 - top1 is >= 18 and <= 26, "RootY = 3 поднимает модель примерно на 3 единицы (≈22 px)", $"{top0 - top1}");
    int top2 = Top(Draw(new CharacterPose { BodyY = -1 }));
    Check(top2 - top0 is >= 4 and <= 11, "BodyY = −1 опускает корпус с головой на единицу", $"{top2 - top0}");
    var legsStay = Draw(new CharacterPose { BodyY = -1 });
    bool Feet(int x, int y) => y > 215;
    Check(Count(legsStay, Feet) == Count(plain, Feet), "при приседе ноги остаются на месте");

    // голова вертится отдельно от тела
    var headTurn = Draw(new CharacterPose { HeadYaw = 90 });
    bool diffAbove = false, diffBelow = false;
    for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            int o = (y * W + x) * 4;
            bool same = headTurn[o] == plain[o] && headTurn[o + 1] == plain[o + 1] && headTurn[o + 2] == plain[o + 2] && headTurn[o + 3] == plain[o + 3];
            if (!same && y < 85) diffAbove = true;
            if (!same && y > 105) diffBelow = true;
        }
    Check(diffAbove && !diffBelow, "поворот головы меняет только голову");

    // наклон вперёд: голова уезжает в +Z (вправо при виде сбоку)
    double cx0 = CentroidX(Draw(null, 90), 0, 40);
    double cxBody = CentroidX(Draw(new CharacterPose { BodyPitch = 25 }, 90), 0, 40);
    double cxHead = CentroidX(Draw(new CharacterPose { HeadPitch = 40 }, 90), 0, 40);
    Check(cxBody - cx0 > 30, "BodyPitch > 0 — наклон вперёд", $"{cxBody - cx0:F0}");
    Check(cxHead - cx0 > 8, "HeadPitch > 0 — кивок вперёд", $"{cxHead - cx0:F0}");
    var legsLean = Draw(new CharacterPose { BodyPitch = 25, BodyRoll = 6 });
    Check(Count(legsLean, (x, y) => y > 205) == Count(plain, (x, y) => y > 205), "наклон корпуса не двигает ног");

    // плащ следует за корпусом и отлетает при CapeSwing
    var magenta = new byte[64 * 32 * 4];
    for (int i = 0; i < magenta.Length; i += 4) { magenta[i] = 255; magenta[i + 2] = 255; magenta[i + 3] = 255; }
    var solid = new RawImage(64, 32, magenta);
    int MinX(byte[] b) { int m = W; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int o = (y * W + x) * 4; if (b[o + 3] == 255 && b[o] > 200 && b[o + 1] < 60 && b[o + 2] > 200) m = Math.Min(m, x); } return m; }
    int capeRest = MinX(Draw(default(CharacterPose), 90, solid)), capeFly = MinX(Draw(new CharacterPose { CapeSwing = 30 }, 90, solid));
    Check(capeRest < W && capeRest - capeFly > 25, "CapeSwing отводит плащ назад", $"{capeRest - capeFly}");
    Check(Draw(default(CharacterPose), 180, solid).SequenceEqual(Draw(null, 180, solid)), "плащ в обычной стойке рисуется как раньше");
    int MaxX(byte[] b) { int m = -1; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int o = (y * W + x) * 4; if (b[o + 3] == 255 && b[o] > 200 && b[o + 1] < 60 && b[o + 2] > 200) m = Math.Max(m, x); } return m; }
    int capeTopRest = MaxX(Draw(default(CharacterPose), 90, solid)), capeTopLean = MaxX(Draw(new CharacterPose { BodyPitch = 25 }, 90, solid));
    Check(capeTopLean - capeTopRest > 20, "плащ крепится к плечам и едет вместе с наклонённым корпусом", $"{capeTopLean - capeTopRest}");
}

Title("Анимации: аниматор");
{
    double clk = 0;
    var an = new CharacterAnimator(() => clk);
    void Tick(double sec, Action? perFrame = null)
    {
        for (double e = 0; e < sec - 1e-9; e += 1.0 / 30) { clk += 1.0 / 30; an.Update(); perFrame?.Invoke(); }
    }
    CharacterAnimator Fresh(Action<CharacterAnimator>? setup = null)
    {
        clk = 0;
        var a = new CharacterAnimator(() => clk);
        setup?.Invoke(a);
        an = a;
        return a;
    }

    bool Calm() => an.Current == CharacterAnimation.Idle && !an.IsActive && CharacterPose.MaxDelta(an.Pose, default) < 4f;

    Fresh();
    Tick(5);
    Check(Calm(), "сначала персонаж просто дышит (основной Idle): вращение не занято");
    Check(!an.Pose.IsNeutral(), "и поза при этом живая, не застывшая");

    // события лаунчера
    Fresh();
    Check(an.OnAuthenticated() == RequestOutcome.Started && an.Current == CharacterAnimation.Wave, "успешный вход — приветствие");
    Fresh(); an.OnLaunchRequested();
    Check(an.Current == CharacterAnimation.Happy, "запуск Minecraft — радость");
    Fresh(); an.BeginLoading(); Tick(0.1);
    Check(an.Current == CharacterAnimation.LookAround && an.IsLoading, "загрузка игры — ожидание (осмотр по сторонам)");
    Fresh(); an.OnLaunchFailed();
    Check(an.Current == CharacterAnimation.Surprised, "ошибка запуска — удивление");
    Fresh(); an.OnLoadingCompleted();
    Check(an.Current == CharacterAnimation.Happy, "завершение загрузки — радость");
    Fresh(); an.Poke();
    Check(an.Current == CharacterAnimation.Jump, "клик по персонажу — прыжок");

    // одиночная реакция: играет, заканчивается, вращение возвращается
    Fresh(); an.OnAuthenticated();
    Tick(1.3);
    Check(an.IsActive && an.Pose.RArmRoll > 60, "во время приветствия вращение занято, рука поднята");
    Tick(1.4);
    Check(an.Current == CharacterAnimation.Idle, "приветствие закончилось само, снова играет основной Idle");
    Check(an.IsActive, "сразу после конца поза ещё возвращается — вращение пока не включается");
    Tick(0.6);
    Check(Calm(), "поза вернулась к спокойному дыханию — вращение возвращается");

    // плавность: никаких скачков позы между кадрами
    Fresh();
    var anWorst = 0f; var anPrev = an.Pose;
    void Watch() { anWorst = MathF.Max(anWorst, CharacterPose.MaxDelta(an.Pose, anPrev)); anPrev = an.Pose; }
    an.OnAuthenticated(); Tick(3.5, Watch);
    Check(anWorst < 13f, "вход в анимацию и выход из неё плавные", $"{anWorst:F1}°/кадр");
    float anGentle = anWorst;
    Fresh(); anWorst = 0; anPrev = an.Pose;
    an.OnLaunchRequested(); Tick(0.9, Watch); an.OnLaunchFailed(); Tick(3.0, Watch);
    Check(anWorst < 45f, "срочная реакция перебивает радость без рывка", $"{anWorst:F1}°/кадр");
    Check(an.Current == CharacterAnimation.Idle || an.Current == CharacterAnimation.Surprised, "после перебивания играет только удивление");

    // приоритеты
    Fresh(); an.OnLaunchRequested();
    Check(an.OnAuthenticated() == RequestOutcome.Queued && an.Current == CharacterAnimation.Happy && an.Waiting.SequenceEqual(new[] { CharacterAnimation.Wave }),
        "равная по важности реакция ждёт и не перебивает");
    Tick(2.1);
    Check(an.Current == CharacterAnimation.Wave, "после окончания радости начинается отложенное приветствие");
    Fresh(); an.OnLaunchRequested(); an.OnAuthenticated(); Tick(0.5);
    Check(an.OnLaunchFailed() == RequestOutcome.Started && an.Current == CharacterAnimation.Surprised, "ошибка перебивает радость");
    Check(an.Waiting.Count == 0, "и отменяет отложенные менее важные реакции — они уже не к месту");
    Tick(1.9);
    Check(an.Current == CharacterAnimation.Idle, "после удивления ничего устаревшего не играет, только основной Idle");
    Fresh(); an.OnLaunchFailed();
    Check(an.OnAuthenticated() == RequestOutcome.Queued && an.Current == CharacterAnimation.Surprised, "приветствие не перебивает удивление");
    Check(an.OnLaunchFailed() == RequestOutcome.Ignored, "повторная ошибка во время удивления не накапливается");
    Fresh(); an.OnAuthenticated();
    Check(an.OnAuthenticated() == RequestOutcome.Ignored, "то же самое действие дважды подряд не повторяется");
    Fresh(); an.OnLaunchRequested(); an.OnAuthenticated(); an.Poke();
    Check(an.Poke() == RequestOutcome.Queued && an.Waiting.Count == 2, "одинаковые отложенные реакции не дублируются");
    Fresh(a => a.QueueLifetime = 0.5); an.OnLaunchFailed(); an.Poke();
    Tick(2.3);
    Check(an.Current == CharacterAnimation.Idle && an.Waiting.Count == 0, "устаревшая отложенная реакция отбрасывается, а не играет с опозданием");
    Fresh(a => a.MaxQueue = 2); an.OnLaunchFailed(); an.OnAuthenticated(); an.Poke();
    Check(an.Waiting.Count == 2 && an.OnLaunchRequested() == RequestOutcome.Ignored, "очередь ограничена и не растёт бесконечно");

    // ожидание загрузки: фон, который реакции временно перекрывают
    Fresh(); an.BeginLoading(); Tick(12);
    Check(an.Current == CharacterAnimation.LookAround && an.IsActive, "ожидание длится, пока идёт загрузка (дольше одного цикла)");
    an.OnLoadingCompleted(); Tick(0.1);
    Check(an.Current == CharacterAnimation.Happy, "завершение загрузки перекрывает ожидание");
    an.EndLoading(); Tick(2.2);
    Check(an.Current == CharacterAnimation.Idle, "ожидание не возвращается, раз загрузка закончилась");
    Tick(0.6);
    Check(!an.IsActive, "и вращение снова свободно");
    Fresh(); an.BeginLoading(); Tick(1); an.OnAuthenticated(); Tick(2.8);
    Check(an.Current == CharacterAnimation.LookAround, "если загрузка ещё идёт, после реакции ожидание возобновляется");
    an.EndLoading(); Tick(1.0);
    Check(an.Current == CharacterAnimation.Idle, "конец загрузки останавливает ожидание");

    // сценарии целиком
    Fresh();
    var anSeen = new List<CharacterAnimation>();
    void AnLog() { if (an.Current is { } c && (anSeen.Count == 0 || anSeen[^1] != c)) anSeen.Add(c); }
    an.OnLaunchRequested(); an.BeginLoading(); Tick(8, AnLog); an.OnLoadingCompleted(); an.EndLoading(); Tick(4, AnLog);
    Check(anSeen.SequenceEqual(new[] { CharacterAnimation.Happy, CharacterAnimation.LookAround, CharacterAnimation.Happy, CharacterAnimation.Idle }),
        "удачный запуск: радость → ожидание → радость → основной Idle", string.Join(",", anSeen));
    Tick(1);
    Check(!an.IsActive, "после удачного запуска персонаж успокаивается");
    Fresh(); anSeen.Clear();
    an.OnLaunchRequested(); an.BeginLoading(); Tick(0.7, AnLog); an.OnLaunchFailed(); an.EndLoading(); Tick(3, AnLog);
    Check(anSeen.SequenceEqual(new[] { CharacterAnimation.Happy, CharacterAnimation.Surprised, CharacterAnimation.Idle }), "неудачный запуск: радость → удивление → основной Idle, ожидание не возвращается", string.Join(",", anSeen));

    // долгое бездействие
    Fresh(a => a.IdleAfter = 10);
    Tick(9.5);
    Check(Calm(), "пока пользователь недавно что-то делал, второстепенный Idle не включается — играет основной");
    Tick(1.0);
    Check(an.Current == CharacterAnimation.IdleSecondary && an.IsActive, "долгое бездействие — второстепенный Idle");
    Tick(20);
    Check(an.Current == CharacterAnimation.IdleSecondary, "второстепенный Idle зациклен");
    an.NotifyActivity(); Tick(0.1);
    Check(an.Current == CharacterAnimation.Idle, "действие пользователя возвращает основной Idle");
    Tick(0.6);
    Check(!an.IsActive, "и вращение возвращается");
    Tick(10.5);
    Check(an.Current == CharacterAnimation.IdleSecondary, "через новый период бездействия второстепенный Idle включается снова");
    an.OnAuthenticated(); Tick(0.1);
    Check(an.Current == CharacterAnimation.Wave, "реакция важнее второстепенного Idle и перебивает его");
    Tick(2.7);
    Check(an.Current == CharacterAnimation.IdleSecondary, "после реакции второстепенный Idle продолжается, если пользователь всё ещё бездействует");
    an.BeginLoading(); Tick(0.1);
    Check(an.Current == CharacterAnimation.LookAround, "ожидание загрузки важнее второстепенного Idle");
    an.EndLoading(); Tick(0.1);
    Check(an.Current == CharacterAnimation.IdleSecondary, "после загрузки — снова второстепенный Idle");
    Fresh(a => a.IdleAfter = 10); an.Poke(); Tick(9.5);
    Check(an.Current != CharacterAnimation.IdleSecondary, "клик по персонажу считается действием пользователя");

    // выключенные анимации
    Fresh(); an.OnAuthenticated(); Tick(0.5); an.Enabled = false;
    Check(an.Current == null && an.Pose.IsNeutral() && !an.IsActive, "выключение мгновенно возвращает стойку и не занимает вращение");
    Check(an.OnAuthenticated() == RequestOutcome.Ignored && an.Waiting.Count == 0, "выключенный аниматор запросов не принимает");
    an.BeginLoading(); Tick(1);
    Check(an.Current == null && !an.IsActive, "и ожидание загрузки не включает");
    an.Enabled = true; an.EndLoading();
    Check(an.OnAuthenticated() == RequestOutcome.Started, "после включения работает снова");

    // страница не показывалась: Update не вызывали, реакция давно закончилась
    Fresh(); an.OnAuthenticated(); Tick(0.3);
    clk += 120; an.NotifyActivity(); an.Update();
    Check(an.Current == CharacterAnimation.Idle, "реакция, прошедшая пока экран был скрыт, не проигрывается с опозданием");
    Tick(1);
    Check(!an.IsActive, "после возвращения на экран поза плавно приходит в норму");
    var v0 = an.Version; Tick(1);
    Check(an.Version > v0, "основной Idle живой: Version растёт, поза дышит");
    an.Enabled = false; var v1 = an.Version; Tick(1);
    Check(an.Version == v1, "а у выключенного аниматора кадр перерисовывать не нужно (Version стоит)");

    // основной Idle: всегда играет и не занимает вращение, переходы к второстепенному и обратно плавные
    Fresh(a => a.IdleAfter = 100000); Tick(60);
    Check(an.Current == CharacterAnimation.Idle && !an.IsActive, "основной Idle играет по кругу сколько угодно долго и вращение не занимает");
    Check(CharacterPose.MaxDelta(an.Pose, default) < 4f, "и амплитуда у него остаётся маленькой");

    Fresh(a => a.IdleAfter = 10);
    float anJ = 0; var anP = an.Pose; var anSeen2 = new List<CharacterAnimation>();
    void Watch2() { anJ = MathF.Max(anJ, CharacterPose.MaxDelta(an.Pose, anP)); anP = an.Pose; if (an.Current is { } c && (anSeen2.Count == 0 || anSeen2[^1] != c)) anSeen2.Add(c); }
    Tick(12, Watch2); an.NotifyActivity(); Tick(4, Watch2);
    Check(anJ < 4f, "переходы между основным и второстепенным Idle без рывков", $"{anJ:F1}°/кадр");
    anJ = 0; an.OnAuthenticated(); Tick(5, Watch2);
    Check(anSeen2.SequenceEqual(new[] { CharacterAnimation.Idle, CharacterAnimation.IdleSecondary, CharacterAnimation.Idle, CharacterAnimation.Wave, CharacterAnimation.Idle }),
        "порядок: основной Idle → второстепенный (бездействие) → основной (действие) → Wave → основной", string.Join(",", anSeen2));
    Check(anJ < 13f, "вход в реакцию из Idle и возврат к нему плавные", $"{anJ:F1}°/кадр");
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

Title("Контент: шейдеры, датапаки, профили модов, совместимость");
{
    var st = new Settings();
    var fake = new IModProvider[] { new FakeProvider() };
    var inst = new Instance { Name = "content-test", McVersion = "1.20.1", Loader = LoaderType.Fabric };
    Directory.CreateDirectory(inst.GameDir);

    // Шейдеры и датапаки: папки и работа с файлами
    Check(ModService.ShaderPacksDir(inst).EndsWith("shaderpacks"), "шейдеры лежат в shaderpacks");
    var dp = new ModService(st, ContentKind.DataPack, fake);
    var threw = false;
    try { dp.Dir(inst); } catch (InvalidOperationException) { threw = true; }
    Check(threw, "датапаки без выбранного мира не работают");
    Directory.CreateDirectory(Path.Combine(ModService.SavesDir(inst), "World1"));
    Check(ModService.ListWorlds(inst).Contains("World1"), "миры инстанса находятся в saves");
    dp.World = "World1";
    Check(dp.Dir(inst) == ModService.DataPacksDir(inst, "World1") && dp.Dir(inst).EndsWith("datapacks"), "датапаки лежат в saves/<мир>/datapacks");
    dp.World = "../../evil";
    Check(!dp.Dir(inst).Contains(".."), "имя мира не выводит за пределы saves");
    dp.World = "World1";
    Directory.CreateDirectory(dp.Dir(inst));
    File.WriteAllText(Path.Combine(dp.Dir(inst), "magic.zip"), "x");
    var dps = dp.ListInstalled(inst);
    Check(dps.Count == 1 && dps[0].Source == "local", "датапак, положенный вручную, виден в списке");
    dp.SetEnabled(inst, dps[0], false);
    Check(File.Exists(Path.Combine(dp.Dir(inst), "magic.zip.disabled")) && dp.ListInstalled(inst)[0].Disabled, "датапак можно выключить");
    var dpOther = new ModService(st, ContentKind.DataPack, fake) { World = "World2" };
    Directory.CreateDirectory(Path.Combine(ModService.SavesDir(inst), "World2"));
    Check(dpOther.ListInstalled(inst).Count == 0, "у каждого мира свой набор датапаков");

    // Профили модов
    var mods = new ModService(st, ContentKind.Mod, fake);
    var profiles = new ModProfileService(mods);
    Directory.CreateDirectory(ModService.ModsDir(inst));
    foreach (var f in new[] { "a.jar", "b.jar", "c.jar" }) File.WriteAllText(Path.Combine(ModService.ModsDir(inst), f), "x");
    profiles.SaveCurrent(inst, "all");
    mods.SetEnabled(inst, mods.ListInstalled(inst).First(m => m.FileName == "b.jar"), false);
    var light = profiles.SaveCurrent(inst, "light");
    Check(light.Keys.Count == 2 && profiles.List(inst).Count == 2, "профиль запоминает только включённые моды");
    var r1 = profiles.Apply(inst, "all");
    Check(r1.Enabled == 1 && r1.Disabled == 0 && File.Exists(Path.Combine(ModService.ModsDir(inst), "b.jar")), "профиль «all» включает b.jar");
    var r2 = profiles.Apply(inst, "LIGHT");
    Check(r2.Disabled == 1 && File.Exists(Path.Combine(ModService.ModsDir(inst), "b.jar.disabled")), "профиль «light» выключает b.jar (имя без учёта регистра)");
    File.Delete(Path.Combine(ModService.ModsDir(inst), "c.jar"));
    var r3 = profiles.Apply(inst, "all");
    Check(r3.Missing == 1, "удалённый мод считается ненайденным, а не ломает применение");
    profiles.SaveCurrent(inst, "all");
    Check(profiles.List(inst).Count(p => p.Name == "all") == 1, "профиль с тем же именем заменяется");
    profiles.Delete(inst, "light");
    Check(profiles.List(inst).Count == 1, "профиль удаляется");
    threw = false;
    try { profiles.Apply(inst, "нет такого"); } catch (InvalidOperationException) { threw = true; }
    Check(threw, "несуществующий профиль даёт понятную ошибку");

    // Совместимость
    var inst2 = new Instance { Name = "compat-test", McVersion = "1.20.1", Loader = LoaderType.Fabric };
    Directory.CreateDirectory(ModService.ModsDir(inst2));
    foreach (var f in new[] { "alpha.jar", "beta.jar", "hand.jar" }) File.WriteAllText(Path.Combine(ModService.ModsDir(inst2), f), "x");
    JsonStore.Save(Path.Combine(inst2.GameDir, "lithium-mods.json"), new ModIndex
    {
        Mods =
        {
            new InstalledMod { Source = "Fake", ProjectId = "p1", Title = "Alpha", FileName = "alpha.jar", VersionId = "v0" },
            new InstalledMod { Source = "Fake", ProjectId = "p2", Title = "Beta", FileName = "beta.jar", VersionId = "v0" },
        }
    });
    var compat = new CompatibilityService(new ModService(st, ContentKind.Mod, fake));
    var rep = await compat.Check(inst2, "1.21", LoaderType.Fabric, null, default);
    Check(rep.Count(CompatState.Ready) == 1 && rep.Count(CompatState.NoBuild) == 1 && rep.Count(CompatState.Unknown) == 1, "совместимость: готов / нет сборки / вручную");
    var alpha = rep.Items.First(x => x.Mod.Title == "Alpha");
    Check(alpha.MissingDeps.SequenceEqual(new[] { "Library" }) && rep.WithMissingDeps == 1, "нехватка обязательной зависимости видна по названию");
    Check(rep.Items[0].State == CompatState.NoBuild || rep.Items[0].MissingDeps.Count > 0, "проблемные моды в отчёте идут первыми");
    var repOld = await compat.Check(inst2, "1.20.1", LoaderType.Fabric, null, default);
    Check(repOld.Count(CompatState.NoBuild) == 0, "под текущую версию сборки есть у всех");
    threw = false;
    try { await compat.Check(inst2, "1.21", LoaderType.Vanilla, null, default); } catch (InvalidOperationException) { threw = true; }
    Check(threw, "для Vanilla проверка не выполняется");
}

// ---------- режим "Lithium" ----------
Title("Режим Lithium");
{
    Check(LithiumMode.RamMb(3800L << 20) == 2048 && LithiumMode.RamMb(16000L << 20) == 4096, "память подбирается по объёму ОЗУ");
    var jvm = LithiumMode.JvmArgs(new[] { "-XX:+UseZGC", "-Xmx8G", "-Dkeep=1" });
    Check(string.Join(" ", jvm) == "-Dkeep=1 -XX:+UseG1GC -XX:MaxGCPauseMillis=200", "остаётся один сборщик мусора");

    var li = new Instance { Name = "li", McVersion = "1.21", Loader = LoaderType.Vanilla };
    Directory.CreateDirectory(li.GameDir);
    var opts = Path.Combine(li.GameDir, "options.txt");
    File.WriteAllText(opts, "renderClouds:\"true\"\nfov:0.5\n");
    var lsvc = new ModService(new Settings());
    var rep0 = await LithiumMode.Enable(li, lsvc, false, true, null, default);
    var on = File.ReadAllLines(opts);
    Check(rep0.ModsSkipped && on.Contains("renderClouds:\"false\"") && on.Contains("particles:1"), "Vanilla: только настройки");
    LithiumMode.Disable(li, lsvc);
    var off = File.ReadAllLines(opts);
    Check(off.SequenceEqual(new[] { "renderClouds:\"true\"", "fov:0.5" }), "выключение возвращает options.txt");
}

listener.Stop();
Console.WriteLine($"\nИтог: {pass} успешно, {fail} с ошибкой");
try { Directory.Delete(data, true); } catch { }
return fail == 0 ? 0 : 1;

/// <summary>Каталог-заглушка для проверок контента: проект p2 «не поддерживает» 1.21, у p1 есть обязательная зависимость dep1.</summary>
class FakeProvider : IModProvider
{
    public string Name => "Fake";

    public Task<List<ModEntry>> Search(string query, string mc, LoaderType loader, int offset, string sort, CancellationToken ct,
        ContentKind kind = ContentKind.Mod) => Task.FromResult(new List<ModEntry>());

    public Task<ModFile?> GetLatest(string projectId, string mc, LoaderType loader, CancellationToken ct, ContentKind kind = ContentKind.Mod) =>
        Task.FromResult<ModFile?>(projectId == "p2" && mc == "1.21"
            ? null
            : new ModFile("v1", projectId + ".jar", "https://example.invalid/" + projectId + ".jar", null, "SHA512",
                projectId == "p1" ? new List<string> { "dep1" } : new List<string>()));

    public Task<ModEntry?> GetProject(string projectId, CancellationToken ct) =>
        Task.FromResult<ModEntry?>(new ModEntry("Fake", projectId, projectId == "dep1" ? "Library" : projectId));
}
