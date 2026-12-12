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
    public string UiFont { get; set; } = "Inter";
    public string CustomFont { get; set; } = "";       // имя файла своего шрифта в папке fonts (пусто — не задан)
    public bool CheckUpdates { get; set; } = true;     // проверять обновления лаунчера при запуске
    public string SkippedUpdate { get; set; } = "";    // тег релиза, о котором напоминать не нужно
    public DateTime? LastUpdateCheck { get; set; }
    public bool AutoBackupWorlds { get; set; }         // копия миров перед каждым запуском игры
    public int AutoBackupKeep { get; set; } = 5;       // сколько автокопий хранить
    public bool Snow { get; set; } = true;            // падающий снег поверх интерфейса
    public int SnowDensity { get; set; } = 40;        // густота снега, 0…100
    public bool BgPattern { get; set; } = true;       // чёрно-белый растровый фон
    public bool BgShimmer { get; set; } = true;       // переливание фона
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
    public ModService Shaders { get; }
    public ModService DataPacks { get; }
    public ModProfileService ModProfiles { get; }
    public CompatibilityService Compat { get; }
    public ModpackService Modpacks { get; }
    public AchievementService Achievements { get; }
    public BackupService Backups { get; }
    public ConfigService Configs { get; }
    public UpdateService Updates { get; }

    public LauncherContext()
    {
        Accounts = new AccountService(Settings);
        Installer = new MinecraftInstaller(Versions);
        Skins = new SkinService(Settings, Accounts);
        Game = new GameService(Settings, Installer, Loaders, Java, Accounts, Instances, Skins);
        Mods = new ModService(Settings);
        Textures = new ModService(Settings, ContentKind.ResourcePack);
        Shaders = new ModService(Settings, ContentKind.ShaderPack);
        DataPacks = new ModService(Settings, ContentKind.DataPack);
        ModProfiles = new ModProfileService(Mods);
        Compat = new CompatibilityService(Mods);
        Modpacks = new ModpackService(Instances, () => Settings.CurseForgeKey);
        Achievements = new AchievementService();
        Backups = new BackupService();
        Configs = new ConfigService();
        Updates = new UpdateService();
    }
}
