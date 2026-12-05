using System.Text.Json;
using System.Text.Json.Serialization;

namespace StarWhaleDeskPet.Core;

public sealed class DailyKeystrokeStats
{
    public string DateKey { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public int TotalKeystrokes { get; set; }
    public int BestBurstKpm { get; set; }
    public int LastMilestoneNotified { get; set; }
    public int Happiness { get; set; } = 60;
    public int TodayPats { get; set; }
}

public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 2;

    public int ConfigSchemaVersion { get; set; } = CurrentSchemaVersion;
    public PetCharacterId ActiveCharacter { get; set; } = PetCharacterId.Whale;
    public StageMode StageMode { get; set; } = StageMode.Single;
    public float Scale { get; set; } = 1.0f;

    public string? AnchorScreenDeviceName { get; set; }

    public float MarginRightDip { get; set; } = 28f;

    public float MarginBottomDip { get; set; } = 12f;

    public bool PrivacyPaused { get; set; }
    public bool ShowKeycapLabels { get; set; } = true;
    public bool ReducedMotion { get; set; }
    public bool AlwaysOnTop { get; set; } = true;

    public float Opacity { get; set; } = 1.0f;

    public bool OfficeClickThrough { get; set; }

    public bool HoverSeeThrough { get; set; } = true;

    public bool EdgeSnapEnabled { get; set; } = true;

    public bool EdgeAutoHide { get; set; }

    public bool PomodoroEnabled { get; set; }
    public int PomodoroWorkMinutes { get; set; } = 25;
    public int PomodoroBreakMinutes { get; set; } = 5;

    public bool WaterReminderEnabled { get; set; } = true;
    public int WaterReminderMinutes { get; set; } = 45;

    public bool DuoAutoChatterEnabled { get; set; } = true;
    public int NightSleepStartHour { get; set; } = 23;
    public int NightSleepEndHour { get; set; } = 6;

    public DailyKeystrokeStats TodayStats { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string GetDefaultConfigDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "StarWhaleDeskPet.OSS");

    public static string GetDefaultConfigPath() =>
        Path.Combine(GetDefaultConfigDirectory(), "config.json");

    public static string GetConfigPathForCharacter(PetCharacterId character) =>
        Path.Combine(
            GetDefaultConfigDirectory(),
            character == PetCharacterId.Whale ? "config-whale.json" : "config-astra.json");

    public static AppConfig LoadForCharacter(PetCharacterId character, string? charConfigPath = null, string? legacyConfigPath = null)
    {
        string target = charConfigPath ?? GetConfigPathForCharacter(character);
        if (File.Exists(target))
        {
            var existing = Load(target);
            existing.ActiveCharacter = character;
            existing.StageMode = StageMode.Single;
            return existing;
        }

        var cfg = new AppConfig
        {
            ActiveCharacter = character,
            StageMode = StageMode.Single,
            MarginRightDip = character == PetCharacterId.Whale ? 24f : 408f
        };

        string legacy = legacyConfigPath ?? GetDefaultConfigPath();
        if (File.Exists(legacy))
        {
            var old = Load(legacy);
            cfg.PrivacyPaused = old.PrivacyPaused;
            cfg.Scale = old.Scale;
            cfg.ReducedMotion = old.ReducedMotion;
            cfg.AlwaysOnTop = old.AlwaysOnTop;
            cfg.PomodoroEnabled = old.PomodoroEnabled;
            cfg.PomodoroWorkMinutes = old.PomodoroWorkMinutes;
            cfg.PomodoroBreakMinutes = old.PomodoroBreakMinutes;
            cfg.WaterReminderEnabled = old.WaterReminderEnabled;
            cfg.WaterReminderMinutes = old.WaterReminderMinutes;
            cfg.NightSleepStartHour = old.NightSleepStartHour;
            cfg.NightSleepEndHour = old.NightSleepEndHour;

            if (old.ActiveCharacter == character)
            {
                cfg.AnchorScreenDeviceName = old.AnchorScreenDeviceName;
                cfg.MarginRightDip = old.MarginRightDip;
                cfg.MarginBottomDip = old.MarginBottomDip;
                cfg.TodayStats = old.TodayStats;
            }
            else
            {
                float stageFootprint = StageDirector.SingleStageDipWidth * old.Scale;
                if (MathF.Abs(cfg.MarginRightDip - old.MarginRightDip) < stageFootprint)
                {
                    cfg.AnchorScreenDeviceName = old.AnchorScreenDeviceName;
                    cfg.MarginBottomDip = old.MarginBottomDip;
                    cfg.MarginRightDip = old.MarginRightDip + stageFootprint + 16f;
                }
            }
        }

        cfg.Normalize();
        return cfg;
    }

    public static AppConfig Load(string? path = null)
    {
        string target = path ?? GetDefaultConfigPath();
        try
        {
            if (File.Exists(target))
            {
                string json = File.ReadAllText(target);
                using var doc = JsonDocument.Parse(json);
                bool hasSchemaVersion = doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(nameof(ConfigSchemaVersion), out _);
                var cfg = doc.RootElement.Deserialize<AppConfig>(JsonOptions);
                if (cfg is not null)
                {
                    if (!hasSchemaVersion)
                    {
                        cfg.ConfigSchemaVersion = 0;
                    }
                    cfg.Normalize();
                    return cfg;
                }
            }
        }
        catch
        {
        }

        var fallback = new AppConfig();
        fallback.Normalize();
        return fallback;
    }

    public void Normalize()
    {
        Scale = float.IsFinite(Scale) ? Math.Clamp(Scale, 0.6f, 1.5f) : 1.0f;
        Opacity = 1.0f;
        HoverSeeThrough = true;
        EdgeAutoHide = false;
        if (ConfigSchemaVersion < CurrentSchemaVersion)
        {
            OfficeClickThrough = false;
            ConfigSchemaVersion = CurrentSchemaVersion;
        }
        PomodoroWorkMinutes = Math.Clamp(PomodoroWorkMinutes, 5, 90);
        PomodoroBreakMinutes = Math.Clamp(PomodoroBreakMinutes, 1, 30);
        WaterReminderMinutes = Math.Clamp(WaterReminderMinutes, 15, 180);
        TodayStats ??= new DailyKeystrokeStats();
        EnsureTodayStatsBucket(DateTime.Now);
        TodayStats.Happiness = Math.Clamp(TodayStats.Happiness, 0, 100);
        TodayStats.TodayPats = Math.Max(0, TodayStats.TodayPats);
    }

    public void EnsureTodayStatsBucket(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd");
        if (!string.Equals(TodayStats.DateKey, today, StringComparison.Ordinal))
        {
            TodayStats = new DailyKeystrokeStats { DateKey = today };
        }
    }

    public void Save(string? path = null)
    {
        string target = path ?? GetDefaultConfigPath();
        string? dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string temp = target + ".tmp";
        string json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(temp, json);
        File.Move(temp, target, overwrite: true);
    }
}
