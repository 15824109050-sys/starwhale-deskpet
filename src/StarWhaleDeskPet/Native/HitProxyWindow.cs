using System.ComponentModel;
using StarWhaleDeskPet.Core;
using static StarWhaleDeskPet.Native.Win32Interop;
using Point = System.Drawing.Point;

namespace StarWhaleDeskPet.Native;

internal sealed class HitProxyWindow : Form
{
    private const int GestureThresholdPixels = 5;
    private readonly System.Windows.Forms.Timer _gestureTimer = new() { Interval = 15 };
    private readonly List<HitRegionRect> _dipRegions = [];
    private List<PixelHitRegion> _pixelRegions = [];
    private List<PixelHitRegion> _nextPixelRegions = [];
    private Rectangle _stageBounds;
    private float _dpiScale = 1f;
    private LeftPress? _press;
    private bool _rightButtonDown;
    private int _rightPhysicalButton = VkRightButton;
    private HitRegionRect? _lastClick;
    private bool _menuSuspended;
    private bool _clickThroughSuspended;
    private bool _stageHiddenSuspended;
    private bool _alwaysOnTop;

    private bool IsSuspended => _menuSuspended || _clickThroughSuspended || _stageHiddenSuspended;

    internal event Action<HitInteractionEvent>? InteractionOccurred;

    internal HitProxyWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        _gestureTimer.Tick += (_, _) => PollGesture();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExLayered | WsExToolWindow | WsExNoActivate;
            if (IsSuspended) parameters.ExStyle |= WsExTransparent;
            parameters.ClassStyle |= CsDoubleClicks;
            return parameters;
        }
    }

    internal bool HasActivePress => _press is not null || _rightButtonDown;
    internal bool IsGestureTimerRunning => _gestureTimer.Enabled;
    internal bool HasHitRegions => !IsSuspended && _pixelRegions.Count > 0;

    internal void SetAlwaysOnTop(bool alwaysOnTop)
    {
        _alwaysOnTop = alwaysOnTop;
        if (Visible && !IsSuspended) RestoreWindowPosition();
    }

    internal void SetMenuSuspended(bool suspended)
    {
        if (_menuSuspended == suspended) return;
        _menuSuspended = suspended;
        UpdateSuspensionState();
    }

    internal void SetClickThroughSuspended(bool suspended)
    {
        if (_clickThroughSuspended == suspended) return;
        _clickThroughSuspended = suspended;
        UpdateSuspensionState();
    }

    internal void SetStageHiddenSuspended(bool hidden)
    {
        if (_stageHiddenSuspended == hidden) return;
        _stageHiddenSuspended = hidden;
        UpdateSuspensionState();
    }

    private void UpdateSuspensionState()
    {
        if (IsHandleCreated)
        {
            nint style = GetWindowLongPtr(Handle, GwlExStyle);
            nint updatedStyle = IsSuspended ? style | WsExTransparent : style & ~WsExTransparent;
            if (updatedStyle != style) SetWindowLongPtr(Handle, GwlExStyle, updatedStyle);
        }

        if (IsSuspended)
        {
            _lastClick = null;
            Hide();
            CancelPress();
        }
        else
        {
            ApplyHitRegions();
        }
    }

    internal void SetStageBounds(Rectangle bounds, float dpiScale)
    {
        if (bounds == _stageBounds && dpiScale == _dpiScale)
        {
            return;
        }

        bool rebuildRegion = bounds.Size != _stageBounds.Size || dpiScale != _dpiScale;
        if (!SetWindowPos(Handle, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            SwpNoActivate | SwpNoZOrder | SwpNoOwnerZOrder))
        {
            Hide();
            throw new Win32Exception();
        }

        _stageBounds = bounds;
        _dpiScale = dpiScale;
        if (rebuildRegion)
        {
            ApplyHitRegions();
        }
    }

    internal void UpdateHitRegions(IReadOnlyList<HitRegionRect> dipRegions)
    {
        _dipRegions.Clear();
        for (int index = 0; index < dipRegions.Count; index++)
        {
            _dipRegions.Add(dipRegions[index]);
        }
        ApplyHitRegions();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!SetLayeredWindowAttributes(Handle, 0, 1, LwaAlpha))
        {
            throw new Win32Exception();
        }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmMouseActivate:
                int mouseMsg = (ushort)(((long)m.LParam >> 16) & 0xFFFF);
                m.Result = mouseMsg is WmRightButtonDown or WmRightButtonUp ? MaActivate : MaNoActivate;
                return;
            case WmDpiChanged:
                m.Result = 0;
                return;
            case WmLeftButtonDown:
            case WmLeftButtonDoubleClick:
                BeginPress(GetScreenPoint(m.LParam), m.Msg == WmLeftButtonDoubleClick);
                return;
            case WmMouseMove when _press is not null:
                if (GetPhysicalCursorPos(out var cursor))
                {
                    MoveActivePress(new Point(cursor.X, cursor.Y));
                }
                return;
            case WmLeftButtonUp:
                FinishPress(GetScreenPoint(m.LParam));
                return;
            case WmRightButtonDown:
                BeginRightPress(GetScreenPoint(m.LParam));
                return;
            case WmRightButtonUp:
                FinishRightPress(GetScreenPoint(m.LParam));
                return;
            case WmCancelMode:
                CancelPress();
                break;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _press = null;
            _rightButtonDown = false;
            _gestureTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    internal readonly record struct PixelHitRegion(HitRegionRect Region, Rectangle Bounds);

    internal static Rectangle ToPixelBounds(HitRegionRect region, float dpiScale, int pixelWidth, int pixelHeight)
    {
        if (GetPriority(region.ZoneType) == 0 || !float.IsFinite(region.X) || !float.IsFinite(region.Y) ||
            !float.IsFinite(region.Width) || !float.IsFinite(region.Height) || region.Width <= 0 || region.Height <= 0)
        {
            return Rectangle.Empty;
        }

        int left = (int)Math.Clamp(Math.Floor((double)region.X * dpiScale), 0, pixelWidth);
        int top = (int)Math.Clamp(Math.Floor((double)region.Y * dpiScale), 0, pixelHeight);
        int right = (int)Math.Clamp(Math.Ceiling(((double)region.X + region.Width) * dpiScale), 0, pixelWidth);
        int bottom = (int)Math.Clamp(Math.Ceiling(((double)region.Y + region.Height) * dpiScale), 0, pixelHeight);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    internal static HitRegionRect? HitTest(IReadOnlyList<PixelHitRegion> regions, Point localPixelPoint)
    {
        HitRegionRect? best = null;
        int bestPriority = 0;
        foreach (var region in regions)
        {
            int priority = GetPriority(region.Region.ZoneType);
            if (priority > bestPriority && region.Bounds.Contains(localPixelPoint))
            {
                best = region.Region;
                bestPriority = priority;
            }
        }
        return best;
    }

    private static int GetPriority(HitZoneType zone) => zone switch
    {
        HitZoneType.PokeCheek or HitZoneType.TouchTailOrEar => 4,
        HitZoneType.PetHead or HitZoneType.CompanionHead => 3,
        HitZoneType.Keyboard => 2,
        HitZoneType.DragBody or HitZoneType.CompanionBody => 1,
        _ => 0
    };

    private void ApplyHitRegions()
    {
        if (IsSuspended) return;
        _nextPixelRegions.Clear();
        foreach (var region in _dipRegions)
        {
            var bounds = ToPixelBounds(region, _dpiScale, _stageBounds.Width, _stageBounds.Height);
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                _nextPixelRegions.Add(new PixelHitRegion(region, bounds));
            }
        }

        if (_nextPixelRegions.Count == 0)
        {
            CancelPress();
            _pixelRegions.Clear();
            Hide();
            return;
        }

        if (!MatchesAppliedRegion())
        {
            try
            {
                SetRegionUnion();
            }
            catch
            {
                _pixelRegions.Clear();
                Hide();
                throw;
            }
        }

        (_pixelRegions, _nextPixelRegions) = (_nextPixelRegions, _pixelRegions);
        if (!Visible)
        {
            Show();
            RestoreWindowPosition();
        }
    }

    private void RestoreWindowPosition()
    {
        nint band = _alwaysOnTop ? HwndTopmost : HwndNotTopmost;
        if (!SetWindowPos(Handle, band, _stageBounds.X, _stageBounds.Y, _stageBounds.Width, _stageBounds.Height,
            SwpNoActivate | SwpNoOwnerZOrder | SwpFrameChanged))
        {
            var error = new Win32Exception();
            Hide();
            throw error;
        }
    }

    private bool MatchesAppliedRegion()
    {
        if (_pixelRegions.Count != _nextPixelRegions.Count)
        {
            return false;
        }
        for (int index = 0; index < _pixelRegions.Count; index++)
        {
            if (_pixelRegions[index].Bounds != _nextPixelRegions[index].Bounds)
            {
                return false;
            }
        }
        return true;
    }

    private void SetRegionUnion()
    {
        nint union = CreateRectRgn(0, 0, 0, 0);
        if (union == 0)
        {
            throw new InvalidOperationException("Unable to create a window region.");
        }

        try
        {
            foreach (var region in _nextPixelRegions)
            {
                var bounds = region.Bounds;
                nint part = CreateRectRgn(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
                if (part == 0)
                {
                    throw new InvalidOperationException("Unable to create a window region.");
                }
                int combined = CombineRgn(union, union, part, RgnOr);
                DeleteObject(part);
                if (combined == RgnError)
                {
                    throw new InvalidOperationException("Unable to combine window regions.");
                }
            }

            if (SetWindowRgn(Handle, union, redraw: Visible) == 0)
            {
                throw new InvalidOperationException("Unable to set the window region.");
            }
            union = 0; // SetWindowRgn takes ownership on success.
        }
        finally
        {
            if (union != 0)
            {
                DeleteObject(union);
            }
        }
    }

    internal void BeginPress(Point screenPoint, bool doubleClick)
    {
        CancelPress();
        var previousClick = _lastClick;
        _lastClick = null;
        if (HitTestScreen(screenPoint) is not { } target)
        {
            return;
        }

        int button = GetSystemMetrics(SmSwapButton) == 0 ? VkLeftButton : VkRightButton;
        bool isDoubleClickCandidate = doubleClick && SameTarget(previousClick, target);
        _press = new LeftPress(target, screenPoint, button, isDoubleClickCandidate);
        _gestureTimer.Start();
    }

    private void BeginRightPress(Point screenPoint)
    {
        if (HitTestScreen(screenPoint) is null)
        {
            return;
        }

        _rightButtonDown = true;
        _rightPhysicalButton = GetSystemMetrics(SmSwapButton) == 0 ? VkRightButton : VkLeftButton;
        _gestureTimer.Start();
    }

    private void FinishRightPress(Point screenPoint)
    {
        _rightButtonDown = false;
        if (_press is null)
        {
            _gestureTimer.Stop();
        }

        if (HitTestScreen(screenPoint) is { } target)
        {
            Emit(HitInteractionKind.ContextMenu, target, screenPoint);
        }
    }

    private void PollGesture()
    {
        if (_rightButtonDown && GetAsyncKeyState(_rightPhysicalButton) >= 0)
        {
            _rightButtonDown = false;
            if (_press is null)
            {
                _gestureTimer.Stop();
            }
        }

        if (_press is not { } press)
        {
            return;
        }

        // A background HWND cannot rely on capture beyond its visible region.
        bool buttonDown = GetAsyncKeyState(press.Button) < 0;
        var screenPoint = GetPhysicalCursorPos(out var cursor) ? new Point(cursor.X, cursor.Y) : press.LastPoint;
        if (buttonDown)
        {
            TrackPress(press, screenPoint);
        }
        else
        {
            FinishPress(screenPoint);
        }
    }

    internal void MoveActivePress(Point screenPoint)
    {
        if (_press is { } press)
        {
            TrackPress(press, screenPoint);
        }
    }

    private void TrackPress(LeftPress press, Point screenPoint)
    {
        int deltaX = screenPoint.X - press.LastPoint.X;
        int deltaY = screenPoint.Y - press.LastPoint.Y;
        if (deltaX == 0 && deltaY == 0)
        {
            return;
        }
        press.LastPoint = screenPoint;

        double offsetX = (double)screenPoint.X - press.StartPoint.X;
        double offsetY = (double)screenPoint.Y - press.StartPoint.Y;
        press.ExceededTapDistance |= offsetX * offsetX + offsetY * offsetY > GestureThresholdPixels * GestureThresholdPixels;

        switch (press.Region.ZoneType)
        {
            case HitZoneType.PetHead:
            case HitZoneType.CompanionHead:
            case HitZoneType.PokeCheek:
            case HitZoneType.TouchTailOrEar:
            case HitZoneType.DragBody:
            case HitZoneType.CompanionBody:
            case HitZoneType.Keyboard:
                if (!press.IsDragging && press.ExceededTapDistance)
                {
                    press.IsDragging = true;
                    deltaX = (int)offsetX;
                    deltaY = (int)offsetY;
                    Emit(HitInteractionKind.DragStarted, press.Region, press.StartPoint);
                }
                if (press.IsDragging && ReferenceEquals(_press, press))
                {
                    Emit(HitInteractionKind.DragDelta, press.Region, screenPoint, deltaX, deltaY);
                }
                break;
        }
    }

    internal void FinishPress(Point screenPoint)
    {
        if (_press is not { } press)
        {
            return;
        }

        TrackPress(press, screenPoint);
        if (!ReferenceEquals(_press, press))
        {
            return;
        }
        _press = null;
        if (!_rightButtonDown)
        {
            _gestureTimer.Stop();
        }

        if (press.IsDragging)
        {
            Emit(HitInteractionKind.DragEnded, press.Region, screenPoint);
        }
        else if (!press.ExceededTapDistance)
        {
            if (press.IsDoubleClickCandidate)
            {
                _lastClick = null;
                Emit(HitInteractionKind.DoubleClick, press.Region, screenPoint);
            }
            else
            {
                _lastClick = press.Region;
                Emit(HitInteractionKind.Click, press.Region, screenPoint);
            }
        }
    }

    internal void SimulateDragPressForTesting(HitRegionRect region, Point startPoint, Point dragPoint)
    {
        _press = new LeftPress(region, startPoint, VkLeftButton);
        _gestureTimer.Start();
        TrackPress(_press, dragPoint);
    }

    internal void SimulateTrackMoveForTesting(Point screenPoint)
    {
        if (_press is { } press)
        {
            TrackPress(press, screenPoint);
        }
    }

    private void CancelPress()
    {
        var press = _press;
        _press = null;
        _rightButtonDown = false;
        _gestureTimer.Stop();
        if (press is { IsDragging: true })
        {
            Emit(HitInteractionKind.DragEnded, press.Region, press.LastPoint);
        }
    }

    private static bool SameTarget(HitRegionRect? candidate, HitRegionRect target)
    {
        if (candidate is not { } hit || hit.CharacterId != target.CharacterId) return false;
        // Treat body hit regions as one double-click target. The keyboard only matches another keyboard click.
        bool hitIsBody = hit.ZoneType is not (HitZoneType.None or HitZoneType.Keyboard);
        bool targetIsBody = target.ZoneType is not (HitZoneType.None or HitZoneType.Keyboard);
        return hitIsBody && targetIsBody ? true : hit.Id == target.Id && hit.ZoneType == target.ZoneType;
    }

    private HitRegionRect? HitTestScreen(Point screenPoint) => IsSuspended ? null : HitTest(_pixelRegions,
        new Point(screenPoint.X - _stageBounds.X, screenPoint.Y - _stageBounds.Y));

    private Point GetScreenPoint(nint lParam)
    {
        var client = new Win32Interop.Point(unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)));
        ClientToScreen(Handle, ref client);
        return new Point(client.X, client.Y);
    }

    private void Emit(HitInteractionKind kind, HitRegionRect region, Point screen, int deltaX = 0, int deltaY = 0) =>
        InteractionOccurred?.Invoke(new HitInteractionEvent(kind, region.ZoneType, region.CharacterId,
            (screen.X - _stageBounds.X) / _dpiScale, (screen.Y - _stageBounds.Y) / _dpiScale,
            deltaX / _dpiScale, deltaY / _dpiScale, screen.X, screen.Y));

    private sealed class LeftPress(HitRegionRect region, Point startPoint, int button, bool isDoubleClickCandidate = false)
    {
        internal readonly HitRegionRect Region = region;
        internal readonly Point StartPoint = startPoint;
        internal readonly int Button = button;
        internal readonly bool IsDoubleClickCandidate = isDoubleClickCandidate;
        internal Point LastPoint = startPoint;
        internal bool ExceededTapDistance;
        internal bool IsDragging;
    }
}
