namespace StarWhaleDeskPet.Core;

public readonly record struct CompanionReminderEvent(
    string Title,
    string Message,
    PetCharacterId SuggestedSpeaker,
    bool CelebrateFireworks = false);

public readonly record struct CompanionHudSnapshot(
    int TodayKeystrokes,
    int BestBurstKpm,
    bool PomodoroActive,
    bool PomodoroIsBreak,
    int PomodoroRemainingSeconds,
    bool PrivacyPaused,
    int Happiness = 60,
    int TodayPats = 0);

public sealed class CompanionService
{
    private static readonly int[] Milestones = [100, 500, 1000, 2000, 5000, 10000, 20000];

    private readonly AppConfig _config;
    private readonly Action? _persistConfig;
    private float _waterActiveSeconds;
    private float _pomodoroRemainingSec;
    private bool _pomodoroRunning;
    private bool _pomodoroInBreak;
    private bool _dirtyStats;
    private float _persistCooldownSec;

    public CompanionService(AppConfig config, Action? persistConfig = null)
    {
        _config = config;
        _persistConfig = persistConfig;
        _pomodoroRunning = config.PomodoroEnabled;
        _pomodoroRemainingSec = config.PomodoroWorkMinutes * 60f;
        SyncBaselineMilestone();
    }

    private void SyncBaselineMilestone()
    {
        foreach (int milestone in Milestones)
        {
            if (_config.TodayStats.TotalKeystrokes >= milestone &&
                _config.TodayStats.LastMilestoneNotified < milestone)
            {
                _config.TodayStats.LastMilestoneNotified = milestone;
            }
        }
    }

    public bool IsPomodoroRunning => _pomodoroRunning;

    public void TogglePomodoro(bool enabled)
    {
        _config.PomodoroEnabled = enabled;
        _pomodoroRunning = enabled;
        _pomodoroInBreak = false;
        _pomodoroRemainingSec = _config.PomodoroWorkMinutes * 60f;
    }

    public void ResetPomodoro()
    {
        _pomodoroInBreak = false;
        _pomodoroRemainingSec = _config.PomodoroWorkMinutes * 60f;
    }

    public (int Happiness, int Gain, int TodayPats) RecordPat(DateTime now)
    {
        _config.EnsureTodayStatsBucket(now);
        var stats = _config.TodayStats;
        if (stats.TodayPats < int.MaxValue) stats.TodayPats++;
        int gain = Math.Clamp(100 - stats.Happiness, 0, 4);
        stats.Happiness += gain;
        _dirtyStats = true;
        return (stats.Happiness, gain, stats.TodayPats);
    }

    public List<CompanionReminderEvent> Tick(
        float dt,
        in FrameInputSummary input,
        DateTime now,
        PetCharacterId activeCharacter,
        bool isPrivacyPaused)
    {
        var events = new List<CompanionReminderEvent>();
        _config.EnsureTodayStatsBucket(now);

        if (!isPrivacyPaused && input.CountedKeystrokes > 0)
        {
            var stats = _config.TodayStats;
            int oldTotal = stats.TotalKeystrokes;
            stats.TotalKeystrokes = (int)Math.Min(int.MaxValue, (long)oldTotal + input.CountedKeystrokes);
            int crossedThresholds = stats.TotalKeystrokes / 120 - oldTotal / 120;
            stats.Happiness = Math.Min(100, stats.Happiness + crossedThresholds);
            int kpmInt = (int)Math.Round(input.RollingKeysPerMinute);
            if (kpmInt > _config.TodayStats.BestBurstKpm)
            {
                _config.TodayStats.BestBurstKpm = kpmInt;
            }

            _dirtyStats = true;

            foreach (int milestone in Milestones)
            {
                if (_config.TodayStats.TotalKeystrokes >= milestone &&
                    _config.TodayStats.LastMilestoneNotified < milestone)
                {
                    _config.TodayStats.LastMilestoneNotified = milestone;
                    string msg = activeCharacter == PetCharacterId.Whale
                        ? $"You reached {milestone} keystrokes today! Ocean bubbles for you."
                        : $"You reached {milestone} keystrokes! Time for starlight.";
                    events.Add(new CompanionReminderEvent("Typing milestone", msg, activeCharacter, CelebrateFireworks: true));
                    break;
                }
            }
        }

        if (_config.WaterReminderEnabled && !isPrivacyPaused)
        {
            if (input.HasAnyActivity)
            {
                _waterActiveSeconds += dt;
            }
            else if (_waterActiveSeconds > 0f)
            {
                _waterActiveSeconds += dt * 0.5f;
            }

            if (_waterActiveSeconds >= _config.WaterReminderMinutes * 60f)
            {
                _waterActiveSeconds = 0f;
                var speaker = activeCharacter == PetCharacterId.Whale ? PetCharacterId.Whale : PetCharacterId.Astra;
                string msg = speaker == PetCharacterId.Whale
                    ? "Time to sip some water and give your eyes a break."
                    : "A little starlight break: drink water and stretch.";
                events.Add(new CompanionReminderEvent("Water and eye break", msg, speaker));
            }
        }

        if (_pomodoroRunning && dt > 0f)
        {
            _pomodoroRemainingSec -= dt;
            while (_pomodoroRemainingSec <= 0f)
            {
                _pomodoroInBreak = !_pomodoroInBreak;
                float nextPhaseSec = (_pomodoroInBreak ? _config.PomodoroBreakMinutes : _config.PomodoroWorkMinutes) * 60f;
                _pomodoroRemainingSec += nextPhaseSec;
                if (_pomodoroInBreak)
                {
                    events.Add(new CompanionReminderEvent(
                        "Focus break",
                        $"Focus time is over. Take a {_config.PomodoroBreakMinutes}-minute break.",
                        PetCharacterId.Whale,
                        CelebrateFireworks: true));
                }
                else
                {
                    events.Add(new CompanionReminderEvent(
                        "Focus session",
                        $"Break over. A new {_config.PomodoroWorkMinutes}-minute focus session begins.",
                        PetCharacterId.Astra));
                }
            }
        }

        if (_dirtyStats)
        {
            _persistCooldownSec += dt;
            if (_persistCooldownSec >= 15f)
            {
                _persistCooldownSec = 0f;
                _dirtyStats = false;
                _persistConfig?.Invoke();
            }
        }

        return events;
    }

    public CompanionHudSnapshot GetHudSnapshot(bool isPrivacyPaused) =>
        new(
            _config.TodayStats.TotalKeystrokes,
            _config.TodayStats.BestBurstKpm,
            _pomodoroRunning,
            _pomodoroInBreak,
            Math.Max(0, (int)MathF.Ceiling(_pomodoroRemainingSec)),
            isPrivacyPaused,
            _config.TodayStats.Happiness,
            _config.TodayStats.TodayPats);
}
