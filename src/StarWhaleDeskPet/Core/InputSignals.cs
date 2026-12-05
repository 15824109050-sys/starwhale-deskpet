using System.Collections.Concurrent;

namespace StarWhaleDeskPet.Core;

/// <summary>
/// An in-memory input pulse used to drive the 63-key animation and typing intensity. It does not carry typed text.
/// </summary>
public readonly record struct AnonymousInputPulse(
    InputZoneKind Zone,
    long TimestampMs,
    bool IsRepeat = false,
    float Intensity = 1f,
    float MouseRatioX = 0.5f,
    float MouseRatioY = 0.5f,
    int KeyIndex = -1,
    bool IsMenuConfirmOrNav = false);

public readonly record struct FrameInputSummary(
    int LeftKeyPulses,
    int RightKeyPulses,
    int CenterKeyPulses,
    int MouseClicks,
    bool MouseMoved,
    float LatestMouseRatioX,
    float LatestMouseRatioY,
    int CountedKeystrokes,
    double RollingKeysPerMinute,
    bool HasAnyActivity,
    int[]? PressedKeyIndices = null,
    int MenuKeyPulses = 0)
{
    public int TotalKeyPulses => LeftKeyPulses + RightKeyPulses + CenterKeyPulses;
    public int NonMenuKeyPulses => Math.Max(0, TotalKeyPulses - MenuKeyPulses);
}

/// <summary>
/// A bounded, thread-safe input aggregator. Privacy pause clears pending signals and stops counting.
/// </summary>
public sealed class BoundedInputAggregator
{
    private const int MaxBufferedPulses = 256;
    private const long RollingWindowMs = 6_000;

    private readonly ConcurrentQueue<AnonymousInputPulse> _queue = new();
    private readonly Queue<long> _recentKeyTimestamps = new();
    private readonly object _statsLock = new();

    private int _approxCount;
    private volatile bool _privacyPaused;
    private float _lastMouseX = 0.5f;
    private float _lastMouseY = 0.5f;

    public bool IsPrivacyPaused => _privacyPaused;

    public void SetPrivacyPaused(bool paused)
    {
        _privacyPaused = paused;
        if (paused)
        {
            ClearAll();
        }
    }

    public void ClearAll()
    {
        while (_queue.TryDequeue(out _))
        {
        }

        Interlocked.Exchange(ref _approxCount, 0);

        lock (_statsLock)
        {
            _recentKeyTimestamps.Clear();
        }
    }

    public void Enqueue(in AnonymousInputPulse pulse)
    {
        if (_privacyPaused)
        {
            return;
        }

        // Drop the oldest pulses if rendering falls behind or input arrives in a burst.
        if (Interlocked.Increment(ref _approxCount) > MaxBufferedPulses)
        {
            if (_queue.TryDequeue(out _))
            {
                Interlocked.Decrement(ref _approxCount);
            }
        }

        _queue.Enqueue(pulse);
    }

    public FrameInputSummary DrainFrame(long nowMs)
    {
        if (_privacyPaused)
        {
            ClearAll();
            return new FrameInputSummary(0, 0, 0, 0, false, _lastMouseX, _lastMouseY, 0, 0, false);
        }

        int left = 0;
        int right = 0;
        int center = 0;
        int clicks = 0;
        bool moved = false;
        int counted = 0;
        int menuKeys = 0;
        List<int>? pressedKeys = null;

        while (_queue.TryDequeue(out var pulse))
        {
            Interlocked.Decrement(ref _approxCount);
            switch (pulse.Zone)
            {
                case InputZoneKind.LeftKeys:
                    left++;
                    break;
                case InputZoneKind.RightKeys:
                    right++;
                    break;
                case InputZoneKind.CenterKeys:
                    center++;
                    break;
                case InputZoneKind.MouseClick:
                    clicks++;
                    continue;
                case InputZoneKind.MouseMove:
                    moved = true;
                    _lastMouseX = Math.Clamp(pulse.MouseRatioX, 0f, 1f);
                    _lastMouseY = Math.Clamp(pulse.MouseRatioY, 0f, 1f);
                    continue;
                default:
                    continue;
            }

            if (pulse.IsMenuConfirmOrNav) menuKeys++;
            if (!pulse.IsRepeat) counted++;
            if (KeyboardLayout63.IsValidIndex(pulse.KeyIndex))
            {
                (pressedKeys ??= new List<int>(8)).Add(pulse.KeyIndex);
            }
        }

        double kpm;
        lock (_statsLock)
        {
            for (int i = 0; i < counted; i++)
            {
                _recentKeyTimestamps.Enqueue(nowMs);
            }

            long cutoff = nowMs - RollingWindowMs;
            while (_recentKeyTimestamps.Count > 0 && _recentKeyTimestamps.Peek() < cutoff)
            {
                _recentKeyTimestamps.Dequeue();
            }

            kpm = _recentKeyTimestamps.Count * (60_000.0 / RollingWindowMs);
        }

        bool any = left > 0 || right > 0 || center > 0 || clicks > 0 || moved;
        return new FrameInputSummary(
            left, right, center, clicks, moved,
            _lastMouseX, _lastMouseY,
            counted, kpm, any,
            pressedKeys?.ToArray(), menuKeys);
    }
}
