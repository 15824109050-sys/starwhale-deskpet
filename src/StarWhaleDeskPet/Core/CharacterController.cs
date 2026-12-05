namespace StarWhaleDeskPet.Core;

public sealed class SpringFloat
{
    public float Value { get; private set; }
    public float Target { get; set; }
    public float Velocity { get; private set; }

    private readonly float _stiffness;
    private readonly float _damping;

    public SpringFloat(float initial = 0f, float stiffness = 240f, float damping = 18f)
    {
        Value = initial;
        Target = initial;
        _stiffness = stiffness;
        _damping = damping;
    }

    public void Impulse(float velocityDelta) => Velocity += velocityDelta;

    public void Deform(float value, float velocity = 0f)
    {
        Value = value;
        Velocity = velocity;
    }

    public void Snap(float value)
    {
        Value = value;
        Target = value;
        Velocity = 0f;
    }

    public void Step(float dt)
    {
        dt = Math.Clamp(dt, 0.001f, 0.05f);
        float force = (Target - Value) * _stiffness;
        Velocity = (Velocity + force * dt) * MathF.Exp(-_damping * dt);
        Value += Velocity * dt;
    }
}

public readonly record struct SpeechBubbleState(
    string Text,
    float RemainingSeconds,
    float TotalSeconds,
    bool IsComicStamp = false,
    bool IsVerticalStamp = false);

public readonly record struct CharacterVisualPose(
    PetCharacterId CharacterId,
    CharacterActivity Activity,
    CharacterExpression Expression,
    IdleActionKind IdleAction,
    float IdleActionProgress,
    float OffsetXDip,
    float OffsetYDip,
    float ScaleX,
    float ScaleY,
    float TiltDeg,
    float ChairOffsetXDip,
    float ChairTiltDeg,
    bool ShowSwivelChair,
    float LeftHandCycle,
    float RightHandCycle,
    float MouseRatioX,
    float MouseRatioY,
    float Opacity,
    float FarewellProgress,
    float KnockRipplePhase,
    bool IsSweating,
    bool IsSleeping,
    bool IsSlacking,
    SpeechBubbleState? Bubble,
    int LeftHandKeyIndex = -1,
    int RightHandKeyIndex = -1,
    float TailWagPhase = 0f,
    float TailWagAmplitude = 0f,
    float EyeGazeX = 0f,
    float EyeGazeY = 0f,
    string? ExternalActionId = null,
    float ExternalActionElapsedSec = 0f,
    float ExternalActionBlend = 0f,
    float EyeBlinkAmount = 0f,
    float LeftEarAngleDeg = 0f,
    float LeftEarBend = 0f,
    float RightEarAngleDeg = 0f,
    float RightEarBend = 0f,
    float TailFlickImpulse = 0f,
    float EarTailBlend = 1f);

/// <summary>Coordinates spring motion, typing gestures, and action playback for one pet.</summary>
public sealed class CharacterController
{
    public const float RandomActionMinIntervalSec = 115f;
    public const float RandomActionMaxIntervalSec = 125f;
    public const float NaturalTypingGapSec = 2.5f;
    public const float ActionCrossfadeSec = 0.22f;

    private const float HandStrikeDurationSec = 0.21f;
    // Always render one full contact frame at phase 0.58 before starting a queued keystroke.
    internal const float HandContactCycle = 0.58f;
    private const float HandContactAge = HandStrikeDurationSec * HandContactCycle;
    private const float FadeOutSeconds = 0.65f;
    private const float BlinkDurationSec = 0.15f;
    private static readonly int[] DefaultLeftKeys = [1, 2, 3, 4, 5, 15, 16, 17, 18, 19, 29, 30, 31, 32, 33, 42, 43, 44, 45];
    private static readonly int[] DefaultRightKeys = [7, 8, 9, 10, 20, 21, 22, 23, 24, 34, 35, 36, 37, 47, 48, 49, 50];

    private readonly Random _random;
    private readonly OrganicEarTailAnimator _earTail;
    private readonly SpringFloat _jellyY = new(1f, 220f, 20f);
    private readonly SpringFloat _tiltDeg = new(0f, 205f, 21.5f);
    private readonly SpringFloat _chairSlideX = new(0f, 150f, 15f);

    private float _elapsed;
    private float _stateTimer;
    private float _idleSeconds;
    private float _sinceLastTypingSec;
    private float _companionActionCooldownSec;
    private IdleActionKind _currentIdleAction = IdleActionKind.None;
    private float _idleActionDurationSec = 4.2f;

    private string[] _externalActionIds = Array.Empty<string>();
    private Func<string, float?>? _externalActionDurationResolver;
    private string? _activeExternalActionId;
    private string? _lastExternalActionId;
    private float _externalActionElapsedSec;
    private float _externalActionBlend;
    private string? _fadingOutExternalActionId;
    private float _fadingOutExternalElapsedSec;
    private float _fadingOutExternalBlend;

    private float _nextBlinkCountdownSec;
    private float _blinkAgeSec = -1f;

    private bool _isManualIdleDemo;
    private float _manualIdleClickShieldSec;
    private float _affectionTailTimer;
    private float _eyeTargetX;
    private float _eyeTargetY;
    private float _eyeGazeX;
    private float _eyeGazeY;
    private float _knockRipplePhase;
    private float _typingBounceCooldown;

    private float _leftStrikeAge = 99f;
    private float _rightStrikeAge = 99f;
    private int _leftLockedKeyIndex = 30;  // S
    private int _rightLockedKeyIndex = 36; // K
    private int _leftPendingKeyIndex = -1;
    private int _rightPendingKeyIndex = -1;
    private bool _leftHasPendingStrike;
    private bool _rightHasPendingStrike;
    private bool _leftContactDelivered = true;
    private bool _rightContactDelivered = true;
    private bool _hadInputThisFrame;
    private bool _handToggle;

    private float _mouseX = 0.5f;
    private float _mouseY = 0.5f;
    private float _dragVelX;
    private float _dragVelY;
    private bool _isDragging;

    private float _expressionOverrideTimer;
    private CharacterExpression? _expressionOverride;
    private float _farewellProgress;
    private bool _showFarewellCushion;
    private bool _farewellFirstStep;
    private SpeechBubbleState? _bubble;

    public PetCharacterId CharacterId { get; }
    public CharacterActivity Activity { get; private set; } = CharacterActivity.Idle;
    public CharacterExpression Expression { get; private set; } = CharacterExpression.Normal;
    public IdleActionKind CurrentIdleAction => _currentIdleAction;
    public string? CurrentExternalActionId => _activeExternalActionId;
    public IReadOnlyList<string> ExternalActionIds => _externalActionIds;
    public float NextRandomActionCooldownSeconds => _companionActionCooldownSec;
    public float FarewellProgress => _farewellProgress;
    internal SpeechBubbleState? CurrentBubble => _bubble;
    internal OrganicEarTailAnimator EarTailAnimator => _earTail;
    public bool IsPrimaryTyper { get; set; }
    public bool ReducedMotion { get; set; }
    private bool ShowChairCushion => Activity == CharacterActivity.LongIdle
        || (Activity == CharacterActivity.IdleAction && _activeExternalActionId is null && _currentIdleAction == IdleActionKind.StretchAndSway)
        || MathF.Abs(_chairSlideX.Value) > 1.5f;

    public CharacterController(PetCharacterId characterId, Random? random = null)
    {
        CharacterId = characterId;
        _random = random ?? new Random((int)characterId * 7919 + Environment.TickCount);
        _earTail = new OrganicEarTailAnimator(characterId, _random);
        ScheduleNextCompanionAction();
        _nextBlinkCountdownSec = 3.8f + (float)_random.NextDouble() * 3.0f;
    }

    public void SetExternalActionPool(IReadOnlyList<string> actionIds, Func<string, float?>? durationResolver = null)
    {
        _externalActionIds = actionIds is { Count: > 0 }
            ? actionIds.Where(static id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : Array.Empty<string>();
        _externalActionDurationResolver = durationResolver;
    }

    public void TriggerEntrance()
    {
        Activity = CharacterActivity.Entrance;
        Expression = CharacterExpression.Normal;
        _currentIdleAction = IdleActionKind.None;
        ClearActiveExternalAction(fadeOut: false);
        _stateTimer = 0f;
        _idleSeconds = 0f;
        _sinceLastTypingSec = 0f;
        ScheduleNextCompanionAction();
        SayComic(CharacterId == PetCharacterId.Whale ? "Surfacing!" : "The stars are aligned!", 1.7f);
        _jellyY.Snap(1f);
    }

    public void TriggerFarewell()
    {
        if (Activity == CharacterActivity.Farewell) return;
        _showFarewellCushion = ShowChairCushion;
        Activity = CharacterActivity.Farewell;
        Expression = CharacterExpression.Cheer;
        _expressionOverride = null;
        _expressionOverrideTimer = 0f;
        _currentIdleAction = IdleActionKind.None;
        ClearActiveExternalAction(fadeOut: false);
        _isDragging = false;
        _stateTimer = 0f;
        _farewellProgress = 0f;
        _farewellFirstStep = true;
        ClearManualDemo();
        _bubble = null;
        _chairSlideX.Snap(_chairSlideX.Value);
        _jellyY.Target = 1f;
        _tiltDeg.Target = 0f;
        if (!ReducedMotion) _jellyY.Impulse(-0.85f);
    }

    public bool TriggerRandomIdleActionDemo()
    {
        if (Activity == CharacterActivity.Farewell) return false;
        if (!StartNextRandomAction())
        {
            return false;
        }
        ProtectManualIdleDemo();
        ScheduleNextCompanionAction();
        return true;
    }

    public bool TriggerExternalActionDemo(string actionId)
    {
        if (Activity == CharacterActivity.Farewell || string.IsNullOrWhiteSpace(actionId)) return false;
        if (!TryStartExternalAction(actionId, isManualPreview: true))
        {
            return false;
        }
        ProtectManualIdleDemo();
        ScheduleNextCompanionAction();
        return true;
    }

    public bool OnRapidClickRandomAction(HitZoneType zone, float offsetRatioFromCenter = 0f)
    {
        if (Activity == CharacterActivity.Farewell) return false;

        _idleSeconds = 0f;
        _sinceLastTypingSec = 0f;
        _hadInputThisFrame = false;
        _affectionTailTimer = 1.8f;

        if (StartNextRandomAction())
        {
            ProtectManualIdleDemo();
            ScheduleNextCompanionAction();
            return true;
        }

        // Keep the interaction spring and idle pose when the pet has no animation clips.
        OnJellyPoke(zone, offsetRatioFromCenter);
        ScheduleNextCompanionAction();
        return false;
    }

    private void ProtectManualIdleDemo()
    {
        _isManualIdleDemo = true;
        _manualIdleClickShieldSec = 1.2f;
    }

    private void ClearManualDemo()
    {
        _isManualIdleDemo = false;
        _manualIdleClickShieldSec = 0f;
    }

    public void SetEyeGazeTarget(float x, float y)
    {
        _eyeTargetX = Math.Clamp(x, -1f, 1f);
        _eyeTargetY = Math.Clamp(y, -1f, 1f);
    }

    public void Say(string text, float durationSec = 3.6f)
    {
        if (Activity == CharacterActivity.Farewell) return;
        _bubble = new SpeechBubbleState(text, durationSec, durationSec, IsComicStamp: false, IsVerticalStamp: false);
    }

    public void SayComic(string text, float durationSec = 1.8f, bool vertical = false)
    {
        _bubble = new SpeechBubbleState(text, durationSec, durationSec, IsComicStamp: true, IsVerticalStamp: vertical);
    }

    public void OnJellyPoke(HitZoneType zone, float offsetRatioFromCenter = 0f)
    {
        if (Activity == CharacterActivity.Farewell) return;

        if (zone != HitZoneType.Keyboard) ResetIdleAfterDirectInteraction();

        if (!_isDragging) _jellyY.Target = 1f;
        _jellyY.Deform(0.935f, 0.85f);
        float pokeSide = Math.Clamp(offsetRatioFromCenter, -1f, 1f);
        if (MathF.Abs(pokeSide) < 0.12f) pokeSide = _random.Next(2) == 0 ? -0.6f : 0.6f;
        _tiltDeg.Impulse(-pokeSide * 13f);
        if (zone == HitZoneType.Keyboard)
        {
            _earTail.OnTypingOrClickPulse(isKeyPulse: false, isMouseClick: true, leftSideBias: pokeSide < 0f);
            return;
        }

        _affectionTailTimer = 1.8f;
        bool tail = zone == HitZoneType.TouchTailOrEar;
        _earTail.OnAffectionOrPoke(touchedTailOrEar: tail);
        _expressionOverride = tail ? CharacterExpression.Startled : CharacterExpression.Cheer;
        _expressionOverrideTimer = 1.25f;
        Say((CharacterId, tail) switch
        {
            (PetCharacterId.Whale, true) => "My tail is ticklish!",
            (PetCharacterId.Whale, false) => "A head pat! You made my day.",
            (PetCharacterId.Astra, true) => "Meow! My tail is shy.",
            _ => "Head pats make me happy!"
        }, 2.4f);
    }

    private void ResetIdleAfterDirectInteraction()
    {
        ClearManualDemo();
        ClearActiveExternalAction(fadeOut: true);
        _idleSeconds = 0f;
        _sinceLastTypingSec = 0f;
        _hadInputThisFrame = true;
        _currentIdleAction = IdleActionKind.None;
        _chairSlideX.Target = 0f;

        if (Activity is CharacterActivity.IdleAction or CharacterActivity.Sleep or CharacterActivity.LongIdle)
        {
            Activity = CharacterActivity.Idle;
            Expression = CharacterExpression.Normal;
            _stateTimer = 0f;
            _bubble = null;
        }
    }

    public void OnDragStart()
    {
        if (Activity == CharacterActivity.Farewell) return;
        ResetIdleAfterDirectInteraction();
        _isDragging = true;
        _dragVelX = 0f;
        _dragVelY = 0f;
        _jellyY.Target = 1.04f;
    }

    public void OnDragDelta(float deltaDipX, float deltaDipY)
    {
        if (Activity == CharacterActivity.Farewell) return;
        _isDragging = true;
        _dragVelX = _dragVelX * 0.55f + deltaDipX * 0.45f;
        _dragVelY = _dragVelY * 0.55f + deltaDipY * 0.45f;

        if (!ReducedMotion)
        {
            _tiltDeg.Target = Math.Clamp(-_dragVelX * 1.15f, -6f, 6f);
            float stretch = 1f + Math.Clamp(MathF.Abs(_dragVelY) * 0.012f, 0f, 0.06f);
            _jellyY.Target = stretch;
        }
    }

    public void OnDragRelease()
    {
        if (!_isDragging) return;
        _isDragging = false;
        _tiltDeg.Target = 0f;
        _jellyY.Target = 1f;

        if (Activity == CharacterActivity.Farewell) return;
        _jellyY.Deform(0.95f, 0.85f);
        _tiltDeg.Impulse(Math.Clamp(_dragVelX * 0.9f, -12f, 12f));
    }

    public void ApplyInput(in FrameInputSummary input, DateTime now)
    {
        if (Activity == CharacterActivity.Farewell)
        {
            return;
        }

        bool shieldClick = _manualIdleClickShieldSec > 0f || _isManualIdleDemo;
        bool shieldMove = _isManualIdleDemo;
        if (input.MouseMoved)
        {
            SetEyeGazeTarget((input.LatestMouseRatioX - 0.5f) * 2f, (input.LatestMouseRatioY - 0.5f) * 2f);
        }
        if (input.MouseMoved && !shieldMove)
        {
            _mouseX = input.LatestMouseRatioX;
            _mouseY = input.LatestMouseRatioY;
        }

        if (!IsPrimaryTyper)
        {
            return;
        }

        bool shieldMenuKey = _isManualIdleDemo;
        bool hasInterruptingKey = shieldMenuKey ? input.NonMenuKeyPulses > 0 : input.TotalKeyPulses > 0;
        int mouseClicks = shieldClick ? 0 : input.MouseClicks;
        bool hasInterruptingKeyOrClick = hasInterruptingKey || mouseClicks > 0;
        bool hasAny = hasInterruptingKeyOrClick || (!shieldMove && input.MouseMoved) ||
            (!shieldClick && !shieldMove && !shieldMenuKey && input.HasAnyActivity);

        if (hasInterruptingKey) _expressionOverride = null;
        if (hasAny)
        {
            bool wasDeepIdle = Activity is CharacterActivity.Sleep or CharacterActivity.LongIdle;
            bool wasIdleAction = Activity == CharacterActivity.IdleAction;

            ClearManualDemo();
            ClearActiveExternalAction(fadeOut: true);
            _idleSeconds = 0f;
            if (hasInterruptingKeyOrClick)
            {
                _sinceLastTypingSec = 0f;
            }
            _hadInputThisFrame = true;
            _currentIdleAction = IdleActionKind.None;
            _chairSlideX.Target = 0f;

            if (wasDeepIdle)
            {
                Activity = CharacterActivity.Startled;
                Expression = CharacterExpression.Startled;
                _stateTimer = 0f;
                if (!_isDragging) _jellyY.Target = 1f;
                _jellyY.Deform(0.955f, 1.0f);
                _earTail.OnStartled();
                Say(CharacterId == PetCharacterId.Whale
                    ? "Whoa! Back to work!"
                    : "Meow! Back to work!", 2.1f);
            }
            else if (wasIdleAction)
            {
                Activity = CharacterActivity.Idle;
                _stateTimer = 0f;
            }
        }

        if (input.TotalKeyPulses > 0 || mouseClicks > 0)
        {
            if (hasInterruptingKeyOrClick && Activity is not (CharacterActivity.Entrance or CharacterActivity.Startled))
            {
                Activity = CharacterActivity.Typing;
                _stateTimer = 0f;
            }

            bool leftTouched = false;
            bool rightTouched = false;
            bool sawCenterIndex = false;

            if (input.PressedKeyIndices is { Length: > 0 } indices)
            {
                for (int i = 0; i < indices.Length; i++)
                {
                    int idx = indices[i];
                    if (!KeyboardLayout63.IsValidIndex(idx)) continue;

                    var zone = KeyboardLayout63.Keys[idx].Zone;
                    if (zone == InputZoneKind.LeftKeys)
                    {
                        EnqueueHandStrike(isLeft: true, idx);
                        leftTouched = true;
                    }
                    else if (zone == InputZoneKind.RightKeys)
                    {
                        EnqueueHandStrike(isLeft: false, idx);
                        rightTouched = true;
                    }
                    else
                    {
                        sawCenterIndex = true;
                        bool useLeft = ChooseHandForCenterKey(leftTouched, rightTouched);
                        EnqueueHandStrike(useLeft, idx);
                        if (useLeft) leftTouched = true;
                        else rightTouched = true;
                    }
                }
            }

            if (!leftTouched && input.LeftKeyPulses > 0)
            {
                EnqueueHandStrike(isLeft: true, -1);
                leftTouched = true;
            }
            if (!rightTouched && input.RightKeyPulses > 0)
            {
                EnqueueHandStrike(isLeft: false, -1);
                rightTouched = true;
            }
            if (!sawCenterIndex && input.CenterKeyPulses > 0)
            {
                bool useLeft = ChooseHandForCenterKey(leftTouched, rightTouched);
                EnqueueHandStrike(useLeft, KeyboardLayout63.SpaceKeyIndex);
                if (useLeft) leftTouched = true;
                else rightTouched = true;
            }

            int left = input.LeftKeyPulses;
            int right = input.RightKeyPulses;

            if (hasInterruptingKeyOrClick)
            {
                _earTail.OnTypingOrClickPulse(
                    isKeyPulse: hasInterruptingKey,
                    isMouseClick: mouseClicks > 0,
                    leftSideBias: left > right || (left == right && _handToggle));

                if (hasInterruptingKey && input.TotalKeyPulses > 0 && !ReducedMotion && _typingBounceCooldown <= 0f)
                {
                    _typingBounceCooldown = 0.16f;
                    _jellyY.Impulse(-0.24f);
                    _tiltDeg.Impulse(left > right ? -4.8f : (right > left ? 4.8f : (_handToggle ? -3.6f : 3.6f)));
                }

                if (Activity != CharacterActivity.Startled)
                {
                    Expression = input.RollingKeysPerMinute >= 210
                        ? CharacterExpression.Sweat
                        : (input.RollingKeysPerMinute >= 70 ? CharacterExpression.Focused : CharacterExpression.Normal);
                }
            }
        }
    }

    public CharacterVisualPose Update(float dt, DateTime now, int nightStartHour, int nightEndHour, long systemIdleMs, bool isPrivacyPaused = false)
    {
        float animDt = float.IsFinite(dt) ? Math.Clamp(dt, 0.001f, 0.05f) : 0.016f;
        _elapsed += animDt;
        _stateTimer += animDt;
        if (_typingBounceCooldown > 0f) _typingBounceCooldown = MathF.Max(0f, _typingBounceCooldown - animDt);
        AdvanceHandStrike(animDt, ref _leftStrikeAge, ref _leftLockedKeyIndex, ref _leftPendingKeyIndex, ref _leftHasPendingStrike, ref _leftContactDelivered);
        AdvanceHandStrike(animDt, ref _rightStrikeAge, ref _rightLockedKeyIndex, ref _rightPendingKeyIndex, ref _rightHasPendingStrike, ref _rightContactDelivered);

        if (_bubble is { } b)
        {
            float rem = b.RemainingSeconds - animDt;
            _bubble = rem > 0f ? b with { RemainingSeconds = rem } : null;
        }

        if (_expressionOverrideTimer > 0f)
        {
            _expressionOverrideTimer = MathF.Max(0f, _expressionOverrideTimer - animDt);
            if (_expressionOverrideTimer <= 0f)
            {
                _expressionOverride = null;
            }
        }

        UpdateLifecycleAndArbitration(animDt, dt, now, nightStartHour, nightEndHour, systemIdleMs, isPrivacyPaused);
        _affectionTailTimer = MathF.Max(0f, _affectionTailTimer - animDt);

        _jellyY.Step(animDt);
        _tiltDeg.Step(animDt);
        _chairSlideX.Step(animDt);

        float opacity = 1f;
        float extraOffsetX = 0f;
        float extraOffsetY = 0f;
        float extraTilt = 0f;
        float extraScaleY = 0f;
        float chairTilt = 0f;
        bool showSwivelChair = Activity == CharacterActivity.Farewell ? _showFarewellCushion : ShowChairCushion;

        if (Activity == CharacterActivity.Entrance)
        {
            float t = Math.Clamp(_stateTimer / 1.05f, 0f, 1f);
            extraOffsetY = 56f * MathF.Pow(1f - t, 5f);
            opacity = Math.Clamp(t * 1.45f, 0f, 1f);
        }
        else if (Activity == CharacterActivity.LongIdle)
        {
            float sway = MathF.Sin(_stateTimer * 3.1f);
            chairTilt = sway * 5.2f;
            extraTilt = sway * 4.0f;
            extraOffsetY = MathF.Abs(sway) * -2.8f;
        }
        else if (Activity == CharacterActivity.Farewell)
        {
            float t = _farewellProgress;
            opacity = 1f - t * t * (3f - 2f * t);
        }
        else if (Activity == CharacterActivity.IdleAction)
        {
            ComputeIdleActionMotion(ref extraOffsetX, ref extraOffsetY, ref extraTilt, ref extraScaleY, ref chairTilt);
        }

        float breathRate = Activity == CharacterActivity.Sleep ? 1.15f : 1.55f;
        float breathAmp = ReducedMotion ? 0.0025f : (Activity == CharacterActivity.Sleep ? 0.0045f : 0.0055f);
        float breath = (MathF.Sin(_elapsed * breathRate) * 0.82f + MathF.Sin(_elapsed * breathRate * 2f + 0.6f) * 0.18f) * breathAmp;

        bool externalVisualActive = _activeExternalActionId is not null;
        float rawScaleY = externalVisualActive
            ? 1f
            : Math.Clamp(_jellyY.Value + breath + extraScaleY, 0.955f, 1.045f);
        float rawScaleX = externalVisualActive
            ? 1f
            : (1f - (rawScaleY - 1f) * 0.45f);

        if (!externalVisualActive && Activity == CharacterActivity.IdleAction && _currentIdleAction == IdleActionKind.KnockGlass)
        {
            float p = Math.Clamp(_stateTimer / _idleActionDurationSec, 0f, 1f);
            float zoom = MathF.Min(1.045f / rawScaleY, 1f + MathF.Sin(p * MathF.PI) * 0.028f);
            rawScaleX *= zoom;
            rawScaleY *= zoom;
        }

        float blinkAmount = AdvanceEyeBlink(animDt, externalVisualActive || ReducedMotion ||
            Activity is CharacterActivity.Sleep or CharacterActivity.Farewell or CharacterActivity.Startled ||
            (Activity == CharacterActivity.IdleAction && _currentIdleAction == IdleActionKind.SipMilkTea));

        float leftCycle = _leftStrikeAge <= HandStrikeDurationSec ? (_leftStrikeAge / HandStrikeDurationSec) : -1f;
        float rightCycle = _rightStrikeAge <= HandStrikeDurationSec ? (_rightStrikeAge / HandStrikeDurationSec) : -1f;

        var finalExpr = _expressionOverride ?? Expression;
        float idleActionProg = Activity == CharacterActivity.IdleAction
            ? Math.Clamp(_stateTimer / MathF.Max(0.1f, _idleActionDurationSec), 0f, 1f)
            : 0f;

        string? outputExternalId = _activeExternalActionId ?? _fadingOutExternalActionId;
        float outputExternalElapsed = _activeExternalActionId is not null ? _externalActionElapsedSec : _fadingOutExternalElapsedSec;
        float outputExternalBlend = _activeExternalActionId is not null ? _externalActionBlend : _fadingOutExternalBlend;

        float wallClockDt = float.IsFinite(dt) && dt > 0f ? MathF.Max(animDt, dt) : animDt;
        var earTail = _earTail.Update(
            animDt,
            Activity,
            _sinceLastTypingSec,
            affectionActive: _affectionTailTimer > 0f,
            reducedMotion: ReducedMotion,
            externalActionBlend: outputExternalBlend,
            wallDt: wallClockDt);

        bool gazeResting = isPrivacyPaused || ReducedMotion ||
            Activity is CharacterActivity.Sleep or CharacterActivity.Farewell ||
            (Activity == CharacterActivity.IdleAction && _currentIdleAction == IdleActionKind.SipMilkTea) ||
            (CharacterId == PetCharacterId.Whale &&
                (Activity == CharacterActivity.LongIdle || finalExpr == CharacterExpression.Cheer));
        if (gazeResting) SetEyeGazeTarget(0f, 0f);
        float gazeBlend = 1f - MathF.Exp(-10.5f * animDt);
        _eyeGazeX += (_eyeTargetX - _eyeGazeX) * gazeBlend;
        _eyeGazeY += (_eyeTargetY - _eyeGazeY) * gazeBlend;
        float gazeLean = (!gazeResting && !_isDragging && Activity is CharacterActivity.Idle or CharacterActivity.Typing)
            ? _eyeGazeX * 0.72f
            : 0f;
        float tiltLimit = _isDragging ? 5.5f : 3.2f;

        return new CharacterVisualPose(
            CharacterId,
            Activity,
            finalExpr,
            _currentIdleAction,
            idleActionProg,
            externalVisualActive ? 0f : (_chairSlideX.Value + extraOffsetX),
            Activity == CharacterActivity.Entrance ? extraOffsetY : (externalVisualActive ? 0f : Math.Clamp(extraOffsetY, -2.5f, 0f)),
            rawScaleX,
            rawScaleY,
            externalVisualActive ? 0f : Math.Clamp(_tiltDeg.Value + extraTilt + gazeLean, -tiltLimit, tiltLimit),
            _chairSlideX.Value + extraOffsetX,
            chairTilt,
            showSwivelChair,
            leftCycle,
            rightCycle,
            _mouseX,
            _mouseY,
            opacity,
            _farewellProgress,
            _knockRipplePhase,
            finalExpr == CharacterExpression.Sweat,
            Activity == CharacterActivity.Sleep,
            Activity == CharacterActivity.LongIdle,
            _bubble,
            _leftLockedKeyIndex,
            _rightLockedKeyIndex,
            earTail.TailWagPhase,
            earTail.TailWagAmplitude,
            gazeResting || externalVisualActive ? 0f : _eyeGazeX,
            gazeResting || externalVisualActive ? 0f : _eyeGazeY,
            outputExternalId,
            outputExternalElapsed,
            outputExternalBlend,
            blinkAmount,
            earTail.LeftEarAngleDeg,
            earTail.LeftEarBend,
            earTail.RightEarAngleDeg,
            earTail.RightEarBend,
            earTail.TailFlickImpulse,
            earTail.EarTailBlend);
    }

    private void EnqueueHandStrike(bool isLeft, int keyIndex)
    {
        int resolvedKey = KeyboardLayout63.IsValidIndex(keyIndex)
            ? keyIndex
            : (isLeft
                ? DefaultLeftKeys[_random.Next(DefaultLeftKeys.Length)]
                : DefaultRightKeys[_random.Next(DefaultRightKeys.Length)]);

        if (isLeft)
        {
            if (!_leftContactDelivered && _leftStrikeAge < HandContactAge)
            {
                _leftPendingKeyIndex = resolvedKey;
                _leftHasPendingStrike = true;
            }
            else
            {
                _leftStrikeAge = 0f;
                _leftLockedKeyIndex = resolvedKey;
                _leftPendingKeyIndex = -1;
                _leftHasPendingStrike = false;
                _leftContactDelivered = false;
            }
        }
        else
        {
            if (!_rightContactDelivered && _rightStrikeAge < HandContactAge)
            {
                _rightPendingKeyIndex = resolvedKey;
                _rightHasPendingStrike = true;
            }
            else
            {
                _rightStrikeAge = 0f;
                _rightLockedKeyIndex = resolvedKey;
                _rightPendingKeyIndex = -1;
                _rightHasPendingStrike = false;
                _rightContactDelivered = false;
            }
        }
    }

    private bool ChooseHandForCenterKey(bool leftBusyThisFrame, bool rightBusyThisFrame)
    {
        bool leftBusy = leftBusyThisFrame || (!_leftContactDelivered && _leftStrikeAge < HandContactAge);
        bool rightBusy = rightBusyThisFrame || (!_rightContactDelivered && _rightStrikeAge < HandContactAge);
        if (!leftBusy && rightBusy) return true;
        if (!rightBusy && leftBusy) return false;
        bool useLeft = _handToggle;
        _handToggle = !_handToggle;
        return useLeft;
    }

    private static void AdvanceHandStrike(
        float dt,
        ref float strikeAge,
        ref int lockedKeyIndex,
        ref int pendingKeyIndex,
        ref bool hasPending,
        ref bool contactDelivered)
    {
        if (hasPending && contactDelivered)
        {
            strikeAge = 0f;
            lockedKeyIndex = pendingKeyIndex;
            pendingKeyIndex = -1;
            hasPending = false;
            contactDelivered = false;
            return;
        }

        if (strikeAge < 10f)
        {
            strikeAge += dt;
        }

        if (!contactDelivered && strikeAge >= HandContactAge)
        {
            strikeAge = HandContactAge;
            contactDelivered = true;
        }
    }

    private void UpdateLifecycleAndArbitration(
        float animDt,
        float wallDt,
        DateTime now,
        int nightStartHour,
        int nightEndHour,
        long systemIdleMs,
        bool isPrivacyPaused)
    {
        bool hadInputThisFrame = _hadInputThisFrame;
        _hadInputThisFrame = false;
        float clockDt = float.IsFinite(wallDt) ? MathF.Max(animDt, wallDt) : animDt;

        _manualIdleClickShieldSec = MathF.Max(0f, _manualIdleClickShieldSec - clockDt);

        if (_fadingOutExternalActionId is not null)
        {
            _fadingOutExternalElapsedSec += clockDt;
            _fadingOutExternalBlend = ReducedMotion
                ? 0f
                : MathF.Max(0f, _fadingOutExternalBlend - clockDt / ActionCrossfadeSec);
            if (_fadingOutExternalBlend <= 0.001f)
            {
                _fadingOutExternalActionId = null;
                _fadingOutExternalElapsedSec = 0f;
                _fadingOutExternalBlend = 0f;
            }
        }

        if (Activity == CharacterActivity.Farewell)
        {
            float farewellDt = _farewellFirstStep ? MathF.Min(clockDt, 0.05f) : clockDt;
            _farewellFirstStep = false;
            _farewellProgress = Math.Min(1f, _farewellProgress + farewellDt / FadeOutSeconds);
            return;
        }

        // Advance the approximately two-minute action timer even while the user is typing.
        if (IsPrimaryTyper && !isPrivacyPaused && Activity is CharacterActivity.Idle or CharacterActivity.Typing)
        {
            _companionActionCooldownSec = MathF.Max(0f, _companionActionCooldownSec - clockDt);
        }
        if (!hadInputThisFrame && Activity != CharacterActivity.Typing)
        {
            _sinceLastTypingSec += clockDt;
        }

        switch (Activity)
        {
            case CharacterActivity.Entrance:
                if (_stateTimer >= 1.15f)
                {
                    Activity = CharacterActivity.Idle;
                    _stateTimer = 0f;
                }
                break;
            case CharacterActivity.Startled:
                if (_stateTimer >= 1.05f)
                {
                    Activity = CharacterActivity.Idle;
                    Expression = CharacterExpression.Normal;
                    _stateTimer = 0f;
                }
                break;
            case CharacterActivity.Typing:
                if (_stateTimer >= 0.72f)
                {
                    Activity = CharacterActivity.Idle;
                    Expression = CharacterExpression.Normal;
                    _stateTimer = 0f;
                }
                break;
            case CharacterActivity.IdleAction:
                if (hadInputThisFrame) break;
                _idleSeconds += clockDt;

                if (_isManualIdleDemo || _activeExternalActionId is not null)
                {
                    _stateTimer += clockDt - animDt;
                }

                if (_activeExternalActionId is not null)
                {
                    _externalActionElapsedSec = _stateTimer;
                    float effectiveFade = MathF.Min(ActionCrossfadeSec, MathF.Max(0.02f, _idleActionDurationSec * 0.25f));
                    float fadeIn = ReducedMotion ? 1f : Math.Clamp(_stateTimer / effectiveFade, 0f, 1f);
                    float remaining = MathF.Max(0f, _idleActionDurationSec - _stateTimer);
                    float fadeOut = ReducedMotion ? 1f : Math.Clamp(remaining / effectiveFade, 0f, 1f);
                    _externalActionBlend = MathF.Min(fadeIn, fadeOut);
                }

                if (_stateTimer >= _idleActionDurationSec)
                {
                    Activity = CharacterActivity.Idle;
                    _currentIdleAction = IdleActionKind.None;
                    ClearActiveExternalAction(fadeOut: false);
                    ClearManualDemo();
                    _stateTimer = 0f;
                    ScheduleNextCompanionAction();
                }
                break;
            case CharacterActivity.Idle:
            default:
                Expression = CharacterExpression.Normal;
                if (!IsPrimaryTyper || isPrivacyPaused || _isDragging || hadInputThisFrame) break;

                _idleSeconds += clockDt;

                // After the interval elapses, wait for about 2.5 seconds without typing before picking a clip.
                double typingGapSec = Math.Max(_sinceLastTypingSec, systemIdleMs / 1000.0);
                if (_companionActionCooldownSec <= 0f && typingGapSec >= NaturalTypingGapSec)
                {
                    StartNextRandomAction();
                    ScheduleNextCompanionAction();
                }
                break;
        }
    }

    private bool StartNextRandomAction()
    {
        if (_externalActionIds.Length == 0)
        {
            return false;
        }

        var candidates = new List<string>(_externalActionIds.Length);
        string? fallbackLast = null;
        for (int i = 0; i < _externalActionIds.Length; i++)
        {
            string id = _externalActionIds[i];
            if (_externalActionIds.Length > 1 &&
                string.Equals(id, _lastExternalActionId, StringComparison.OrdinalIgnoreCase))
            {
                fallbackLast ??= id;
            }
            else
            {
                candidates.Add(id);
            }
        }

        // Try a different clip first. Skip broken clips and repeat only if no other playable clip remains.
        while (candidates.Count > 0)
        {
            int pickIdx = _random.Next(candidates.Count);
            string picked = candidates[pickIdx];
            candidates.RemoveAt(pickIdx);
            if (TryStartExternalAction(picked, isManualPreview: false))
            {
                return true;
            }
        }

        if (fallbackLast is not null && TryStartExternalAction(fallbackLast, isManualPreview: false))
        {
            return true;
        }
        return false;
    }

    private bool TryStartExternalAction(string actionId, bool isManualPreview)
    {
        float resolvedDuration;
        if (_externalActionDurationResolver is not null)
        {
            float? rawDur = _externalActionDurationResolver(actionId);
            if (rawDur is not { } d || !float.IsFinite(d) || d <= 0f)
            {
                // Do not enter playback if decoding failed or the clip exceeded its memory budget.
                return false;
            }
            resolvedDuration = isManualPreview ? d : Math.Clamp(d, 2.4f, 12.0f);
        }
        else
        {
            resolvedDuration = 4.5f;
        }

        _lastExternalActionId = actionId;
        _activeExternalActionId = actionId;
        _fadingOutExternalActionId = null;
        _fadingOutExternalElapsedSec = 0f;
        _fadingOutExternalBlend = 0f;
        _externalActionElapsedSec = 0f;
        _externalActionBlend = ReducedMotion ? 1f : 0f;

        _currentIdleAction = IdleActionKind.None;
        ClearManualDemo();
        _expressionOverride = null;
        Activity = CharacterActivity.IdleAction;
        Expression = CharacterExpression.Normal;
        _stateTimer = 0f;
        _knockRipplePhase = 0f;
        _chairSlideX.Target = 0f;
        _bubble = null;
        _jellyY.Snap(1f);
        _tiltDeg.Snap(0f);
        _idleActionDurationSec = resolvedDuration;
        return true;
    }

    private void ClearActiveExternalAction(bool fadeOut)
    {
        if (_activeExternalActionId is null) return;
        if (fadeOut && !ReducedMotion && _externalActionBlend > 0.05f)
        {
            _fadingOutExternalActionId = _activeExternalActionId;
            _fadingOutExternalElapsedSec = _externalActionElapsedSec;
            _fadingOutExternalBlend = _externalActionBlend;
        }
        else
        {
            _fadingOutExternalActionId = null;
            _fadingOutExternalElapsedSec = 0f;
            _fadingOutExternalBlend = 0f;
        }
        _activeExternalActionId = null;
        _externalActionElapsedSec = 0f;
        _externalActionBlend = 0f;
    }

    private void ComputeIdleActionMotion(
        ref float extraOffsetX,
        ref float extraOffsetY,
        ref float extraTilt,
        ref float extraScaleY,
        ref float chairTilt)
    {
        _ = extraOffsetX;
        _ = extraOffsetY;
        _ = extraTilt;
        _ = extraScaleY;
        _ = chairTilt;
    }

    private float AdvanceEyeBlink(float dt, bool suppressed)
    {
        if (suppressed)
        {
            _blinkAgeSec = -1f;
            return 0f;
        }

        if (_blinkAgeSec >= 0f)
        {
            _blinkAgeSec += dt;
            if (_blinkAgeSec >= BlinkDurationSec)
            {
                _blinkAgeSec = -1f;
                _nextBlinkCountdownSec = 3.8f + (float)_random.NextDouble() * 3.0f;
                return 0f;
            }
            return MathF.Sin((_blinkAgeSec / BlinkDurationSec) * MathF.PI);
        }

        _nextBlinkCountdownSec -= dt;
        if (_nextBlinkCountdownSec <= 0f)
        {
            _blinkAgeSec = 0f;
        }
        return 0f;
    }

    private void ScheduleNextCompanionAction()
    {
        _companionActionCooldownSec = RandomActionMinIntervalSec +
            (float)_random.NextDouble() * (RandomActionMaxIntervalSec - RandomActionMinIntervalSec);
    }
}
