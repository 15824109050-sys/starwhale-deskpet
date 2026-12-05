using static StarWhaleDeskPet.Native.Win32Interop;
using Point = System.Drawing.Point;

namespace StarWhaleDeskPet.Native;

public readonly record struct MonitorWorkAreaInfo(
    string DeviceName,
    int WorkLeft,
    int WorkTop,
    int WorkRight,
    int WorkBottom,
    float DpiScale,
    bool IsPrimary,
    int? MonitorLeft = null,
    int? MonitorTop = null,
    int? MonitorRight = null,
    int? MonitorBottom = null)
{
    public int BoundsLeft => MonitorLeft ?? WorkLeft;
    public int BoundsTop => MonitorTop ?? WorkTop;
    public int BoundsRight => MonitorRight ?? WorkRight;
    public int BoundsBottom => MonitorBottom ?? WorkBottom;
}

public static class ScreenWorkAreaHelper
{
    public static ScreenAnchorPlacement ResolvePlacement(IReadOnlyList<MonitorWorkAreaInfo> monitors,
        string? preferredDeviceName, float stageDipWidth, float stageDipHeight, float marginRightDip, float marginBottomDip)
    {
        var monitor = FindMonitorByName(monitors, preferredDeviceName);
        return AnchorToCorner(monitor, ToPixelSize(stageDipWidth, monitor.DpiScale),
            ToPixelSize(stageDipHeight, monitor.DpiScale), marginRightDip, marginBottomDip);
    }

    public static Point ClampWindowPosition(IReadOnlyList<MonitorWorkAreaInfo> monitors,
        int proposedX, int proposedY, int winPixelWidth, int winPixelHeight)
    {
        var monitor = FindMonitorForWindow(monitors, proposedX, proposedY, winPixelWidth, winPixelHeight);
        return ClampToMonitor(monitor, proposedX, proposedY, winPixelWidth, winPixelHeight);
    }

    public static Point SnapWindowPosition(IReadOnlyList<MonitorWorkAreaInfo> monitors,
        int proposedX, int proposedY, int winPixelWidth, int winPixelHeight, float snapDistanceDip = 28f)
    {
        var monitor = FindMonitorForWindow(monitors, proposedX, proposedY, winPixelWidth, winPixelHeight);
        return SnapToMonitor(monitor, proposedX, proposedY, winPixelWidth, winPixelHeight, snapDistanceDip);
    }

    public static Point ComputeEdgePeekTargetOffset(
        MonitorWorkAreaInfo monitor,
        ScreenAnchorPlacement placement,
        IReadOnlyList<MonitorWorkAreaInfo>? allMonitors = null)
    {
        if (placement.WindowPixelWidth <= 0 || placement.WindowPixelHeight <= 0 || !(placement.DpiScale > 0f))
        {
            return Point.Empty;
        }

        int dockThresholdPx = Math.Max(2, (int)Math.Round(14.0 * placement.DpiScale, MidpointRounding.AwayFromZero));
        int distLeft = Math.Max(0, placement.WindowScreenX - monitor.WorkLeft);
        int distRight = Math.Max(0, monitor.WorkRight - (placement.WindowScreenX + placement.WindowPixelWidth));
        int distTop = Math.Max(0, placement.WindowScreenY - monitor.WorkTop);
        int distBottom = Math.Max(0, monitor.WorkBottom - (placement.WindowScreenY + placement.WindowPixelHeight));

        bool dockedLeft = distLeft <= dockThresholdPx;
        bool dockedRight = distRight <= dockThresholdPx;
        bool dockedTop = distTop <= dockThresholdPx;
        bool dockedBottom = distBottom <= dockThresholdPx;

        Point rightOffset = new((int)Math.Round(placement.WindowPixelWidth * 0.42, MidpointRounding.AwayFromZero), 0);
        Point leftOffset = new(-(int)Math.Round(placement.WindowPixelWidth * 0.52, MidpointRounding.AwayFromZero), 0);
        Point bottomOffset = new(0, (int)Math.Round(placement.WindowPixelHeight * 0.32, MidpointRounding.AwayFromZero));
        Point topOffset = new(0, -(int)Math.Round(placement.WindowPixelHeight * 0.52, MidpointRounding.AwayFromZero));

        bool CanPeekWithoutCrossingMonitor(Point candidate)
        {
            if (candidate == Point.Empty || allMonitors is null || allMonitors.Count <= 1)
            {
                return true;
            }

            long left = (long)placement.WindowScreenX + candidate.X;
            long top = (long)placement.WindowScreenY + candidate.Y;
            long right = left + placement.WindowPixelWidth;
            long bottom = top + placement.WindowPixelHeight;
            foreach (var other in allMonitors)
            {
                if (other == monitor)
                {
                    continue;
                }
                long overlapX = Math.Min(right, other.BoundsRight) - Math.Max(left, other.BoundsLeft);
                long overlapY = Math.Min(bottom, other.BoundsBottom) - Math.Max(top, other.BoundsTop);
                if (overlapX > 0 && overlapY > 0)
                {
                    return false;
                }
            }
            return true;
        }

        if (dockedRight && (!dockedBottom || distRight <= distBottom) && CanPeekWithoutCrossingMonitor(rightOffset))
        {
            return rightOffset;
        }
        if (dockedLeft && (!dockedBottom || distLeft <= distBottom) && CanPeekWithoutCrossingMonitor(leftOffset))
        {
            return leftOffset;
        }
        if (dockedBottom && CanPeekWithoutCrossingMonitor(bottomOffset))
        {
            return bottomOffset;
        }
        if (dockedTop && CanPeekWithoutCrossingMonitor(topOffset))
        {
            return topOffset;
        }
        if (dockedRight && CanPeekWithoutCrossingMonitor(rightOffset))
        {
            return rightOffset;
        }
        if (dockedLeft && CanPeekWithoutCrossingMonitor(leftOffset))
        {
            return leftOffset;
        }

        return Point.Empty;
    }

    public static bool IsCursorNearVisibleStage(
        MonitorWorkAreaInfo monitor,
        ScreenAnchorPlacement placement,
        Point visualOffsetPx,
        Point cursorScreenPx,
        float wakePaddingDip = 18f)
    {
        int actualLeft = placement.WindowScreenX + visualOffsetPx.X;
        int actualTop = placement.WindowScreenY + visualOffsetPx.Y;
        int actualRight = actualLeft + placement.WindowPixelWidth;
        int actualBottom = actualTop + placement.WindowPixelHeight;

        int visLeft = Math.Clamp(actualLeft, monitor.WorkLeft, Math.Max(monitor.WorkLeft, monitor.WorkRight - 12));
        int visRight = Math.Clamp(actualRight, Math.Min(monitor.WorkRight, monitor.WorkLeft + 12), monitor.WorkRight);
        int visTop = Math.Clamp(actualTop, monitor.WorkTop, Math.Max(monitor.WorkTop, monitor.WorkBottom - 12));
        int visBottom = Math.Clamp(actualBottom, Math.Min(monitor.WorkBottom, monitor.WorkTop + 12), monitor.WorkBottom);

        int pad = Math.Max(4, (int)Math.Round((double)wakePaddingDip * placement.DpiScale, MidpointRounding.AwayFromZero));
        return cursorScreenPx.X >= visLeft - pad && cursorScreenPx.X <= visRight + pad &&
               cursorScreenPx.Y >= visTop - pad && cursorScreenPx.Y <= visBottom + pad;
    }

    public static ScreenAnchorPlacement ComputeAnchorFromWindowPosition(IReadOnlyList<MonitorWorkAreaInfo> monitors,
        int winX, int winY, int winPixelWidth, int winPixelHeight)
    {
        var monitor = FindMonitorForWindow(monitors, winX, winY, winPixelWidth, winPixelHeight);
        return GetPlacement(monitor, winX, winY, winPixelWidth, winPixelHeight);
    }

    public static unsafe IReadOnlyList<MonitorWorkAreaInfo> GetCurrentMonitors()
    {
        var monitors = new List<MonitorWorkAreaInfo>();
        nint previousDpiContext = SetThreadDpiAwarenessContext(DpiAwarenessPerMonitorV2);
        try
        {
            bool enumerated = EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
                if (GetMonitorInfo(monitor, ref info) && info.Work.Right > info.Work.Left && info.Work.Bottom > info.Work.Top)
                {
                    uint dpi = ReadMonitorDpi(monitor, info.Monitor, previousDpiContext != 0);
                    monitors.Add(new MonitorWorkAreaInfo(
                        new string(info.DeviceName),
                        info.Work.Left,
                        info.Work.Top,
                        info.Work.Right,
                        info.Work.Bottom,
                        dpi / (float)DefaultDpi,
                        (info.Flags & MonitorInfoPrimary) != 0,
                        info.Monitor.Left,
                        info.Monitor.Top,
                        info.Monitor.Right,
                        info.Monitor.Bottom));
                }
                return true;
            }, 0);
            return enumerated ? monitors : Array.Empty<MonitorWorkAreaInfo>();
        }
        finally
        {
            if (previousDpiContext != 0)
            {
                SetThreadDpiAwarenessContext(previousDpiContext);
            }
        }
    }

    internal static MonitorWorkAreaInfo FindMonitorByName(IReadOnlyList<MonitorWorkAreaInfo> monitors, string? name)
    {
        RequireMonitors(monitors);
        var fallback = monitors[0];
        foreach (var monitor in monitors)
        {
            if (string.Equals(monitor.DeviceName, name, StringComparison.OrdinalIgnoreCase))
            {
                return monitor;
            }
            if (monitor.IsPrimary)
            {
                fallback = monitor;
            }
        }
        return fallback;
    }

    internal static MonitorWorkAreaInfo FindMonitorForWindow(IReadOnlyList<MonitorWorkAreaInfo> monitors,
        int x, int y, int width, int height)
    {
        RequireMonitors(monitors);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        long right = (long)x + width;
        long bottom = (long)y + height;
        var best = monitors[0];
        long bestArea = -1;
        double bestDistance = double.PositiveInfinity;
        foreach (var monitor in monitors)
        {
            long overlapX = Math.Max(0, Math.Min(right, monitor.WorkRight) - Math.Max(x, monitor.WorkLeft));
            long overlapY = Math.Max(0, Math.Min(bottom, monitor.WorkBottom) - Math.Max(y, monitor.WorkTop));
            long area = overlapX * overlapY;
            double gapX = Math.Max(0, Math.Max(monitor.WorkLeft - right, (long)x - monitor.WorkRight));
            double gapY = Math.Max(0, Math.Max(monitor.WorkTop - bottom, (long)y - monitor.WorkBottom));
            double distance = gapX * gapX + gapY * gapY;
            if (area > bestArea || (area == bestArea &&
                (distance < bestDistance || (distance == bestDistance && monitor.IsPrimary && !best.IsPrimary))))
            {
                best = monitor;
                bestArea = area;
                bestDistance = distance;
            }
        }
        return best;
    }

    internal static ScreenAnchorPlacement AnchorToCorner(MonitorWorkAreaInfo monitor, int width, int height,
        float marginRightDip, float marginBottomDip)
    {
        if (!float.IsFinite(marginRightDip) || !float.IsFinite(marginBottomDip))
        {
            throw new ArgumentException("The stage margin must be finite and expressed in DIPs.");
        }

        double x = (long)monitor.WorkRight - width - Math.Round((double)marginRightDip * monitor.DpiScale, MidpointRounding.AwayFromZero);
        double y = (long)monitor.WorkBottom - height - Math.Round((double)marginBottomDip * monitor.DpiScale, MidpointRounding.AwayFromZero);
        var origin = ClampToMonitor(monitor, x, y, width, height);
        return GetPlacement(monitor, origin.X, origin.Y, width, height);
    }

    internal static Point ClampToMonitor(MonitorWorkAreaInfo monitor, double x, double y, int width, int height)
    {
        long maxX = Math.Max(monitor.WorkLeft, (long)monitor.WorkRight - width);
        long maxY = Math.Max(monitor.WorkTop, (long)monitor.WorkBottom - height);
        return new Point((int)Math.Clamp(x, monitor.WorkLeft, maxX), (int)Math.Clamp(y, monitor.WorkTop, maxY));
    }

    internal static Point SnapToMonitor(MonitorWorkAreaInfo monitor, double x, double y, int width, int height, float snapDistanceDip)
    {
        var clamped = ClampToMonitor(monitor, x, y, width, height);
        if (!(snapDistanceDip > 0f) || !float.IsFinite(snapDistanceDip))
        {
            return clamped;
        }

        int snapPx = Math.Max(1, (int)Math.Round((double)snapDistanceDip * monitor.DpiScale, MidpointRounding.AwayFromZero));
        int maxX = Math.Max(monitor.WorkLeft, monitor.WorkRight - width);
        int maxY = Math.Max(monitor.WorkTop, monitor.WorkBottom - height);

        int sx = clamped.X;
        int sy = clamped.Y;
        int distLeft = Math.Abs(sx - monitor.WorkLeft);
        int distRight = Math.Abs(maxX - sx);
        if (distLeft <= snapPx || distRight <= snapPx)
        {
            sx = distLeft <= distRight ? monitor.WorkLeft : maxX;
        }

        int distTop = Math.Abs(sy - monitor.WorkTop);
        int distBottom = Math.Abs(maxY - sy);
        if (distTop <= snapPx || distBottom <= snapPx)
        {
            sy = distTop <= distBottom ? monitor.WorkTop : maxY;
        }

        return new Point(sx, sy);
    }

    internal static ScreenAnchorPlacement GetPlacement(MonitorWorkAreaInfo monitor, int x, int y, int width, int height) =>
        new(monitor.DeviceName, x, y, width, height, monitor.DpiScale,
            Math.Max(0L, (long)monitor.WorkRight - x - width) / monitor.DpiScale,
            Math.Max(0L, (long)monitor.WorkBottom - y - height) / monitor.DpiScale);

    internal static int ToPixelSize(float dipSize, float dpiScale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dipSize);
        double pixels = Math.Round((double)dipSize * dpiScale, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(pixels) || pixels > int.MaxValue || !(dpiScale > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(dipSize));
        }
        return Math.Max(1, (int)pixels);
    }

    private static void RequireMonitors(IReadOnlyList<MonitorWorkAreaInfo> monitors)
    {
        if (monitors.Count == 0)
        {
            throw new ArgumentException("At least one monitor work area is required.", nameof(monitors));
        }
    }

    private static uint ReadMonitorDpi(nint monitor, Rect bounds, bool perMonitorAware)
    {
        if (perMonitorAware)
        {
            int x = bounds.Left + (bounds.Right - bounds.Left) / 2;
            int y = bounds.Top + (bounds.Bottom - bounds.Top) / 2;
            nint probe = MonitorFromPoint(new Win32Interop.Point(x, y), 0) == monitor
                ? CreateWindowEx(WsExToolWindow | WsExNoActivate, "STATIC", null, WsPopup, x, y, 1, 1, 0, 0, 0, 0)
                : 0;
            if (probe != 0)
            {
                try
                {
                    uint dpi = GetDpiForWindow(probe);
                    if (dpi != 0)
                    {
                        return dpi;
                    }
                }
                finally
                {
                    DestroyWindow(probe);
                }
            }
        }
        return GetDpiForMonitor(monitor, MdtEffectiveDpi, out uint fallbackDpi, out _) == 0 && fallbackDpi != 0
            ? fallbackDpi : DefaultDpi;
    }
}
