using System.ComponentModel;
using Microsoft.Win32;
using static StarWhaleDeskPet.Native.ScreenWorkAreaHelper;
using static StarWhaleDeskPet.Native.Win32Interop;
using Point = System.Drawing.Point;

namespace StarWhaleDeskPet.Native;

/// <summary>Create, use, and dispose on a PerMonitorV2-aware WinForms message thread.</summary>
public sealed class NativeStageHost : INativeStageHost
{
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;
    private readonly LayeredVisualWindow _visual = new();
    private readonly HitProxyWindow _hitProxy = new();
    private IReadOnlyList<MonitorWorkAreaInfo> _monitors = Array.Empty<MonitorWorkAreaInfo>();
    private string? _preferredDeviceName;
    private float _stageDipWidth;
    private float _stageDipHeight;
    private float _marginRightDip;
    private float _marginBottomDip;
    private PointF _dragOffsetDip;
    private int _visualOffsetX;
    private int _visualOffsetY;
    private bool _isDragging;
    private bool _alwaysOnTop = true;
    private int _displayRefreshPending;
    private bool _initialized;
    private volatile bool _disposed;

    public event Action<HitInteractionEvent>? InteractionOccurred;
    public event Action<ScreenAnchorPlacement>? PlacementChanged;

    public bool EdgeSnapEnabled { get; set; } = true;
    public bool IsStageHidden { get; private set; }
    public bool HasActivePress => !_disposed && _hitProxy.HasActivePress;
    public float CurrentDpiScale => _initialized ? CurrentPlacement.DpiScale : 1f;
    public ScreenAnchorPlacement CurrentPlacement { get; private set; }
    public Point CurrentVisualOffset => new(_visualOffsetX, _visualOffsetY);
    public IReadOnlyList<MonitorWorkAreaInfo> CurrentMonitors => _monitors;
    public MonitorWorkAreaInfo? CurrentMonitor =>
        _initialized && _monitors.Count > 0 ? FindMonitorByName(_monitors, CurrentPlacement.DeviceName) : null;

    public void InitializeStage(float stageDipWidth, float stageDipHeight, string? preferredDeviceName,
        float marginRightDip, float marginBottomDip, bool alwaysOnTop)
    {
        VerifyAccess();
        if (_initialized)
        {
            throw new InvalidOperationException("The stage is already initialized.");
        }

        var monitors = GetCurrentMonitors();
        if (monitors.Count == 0)
        {
            throw new InvalidOperationException("The current Windows session has no monitor work area.");
        }
        var placement = ResolvePlacement(monitors, preferredDeviceName, stageDipWidth, stageDipHeight, marginRightDip, marginBottomDip);

        // An owned HWND stays above its owner in both Z-order bands.
        _hitProxy.Owner = _visual;
        _alwaysOnTop = alwaysOnTop;
        ApplyPlacement(placement);
        ApplyTopmost(alwaysOnTop);
        _visual.Show();

        _monitors = monitors;
        _stageDipWidth = stageDipWidth;
        _stageDipHeight = stageDipHeight;
        _preferredDeviceName = preferredDeviceName;
        _marginRightDip = marginRightDip;
        _marginBottomDip = marginBottomDip;
        _hitProxy.InteractionOccurred += OnInteraction;
        _visual.DisplayGeometryChanged += QueueDisplayRefresh;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _initialized = true;
        PlacementChanged?.Invoke(CurrentPlacement);
    }

    public void ResizeStage(float stageDipWidth, float stageDipHeight)
    {
        RequireInitialized();
        SetVisualOffset(0, 0);
        var placement = ResolvePlacement(_monitors, _preferredDeviceName, stageDipWidth, stageDipHeight,
            _marginRightDip, _marginBottomDip);
        _stageDipWidth = stageDipWidth;
        _stageDipHeight = stageDipHeight;
        ApplyPlacement(placement);
    }

    public void SetAlwaysOnTop(bool alwaysOnTop)
    {
        RequireInitialized();
        _alwaysOnTop = alwaysOnTop;
        ApplyTopmost(alwaysOnTop);
    }

    public void SetMenuSuspended(bool suspended)
    {
        RequireInitialized();
        _hitProxy.SetMenuSuspended(suspended);
    }

    public void SetClickThrough(bool clickThrough)
    {
        RequireInitialized();
        _hitProxy.SetClickThroughSuspended(clickThrough);
    }

    public void SetStageHidden(bool hidden)
    {
        RequireInitialized();
        if (IsStageHidden == hidden) return;
        IsStageHidden = hidden;

        if (hidden)
        {
            _isDragging = false;
            _hitProxy.SetStageHiddenSuspended(true);
            _visual.Hide();
        }
        else
        {
            _visual.Show();
            PositionWindows(CurrentPlacement, visualAlreadyPlaced: false);
            ApplyTopmost(_alwaysOnTop);
            _hitProxy.SetStageHiddenSuspended(false);
        }
    }

    public void SetVisualOffset(int offsetPixelX, int offsetPixelY)
    {
        RequireInitialized();
        if (_isDragging)
        {
            offsetPixelX = 0;
            offsetPixelY = 0;
        }
        if (_visualOffsetX == offsetPixelX && _visualOffsetY == offsetPixelY)
        {
            return;
        }

        _visualOffsetX = offsetPixelX;
        _visualOffsetY = offsetPixelY;
        PositionWindows(CurrentPlacement, visualAlreadyPlaced: false);
    }

    public void MoveToScreenCorner(string? preferredDeviceName, float marginRightDip, float marginBottomDip)
    {
        RequireInitialized();
        var placement = ResolvePlacement(_monitors, preferredDeviceName, _stageDipWidth, _stageDipHeight,
            marginRightDip, marginBottomDip);
        _preferredDeviceName = preferredDeviceName;
        _marginRightDip = marginRightDip;
        _marginBottomDip = marginBottomDip;
        SetVisualOffset(0, 0);
        ApplyPlacement(placement);
    }

    public void PresentPremultipliedBgra(ReadOnlySpan<byte> bgraPremulPixels, int pixelWidth, int pixelHeight)
    {
        RequireInitialized();
        var placement = CurrentPlacement;
        if (pixelWidth != placement.WindowPixelWidth || pixelHeight != placement.WindowPixelHeight)
        {
            var monitor = FindMonitorByName(_monitors, placement.DeviceName);
            placement = AnchorToCorner(monitor, pixelWidth, pixelHeight, _marginRightDip, _marginBottomDip);
        }

        _visual.PresentPremultipliedBgra(bgraPremulPixels, pixelWidth, pixelHeight,
            placement.WindowScreenX + _visualOffsetX, placement.WindowScreenY + _visualOffsetY);
        ApplyPlacement(placement, visualAlreadyPlaced: true);
    }

    public void UpdateHitRegions(IReadOnlyList<HitRegionRect> dipRegions)
    {
        RequireInitialized();
        ArgumentNullException.ThrowIfNull(dipRegions);
        _hitProxy.UpdateHitRegions(dipRegions);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        VerifyAccess();
        _disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _visual.DisplayGeometryChanged -= QueueDisplayRefresh;
        _hitProxy.InteractionOccurred -= OnInteraction;
        try
        {
            _hitProxy.Dispose();
        }
        finally
        {
            _visual.Dispose();
        }
    }

    private void ApplyPlacement(ScreenAnchorPlacement placement, bool visualAlreadyPlaced = false)
    {
        if (_initialized && placement == CurrentPlacement)
        {
            return;
        }

        PositionWindows(placement, visualAlreadyPlaced);
        CurrentPlacement = placement;
        if (_initialized)
        {
            PlacementChanged?.Invoke(placement);
        }
    }

    private void PositionWindows(ScreenAnchorPlacement placement, bool visualAlreadyPlaced)
    {
        var bounds = new Rectangle(
            placement.WindowScreenX + _visualOffsetX,
            placement.WindowScreenY + _visualOffsetY,
            placement.WindowPixelWidth,
            placement.WindowPixelHeight);
        if (!visualAlreadyPlaced && !SetWindowPos(_visual.Handle, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            SwpNoActivate | SwpNoZOrder | SwpNoOwnerZOrder))
        {
            throw new Win32Exception();
        }

        _hitProxy.SetStageBounds(bounds, placement.DpiScale);
    }

    private void ApplyTopmost(bool alwaysOnTop)
    {
        nint band = alwaysOnTop ? HwndTopmost : HwndNotTopmost;
        const uint flags = SwpNoActivate | SwpNoMove | SwpNoSize | SwpNoOwnerZOrder;
        if (!SetWindowPos(_visual.Handle, band, 0, 0, 0, 0, flags))
        {
            throw new Win32Exception();
        }
        _hitProxy.SetAlwaysOnTop(alwaysOnTop);
    }

    private void OnInteraction(HitInteractionEvent interaction)
    {
        if (interaction.Kind == HitInteractionKind.DragStarted)
        {
            _isDragging = true;
            if (_visualOffsetX != 0 || _visualOffsetY != 0)
            {
                var monitor = FindMonitorByName(_monitors, CurrentPlacement.DeviceName);
                var clamped = ClampToMonitor(
                    monitor,
                    CurrentPlacement.WindowScreenX + _visualOffsetX,
                    CurrentPlacement.WindowScreenY + _visualOffsetY,
                    CurrentPlacement.WindowPixelWidth,
                    CurrentPlacement.WindowPixelHeight);
                var settled = GetPlacement(monitor, clamped.X, clamped.Y,
                    CurrentPlacement.WindowPixelWidth, CurrentPlacement.WindowPixelHeight);
                _visualOffsetX = 0;
                _visualOffsetY = 0;
                _preferredDeviceName = settled.DeviceName;
                _marginRightDip = settled.MarginRightDip;
                _marginBottomDip = settled.MarginBottomDip;
                if (settled == CurrentPlacement)
                {
                    PositionWindows(settled, visualAlreadyPlaced: false);
                }
                else
                {
                    ApplyPlacement(settled);
                }
                _dragOffsetDip = new PointF(
                    (interaction.ScreenX - CurrentPlacement.WindowScreenX) / CurrentDpiScale,
                    (interaction.ScreenY - CurrentPlacement.WindowScreenY) / CurrentDpiScale);
            }
            else
            {
                _dragOffsetDip = new PointF(interaction.LocalDipX, interaction.LocalDipY);
            }
        }
        else if (interaction.Kind == HitInteractionKind.DragDelta)
        {
            if (!_hitProxy.HasHitRegions)
            {
                return;
            }
            var monitor = FindMonitorForWindow(_monitors, interaction.ScreenX, interaction.ScreenY, 1, 1);
            float scale = monitor.DpiScale;
            bool sameScale = scale == CurrentDpiScale;
            int width = sameScale ? CurrentPlacement.WindowPixelWidth : ToPixelSize(_stageDipWidth, scale);
            int height = sameScale ? CurrentPlacement.WindowPixelHeight : ToPixelSize(_stageDipHeight, scale);
            double x = interaction.ScreenX - Math.Round((double)_dragOffsetDip.X * scale, MidpointRounding.AwayFromZero);
            double y = interaction.ScreenY - Math.Round((double)_dragOffsetDip.Y * scale, MidpointRounding.AwayFromZero);
            var origin = EdgeSnapEnabled
                ? SnapToMonitor(monitor, x, y, width, height, 28f)
                : ClampToMonitor(monitor, x, y, width, height);
            var placement = GetPlacement(monitor, origin.X, origin.Y, width, height);
            _preferredDeviceName = placement.DeviceName;
            _marginRightDip = placement.MarginRightDip;
            _marginBottomDip = placement.MarginBottomDip;
            ApplyPlacement(placement);
            interaction = interaction with
            {
                LocalDipX = (interaction.ScreenX - CurrentPlacement.WindowScreenX) / CurrentDpiScale,
                LocalDipY = (interaction.ScreenY - CurrentPlacement.WindowScreenY) / CurrentDpiScale
            };
        }
        else if (interaction.Kind == HitInteractionKind.DragEnded)
        {
            _isDragging = false;
        }

        if (!_disposed)
        {
            InteractionOccurred?.Invoke(interaction);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => QueueDisplayRefresh();

    private void QueueDisplayRefresh()
    {
        if (_disposed || !_visual.IsHandleCreated || Interlocked.Exchange(ref _displayRefreshPending, 1) != 0)
        {
            return;
        }

        try
        {
            _visual.BeginInvoke(RefreshDisplayGeometry);
        }
        catch (InvalidOperationException) when (_disposed || !_visual.IsHandleCreated)
        {
            Interlocked.Exchange(ref _displayRefreshPending, 0);
        }
    }

    private void RefreshDisplayGeometry()
    {
        Interlocked.Exchange(ref _displayRefreshPending, 0);
        if (_disposed)
        {
            return;
        }

        var monitors = GetCurrentMonitors();
        if (monitors.Count > 0)
        {
            _monitors = monitors;
            SetVisualOffset(0, 0);
            ApplyPlacement(ResolvePlacement(monitors, _preferredDeviceName, _stageDipWidth, _stageDipHeight,
                _marginRightDip, _marginBottomDip));
        }
    }

    private void RequireInitialized()
    {
        VerifyAccess();
        if (!_initialized)
        {
            throw new InvalidOperationException("Initialize the stage first.");
        }
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Environment.CurrentManagedThreadId != _ownerThread)
        {
            throw new InvalidOperationException("Stage operations must run on the WinForms thread that created the host.");
        }
    }
}
