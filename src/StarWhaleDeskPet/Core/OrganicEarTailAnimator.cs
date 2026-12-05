namespace StarWhaleDeskPet.Core;

public enum EarTwitchPattern
{
    None,
    SingleLeft,
    SingleRight,
    DualStaggered,
    GentlePress,
    HappyFlutter
}

public enum TailRhythmMode
{
    GentleWag,
    RestPause,
    PlayfulFlick
}

public readonly record struct EarTailSnapshot(
    float LeftEarAngleDeg,
    float LeftEarBend,
    float RightEarAngleDeg,
    float RightEarBend,
    float TailWagPhase,
    float TailWagAmplitude,
    float TailFlickImpulse,
    float EarTailBlend,
    EarTwitchPattern ActiveEarPattern,
    TailRhythmMode ActiveTailMode);

internal sealed class OrganicEarTailAnimator
{
    public const float EarTwitchMinIntervalSec = 3.5f;
    public const float EarTwitchMaxIntervalSec = 8.5f;
    public const float DualStaggerMinSec = 0.06f;
    public const float DualStaggerMaxSec = 0.10f;

    private readonly PetCharacterId _characterId;
    private readonly Random _random;
    private readonly bool _isWhale;

    private readonly SpringFloat _leftEarAngle;
    private readonly SpringFloat _rightEarAngle;
    private readonly SpringFloat _leftEarBend;
    private readonly SpringFloat _rightEarBend;
    private readonly SpringFloat _tailFlick;

    private float _elapsed;

    private float _nextEarTwitchCooldownSec;
    private EarTwitchPattern _activeEarPattern = EarTwitchPattern.None;
    private float _earPatternElapsedSec;
    private float _earPatternDurationSec;
    private float _earStaggerSec;
    private bool _earLeftFirst = true;
    private int _earPulseStep;
    private int _earTotalPulses;
    private float _typingAlertLevel;
    private float _typingFlutterCooldownSec;
    private float _pendingEchoEarDelaySec = -1f;

    private TailRhythmMode _tailMode = TailRhythmMode.GentleWag;
    private float _tailModeTimerSec;
    private float _tailModeDurationSec;
    private float _tailWagPhase;
    private float _tailEnvelope;
    private float _tailSpeedSmooth;
    private float _tailTargetAmplitude;
    private int _tailFlickPulsesDone;
    private int _tailFlickPulsesTotal;
    private float _tailFlickNextPulseSec;
    private float _tailFlickDir = 1f;
    private int _pausesSinceLastFlick;

    public EarTwitchPattern ActiveEarPattern => _activeEarPattern;
    public TailRhythmMode ActiveTailMode => _tailMode;
    public float NextEarTwitchCooldownSec => _nextEarTwitchCooldownSec;
    internal float TypingAlertLevel => _typingAlertLevel;

    public OrganicEarTailAnimator(PetCharacterId characterId, Random random)
    {
        _characterId = characterId;
        _random = random;
        _isWhale = characterId == PetCharacterId.Whale;

        float earStiff = _isWhale ? 225f : 295f;
        float earDamp = _isWhale ? 13.0f : 14.5f;
        _leftEarAngle = new SpringFloat(0f, earStiff, earDamp);
        _rightEarAngle = new SpringFloat(0f, earStiff, earDamp);
        _leftEarBend = new SpringFloat(0f, 240f, 15.5f);
        _rightEarBend = new SpringFloat(0f, 240f, 15.5f);
        _tailFlick = new SpringFloat(0f, _isWhale ? 190f : 270f, _isWhale ? 11.5f : 13.0f);

        _tailEnvelope = _isWhale ? 0.90f : 0.92f;
        _tailTargetAmplitude = _tailEnvelope;
        _tailSpeedSmooth = _isWhale ? 2.25f : 3.05f;
        EnterTailMode(TailRhythmMode.GentleWag);
        ScheduleNextEarTwitch(relaxed: false);
    }

    public void OnTypingOrClickPulse(bool isKeyPulse, bool isMouseClick, bool leftSideBias)
    {
        _typingAlertLevel = MathF.Min(1f, _typingAlertLevel + (isKeyPulse ? 0.42f : 0.50f));
        if (_tailMode == TailRhythmMode.RestPause)
        {
            EnterTailMode(TailRhythmMode.GentleWag);
        }

        if (_typingFlutterCooldownSec > 0f) return;
        _typingFlutterCooldownSec = isMouseClick ? 0.36f : 0.48f;

        float perkImpulse = isMouseClick ? 34f : 22f;
        if (leftSideBias)
        {
            _leftEarAngle.Impulse(perkImpulse);
            _rightEarAngle.Impulse(perkImpulse * 0.48f);
            _leftEarBend.Impulse(2.2f);
        }
        else
        {
            _rightEarAngle.Impulse(perkImpulse);
            _leftEarAngle.Impulse(perkImpulse * 0.48f);
            _rightEarBend.Impulse(2.2f);
        }
    }

    public void OnAffectionOrPoke(bool touchedTailOrEar)
    {
        _typingAlertLevel = 1f;
        StartEarPattern(EarTwitchPattern.HappyFlutter);

        EnterTailMode(TailRhythmMode.PlayfulFlick, forcedPulses: 2, allowEarEcho: false);
        if (touchedTailOrEar)
        {
            _tailFlick.Impulse(10.5f * _tailFlickDir);
        }
    }

    public void OnStartled()
    {
        _typingAlertLevel = 1f;
        _leftEarAngle.Impulse(78f);
        _rightEarAngle.Impulse(78f);
        _leftEarBend.Impulse(4.5f);
        _rightEarBend.Impulse(4.5f);
        _tailFlick.Impulse(11f);
        EnterTailMode(TailRhythmMode.GentleWag);
    }

    public EarTailSnapshot Update(
        float animDt,
        CharacterActivity activity,
        float sinceLastTypingSec,
        bool affectionActive,
        bool reducedMotion,
        float externalActionBlend,
        float wallDt = -1f)
    {
        float dt = float.IsFinite(animDt) ? Math.Clamp(animDt, 0.001f, 0.05f) : 0.016f;
        float clockDt = float.IsFinite(wallDt) && wallDt > 0f ? MathF.Max(dt, wallDt) : dt;
        _elapsed += dt;
        _typingFlutterCooldownSec = MathF.Max(0f, _typingFlutterCooldownSec - clockDt);

        bool isFarewell = activity == CharacterActivity.Farewell;
        bool isSleeping = activity == CharacterActivity.Sleep;
        bool isActiveTyping = activity == CharacterActivity.Typing;
        bool isStartled = activity == CharacterActivity.Startled;
        bool isRelaxedIdle = activity == CharacterActivity.Idle && sinceLastTypingSec >= 20f && !affectionActive;

        float clampedExt = float.IsFinite(externalActionBlend) ? Math.Clamp(externalActionBlend, 0f, 1f) : 0f;
        float blend = (reducedMotion || isFarewell) ? 0f : (1f - clampedExt);

        if (isActiveTyping || affectionActive || isStartled)
        {
            _typingAlertLevel += (1f - _typingAlertLevel) * (1f - MathF.Exp(-8.5f * clockDt));
        }
        else if (isSleeping)
        {
            _typingAlertLevel *= MathF.Exp(-4.0f * clockDt);
        }
        else
        {
            _typingAlertLevel = MathF.Max(0f, _typingAlertLevel - 0.58f * clockDt);
        }

        bool suppressNewEvents = reducedMotion || isFarewell || isSleeping || clampedExt > 0.35f;

        UpdateEars(dt, suppressNewEvents, isRelaxedIdle);
        UpdateTail(dt, isSleeping, isActiveTyping, isStartled, affectionActive, isRelaxedIdle, suppressNewEvents);

        float breathRate = isSleeping ? 1.15f : 1.55f;
        float earLiveFactor = isSleeping ? 0f : 1f;
        float breathEarDeg = MathF.Sin(_elapsed * breathRate - 0.35f) * (_isWhale ? 1.25f : 0.95f) * earLiveFactor;
        float breathEarBend = MathF.Sin(_elapsed * breathRate - 0.55f) * 0.06f * earLiveFactor;

        float alertPerkDeg = _typingAlertLevel * (_isWhale ? 2.4f : 3.0f) * earLiveFactor;
        float alertPerkBend = _typingAlertLevel * 0.16f * earLiveFactor;

        float rawLeftAngle = (_leftEarAngle.Value + breathEarDeg + alertPerkDeg) * earLiveFactor;
        float rawRightAngle = (_rightEarAngle.Value + breathEarDeg + alertPerkDeg) * earLiveFactor;
        float rawLeftBend = (_leftEarBend.Value + breathEarBend + alertPerkBend) * earLiveFactor;
        float rawRightBend = (_rightEarBend.Value + breathEarBend + alertPerkBend) * earLiveFactor;

        return new EarTailSnapshot(
            LeftEarAngleDeg: rawLeftAngle * blend,
            LeftEarBend: Math.Clamp(rawLeftBend, -1.1f, 1.1f) * blend,
            RightEarAngleDeg: rawRightAngle * blend,
            RightEarBend: Math.Clamp(rawRightBend, -1.1f, 1.1f) * blend,
            TailWagPhase: _tailWagPhase,
            TailWagAmplitude: MathF.Max(0f, _tailEnvelope) * blend,
            TailFlickImpulse: Math.Clamp(_tailFlick.Value, -1.25f, 1.25f) * blend,
            EarTailBlend: blend,
            ActiveEarPattern: _activeEarPattern,
            ActiveTailMode: _tailMode);
    }

    private void UpdateEars(float dt, bool suppressNewEvents, bool isRelaxedIdle)
    {
        if (suppressNewEvents)
        {
            _activeEarPattern = EarTwitchPattern.None;
            _pendingEchoEarDelaySec = -1f;
            _leftEarAngle.Target = 0f;
            _rightEarAngle.Target = 0f;
            _leftEarBend.Target = 0f;
            _rightEarBend.Target = 0f;
        }
        else
        {
            if (_pendingEchoEarDelaySec >= 0f)
            {
                _pendingEchoEarDelaySec -= dt;
                if (_pendingEchoEarDelaySec <= 0f)
                {
                    _pendingEchoEarDelaySec = -1f;
                    if (_activeEarPattern == EarTwitchPattern.None)
                    {
                        StartEarPattern(_random.Next(2) == 0 ? EarTwitchPattern.SingleLeft : EarTwitchPattern.SingleRight, subtle: true);
                    }
                }
            }

            if (_activeEarPattern != EarTwitchPattern.None)
            {
                StepActiveEarPattern(dt);
            }
            else
            {
                _nextEarTwitchCooldownSec -= dt;
                if (_nextEarTwitchCooldownSec <= 0f)
                {
                    TriggerRandomEarTwitch();
                    ScheduleNextEarTwitch(isRelaxedIdle);
                }
            }
        }

        _leftEarAngle.Step(dt);
        _rightEarAngle.Step(dt);
        _leftEarBend.Step(dt);
        _rightEarBend.Step(dt);
    }

    private void TriggerRandomEarTwitch()
    {
        double roll = _random.NextDouble();
        EarTwitchPattern pattern = roll switch
        {
            < 0.28 => EarTwitchPattern.SingleLeft,
            < 0.56 => EarTwitchPattern.SingleRight,
            < 0.82 => EarTwitchPattern.DualStaggered,
            _ => EarTwitchPattern.GentlePress
        };
        StartEarPattern(pattern);
    }

    internal void StartEarPattern(EarTwitchPattern pattern, bool subtle = false)
    {
        _activeEarPattern = pattern;
        _earPatternElapsedSec = 0f;
        _earPulseStep = 0;
        _earLeftFirst = _random.Next(2) == 0;
        _earStaggerSec = DualStaggerMinSec + (float)_random.NextDouble() * (DualStaggerMaxSec - DualStaggerMinSec);
        float scale = subtle ? 0.68f : 1f;

        switch (pattern)
        {
            case EarTwitchPattern.SingleLeft:
                _earPatternDurationSec = 0.42f;
                ApplySingleEarTwitch(isLeft: true, strength: (_isWhale ? 1.0f : 1.05f) * scale);
                break;

            case EarTwitchPattern.SingleRight:
                _earPatternDurationSec = 0.42f;
                ApplySingleEarTwitch(isLeft: false, strength: (_isWhale ? 1.0f : 1.05f) * scale);
                break;

            case EarTwitchPattern.DualStaggered:
                _earTotalPulses = _random.Next(2) == 0 ? 1 : 2;
                _earPatternDurationSec = _earTotalPulses == 1 ? 0.52f : 0.78f;
                ApplySingleEarTwitch(_earLeftFirst, strength: 0.82f * scale);
                _earPulseStep = 1;
                break;

            case EarTwitchPattern.GentlePress:
                _earPatternDurationSec = 0.56f;
                float pressAngle = (_isWhale ? -5.8f : -6.6f) * scale;
                float pressBend = -0.40f * scale;
                _leftEarAngle.Target = pressAngle;
                _rightEarAngle.Target = pressAngle * 0.94f;
                _leftEarBend.Target = pressBend;
                _rightEarBend.Target = pressBend;
                break;

            case EarTwitchPattern.HappyFlutter:
                _earTotalPulses = 2;
                _earStaggerSec = 0.07f;
                _earPatternDurationSec = 0.68f;
                ApplyHappyEarFlap(isLeft: true);
                _earPulseStep = 1;
                break;

            default:
                _activeEarPattern = EarTwitchPattern.None;
                break;
        }
    }

    private void StepActiveEarPattern(float dt)
    {
        _earPatternElapsedSec += dt;

        switch (_activeEarPattern)
        {
            case EarTwitchPattern.DualStaggered:
                if (_earPulseStep == 1 && _earPatternElapsedSec >= _earStaggerSec)
                {
                    ApplySingleEarTwitch(!_earLeftFirst, strength: 0.78f);
                    _earPulseStep = 2;
                }
                else if (_earTotalPulses == 2 && _earPulseStep == 2 && _earPatternElapsedSec >= 0.24f)
                {
                    ApplySingleEarTwitch(_earLeftFirst, strength: 0.62f);
                    _earPulseStep = 3;
                }
                else if (_earTotalPulses == 2 && _earPulseStep == 3 && _earPatternElapsedSec >= 0.24f + _earStaggerSec)
                {
                    ApplySingleEarTwitch(!_earLeftFirst, strength: 0.58f);
                    _earPulseStep = 4;
                }
                break;

            case EarTwitchPattern.GentlePress:
                if (_earPulseStep == 0 && _earPatternElapsedSec >= 0.17f)
                {
                    _leftEarAngle.Target = 0f;
                    _rightEarAngle.Target = 0f;
                    _leftEarBend.Target = 0f;
                    _rightEarBend.Target = 0f;
                    _leftEarAngle.Impulse(28f);
                    _rightEarAngle.Impulse(26f);
                    _earPulseStep = 1;
                }
                break;

            case EarTwitchPattern.HappyFlutter:
                if (_earPulseStep == 1 && _earPatternElapsedSec >= _earStaggerSec)
                {
                    ApplyHappyEarFlap(isLeft: false);
                    _earPulseStep = 2;
                }
                else if (_earPulseStep == 2 && _earPatternElapsedSec >= 0.20f)
                {
                    ApplyHappyEarFlap(isLeft: true, strength: 0.85f);
                    _earPulseStep = 3;
                }
                else if (_earPulseStep == 3 && _earPatternElapsedSec >= 0.20f + _earStaggerSec)
                {
                    ApplyHappyEarFlap(isLeft: false, strength: 0.85f);
                    _earPulseStep = 4;
                }
                break;
        }

        if (_earPatternElapsedSec >= _earPatternDurationSec)
        {
            _activeEarPattern = EarTwitchPattern.None;
            _leftEarAngle.Target = 0f;
            _rightEarAngle.Target = 0f;
            _leftEarBend.Target = 0f;
            _rightEarBend.Target = 0f;
        }
    }

    private void ApplySingleEarTwitch(bool isLeft, float strength)
    {
        float angleVel = (_isWhale ? -118f : -142f) * strength;
        float bendVel = -6.8f * strength;
        if (isLeft)
        {
            _leftEarAngle.Target = 0f;
            _leftEarBend.Target = 0f;
            _leftEarAngle.Impulse(angleVel);
            _leftEarBend.Impulse(bendVel);
        }
        else
        {
            _rightEarAngle.Target = 0f;
            _rightEarBend.Target = 0f;
            _rightEarAngle.Impulse(angleVel);
            _rightEarBend.Impulse(bendVel);
        }
    }

    private void ApplyHappyEarFlap(bool isLeft, float strength = 1f)
    {
        float angleVel = (_isWhale ? 128f : 138f) * strength;
        float bendVel = 6.2f * strength;
        if (isLeft)
        {
            _leftEarAngle.Impulse(angleVel);
            _leftEarBend.Impulse(bendVel);
        }
        else
        {
            _rightEarAngle.Impulse(angleVel);
            _rightEarBend.Impulse(bendVel);
        }
    }

    private void ScheduleNextEarTwitch(bool relaxed)
    {
        float baseDelay = EarTwitchMinIntervalSec +
            (float)_random.NextDouble() * (EarTwitchMaxIntervalSec - EarTwitchMinIntervalSec);
        _nextEarTwitchCooldownSec = relaxed ? baseDelay * 1.35f : baseDelay;
    }

    private void UpdateTail(
        float dt,
        bool isSleeping,
        bool isActiveTyping,
        bool isStartled,
        bool affectionActive,
        bool isRelaxedIdle,
        bool suppressNewEvents)
    {
        _tailModeTimerSec += dt;

        if ((isActiveTyping || affectionActive || isStartled) && _tailMode == TailRhythmMode.RestPause)
        {
            EnterTailMode(TailRhythmMode.GentleWag);
        }

        if (!isSleeping && !suppressNewEvents)
        {
            if (_tailMode == TailRhythmMode.PlayfulFlick && _tailFlickPulsesDone < _tailFlickPulsesTotal &&
                _tailModeTimerSec >= _tailFlickNextPulseSec)
            {
                float kick = (_isWhale ? 8.2f : 11.4f) * _tailFlickDir;
                _tailFlick.Impulse(kick);
                _tailFlickDir = -_tailFlickDir;
                _tailFlickPulsesDone++;
                _tailFlickNextPulseSec += _isWhale ? 0.34f : 0.25f;
            }

            if (_tailModeTimerSec >= _tailModeDurationSec)
            {
                AdvanceTailRhythmState(isActiveTyping || affectionActive, isRelaxedIdle);
            }
        }

        float baseCadence = _isWhale ? 2.25f : 3.05f;
        float harmonicMod = _isWhale
            ? 1f + 0.16f * MathF.Sin(_elapsed * 0.68f) + 0.08f * MathF.Sin(_elapsed * 1.43f + 0.7f)
            : 1f + 0.22f * MathF.Sin(_elapsed * 0.95f) + 0.10f * MathF.Sin(_elapsed * 2.15f + 0.4f);

        float targetSpeed;
        float targetAmp;

        if (isSleeping)
        {
            targetSpeed = 1.32f;
            targetAmp = 0.32f;
            _tailFlick.Target = 0f;
        }
        else
        {
            (float modeSpeedMul, float modeAmp) = _tailMode switch
            {
                TailRhythmMode.RestPause => (_isWhale ? 0.42f : 0.34f, _isWhale ? 0.16f : 0.10f),
                TailRhythmMode.PlayfulFlick => (_isWhale ? 1.18f : 1.32f, _isWhale ? 1.05f : 1.08f),
                _ => (1f, _tailTargetAmplitude)
            };

            targetSpeed = baseCadence * harmonicMod * modeSpeedMul;
            targetAmp = modeAmp;

            if (isRelaxedIdle && _tailMode == TailRhythmMode.GentleWag)
            {
                targetSpeed *= 0.88f;
                targetAmp *= 0.88f;
            }

            if (isActiveTyping || isStartled)
            {
                targetSpeed *= 1.18f;
                targetAmp = MathF.Max(targetAmp, 1.12f);
            }

            if (affectionActive)
            {
                targetSpeed *= 1.24f;
                targetAmp = MathF.Max(targetAmp, 1.26f);
            }
        }

        float envRate = targetAmp > _tailEnvelope ? 3.8f : 2.1f;
        _tailEnvelope += (targetAmp - _tailEnvelope) * (1f - MathF.Exp(-envRate * dt));
        _tailSpeedSmooth += (targetSpeed - _tailSpeedSmooth) * (1f - MathF.Exp(-3.2f * dt));

        _tailWagPhase = (_tailWagPhase + _tailSpeedSmooth * dt) % MathF.Tau;
        _tailFlick.Step(dt);
    }

    private void AdvanceTailRhythmState(bool isEnergized, bool isRelaxedIdle)
    {
        switch (_tailMode)
        {
            case TailRhythmMode.GentleWag:
                if (isEnergized)
                {
                    if (_random.NextDouble() < (_isWhale ? 0.32 : 0.48))
                    {
                        EnterTailMode(TailRhythmMode.PlayfulFlick);
                    }
                    else
                    {
                        EnterTailMode(TailRhythmMode.GentleWag);
                    }
                }
                else
                {
                    EnterTailMode(TailRhythmMode.RestPause, relaxed: isRelaxedIdle);
                }
                break;

            case TailRhythmMode.RestPause:
                double flickChance = _isWhale ? 0.42 : 0.58;
                if (_pausesSinceLastFlick >= 2 || _random.NextDouble() < flickChance)
                {
                    _pausesSinceLastFlick = 0;
                    EnterTailMode(TailRhythmMode.PlayfulFlick);
                }
                else
                {
                    _pausesSinceLastFlick++;
                    EnterTailMode(TailRhythmMode.GentleWag);
                }
                break;

            case TailRhythmMode.PlayfulFlick:
            default:
                EnterTailMode(TailRhythmMode.GentleWag);
                break;
        }
    }

    internal void EnterTailMode(TailRhythmMode mode, bool relaxed = false, int? forcedPulses = null, bool allowEarEcho = true)
    {
        _tailMode = mode;
        _tailModeTimerSec = 0f;

        switch (mode)
        {
            case TailRhythmMode.GentleWag:
                float beatSec = _isWhale ? 2.75f : 2.05f;
                float beats = 2.0f + (float)_random.NextDouble() * 1.15f;
                _tailModeDurationSec = beatSec * beats;
                _tailTargetAmplitude = (_isWhale ? 0.86f : 0.84f) + (float)_random.NextDouble() * 0.18f;
                break;

            case TailRhythmMode.RestPause:
                float minPause = _isWhale ? 1.8f : 1.4f;
                float maxPause = _isWhale ? 3.6f : 3.0f;
                _tailModeDurationSec = (minPause + (float)_random.NextDouble() * (maxPause - minPause)) * (relaxed ? 1.25f : 1f);
                break;

            case TailRhythmMode.PlayfulFlick:
                _tailFlickPulsesTotal = forcedPulses ?? (_random.Next(2) == 0 ? 1 : 2);
                _tailFlickPulsesDone = 0;
                _tailFlickNextPulseSec = 0.04f;
                _tailFlickDir = _random.Next(2) == 0 ? 1f : -1f;
                _tailModeDurationSec = _tailFlickPulsesTotal == 1 ? 0.85f : 1.25f;

                if (allowEarEcho && !_isWhale && _random.NextDouble() < 0.50)
                {
                    _pendingEchoEarDelaySec = 0.10f + (float)_random.NextDouble() * 0.06f;
                }
                break;
        }
    }
}
