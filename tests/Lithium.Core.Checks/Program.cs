using Lithium.Core;
using Lithium.Core.Infra;
using Lithium.Core.Modding;
using Lithium.Core.Profiles;
<<<<<<< HEAD
using Lithium.Core.Achievements;
using Lithium.Core.Effects;
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
using System.IO.Compression;
using System.Net;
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
string cfFilesJson = "{\"data\":[]}", cfModsJson = "{\"data\":[]}";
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

<<<<<<< HEAD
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

=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
listener.Stop();
Console.WriteLine($"\nИтог: {pass} успешно, {fail} с ошибкой");
try { Directory.Delete(data, true); } catch { }
return fail == 0 ? 0 : 1;
