using System.ComponentModel;
using static StarWhaleDeskPet.Native.Win32Interop;

namespace StarWhaleDeskPet.Native;

public enum GlobalHotkeyAction
{
    TogglePrivacyPause = 1,
    SwitchCharacter = 2,
    ToggleDuoMode = 3,
    ToggleOfficeClickThrough = 4
}

/// <summary>Create, register, and dispose on the same WinForms message thread.</summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private readonly HashSet<GlobalHotkeyAction> _registered = [];
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;
    private HotkeyWindow? _window;
    private bool _disposed;

    public event Action<GlobalHotkeyAction>? HotkeyPressed;

    public bool RegisterDefaults()
    {
        bool privacy = TryRegister(GlobalHotkeyAction.TogglePrivacyPause);
        bool character = TryRegister(GlobalHotkeyAction.SwitchCharacter);
        bool duo = TryRegister(GlobalHotkeyAction.ToggleDuoMode);
        return privacy && character && duo;
    }

    public bool TryRegister(GlobalHotkeyAction action) => TryRegister(action, virtualKeyOverride: null);

    public bool TryRegister(GlobalHotkeyAction action, uint? virtualKeyOverride)
    {
        VerifyAccess();
        uint virtualKey = virtualKeyOverride ?? action switch
        {
            GlobalHotkeyAction.TogglePrivacyPause => 'P',
            GlobalHotkeyAction.SwitchCharacter => 'S',
            GlobalHotkeyAction.ToggleDuoMode => 'D',
            GlobalHotkeyAction.ToggleOfficeClickThrough => 'O',
            _ => 0
        };
        if (virtualKey == 0 || _registered.Contains(action))
        {
            return virtualKey != 0;
        }

        if (_window is null)
        {
            var window = new HotkeyWindow(this);
            try
            {
                window.CreateHandle(new CreateParams { Parent = HwndMessage });
            }
            catch (Win32Exception)
            {
                window.DestroyHandle();
                return false;
            }
            _window = window;
        }

        if (!RegisterHotKey(_window.Handle, (int)action, ModControl | ModAlt | ModNoRepeat, virtualKey))
        {
            return false;
        }
        _registered.Add(action);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        VerifyAccess();
        _disposed = true;

        if (_window is { } window)
        {
            foreach (var action in _registered)
            {
                UnregisterHotKey(window.Handle, (int)action);
            }
            _registered.Clear();
            _window = null;
            window.DestroyHandle();
        }
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Environment.CurrentManagedThreadId != _ownerThread)
        {
            throw new InvalidOperationException("Hotkey operations must run on the WinForms thread that registered them.");
        }
    }

    private sealed class HotkeyWindow(GlobalHotkeyService service) : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey)
            {
                var action = (GlobalHotkeyAction)(int)m.WParam;
                if (!service._disposed && service._registered.Contains(action))
                {
                    service.HotkeyPressed?.Invoke(action);
                }
                return;
            }
            base.WndProc(ref m);
        }
    }
}
