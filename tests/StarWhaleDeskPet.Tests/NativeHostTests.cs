using System.Drawing;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;
using Xunit;

namespace StarWhaleDeskPet.Tests;

public sealed class NativeHostTests
{
    private static readonly MonitorWorkAreaInfo[] Monitors =
    [
        new("Left", -1920, 0, 0, 1040, 1.25f, false),
        new("Primary", 0, 0, 1920, 1040, 1f, true),
        new("Right", 1920, -180, 4480, 1220, 1.5f, false)
    ];

    [Theory]
    [InlineData("left", "Left", -285, 875, 250, 150, 1.25f)]
    [InlineData("Right", "Right", 4138, 1022, 300, 180, 1.5f)]
    [InlineData("Unplugged", "Primary", 1692, 908, 200, 120, 1f)]
    [InlineData(null, "Primary", 1692, 908, 200, 120, 1f)]
    public void ResolvePlacement_UsesTheSelectedWorkAreaAndItsOwnDpi(string? preferred, string name,
        int x, int y, int width, int height, float dpi)
    {
        var placement = ScreenWorkAreaHelper.ResolvePlacement(Monitors, preferred, 200, 120, 28, 12);

        Assert.Equal(new ScreenAnchorPlacement(name, x, y, width, height, dpi, 28, 12), placement);
        Assert.Equal(placement, ScreenWorkAreaHelper.ComputeAnchorFromWindowPosition(Monitors, x, y, width, height));
    }

    [Fact]
    public void ResolvePlacement_ClampsOversizedStageOrMarginsAt200Percent()
    {
        MonitorWorkAreaInfo[] monitors = [new("HighDpi", -1600, -900, 0, 0, 2f, true)];
        var placement = ScreenWorkAreaHelper.ResolvePlacement(monitors, "HighDpi", 820, 100, 5000, -20);

        Assert.Equal(new ScreenAnchorPlacement("HighDpi", -1600, -200, 1640, 200, 2f, 0, 0), placement);
    }

    [Theory]
    [InlineData(-2050, 1030, 250, 150, -1920, 890)]
    [InlineData(-340, 300, 250, 150, -340, 300)]
    [InlineData(-30, 300, 250, 150, 0, 300)]
    [InlineData(4410, 1140, 300, 180, 4180, 1040)]
    [InlineData(2100, -280, 300, 180, 2100, -180)]
    [InlineData(5000, 1140, 300, 180, 4180, 1040)]
    public void ClampWindowPosition_UsesOverlapOrNearestMonitor(int x, int y, int width, int height, int clampedX, int clampedY)
    {
        Assert.Equal(new Point(clampedX, clampedY),
            ScreenWorkAreaHelper.ClampWindowPosition(Monitors, x, y, width, height));
    }

    [Fact]
    public void MapKeyIndex_MapsAll63PhysicalKeysInLayoutOrder()
    {
        ushort[] scanCodes =
        [
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E,
            0x0F, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x2B,
            0x3A, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x1C,
            0x2A, 0x2C, 0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0xE048,
            0x1D, 0xE05B, 0x38, 0x39, 0xE038, 0xE05D, 0xE04B, 0xE050, 0xE04D
        ];

        Assert.Equal(KeyboardLayout63.Keys.Length, scanCodes.Length);
        for (int keyIndex = 0; keyIndex < scanCodes.Length; keyIndex++)
        {
            ushort scanCode = scanCodes[keyIndex];
            bool isE0 = (scanCode & 0xFF00) == 0xE000;
            Assert.Equal(keyIndex, RawInputActivityMonitor.MapKeyIndex((ushort)(scanCode & 0xFF), 0, isE0));
        }
    }

    [Theory]
    [InlineData(0x02, '1', 0x4F, 0x61, 1)]
    [InlineData(0x03, '2', 0x50, 0x62, 2)]
    [InlineData(0x04, '3', 0x51, 0x63, 3)]
    [InlineData(0x05, '4', 0x4B, 0x64, 4)]
    [InlineData(0x06, '5', 0x4C, 0x65, 5)]
    [InlineData(0x07, '6', 0x4D, 0x66, 6)]
    [InlineData(0x08, '7', 0x47, 0x67, 7)]
    [InlineData(0x09, '8', 0x48, 0x68, 8)]
    [InlineData(0x0A, '9', 0x49, 0x69, 9)]
    [InlineData(0x0B, '0', 0x52, 0x60, 10)]
    public void MapKeyIndex_MapsMainAndKeypadDigitsToTheSameIndices(int makeCode, int vKey,
        int keypadMakeCode, int keypadVKey, int keyIndex)
    {
        Assert.Equal(keyIndex, RawInputActivityMonitor.MapKeyIndex((ushort)makeCode, (ushort)vKey, false));
        Assert.Equal(keyIndex, RawInputActivityMonitor.MapKeyIndex(0, (ushort)vKey, false));
        Assert.Equal(keyIndex, RawInputActivityMonitor.MapKeyIndex((ushort)keypadMakeCode, (ushort)keypadVKey, false));
        Assert.Equal(keyIndex, RawInputActivityMonitor.MapKeyIndex(0, (ushort)keypadVKey, false));
    }

    [Theory]
    [InlineData(0xA1, false, 52)]
    [InlineData(0x12, false, 56)]
    [InlineData(0x12, true, 58)]
    [InlineData(0xA4, false, 56)]
    [InlineData(0xA5, false, 58)]
    [InlineData(0x5B, false, 55)]
    [InlineData(0x5C, false, 55)]
    [InlineData(0x5D, false, 59)]
    public void MapKeyIndex_UsesVirtualKeysWhenScanCodeIsMissing(int vKey, bool isE0, int keyIndex)
    {
        Assert.Equal(keyIndex, RawInputActivityMonitor.MapKeyIndex(0, (ushort)vKey, isE0));
    }

    [Theory]
    [InlineData(0x1E, 'A', 0, 29, InputZoneKind.LeftKeys)]
    [InlineData(0x10, 'P', 0, 15, InputZoneKind.LeftKeys)]
    [InlineData(0x26, 'L', 0, 37, InputZoneKind.RightKeys)]
    [InlineData(0x07, '6', 0, 6, InputZoneKind.LeftKeys)]
    [InlineData(0x4F, 0x61, 0, 1, InputZoneKind.LeftKeys)]
    [InlineData(0x39, 0x20, 0, 57, InputZoneKind.CenterKeys)]
    [InlineData(0x1C, 0x0D, 0, 40, InputZoneKind.RightKeys)]
    [InlineData(0x1C, 0x0D, Win32Interop.RiKeyE0, 40, InputZoneKind.RightKeys)]
    [InlineData(0x38, 0x12, Win32Interop.RiKeyE0, 58, InputZoneKind.RightKeys)]
    [InlineData(0x48, 0x26, Win32Interop.RiKeyE0, 53, InputZoneKind.RightKeys)]
    [InlineData(0x48, 0x26, 0, -1, InputZoneKind.RightKeys)]
    [InlineData(0x1D, 0x13, Win32Interop.RiKeyE1, -1, InputZoneKind.CenterKeys)]
    [InlineData(0x29, 0xC0, 0, -1, InputZoneKind.LeftKeys)]
    [InlineData(0, 'W', 0, 16, InputZoneKind.LeftKeys)]
    [InlineData(0, 'K', 0, 36, InputZoneKind.RightKeys)]
    [InlineData(0, 0xA0, 0, 41, InputZoneKind.LeftKeys)]
    [InlineData(0, 0x6B, 0, -1, InputZoneKind.RightKeys)]
    public void KeyboardPulse_UsesLayoutZoneForMappedKeysAndFallbackForUnknownKeys(int makeCode, int vKey,
        int flags, int keyIndex, InputZoneKind zone)
    {
        using var monitor = new RawInputActivityMonitor();
        var pulses = new List<AnonymousInputPulse>();
        monitor.PulseReceived += pulses.Add;

        monitor.ProcessKeyboardInput(1, (ushort)makeCode, (ushort)vKey, (ushort)flags, 100);

        Assert.Equal(new AnonymousInputPulse(zone, 100, KeyIndex: keyIndex), Assert.Single(pulses));
    }

    [Fact]
    public void KeyboardPulse_DeduplicatesPerKeyAndDeviceAndReleasesTheSlot()
    {
        using var monitor = new RawInputActivityMonitor();
        var pulses = new List<AnonymousInputPulse>();
        monitor.PulseReceived += pulses.Add;

        monitor.ProcessKeyboardInput(1, 0x1E, 'A', 0, 100);
        monitor.ProcessKeyboardInput(1, 0x1E, 'A', 0, 101);
        monitor.ProcessKeyboardInput(1, 0x1F, 'S', 0, 102);
        monitor.ProcessKeyboardInput(2, 0x1E, 'A', 0, 103);
        monitor.ProcessKeyboardInput(1, 0x1E, 'Q', Win32Interop.RiKeyBreak, 104);
        monitor.ProcessKeyboardInput(1, 0x1E, 'A', 0, 105);
        monitor.ProcessKeyboardInput(2, 0x1E, 'A', 0, 106);

        Assert.Equal(new long[] { 100, 102, 103, 105 }, pulses.Select(pulse => pulse.TimestampMs));
        Assert.All(pulses, pulse => Assert.False(pulse.IsRepeat));
    }

    [Fact]
    public void KeyboardPulse_DistinguishesExtendedKeysAndIgnoresOverrun()
    {
        using var monitor = new RawInputActivityMonitor();
        var pulses = new List<AnonymousInputPulse>();
        monitor.PulseReceived += pulses.Add;

        monitor.ProcessKeyboardInput(1, 0x1D, 0x11, 0, 100);
        monitor.ProcessKeyboardInput(1, 0x1D, 0x11, Win32Interop.RiKeyE0, 101);
        monitor.ProcessKeyboardInput(1, 0x1D, 0x11, Win32Interop.RiKeyE0, 102);
        monitor.ProcessKeyboardInput(1, 0xFF, 0x11, 0, 103);
        monitor.ProcessKeyboardInput(1, 0x1D, 0xFF, 0, 104);

        Assert.Equal(new long[] { 100, 101 }, pulses.Select(pulse => pulse.TimestampMs));
        Assert.All(pulses, pulse => Assert.Equal(54, pulse.KeyIndex));
    }

    [Fact]
    public void KeyboardPulse_KeepsTheKeypadZoneWhenNumLockIsOff()
    {
        using var monitor = new RawInputActivityMonitor();
        var pulses = new List<AnonymousInputPulse>();
        monitor.PulseReceived += pulses.Add;

        monitor.ProcessKeyboardInput(1, 0x4F, 0x23, 0, 100);
        monitor.ProcessKeyboardInput(1, 0x4F, 0x23, Win32Interop.RiKeyE0, 101);

        Assert.Equal(new[] { InputZoneKind.RightKeys, InputZoneKind.CenterKeys }, pulses.Select(pulse => pulse.Zone));
        Assert.All(pulses, pulse => Assert.Equal(-1, pulse.KeyIndex));
    }

    [Fact]
    public void PrivacyPause_DropsInputAndClearsHeldSlotsAndMouseHistory()
    {
        using var monitor = new RawInputActivityMonitor();
        var pulses = new List<AnonymousInputPulse>();
        monitor.PulseReceived += pulses.Add;
        var motion = new Win32Interop.RawMouse { LastX = 30, LastY = -8 };

        monitor.ProcessKeyboardInput(1, 0x1E, 'A', 0, 100);
        monitor.ProcessMouseInput(in motion, 100);
        monitor.ProcessMouseInput(in motion, 101);
        monitor.SetPrivacyPaused(true);
        Assert.True(monitor.IsPrivacyPaused);
        Assert.False(monitor.IsRawInputActive);
        monitor.ProcessKeyboardInput(1, 0x1E, 'A', Win32Interop.RiKeyBreak, 102);
        monitor.ProcessKeyboardInput(1, 0x26, 'L', 0, 103);
        monitor.ProcessMouseInput(in motion, 104);
        Assert.Equal(2, pulses.Count);

        monitor.SetPrivacyPaused(false);
        monitor.ProcessKeyboardInput(1, 0x1E, 'A', 0, 105);
        monitor.ProcessMouseInput(in motion, 106);

        Assert.False(monitor.IsPrivacyPaused);
        Assert.Equal(4, pulses.Count);
        Assert.Equal(new AnonymousInputPulse(InputZoneKind.LeftKeys, 105, KeyIndex: 29), pulses[2]);
        Assert.Equal(pulses[1] with { TimestampMs = 106 }, pulses[3]);
    }

    [Fact]
    public void MousePulses_ThrottleMovementAndCountBothButtonDowns()
    {
        using var monitor = new RawInputActivityMonitor();
        var pulses = new List<AnonymousInputPulse>();
        monitor.PulseReceived += pulses.Add;
        var motion = new Win32Interop.RawMouse { LastX = 100, LastY = -80 };
        var buttons = new Win32Interop.RawMouse
        {
            ButtonFlags = Win32Interop.RiMouseLeftButtonDown | Win32Interop.RiMouseRightButtonDown
        };

        monitor.ProcessMouseInput(in motion, 100);
        monitor.ProcessMouseInput(in motion, 129);
        monitor.ProcessMouseInput(in buttons, 129);
        monitor.ProcessMouseInput(in motion, 130);

        Assert.Equal(new[] { InputZoneKind.MouseMove, InputZoneKind.MouseClick, InputZoneKind.MouseClick, InputZoneKind.MouseMove },
            pulses.Select(pulse => pulse.Zone));
        Assert.Equal(new long[] { 100, 129, 129, 130 }, pulses.Select(pulse => pulse.TimestampMs));
        Assert.InRange(pulses[3].MouseRatioX, pulses[0].MouseRatioX, 1f);
        Assert.InRange(pulses[3].MouseRatioY, 0f, pulses[0].MouseRatioY);
        Assert.InRange(pulses[3].Intensity, 0f, 1f);
    }

    [Fact]
    public void PrivacyPause_DiscardsPendingPulsesEvenWhenResumedByTheSubscriber()
    {
        using var monitor = new RawInputActivityMonitor();
        var pulses = new List<AnonymousInputPulse>();
        monitor.PulseReceived += pulse =>
        {
            pulses.Add(pulse);
            monitor.SetPrivacyPaused(true);
            monitor.SetPrivacyPaused(false);
        };
        var packet = new Win32Interop.RawMouse
        {
            LastX = 30,
            ButtonFlags = Win32Interop.RiMouseLeftButtonDown | Win32Interop.RiMouseRightButtonDown
        };

        monitor.ProcessMouseInput(in packet, 100);

        Assert.Equal(InputZoneKind.MouseMove, Assert.Single(pulses).Zone);
    }

    [Theory]
    [InlineData(300u, 100u, 200L)]
    [InlineData(19u, uint.MaxValue - 10u, 30L)]
    [InlineData(0u, uint.MaxValue, 1L)]
    public void SystemIdle_UsesUnsignedTickDifference(uint now, uint lastInput, long expected) =>
        Assert.Equal(expected, RawInputActivityMonitor.ComputeIdleMilliseconds(now, lastInput));

    [Theory]
    [InlineData(16, 16, HitZoneType.PetHead)]
    [InlineData(31, 31, HitZoneType.PokeCheek)]
    [InlineData(76, 31, HitZoneType.TouchTailOrEar)]
    [InlineData(76, 76, HitZoneType.DragBody)]
    [InlineData(150, 76, null)]
    public void HitTest_PrefersSpecificRegionsAtPhysicalPixelPositions(int x, int y, HitZoneType? expected)
    {
        HitRegionRect[] dipRegions =
        [
            new("body", PetCharacterId.Whale, HitZoneType.DragBody, 0, 0, 100, 100),
            new("head", PetCharacterId.Whale, HitZoneType.PetHead, 10, 10, 55, 35),
            new("cheek", PetCharacterId.Whale, HitZoneType.PokeCheek, 20, 20, 10, 10),
            new("tail", PetCharacterId.Whale, HitZoneType.TouchTailOrEar, 50, 20, 10, 10)
        ];
        var pixelRegions = dipRegions.Select(region => new HitProxyWindow.PixelHitRegion(region,
            HitProxyWindow.ToPixelBounds(region, 1.5f, 150, 150))).ToArray();

        Assert.Equal(expected, HitProxyWindow.HitTest(pixelRegions, new Point(x, y))?.ZoneType);
        Array.Reverse(pixelRegions);
        Assert.Equal(expected, HitProxyWindow.HitTest(pixelRegions, new Point(x, y))?.ZoneType);
    }

    [Fact]
    public void ToPixelBounds_UsesHalfOpenBoundsAndClipsToTheStage()
    {
        var dip = new HitRegionRect("ear", PetCharacterId.Astra, HitZoneType.TouchTailOrEar, -1, 4.25f, 7.25f, 7f);

        var pixels = HitProxyWindow.ToPixelBounds(dip, 1.5f, 9, 15);

        Assert.Equal(Rectangle.FromLTRB(0, 6, 9, 15), pixels);
        Assert.True(pixels.Contains(8, 14));
        Assert.False(pixels.Contains(9, 14));
        Assert.False(pixels.Contains(8, 15));
    }

    [Fact]
    public void HitProxyWindow_ClearingHitRegionsCancelsActiveDragAndStopsGestureTimer()
    {
        using var proxy = new HitProxyWindow();
        var events = new List<HitInteractionEvent>();
        proxy.InteractionOccurred += events.Add;

        var body = new HitRegionRect("body", PetCharacterId.Whale, HitZoneType.DragBody, 0, 0, 120, 120);
        proxy.SimulateDragPressForTesting(body, new Point(100, 100), new Point(120, 120));

        Assert.True(proxy.HasActivePress);
        Assert.True(proxy.IsGestureTimerRunning);
        Assert.Contains(events, e => e.Kind == HitInteractionKind.DragStarted);
        Assert.Contains(events, e => e.Kind == HitInteractionKind.DragDelta);

        events.Clear();
        proxy.UpdateHitRegions(Array.Empty<HitRegionRect>());

        Assert.False(proxy.HasActivePress);
        Assert.False(proxy.IsGestureTimerRunning);
        Assert.False(proxy.HasHitRegions);
        Assert.Single(events, e => e.Kind == HitInteractionKind.DragEnded);

        events.Clear();
        proxy.SimulateTrackMoveForTesting(new Point(200, 200));
        Assert.Empty(events);
    }
}
