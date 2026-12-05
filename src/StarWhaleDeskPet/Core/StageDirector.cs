using StarWhaleDeskPet.Native;

namespace StarWhaleDeskPet.Core;

public readonly record struct StageFrameState(
    StageMode Mode,
    PetCharacterId PrimaryCharacter,
    CharacterVisualPose PrimaryPose,
    CompanionHudSnapshot Hud,
    bool IsFarewellCompleted,
    bool TriggerFireworksBurst,
    int KeyBurstCount,
    int LeftKeyPulses,
    int RightKeyPulses,
    int CenterKeyPulses,
    bool MouseClicked,
    int[]? PressedKeyIndices = null,
    int AffectionBurstCount = 0,
    int LastAffectionGain = 0);

public enum PendingMenuDemoKind { None, RandomIdleAction, ExternalAction }

public sealed class StageDirector
{
    public const float SingleStageDipWidth = 368f;
    public const float StageDipHeight = 348f;
    public static readonly TimeSpan RapidClickWindow = TimeSpan.FromMilliseconds(450);

    private static readonly int[] FallbackLeftKeys = [1, 2, 3, 4, 5, 15, 16, 17, 18, 19, 29, 30, 31, 32, 33, 42, 43, 44, 45];
    private static readonly int[] FallbackRightKeys = [7, 8, 9, 10, 20, 21, 22, 23, 24, 34, 35, 36, 37, 47, 48, 49, 50];

    private readonly AppConfig _config;
    private readonly Random _fallbackKeyRng;
    private readonly CharacterController _whale;
    private readonly CharacterController _astra;
    private readonly CompanionService _companion;
    private bool _farewellActive;
    private PendingMenuDemoKind _pendingMenuDemo;
    private string? _pendingExternalActionId;
    private int _affectionBurstCount;
    private int _lastAffectionGain;
    private DateTime? _lastPetBodyClickTime;
    private PetCharacterId _lastPetBodyClickCharacter;

    public StageDirector(AppConfig config, Random? random = null, Action? persistConfig = null)
    {
        _config = config;
        var rng = random ?? new Random();
        _fallbackKeyRng = new Random(rng.Next());
        _whale = new CharacterController(PetCharacterId.Whale, new Random(rng.Next()));
        _astra = new CharacterController(PetCharacterId.Astra, new Random(rng.Next()));
        _companion = new CompanionService(config, persistConfig);

        SyncOwnershipFlags();
        GetController(_config.ActiveCharacter).TriggerEntrance();
    }

    public AppConfig Config => _config;
    public CompanionService Companion => _companion;
    public bool IsFarewellRunning => _farewellActive;
    public float CurrentStageDipWidth => SingleStageDipWidth * _config.Scale;
    public float CurrentStageDipHeight => StageDipHeight * _config.Scale;

    public CharacterController GetController(PetCharacterId id) =>
        id == PetCharacterId.Whale ? _whale : _astra;

    public void RequestFarewell()
    {
        if (_farewellActive) return;
        _farewellActive = true;
        _lastPetBodyClickTime = null;
        CancelPendingMenuDemo();
        _affectionBurstCount = 0;
        GetController(_config.ActiveCharacter).TriggerFarewell();
    }

    public void SyncExternalActionPool(
        PetCharacterId id,
        IReadOnlyList<string> actionIds,
        Func<string, float?>? durationResolver = null)
    {
        GetController(id).SetExternalActionPool(actionIds, durationResolver);
    }

    public void QueueMenuDemo(PendingMenuDemoKind demo)
    {
        if (!_farewellActive)
        {
            _pendingMenuDemo = demo;
            if (demo != PendingMenuDemoKind.ExternalAction)
            {
                _pendingExternalActionId = null;
            }
        }
    }

    public void QueueExternalActionDemo(string actionId)
    {
        if (!_farewellActive && !string.IsNullOrWhiteSpace(actionId))
        {
            _pendingMenuDemo = PendingMenuDemoKind.ExternalAction;
            _pendingExternalActionId = actionId;
        }
    }

    public void CancelPendingMenuDemo()
    {
        _pendingMenuDemo = PendingMenuDemoKind.None;
        _pendingExternalActionId = null;
    }

    public void TriggerTrayAffectionPoke(DateTime? now = null)
    {
        if (_farewellActive) return;
        CancelPendingMenuDemo();
        GetController(_config.ActiveCharacter).OnJellyPoke(HitZoneType.DragBody);
        RecordAffection(now ?? DateTime.Now);
    }

    private void RecordAffection(DateTime now)
    {
        _lastAffectionGain = _companion.RecordPat(now).Gain;
        _affectionBurstCount++;
    }

    public void HandleInteraction(in HitInteractionEvent evt, DateTime? now = null)
    {
        if (_farewellActive) return;
        var ctrl = GetController(evt.CharacterId);
        var timestamp = now ?? DateTime.Now;

        switch (evt.Kind)
        {
            case HitInteractionKind.DragStarted:
                _lastPetBodyClickTime = null;
                CancelPendingMenuDemo();
                ctrl.OnDragStart();
                break;
            case HitInteractionKind.DragDelta:
                _lastPetBodyClickTime = null;
                ctrl.OnDragDelta(evt.DeltaDipX, evt.DeltaDipY);
                break;
            case HitInteractionKind.DragEnded:
                _lastPetBodyClickTime = null;
                ctrl.OnDragRelease();
                break;
            case HitInteractionKind.DoubleClick:
            {
                float centerX = CurrentStageDipWidth * 0.53f;
                float ratio = (evt.LocalDipX - centerX) / MathF.Max(1f, CurrentStageDipWidth * 0.35f);
                _lastPetBodyClickTime = null;
                if (evt.ZoneType != HitZoneType.Keyboard)
                {
                    CancelPendingMenuDemo();
                    ctrl.OnRapidClickRandomAction(evt.ZoneType, ratio);
                    RecordAffection(timestamp);
                }
                else
                {
                    ctrl.OnJellyPoke(evt.ZoneType, ratio);
                }
                break;
            }
            case HitInteractionKind.Click:
            {
                float centerX = CurrentStageDipWidth * 0.53f;
                float ratio = (evt.LocalDipX - centerX) / MathF.Max(1f, CurrentStageDipWidth * 0.35f);
                if (evt.ZoneType != HitZoneType.Keyboard)
                {
                    CancelPendingMenuDemo();
                    bool isRapidSecondClick = _lastPetBodyClickTime is { } prevTime &&
                        _lastPetBodyClickCharacter == evt.CharacterId &&
                        timestamp - prevTime >= TimeSpan.Zero &&
                        timestamp - prevTime <= RapidClickWindow;
                    if (isRapidSecondClick)
                    {
                        _lastPetBodyClickTime = null;
                        ctrl.OnRapidClickRandomAction(evt.ZoneType, ratio);
                    }
                    else
                    {
                        _lastPetBodyClickTime = timestamp;
                        _lastPetBodyClickCharacter = evt.CharacterId;
                        ctrl.OnJellyPoke(evt.ZoneType, ratio);
                    }
                    RecordAffection(timestamp);
                }
                else
                {
                    _lastPetBodyClickTime = null;
                    ctrl.OnJellyPoke(evt.ZoneType, ratio);
                }
                break;
            }
        }
    }

    public StageFrameState Step(float dt, in FrameInputSummary input, DateTime now, long systemIdleMs, bool isPrivacyPaused,
        (float X, float Y)? physicalGazeTarget = null)
    {
        float wallDt = MathF.Max(0.001f, dt);

        _whale.ReducedMotion = _config.ReducedMotion;
        _astra.ReducedMotion = _config.ReducedMotion;

        bool triggerFireworks = false;
        var activeId = _config.ActiveCharacter;
        var primary = GetController(activeId);

        var acceptedInput = _farewellActive || isPrivacyPaused ? default : input;
        var resolvedIndices = ResolveKeyIndices(acceptedInput, _fallbackKeyRng);
        var resolvedInput = ReferenceEquals(resolvedIndices, acceptedInput.PressedKeyIndices)
            ? acceptedInput
            : acceptedInput with { PressedKeyIndices = resolvedIndices };

        if (!_farewellActive)
        {
            primary.ApplyInput(resolvedInput, now);
            if (physicalGazeTarget is { } gaze && !isPrivacyPaused && !_config.ReducedMotion)
            {
                primary.SetEyeGazeTarget(gaze.X, gaze.Y);
            }
        }

        var primaryPose = primary.Update(
            wallDt,
            now,
            _config.NightSleepStartHour,
            _config.NightSleepEndHour,
            systemIdleMs,
            isPrivacyPaused);

        if (!_farewellActive)
        {
            var reminders = _companion.Tick(wallDt, resolvedInput, now, activeId, isPrivacyPaused);
            foreach (var r in reminders)
            {
                primary.Say(r.Message, 4.8f);
                primaryPose = primaryPose with { Bubble = primary.CurrentBubble };
                if (r.CelebrateFireworks)
                {
                    triggerFireworks = true;
                }
            }
        }

        var frame = new StageFrameState(
            StageMode.Single,
            activeId,
            primaryPose,
            _companion.GetHudSnapshot(_farewellActive ? _config.PrivacyPaused : isPrivacyPaused),
            _farewellActive && primaryPose.FarewellProgress >= 0.999f,
            triggerFireworks,
            resolvedInput.TotalKeyPulses,
            resolvedInput.LeftKeyPulses,
            resolvedInput.RightKeyPulses,
            resolvedInput.CenterKeyPulses,
            resolvedInput.MouseClicks > 0,
            resolvedIndices,
            _affectionBurstCount,
            _affectionBurstCount > 0 ? _lastAffectionGain : 0);

        _affectionBurstCount = 0;
        var demo = _pendingMenuDemo;
        string? pendingExternalId = _pendingExternalActionId;
        CancelPendingMenuDemo();
        if (!_farewellActive && input.NonMenuKeyPulses == 0)
        {
            switch (demo)
            {
                case PendingMenuDemoKind.RandomIdleAction: primary.TriggerRandomIdleActionDemo(); break;
                case PendingMenuDemoKind.ExternalAction when !string.IsNullOrWhiteSpace(pendingExternalId):
                    primary.TriggerExternalActionDemo(pendingExternalId);
                    break;
            }
        }
        return frame;
    }

    private static int[]? ResolveKeyIndices(in FrameInputSummary input, Random rng)
    {
        if (input.TotalKeyPulses <= 0)
        {
            return input.PressedKeyIndices;
        }

        int mappedLeft = 0;
        int mappedRight = 0;
        int mappedCenter = 0;
        if (input.PressedKeyIndices is { Length: > 0 } existing)
        {
            for (int i = 0; i < existing.Length; i++)
            {
                int idx = existing[i];
                if (!KeyboardLayout63.IsValidIndex(idx)) continue;
                switch (KeyboardLayout63.Keys[idx].Zone)
                {
                    case InputZoneKind.LeftKeys: mappedLeft++; break;
                    case InputZoneKind.RightKeys: mappedRight++; break;
                    default: mappedCenter++; break;
                }
            }
        }

        int missingLeft = Math.Max(0, Math.Min(input.LeftKeyPulses - mappedLeft, 3));
        int missingRight = Math.Max(0, Math.Min(input.RightKeyPulses - mappedRight, 3));
        int missingCenter = Math.Max(0, Math.Min(input.CenterKeyPulses - mappedCenter, 2));
        if (missingLeft == 0 && missingRight == 0 && missingCenter == 0)
        {
            return input.PressedKeyIndices;
        }

        var list = new List<int>((input.PressedKeyIndices?.Length ?? 0) + missingLeft + missingRight + missingCenter);
        if (input.PressedKeyIndices is { Length: > 0 } src)
        {
            for (int i = 0; i < src.Length; i++)
            {
                if (KeyboardLayout63.IsValidIndex(src[i])) list.Add(src[i]);
            }
        }
        for (int i = 0; i < missingLeft; i++) list.Add(FallbackLeftKeys[rng.Next(FallbackLeftKeys.Length)]);
        for (int i = 0; i < missingRight; i++) list.Add(FallbackRightKeys[rng.Next(FallbackRightKeys.Length)]);
        for (int i = 0; i < missingCenter; i++) list.Add(KeyboardLayout63.SpaceKeyIndex);
        return list.ToArray();
    }

    private void SyncOwnershipFlags()
    {
        _whale.IsPrimaryTyper = _config.ActiveCharacter == PetCharacterId.Whale;
        _astra.IsPrimaryTyper = _config.ActiveCharacter == PetCharacterId.Astra;
    }
}
