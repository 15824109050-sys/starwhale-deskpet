using System.Buffers.Binary;
using System.ComponentModel;
using System.Security.Cryptography;
using StarWhaleDeskPet.Core;
using static StarWhaleDeskPet.Native.Win32Interop;

namespace StarWhaleDeskPet.Native;

/// <summary>Create, start, pause, and dispose on the same WinForms message thread.</summary>
public sealed class RawInputActivityMonitor : IAnonymousInputSource
{
    private const int MousePulseIntervalMs = 30;
    private const int MouseIdleResetMs = 150;
    private const float MotionScale = 64f;
    private static RawInputActivityMonitor? s_registeredMonitor;

    private readonly int _ownerThread = Environment.CurrentManagedThreadId;
    private readonly byte[] _slotKey = RandomNumberGenerator.GetBytes(32);
    private readonly HashSet<AnonymousKeySlot> _heldSlots = [];
    private InputWindow? _window;
    private bool _started;
    private bool _disposed;
    private int _privacyGeneration;
    private long _lastMouseMoveMs = -MouseIdleResetMs;
    private long _lastMousePulseMs = -MousePulseIntervalMs;
    private float _pendingMouseX;
    private float _pendingMouseY;
    private float _mouseRatioX = 0.5f;
    private float _mouseRatioY = 0.5f;
    private (int X, int Y, bool VirtualDesktop)? _lastAbsoluteBucket;

    public event Action<AnonymousInputPulse>? PulseReceived;

    public bool IsRawInputActive => _window is not null;
    public bool IsPrivacyPaused { get; private set; }

    public void Start()
    {
        VerifyAccess();
        _started = true;
        if (!IsPrivacyPaused)
        {
            RegisterInput();
        }
    }

    public void SetPrivacyPaused(bool paused)
    {
        VerifyAccess();
        if (IsPrivacyPaused == paused)
        {
            return;
        }

        IsPrivacyPaused = paused;
        if (paused)
        {
            _privacyGeneration++;
            _heldSlots.Clear();
            ClearMouseState();
            UnregisterInput();
            RandomNumberGenerator.Fill(_slotKey);
        }
        else if (_started)
        {
            RegisterInput();
        }
    }

    public unsafe long GetSystemIdleMilliseconds()
    {
        var info = new LastInputInfo { Size = (uint)sizeof(LastInputInfo) };
        return GetLastInputInfo(ref info) ? ComputeIdleMilliseconds(unchecked((uint)Environment.TickCount), info.Tick) : 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        VerifyAccess();
        _disposed = true;
        _heldSlots.Clear();
        ClearMouseState();
        CryptographicOperations.ZeroMemory(_slotKey);
        UnregisterInput();
    }

    internal static long ComputeIdleMilliseconds(uint nowTick, uint lastInputTick) => unchecked(nowTick - lastInputTick);

    internal void ProcessKeyboardInput(nint device, ushort makeCode, ushort vKey, ushort flags, long timestampMs)
    {
        if (_disposed || IsPrivacyPaused || makeCode == 0xFF || vKey >= 0xFF || (makeCode == 0 && vKey == 0))
        {
            return;
        }

        bool isE0 = (flags & RiKeyE0) != 0;
        ushort scanCode = makeCode;
        if (makeCode != 0 && isE0)
        {
            scanCode |= 0xE000;
        }
        else if (makeCode != 0 && (flags & RiKeyE1) != 0)
        {
            scanCode |= 0xE100;
        }
        var slot = GetAnonymousSlot(device, scanCode, vKey);
        if ((flags & RiKeyBreak) != 0)
        {
            _heldSlots.Remove(slot);
        }
        else if (_heldSlots.Add(slot))
        {
            // Treat the E1 Pause sequence as unmapped because it contains a Control scan code.
            int keyIndex = (flags & RiKeyE1) == 0 ? MapKeyIndex(makeCode, vKey, isE0) : -1;
            var zone = keyIndex >= 0 ? KeyboardLayout63.Keys[keyIndex].Zone : ClassifyKeyZone(scanCode, vKey);
            Publish(new AnonymousInputPulse(zone, timestampMs, KeyIndex: keyIndex));
        }
    }

    internal void ProcessMouseInput(in RawMouse mouse, long timestampMs)
    {
        if (_disposed || IsPrivacyPaused)
        {
            return;
        }

        int generation = _privacyGeneration;
        ReadMotion(mouse, out float dx, out float dy);
        if (dx != 0 || dy != 0)
        {
            if (timestampMs - _lastMouseMoveMs >= MouseIdleResetMs)
            {
                _pendingMouseX = _pendingMouseY = 0;
                _mouseRatioX = _mouseRatioY = 0.5f;
            }
            _lastMouseMoveMs = timestampMs;
            _pendingMouseX = Math.Clamp(_pendingMouseX + dx, -MotionScale * 4, MotionScale * 4);
            _pendingMouseY = Math.Clamp(_pendingMouseY + dy, -MotionScale * 4, MotionScale * 4);
            if (timestampMs - _lastMousePulseMs >= MousePulseIntervalMs)
            {
                // Smooth the ratio around neutral and keep both axes bounded regardless of device sensitivity.
                float moveX = MathF.Tanh(_pendingMouseX / MotionScale);
                float moveY = MathF.Tanh(_pendingMouseY / MotionScale);
                _mouseRatioX += (0.5f + moveX * 0.5f - _mouseRatioX) * 0.35f;
                _mouseRatioY += (0.5f + moveY * 0.5f - _mouseRatioY) * 0.35f;
                float intensity = MathF.Min(1f, MathF.Sqrt(moveX * moveX + moveY * moveY));
                _pendingMouseX = _pendingMouseY = 0;
                _lastMousePulseMs = timestampMs;
                Publish(new AnonymousInputPulse(InputZoneKind.MouseMove, timestampMs,
                    Intensity: intensity, MouseRatioX: _mouseRatioX, MouseRatioY: _mouseRatioY));
            }
        }

        if (generation == _privacyGeneration && (mouse.ButtonFlags & RiMouseLeftButtonDown) != 0)
        {
            Publish(new AnonymousInputPulse(InputZoneKind.MouseClick, timestampMs));
        }
        if (generation == _privacyGeneration && (mouse.ButtonFlags & RiMouseRightButtonDown) != 0)
        {
            Publish(new AnonymousInputPulse(InputZoneKind.MouseClick, timestampMs));
        }
    }

    internal static int MapKeyIndex(ushort makeCode, ushort vKey, bool isE0)
    {
        int keyIndex = (makeCode, isE0) switch
        {
            (>= 0x01 and <= 0x0F, false) => makeCode - 0x01, // Escape through Tab
            (>= 0x10 and <= 0x1B, false) => makeCode - 0x10 + 15, // Q through the right bracket
            (0x2B, false) => 27, // Backslash
            (0x3A, false) => 28, // Caps Lock
            (>= 0x1E and <= 0x28, false) => makeCode - 0x1E + 29, // A through Apostrophe
            (0x1C, _) => 40, // Main keyboard and numpad Enter
            (0x2A, false) => 41, // Left Shift
            (>= 0x2C and <= 0x36, false) => makeCode - 0x2C + 42,
            (0x48, true) => 53, // Up
            (0x1D, _) => 54, // Left and right Control
            (0x5B or 0x5C, true) => 55, // Left and right Windows keys
            (0x38, false) => 56, // Left Alt
            (0x39, false) => KeyboardLayout63.SpaceKeyIndex,
            (0x38, true) => 58, // Right Alt
            (0x5D, true) => 59, // Apps/Menu
            (0x4B, true) => 60, // Left
            (0x50, true) => 61, // Down
            (0x4D, true) => 62, // Right
            _ => -1
        };
        if (keyIndex >= 0)
        {
            return keyIndex;
        }

        var key = (Keys)vKey;
        // Map numpad digits to the number row and keep the original region when Num Lock is off.
        if (key is >= Keys.NumPad0 and <= Keys.NumPad9)
        {
            return key == Keys.NumPad0 ? 10 : key - Keys.NumPad0;
        }

        if (makeCode != 0)
        {
            return -1;
        }

        return key switch
        {
            Keys.Escape => 0,
            >= Keys.D1 and <= Keys.D9 => key - Keys.D0,
            Keys.D0 => 10,
            Keys.OemMinus => 11,
            Keys.Oemplus => 12,
            Keys.Back => 13,
            Keys.Tab => 14,
            Keys.Q => 15,
            Keys.W => 16,
            Keys.E => 17,
            Keys.R => 18,
            Keys.T => 19,
            Keys.Y => 20,
            Keys.U => 21,
            Keys.I => 22,
            Keys.O => 23,
            Keys.P => 24,
            Keys.OemOpenBrackets => 25,
            Keys.OemCloseBrackets => 26,
            Keys.OemPipe => 27,
            Keys.CapsLock => 28,
            Keys.A => 29,
            Keys.S => 30,
            Keys.D => 31,
            Keys.F => 32,
            Keys.G => 33,
            Keys.H => 34,
            Keys.J => 35,
            Keys.K => 36,
            Keys.L => 37,
            Keys.OemSemicolon => 38,
            Keys.OemQuotes => 39,
            Keys.Enter => 40,
            Keys.ShiftKey or Keys.LShiftKey => 41,
            Keys.Z => 42,
            Keys.X => 43,
            Keys.C => 44,
            Keys.V => 45,
            Keys.B => 46,
            Keys.N => 47,
            Keys.M => 48,
            Keys.Oemcomma => 49,
            Keys.OemPeriod => 50,
            Keys.OemQuestion => 51,
            Keys.RShiftKey => 52,
            Keys.Up => 53,
            Keys.ControlKey or Keys.LControlKey or Keys.RControlKey => 54,
            Keys.LWin or Keys.RWin => 55,
            Keys.LMenu => 56,
            Keys.Space => KeyboardLayout63.SpaceKeyIndex,
            Keys.Menu => isE0 ? 58 : 56,
            Keys.RMenu => 58,
            Keys.Apps => 59,
            Keys.Left => 60,
            Keys.Down => 61,
            Keys.Right => 62,
            _ => -1
        };
    }

    private static InputZoneKind ClassifyKeyZone(ushort makeCode, ushort vKey)
    {
        // Prefer physical positions so layouts and modifier state do not change the zones.
        if (makeCode != 0)
        {
            return makeCode switch
            {
                >= 0x02 and <= 0x06 or >= 0x10 and <= 0x14 or >= 0x1E and <= 0x22 or
                    0x29 or >= 0x2C and <= 0x30 or 0x56 => InputZoneKind.LeftKeys,
                >= 0x07 and <= 0x0D or >= 0x15 and <= 0x1B or >= 0x23 and <= 0x28 or
                    0x2B or >= 0x31 and <= 0x35 or 0x37 or >= 0x47 and <= 0x53 or
                    0xE01C or 0xE035 => InputZoneKind.RightKeys,
                _ => InputZoneKind.CenterKeys
            };
        }

        return vKey switch
        {
            >= '1' and <= '5' or 'Q' or 'W' or 'E' or 'R' or 'T' or 'A' or 'S' or 'D' or 'F' or 'G' or
                'Z' or 'X' or 'C' or 'V' or 'B' or 0xC0 => InputZoneKind.LeftKeys,
            >= '6' and <= '9' or '0' or 'Y' or 'U' or 'I' or 'O' or 'P' or 'H' or 'J' or 'K' or 'L' or 'N' or 'M' or
                >= 0x60 and <= 0x6F or >= 0xBA and <= 0xBF or >= 0xDB and <= 0xDE => InputZoneKind.RightKeys,
            _ => InputZoneKind.CenterKeys
        };
    }

    private AnonymousKeySlot GetAnonymousSlot(nint device, ushort scanCode, ushort vKey)
    {
        ulong deviceSlot = GetAnonymousDevice(device);
        Span<byte> identity = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(identity, deviceSlot);
        BinaryPrimitives.WriteUInt32LittleEndian(identity[8..], scanCode == 0 ? 0x10000u | vKey : scanCode);
        return new AnonymousKeySlot(deviceSlot, HashSlot(identity));
    }

    private ulong GetAnonymousDevice(nint device)
    {
        Span<byte> identity = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(identity, (long)device);
        return HashSlot(identity);
    }

    private ulong HashSlot(Span<byte> identity)
    {
        Span<byte> hash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(_slotKey, identity, hash);
        CryptographicOperations.ZeroMemory(identity);
        ulong slot = BinaryPrimitives.ReadUInt64LittleEndian(hash);
        CryptographicOperations.ZeroMemory(hash);
        return slot;
    }

    private void ReadMotion(in RawMouse mouse, out float dx, out float dy)
    {
        if ((mouse.Flags & MouseMoveAbsolute) == 0)
        {
            _lastAbsoluteBucket = null;
            dx = mouse.LastX;
            dy = mouse.LastY;
            return;
        }

        // Absolute devices supply 0..65535. Keep a coarse bucket only to estimate motion.
        var sample = (X: Math.Clamp(mouse.LastX, 0, 65535) >> 9, Y: Math.Clamp(mouse.LastY, 0, 65535) >> 9,
            VirtualDesktop: (mouse.Flags & MouseVirtualDesktop) != 0);
        if (_lastAbsoluteBucket is { } previous && previous.VirtualDesktop == sample.VirtualDesktop)
        {
            dx = (sample.X - previous.X) * 4f;
            dy = (sample.Y - previous.Y) * 4f;
        }
        else
        {
            dx = dy = 0;
        }
        _lastAbsoluteBucket = sample;
    }

    private void ClearMouseState()
    {
        _lastAbsoluteBucket = null;
        _lastMouseMoveMs = -MouseIdleResetMs;
        _lastMousePulseMs = -MousePulseIntervalMs;
        _pendingMouseX = _pendingMouseY = 0;
        _mouseRatioX = _mouseRatioY = 0.5f;
    }

    private void Publish(AnonymousInputPulse pulse)
    {
        if (!_disposed && !IsPrivacyPaused)
        {
            PulseReceived?.Invoke(pulse);
        }
    }

    private void RegisterInput()
    {
        // Windows keeps one target per keyboard/mouse usage in the process.
        if (_window is not null || Interlocked.CompareExchange(ref s_registeredMonitor, this, null) is not null)
        {
            return;
        }

        var window = new InputWindow(this);
        try
        {
            window.CreateHandle(new CreateParams { Parent = HwndMessage });
            if (ChangeRegistration(RidevInputSink | RidevDeviceNotify, window.Handle))
            {
                _window = window;
            }
        }
        catch (Win32Exception)
        {
            // GetSystemIdleMilliseconds remains available when Raw Input cannot be started.
        }
        finally
        {
            if (_window is null)
            {
                window.DestroyHandle();
                Interlocked.Exchange(ref s_registeredMonitor, null);
            }
        }
    }

    private void UnregisterInput()
    {
        if (_window is not { } window)
        {
            return;
        }

        _window = null;
        try
        {
            ChangeRegistration(RidevRemove, 0);
            // Destroy the old target so already queued WM_INPUT cannot be processed after resume.
            window.DestroyHandle();
        }
        finally
        {
            Interlocked.Exchange(ref s_registeredMonitor, null);
        }
    }

    private static unsafe bool ChangeRegistration(uint flags, nint target)
    {
        RawInputDevice* devices = stackalloc RawInputDevice[2];
        devices[0] = new RawInputDevice
        {
            UsagePage = HidUsagePageGeneric,
            Usage = HidUsageGenericKeyboard,
            Flags = flags,
            Target = target
        };
        devices[1] = devices[0];
        devices[1].Usage = HidUsageGenericMouse;
        uint size = (uint)sizeof(RawInputDevice);
        bool changed = RegisterRawInputDevices(devices, 2, size);
        if (!changed && flags == RidevRemove)
        {
            bool keyboardRemoved = RegisterRawInputDevices(devices, 1, size);
            bool mouseRemoved = RegisterRawInputDevices(devices + 1, 1, size);
            return keyboardRemoved && mouseRemoved;
        }
        return changed;
    }

    private unsafe void ReadInput(nint handle)
    {
        RawInput input = default;
        uint size = (uint)sizeof(RawInput);
        uint headerSize = (uint)sizeof(RawInputHeader);
        try
        {
            uint read = GetRawInputData(handle, RidInput, &input, ref size, headerSize);
            if (read == uint.MaxValue || read != input.Header.Size)
            {
                return;
            }

            long now = Environment.TickCount64;
            switch (input.Header.Type)
            {
                case RimTypeKeyboard when read >= headerSize + sizeof(RawKeyboard):
                    ref var keyboard = ref input.Data.Keyboard;
                    ProcessKeyboardInput(input.Header.Device, keyboard.MakeCode, keyboard.VKey, keyboard.Flags, now);
                    break;
                case RimTypeMouse when read >= headerSize + sizeof(RawMouse):
                    ProcessMouseInput(in input.Data.Mouse, now);
                    break;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(new Span<byte>(&input, sizeof(RawInput)));
        }
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Environment.CurrentManagedThreadId != _ownerThread)
        {
            throw new InvalidOperationException("Input capture operations must run on the WinForms thread that started capture.");
        }
    }

    private readonly record struct AnonymousKeySlot(ulong Device, ulong Key);

    private sealed class InputWindow(RawInputActivityMonitor monitor) : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            try
            {
                if (!ReferenceEquals(this, monitor._window) || monitor.IsPrivacyPaused)
                {
                    return;
                }
                if (m.Msg == WmInput)
                {
                    monitor.ReadInput(m.LParam);
                }
                else if (m.Msg == WmInputDeviceChange && m.WParam == GidcRemoval)
                {
                    ulong removed = monitor.GetAnonymousDevice(m.LParam);
                    monitor._heldSlots.RemoveWhere(slot => slot.Device == removed);
                }
            }
            finally
            {
                base.WndProc(ref m);
            }
        }
    }
}
