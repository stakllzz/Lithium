namespace Lithium.Core;

public class Settings
{
    public string MsClientId { get; set; } = "";
    public string CurseForgeKey { get; set; } = "";
    public bool AutoJava { get; set; } = true;
    public string JavaPath { get; set; } = "";
    public int MinRamMb { get; set; } = 1024;
    public int MaxRamMb { get; set; } = 4096;
    public string JvmArgs { get; set; } = "-XX:+UseG1GC -XX:+ParallelRefProcEnabled -XX:MaxGCPauseMillis=200";
    public string? LastInstanceId { get; set; }
    public bool Animations { get; set; } = true;
    public string AccentColor { get; set; } = "#FFFFFF";
<<<<<<< HEAD
    public string UiFont { get; set; } = "Inter";
    public bool Snow { get; set; } = true;            // падающий снег поверх интерфейса
    public int SnowDensity { get; set; } = 40;        // густота снега, 0…100      // ключ шрифта интерфейса (FontTheme.All)
=======
    public string UiFont { get; set; } = "Inter";      // ключ шрифта интерфейса (FontTheme.All)
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    public string SkinServerUrl { get; set; } = "";   // общий сервер скинов (необязательно)
    public string Language { get; set; } = "";        // "ru" / "en"; пусто — по языку системы
    public bool SetupDone { get; set; }               // мастер первого запуска пройден или пропущен
    public bool LithiumFound { get; set; }            // пасхалка: таблица Менделеева за логотипом

    // Поведение при запуске и выходе
    public int OnLaunch { get; set; }          // 0 — оставить окно, 1 — свернуть на время игры
    public int OnExit { get; set; } = 1;       // 0 — ничего, 1 — вернуть окно, 2 — закрыть лаунчер
    public bool AutoLaunch { get; set; }       // запускать последний инстанс при открытии лаунчера

    // Discord Rich Presence
    public bool DiscordEnabled { get; set; }
    public string DiscordAppId { get; set; } = "";
    public string DiscordDetails { get; set; } = "Играет в Minecraft {version}";
    public string DiscordState { get; set; } = "{instance} · {loader}";
    public string DiscordIdleDetails { get; set; } = "В лаунчере";
    public string DiscordIdleState { get; set; } = "Выбирает, во что поиграть";
    public bool DiscordShowTimer { get; set; } = true;
    public string DiscordLargeImage { get; set; } = "";
    public string DiscordLargeText { get; set; } = "Lithium Launcher";
    public string DiscordButtonLabel { get; set; } = "";
    public string DiscordButtonUrl { get; set; } = "";

    public void Save() => JsonStore.Save(AppPaths.SettingsFile, this);
}

/// <summary>Единая точка сборки всех сервисов ядра.</summary>
public class LauncherContext
{
    public Settings Settings { get; } = JsonStore.Load<Settings>(AppPaths.SettingsFile);
    public InstanceStore Instances { get; } = new();
    public ServerStore Servers { get; } = new();
    public DiscordRpc Discord { get; } = new();
    public AccountService Accounts { get; }
    public VersionService Versions { get; } = new();
    public MinecraftInstaller Installer { get; }
    public JavaService Java { get; } = new();
    public LoaderService Loaders { get; } = new();
    public SkinService Skins { get; }
    public GameService Game { get; }
    public ModService Mods { get; }
    public ModService Textures { get; }
    public ModpackService Modpacks { get; }
<<<<<<< HEAD
    public AchievementService Achievements { get; }
=======
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047

    public LauncherContext()
    {
        Accounts = new AccountService(Settings);
        Installer = new MinecraftInstaller(Versions);
        Skins = new SkinService(Settings, Accounts);
        Game = new GameService(Settings, Installer, Loaders, Java, Accounts, Instances, Skins);
        Mods = new ModService(Settings);
        Textures = new ModService(Settings, ContentKind.ResourcePack);
<<<<<<< HEAD
        Modpacks = new ModpackService(Instances, () => Settings.CurseForgeKey);
        Achievements = new AchievementService();
=======
<<<<<<< HEAD
        Modpacks = new ModpackService(Instances, () => Settings.CurseForgeKey);
=======
        Modpacks = new ModpackService(Instances);
>>>>>>> ebf5081875869ccc7b963d10358789de15052bf3
>>>>>>> b0b98f195b93c2fbdfbbcbc6e19e8654e3fbe047
    }
}
