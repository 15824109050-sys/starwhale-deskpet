using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using StarWhaleDeskPet.App;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;
using Xunit;

namespace StarWhaleDeskPet.Tests;

public sealed class V5InteractionTests
{
    private static readonly DateTime Day = new(2026, 12, 4, 14, 0, 0);
    private static readonly FrameInputSummary Mouse = new(0, 0, 0, 1, true, 0.9f, 0.1f, 0, 0, true);
    private static readonly FrameInputSummary Key = new(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 10, true, [29]);

    [Fact]
    public void MenuKeepsStreamlinedStructureWithoutRemovedControlsAndReadsLiveToggleState() => OnSta(() =>
    {
        var config = new AppConfig();
        bool stageHidden = false;
        int settingsClicks = 0, hideClicks = 0, pauseClicks = 0, clickThroughClicks = 0, resetClicks = 0, exitClicks = 0;
        var suspension = new List<bool>();
        var callbacks = new PetMenuCallbacks
        {
            OpenSettings = () => settingsClicks++,
            IsStageHidden = () => stageHidden,
            ToggleStageHidden = () => { stageHidden = !stageHidden; hideClicks++; },
            TogglePrivacyPaused = () => { config.PrivacyPaused = !config.PrivacyPaused; pauseClicks++; },
            ToggleClickThrough = () => { config.OfficeClickThrough = !config.OfficeClickThrough; clickThroughClicks++; },
            ResetCornerPosition = () => resetClicks++,
            RequestFarewellExit = () => exitClicks++
        };
        using var menu = PetMenuFactory.BuildMenu(config, callbacks, suspension.Add);
        var items = menu.Items.Cast<ToolStripItem>().ToArray();

        Assert.IsType<PetMenuRenderer>(menu.Renderer);
        Assert.Equal("Segoe UI", menu.Font.Name);
        Assert.True(menu.ShowCheckMargin);
        Assert.False(menu.ShowImageMargin);

        Assert.Equal(8, items.Length);
        Assert.IsType<ToolStripSeparator>(items[1]);
        Assert.IsType<ToolStripSeparator>(items[6]);
        var menuItems = items.OfType<ToolStripMenuItem>().ToArray();
        Assert.Equal(6, menuItems.Length);
        Assert.All(menuItems, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Text));
            Assert.False(item.HasDropDownItems);
        });
        Assert.Equal(
            new[] { "Settings...", "Hide pet", "Pause input reactions", "Enable click-through", "Reset position", "Exit" },
            menuItems.Select(i => i.Text ?? "").ToArray());
        Assert.False(menuItems[2].Checked);
        Assert.False(menuItems[3].Checked);

        menu.Show(new Point(20, 20));
        Assert.True(menu.Visible);

        stageHidden = true;
        config.PrivacyPaused = true;
        config.OfficeClickThrough = true;
        menu.RefreshMenuState();
        Assert.Equal("Show pet", menuItems[1].Text);
        Assert.Equal("Resume input reactions", menuItems[2].Text);
        Assert.True(menuItems[2].Checked);
        Assert.Equal("Disable click-through", menuItems[3].Text);
        Assert.True(menuItems[3].Checked);
        Assert.Equal(items, menu.Items.Cast<ToolStripItem>());
        if (menu.Visible) menu.Close();
        Assert.False(suspension[^1]);

        menuItems[0].PerformClick();
        menuItems[1].PerformClick();
        menuItems[2].PerformClick();
        menuItems[3].PerformClick();
        menuItems[4].PerformClick();
        menuItems[5].PerformClick();
        Assert.Equal((1, 1, 1, 1, 1, 1), (settingsClicks, hideClicks, pauseClicks, clickThroughClicks, resetClicks, exitClicks));
        Assert.False(stageHidden);
        Assert.False(config.PrivacyPaused);
        Assert.False(config.OfficeClickThrough);

        menu.Opening += (_, e) => e.Cancel = true;
        suspension.Clear();
        menu.Show(new Point(20, 20));
        Assert.False(menu.Visible);
        Assert.Equal(new[] { true, false }, suspension);
    });

    [Fact]
    public void OpenSettingsFormRefreshesHudOnMidnightRolloverWithoutInput() => OnSta(() =>
    {
        var config = new AppConfig();
        var beforeMidnight = Day.Date.AddDays(1).AddSeconds(-1);
        config.EnsureTodayStatsBucket(beforeMidnight);
        config.TodayStats.TotalKeystrokes = 350;
        config.TodayStats.Happiness = 77;
        var director = new StageDirector(config);
        using var form = new PetSettingsForm(config, director.Companion, CreateSettingsCallbacks(config, director.Companion));
        form.Show();
        Assert.True(form.Visible);
        Assert.Contains("Keys today: 350 · Happiness: 77%", form.StatsHeaderLabel.Text);
        var lastSettingsHud = (Keystrokes: 350, Happiness: 77);
        var midnight = beforeMidnight.AddSeconds(1);

        var frame = director.Step(0.016f, default, midnight, 0, false);
        Assert.Equal((0, 0), (frame.KeyBurstCount, frame.AffectionBurstCount));
        PetApplicationContext.RefreshSettingsHudIfChanged(form, frame.Hud, ref lastSettingsHud);
        Assert.Equal((0, 60), lastSettingsHud);
        Assert.Contains("Keys today: 0 · Happiness: 60%", form.StatsHeaderLabel.Text);
        Assert.True(form.Visible);

        var typed = director.Step(0.016f, Key, midnight, 0, false);
        PetApplicationContext.RefreshSettingsHudIfChanged(form, typed.Hud, ref lastSettingsHud);
        Assert.Contains("Keys today: 1 · Happiness: 60%", form.StatsHeaderLabel.Text);

        director.HandleInteraction(Pat(), midnight);
        var patted = director.Step(0.016f, default, midnight, 0, false);
        PetApplicationContext.RefreshSettingsHudIfChanged(form, patted.Hud, ref lastSettingsHud);
        Assert.Equal((1, 64), lastSettingsHud);
        Assert.Contains("Keys today: 1 · Happiness: 64%", form.StatsHeaderLabel.Text);
    });

    [Theory]
    [InlineData(Win32Interop.WmLeftButtonDown, Win32Interop.MaNoActivate)]
    [InlineData(Win32Interop.WmLeftButtonDoubleClick, Win32Interop.MaNoActivate)]
    [InlineData(Win32Interop.WmRightButtonDown, Win32Interop.MaActivate)]
    [InlineData(Win32Interop.WmRightButtonUp, Win32Interop.MaActivate)]
    public void HitProxyMouseActivateUsesOnlyRightButton(int mouseMessage, int expected) => OnSta(() =>
    {
        using var proxy = new HitProxyWindow();
        Assert.NotEqual(0, Win32Interop.GetWindowLongPtr(proxy.Handle, Win32Interop.GwlExStyle) & Win32Interop.WsExNoActivate);
        var result = SendMessage(proxy.Handle, Win32Interop.WmMouseActivate, 0, (mouseMessage << 16) | 1);
        Assert.Equal(expected, result);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TopmostMenuAcceptsEitherMouseButton(bool rightButton) => OnSta(() =>
    {
        var config = new AppConfig();
        var suspension = new List<bool>();
        int calls = 0;
        var cb = new PetMenuCallbacks
        {
            OpenSettings = () => { },
            IsStageHidden = () => false,
            ToggleStageHidden = () => { },
            TogglePrivacyPaused = () => { },
            ToggleClickThrough = () => { },
            ResetCornerPosition = () => calls++,
            RequestFarewellExit = () => { }
        };
        using var menu = PetMenuFactory.BuildMenu(config, cb, suspension.Add);
        menu.Show(new Point(20, 20));
        Assert.True(menu.Visible);
        Assert.True(menu.ShowCheckMargin);
        nint style = Win32Interop.GetWindowLongPtr(menu.Handle, Win32Interop.GwlExStyle);
        Assert.True((style & Win32Interop.WsExTopmost) != 0, $"Menu window extended style: 0x{style:X}.");

        var item = Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), entry => entry.Text == "Reset position");
        Rectangle bounds = item.Bounds;
        int position = ((bounds.Top + bounds.Height / 2) << 16) | (bounds.Left + bounds.Width / 2);
        SendMessage(menu.Handle, Win32Interop.WmMouseMove, 0, position);
        SendMessage(menu.Handle, (uint)(rightButton ? Win32Interop.WmRightButtonDown : Win32Interop.WmLeftButtonDown),
            rightButton ? Win32Interop.VkRightButton : Win32Interop.VkLeftButton, position);
        SendMessage(menu.Handle, (uint)(rightButton ? Win32Interop.WmRightButtonUp : Win32Interop.WmLeftButtonUp), 0, position);
        Assert.Equal(1, calls);
        Assert.False(menu.Visible);
        Assert.Equal(new[] { true, false }, suspension);
    });

    [Fact]
    public void ClosingOrCancellingMenuRestoresLatestProxyRegions() => OnSta(() =>
    {
        using var proxy = new HitProxyWindow();
        proxy.SetStageBounds(new Rectangle(10, 15, 240, 240), 1f);
        proxy.UpdateHitRegions([new HitRegionRect("head", PetCharacterId.Whale, HitZoneType.PetHead, 4, 4, 20, 30)]);
        Assert.True(proxy.Visible);

        proxy.SetMenuSuspended(true);
        Assert.False(proxy.Visible);
        proxy.SetStageBounds(new Rectangle(-50, 15, 360, 360), 1.5f);
        proxy.UpdateHitRegions([new HitRegionRect("body", PetCharacterId.Whale, HitZoneType.DragBody, 90, 40, 30, 30)]);
        proxy.SetMenuSuspended(true);
        Assert.False(proxy.Visible);
        Assert.False(proxy.HasHitRegions);

        proxy.SetMenuSuspended(false);
        Assert.True(proxy.Visible);
        Assert.True(proxy.HasHitRegions);

        var hits = new List<HitInteractionEvent>();
        proxy.InteractionOccurred += hits.Add;
        SendMessage(proxy.Handle, Win32Interop.WmRightButtonUp, 0, (75 << 16) | 150);
        SendMessage(proxy.Handle, Win32Interop.WmRightButtonUp, 0, (10 << 16) | 70);
        SendMessage(proxy.Handle, Win32Interop.WmRightButtonUp, 0, (10 << 16) | 10);
        var hit = Assert.Single(hits);
        Assert.Equal((HitInteractionKind.ContextMenu, HitZoneType.DragBody, 100, 90),
            (hit.Kind, hit.ZoneType, hit.ScreenX, hit.ScreenY));

        proxy.SetMenuSuspended(true);
        proxy.UpdateHitRegions([]);
        proxy.SetMenuSuspended(false);
        Assert.False(proxy.Visible);
    });

    [Fact]
    public void MenuDemoConsumesItsSlotWhileOrdinaryKey120RetainsCountKpmAndHandStrike()
    {
        var config = new AppConfig();
        config.EnsureTodayStatsBucket(Day);
        config.TodayStats.TotalKeystrokes = 119;
        var director = new StageDirector(config, new Random(29));
        director.SyncExternalActionPool(PetCharacterId.Whale, ["sip_tea", "heart_pose"], _ => 5.0f);
        var aggregator = new BoundedInputAggregator();
        for (int i = 0; i < 25; i++) director.Step(0.05f, default, Day, 0, false);

        aggregator.Enqueue(new AnonymousInputPulse(InputZoneKind.LeftKeys, 1_000, KeyIndex: 30));
        Assert.Equal(10, aggregator.DrainFrame(1_010).RollingKeysPerMinute);
        director.QueueMenuDemo(PendingMenuDemoKind.RandomIdleAction);
        director.QueueExternalActionDemo("sip_tea");
        aggregator.Enqueue(new AnonymousInputPulse(InputZoneKind.MouseClick, 1_020));
        aggregator.Enqueue(new AnonymousInputPulse(InputZoneKind.LeftKeys, 1_035, KeyIndex: 29));

        var input = aggregator.DrainFrame(1_040);
        var frame = director.Step(0.016f, input, Day, 0, false);
        Assert.Equal(120, frame.Hud.TodayKeystrokes);
        Assert.Equal(61, frame.Hud.Happiness);
        Assert.Equal(20, input.RollingKeysPerMinute);
        Assert.Equal(20, frame.Hud.BestBurstKpm);
        Assert.Equal(29, frame.PrimaryPose.LeftHandKeyIndex);
        Assert.InRange(frame.PrimaryPose.LeftHandCycle, 0f, 0.2f);
        Assert.Equal(CharacterActivity.Typing, director.Step(0.016f, default, Day, 0, false).PrimaryPose.Activity);

        director.QueueMenuDemo(PendingMenuDemoKind.RandomIdleAction);
        director.QueueExternalActionDemo("sip_tea");
        director.Step(0.016f, Mouse, Day, 0, false);
        Assert.Equal("sip_tea", director.Step(0.016f, Mouse, Day, 0, false).PrimaryPose.ExternalActionId);

        director.QueueExternalActionDemo("heart_pose");
        director.HandleInteraction(Pat(), Day);
        Assert.Null(director.Step(0.016f, default, Day, 0, false).PrimaryPose.ExternalActionId);

        director.QueueExternalActionDemo("heart_pose");
        director.CancelPendingMenuDemo();
        director.Step(0.016f, default, Day, 0, true);
        Assert.Null(director.Step(0.016f, default, Day, 0, true).PrimaryPose.ExternalActionId);
    }

    [Theory]
    [InlineData(Keys.Enter, true, false)]
    [InlineData(Keys.Enter, false, false)]
    [InlineData(Keys.Space, false, false)]
    [InlineData(Keys.Space, false, true)]
    public void KeyboardMenuConfirmationKeepsKey120AndOnlyOrdinaryTypingCancelsDemo(
        Keys confirmKey, bool rawInputFirst, bool typeLetter) => OnSta(() =>
    {
        var config = new AppConfig();
        config.EnsureTodayStatsBucket(Day);
        config.TodayStats.TotalKeystrokes = 119;
        var director = new StageDirector(config, new Random(29));
        director.SyncExternalActionPool(PetCharacterId.Whale, ["sip_tea"], _ => 5.0f);
        for (int i = 0; i < 25; i++) director.Step(0.05f, default, Day, 0, false);

        using var menu = new PetContextMenu(null);
        menu.Items.Add("Sip bubble tea", null, (_, _) => director.QueueExternalActionDemo("sip_tea"));
        menu.Show(new Point(20, 20));
        Assert.True(PressMenuKey(menu, Keys.Down));

        var aggregator = new BoundedInputAggregator();
        var arrow = MenuKeyPulse(Keys.Down, Environment.TickCount64);
        Assert.True(menu.IsMenuInputPulse(MenuKeyPulse(Keys.Tab, arrow.TimestampMs)));
        Assert.False(menu.IsMenuInputPulse(MenuKeyPulse(Keys.A, arrow.TimestampMs)));
        aggregator.Enqueue(arrow with { IsMenuConfirmOrNav = menu.IsMenuInputPulse(arrow) });
        var navigation = aggregator.DrainFrame(arrow.TimestampMs);
        Assert.Equal((1, 0, 10d), (navigation.MenuKeyPulses, navigation.NonMenuKeyPulses, navigation.RollingKeysPerMinute));

        var confirm = MenuKeyPulse(confirmKey, Environment.TickCount64);
        if (rawInputFirst) aggregator.Enqueue(confirm with { IsMenuConfirmOrNav = menu.IsMenuInputPulse(confirm) });
        Assert.True(PressMenuKey(menu, confirmKey));
        Assert.False(menu.Visible);

        long nowMs = Environment.TickCount64;
        var letter = MenuKeyPulse(Keys.A, nowMs);
        bool isMenuLetter = menu.IsMenuInputPulse(letter);
        Assert.False(isMenuLetter);
        if (typeLetter) aggregator.Enqueue(letter with { IsMenuConfirmOrNav = isMenuLetter });

        var otherConfirmKey = confirmKey == Keys.Enter ? Keys.Space : Keys.Enter;
        Assert.False(menu.IsMenuInputPulse(MenuKeyPulse(otherConfirmKey, nowMs)));
        var postClosePulse = confirm with { TimestampMs = nowMs };
        if (!rawInputFirst)
        {
            aggregator.Enqueue(postClosePulse with { IsMenuConfirmOrNav = menu.IsMenuInputPulse(postClosePulse) });
        }
        Assert.False(menu.IsMenuInputPulse(postClosePulse));

        var input = aggregator.DrainFrame(nowMs);
        int ordinaryKeys = typeLetter ? 1 : 0;
        Assert.Equal((1 + ordinaryKeys, 1, ordinaryKeys, 1 + ordinaryKeys),
            (input.TotalKeyPulses, input.MenuKeyPulses, input.NonMenuKeyPulses, input.CountedKeystrokes));
        Assert.Contains(confirm.KeyIndex, input.PressedKeyIndices!);
        var frame = director.Step(0.016f, input, Day, 0, false);
        Assert.Equal(120 + ordinaryKeys, frame.Hud.TodayKeystrokes);
        Assert.Equal(61, frame.Hud.Happiness);
        Assert.Equal(20 + 10 * ordinaryKeys, input.RollingKeysPerMinute);
        Assert.Equal(20 + 10 * ordinaryKeys, frame.Hud.BestBurstKpm);
        var pose = frame.PrimaryPose;
        Assert.Contains(confirm.KeyIndex, new[] { pose.LeftHandKeyIndex, pose.RightHandKeyIndex });
        Assert.InRange(pose.LeftHandKeyIndex == confirm.KeyIndex ? pose.LeftHandCycle : pose.RightHandCycle, 0f, 0.2f);

        var next = director.Step(0.016f, default, Day, 0, false).PrimaryPose;
        Assert.Equal(typeLetter ? CharacterActivity.Typing : CharacterActivity.IdleAction, next.Activity);
        Assert.Equal(typeLetter ? null : "sip_tea", next.ExternalActionId);
    });

    [Fact]
    public void ClosedMenuDoesNotTagAnExpiredConfirmationOrOneAfterMouseClose() => OnSta(() =>
    {
        using var menu = new PetContextMenu(null);
        menu.Items.Add("Sip bubble tea");
        menu.Show(new Point(20, 20));
        Assert.True(PressMenuKey(menu, Keys.Down));
        Assert.True(PressMenuKey(menu, Keys.Enter));
        Assert.False(menu.Visible);
        Assert.False(menu.IsMenuInputPulse(MenuKeyPulse(Keys.Enter, Environment.TickCount64 + 251)));

        menu.Show(new Point(20, 20));
        menu.Close(ToolStripDropDownCloseReason.AppClicked);
        Assert.False(menu.IsMenuInputPulse(MenuKeyPulse(Keys.Enter, Environment.TickCount64)));
    });

    [Fact]
    public void CrossFrameLateMenuConfirmPulseKeepsStartedExternalDemoWhileOrdinaryKeyInterrupts() => OnSta(() =>
    {
        var config = new AppConfig();
        config.EnsureTodayStatsBucket(Day);
        config.TodayStats.TotalKeystrokes = 119;
        var director = new StageDirector(config, new Random(29));
        director.SyncExternalActionPool(PetCharacterId.Whale, ["sip_tea"], _ => 5.0f);
        for (int i = 0; i < 25; i++) director.Step(0.05f, default, Day, 0, false);

        using var menu = new PetContextMenu(null);
        menu.Items.Add("Sip bubble tea", null, (_, _) => director.QueueExternalActionDemo("sip_tea"));
        menu.Show(new Point(20, 20));
        Assert.True(PressMenuKey(menu, Keys.Down));
        Assert.True(PressMenuKey(menu, Keys.Enter));
        Assert.False(menu.Visible);

        var started = director.Step(0.016f, default, Day, 0, false);
        var active = director.Step(0.016f, default, Day, 0, false).PrimaryPose;
        Assert.Equal(CharacterActivity.IdleAction, active.Activity);
        Assert.Equal("sip_tea", active.ExternalActionId);

        var aggregator = new BoundedInputAggregator();
        long lateMs = Environment.TickCount64 + 80;
        var lateEnter = MenuKeyPulse(Keys.Enter, lateMs);
        Assert.True(menu.IsMenuInputPulse(lateEnter));
        aggregator.Enqueue(lateEnter with { IsMenuConfirmOrNav = true });
        var lateFrame = director.Step(0.016f, aggregator.DrainFrame(lateMs), Day, 0, false);
        Assert.Equal(120, lateFrame.Hud.TodayKeystrokes);
        Assert.Equal(61, lateFrame.Hud.Happiness);
        Assert.Equal(CharacterActivity.IdleAction, lateFrame.PrimaryPose.Activity);
        Assert.Equal("sip_tea", lateFrame.PrimaryPose.ExternalActionId);

        var letter = MenuKeyPulse(Keys.A, lateMs + 20);
        Assert.False(menu.IsMenuInputPulse(letter));
        aggregator.Enqueue(letter);
        var interrupted = director.Step(0.016f, aggregator.DrainFrame(lateMs + 20), Day, 0, false);
        Assert.Equal(CharacterActivity.Typing, interrupted.PrimaryPose.Activity);
    });

    [Theory]
    [InlineData(PendingMenuDemoKind.ExternalAction)]
    [InlineData(PendingMenuDemoKind.RandomIdleAction)]
    public void PrivacyPauseAllowsManualDemosAndTheirAnimationsAdvance(PendingMenuDemoKind demo)
    {
        var config = new AppConfig { PrivacyPaused = true };
        var director = new StageDirector(config, new Random(29));
        director.SyncExternalActionPool(PetCharacterId.Whale, ["sip_tea", "heart_pose"], _ => 5.0f);
        var aggregator = new BoundedInputAggregator();
        aggregator.SetPrivacyPaused(true);
        aggregator.Enqueue(MenuKeyPulse(Keys.A, 1_000));
        var input = aggregator.DrainFrame(1_010);
        Assert.Equal(0, input.TotalKeyPulses);

        if (demo == PendingMenuDemoKind.ExternalAction) director.QueueExternalActionDemo("sip_tea");
        else director.QueueMenuDemo(demo);
        director.Step(0.016f, input, Day, 0, true);
        var first = director.Step(0.05f, input, Day, 0, true);
        var later = director.Step(0.25f, input, Day, 0, true);
        Assert.Equal(CharacterActivity.IdleAction, first.PrimaryPose.Activity);
        Assert.Equal(CharacterActivity.IdleAction, later.PrimaryPose.Activity);
        Assert.NotNull(first.PrimaryPose.ExternalActionId);
        Assert.True(later.Hud.PrivacyPaused);
        Assert.Equal(0, later.Hud.TodayKeystrokes);
        Assert.True(later.PrimaryPose.ExternalActionElapsedSec > first.PrimaryPose.ExternalActionElapsedSec);
        var finished = director.Step(5.3f, input, Day, 0, true);
        Assert.Equal(CharacterActivity.Idle, finished.PrimaryPose.Activity);
        Assert.Null(finished.PrimaryPose.ExternalActionId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShortDemosKeepPlayingWithGlobalMouseAndYieldToDirectInteractionOrKeys(bool random)
    {
        var controller = new CharacterController(PetCharacterId.Astra, new Random(9)) { IsPrimaryTyper = true };
        controller.SetExternalActionPool(["sip_tea", "heart_pose"], _ => 5.0f);
        void Start()
        {
            if (random) controller.TriggerRandomIdleActionDemo();
            else controller.TriggerExternalActionDemo("sip_tea");
        }

        Start();
        var actionId = controller.CurrentExternalActionId;
        Assert.NotNull(actionId);
        for (int i = 0; i < 10; i++)
        {
            controller.ApplyInput(Mouse with { MouseClicks = i is 0 or 8 ? 1 : 0 }, Day);
            var pose = controller.Update(0.20f, Day, 23, 6, 305_000);
            Assert.Equal(CharacterActivity.IdleAction, pose.Activity);
            Assert.Equal(actionId, pose.ExternalActionId);
        }
        controller.ApplyInput(Key, Day);
        Assert.Equal(CharacterActivity.Typing, controller.Update(0.016f, Day, 23, 6, 0).Activity);

        Start();
        controller.OnJellyPoke(HitZoneType.PetHead);
        var poked = controller.Update(0.016f, Day, 23, 6, 0);
        Assert.NotEqual(CharacterActivity.IdleAction, poked.Activity);
        Assert.Equal(CharacterExpression.Cheer, poked.Expression);

        Start();
        controller.OnDragStart();
        Assert.NotEqual(CharacterActivity.IdleAction, controller.Update(0.016f, Day, 23, 6, 0).Activity);
    }

    [Fact]
    public void PatScoringRollsOverAtMidnightAndExcludesGlobalAndKeyboardClicks()
    {
        var config = new AppConfig();
        var beforeMidnight = Day.Date.AddHours(23).AddMinutes(59);
        config.EnsureTodayStatsBucket(beforeMidnight);
        config.TodayStats.Happiness = 94;
        var director = new StageDirector(config);
        director.HandleInteraction(Pat(), beforeMidnight);
        var first = director.Step(0.016f, Mouse, beforeMidnight, 0, false);
        Assert.Equal((98, 4, 1), (first.Hud.Happiness, first.LastAffectionGain, first.Hud.TodayPats));

        director.HandleInteraction(Pat() with { Kind = HitInteractionKind.DoubleClick }, beforeMidnight);
        var capped = director.Step(0.016f, Mouse, beforeMidnight, 0, false);
        Assert.Equal((100, 2, 2), (capped.Hud.Happiness, capped.LastAffectionGain, capped.Hud.TodayPats));

        director.TriggerTrayAffectionPoke(beforeMidnight);
        director.HandleInteraction(Pat(), beforeMidnight);
        director.HandleInteraction(Pat() with { ZoneType = HitZoneType.Keyboard }, beforeMidnight);
        var max = director.Step(0.016f, Mouse, beforeMidnight, 0, false);
        Assert.Equal((100, 0, 4, 2), (max.Hud.Happiness, max.LastAffectionGain, max.Hud.TodayPats, max.AffectionBurstCount));
        Assert.Equal(0, director.Step(0.016f, Mouse, beforeMidnight, 0, false).AffectionBurstCount);

        var midnight = beforeMidnight.AddMinutes(1);
        director.HandleInteraction(Pat(), midnight);
        var newDay = director.Step(0.016f, Key with { CountedKeystrokes = 240 }, midnight, 0, false);
        Assert.Equal((66, 4, 1, 240), (newDay.Hud.Happiness, newDay.LastAffectionGain, newDay.Hud.TodayPats, newDay.Hud.TodayKeystrokes));
        Assert.Equal(66, director.Step(0.016f, Key with { CountedKeystrokes = 120 }, midnight, 0, true).Hud.Happiness);
    }

    [Fact]
    public void LegacyStatsKeepTheirCountAndDefaultHappiness()
    {
        var stats = Assert.IsType<DailyKeystrokeStats>(JsonSerializer.Deserialize<DailyKeystrokeStats>("""{"TotalKeystrokes":350}"""));
        Assert.Equal((350, 60, 0), (stats.TotalKeystrokes, stats.Happiness, stats.TodayPats));
        stats.Happiness = 120;
        stats.TodayPats = -2;
        var config = new AppConfig { TodayStats = stats };
        config.Normalize();
        Assert.Equal((100, 0), (stats.Happiness, stats.TodayPats));
    }

    [Fact]
    public void SnapAndEdgePeekOffsets_AlignToEdgesAndWakeNearVisibleStrip()
    {
        var monitor = new MonitorWorkAreaInfo("Primary", 0, 0, 1920, 1040, 1.0f, true);
        MonitorWorkAreaInfo[] monitors = [monitor];

        var snapped = ScreenWorkAreaHelper.SnapWindowPosition(monitors, 1920 - 368 - 20, 1040 - 348 - 18, 368, 348, 28f);
        Assert.Equal(new Point(1920 - 368, 1040 - 348), snapped);

        var free = ScreenWorkAreaHelper.SnapWindowPosition(monitors, 900, 420, 368, 348, 28f);
        Assert.Equal(new Point(900, 420), free);

        var rightDocked = ScreenWorkAreaHelper.ResolvePlacement(monitors, "Primary", 368, 348, 0f, 80f);
        var rightPeek = ScreenWorkAreaHelper.ComputeEdgePeekTargetOffset(monitor, rightDocked);
        Assert.True(rightPeek.X > 140 && rightPeek.Y == 0);
        Assert.False(ScreenWorkAreaHelper.IsCursorNearVisibleStage(monitor, rightDocked, rightPeek, new Point(800, 500)));
        Assert.True(ScreenWorkAreaHelper.IsCursorNearVisibleStage(monitor, rightDocked, rightPeek, new Point(1910, rightDocked.WindowScreenY + 120)));

        var bottomDocked = ScreenWorkAreaHelper.ResolvePlacement(monitors, "Primary", 368, 348, 48f, 0f);
        var bottomPeek = ScreenWorkAreaHelper.ComputeEdgePeekTargetOffset(monitor, bottomDocked, monitors);
        Assert.True(bottomPeek.X == 0 && bottomPeek.Y > 90);

        var rightMonitor = new MonitorWorkAreaInfo("Right", 1920, 0, 3840, 1040, 1.0f, false);
        MonitorWorkAreaInfo[] dualMonitors = [monitor, rightMonitor];
        Assert.Equal(Point.Empty, ScreenWorkAreaHelper.ComputeEdgePeekTargetOffset(monitor, rightDocked, dualMonitors));
        var sharedCorner = ScreenWorkAreaHelper.ResolvePlacement(dualMonitors, "Primary", 368, 348, 0f, 0f);
        var fallbackBottom = ScreenWorkAreaHelper.ComputeEdgePeekTargetOffset(monitor, sharedCorner, dualMonitors);
        Assert.True(fallbackBottom.X == 0 && fallbackBottom.Y > 90);

        var staggeredRight = new MonitorWorkAreaInfo("RightTopTaskbar", 1920, 768, 3840, 1800, 1.0f, false, 1920, 720, 3840, 1800);
        var leftMidLow = ScreenWorkAreaHelper.ResolvePlacement([monitor, staggeredRight], "Primary", 368, 348, 0f, 280f);
        Assert.Equal(Point.Empty, ScreenWorkAreaHelper.ComputeEdgePeekTargetOffset(monitor, leftMidLow, [monitor, staggeredRight]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HitProxyRestoresCurrentPhysicalBoundsAndZOrderAndAcceptsDrag(bool alwaysOnTop) => OnSta(() =>
    {
        using var visual = new LayeredVisualWindow();
        using var proxy = new HitProxyWindow { Owner = visual };
        visual.Show();
        proxy.SetStageBounds(new Rectangle(100, 100, 368, 348), 1f);
        proxy.UpdateHitRegions([new HitRegionRect("head", PetCharacterId.Whale, HitZoneType.PetHead, 20, 20, 80, 80)]);
        Assert.True(proxy.Visible);
        Assert.True(proxy.HasHitRegions);

        proxy.SetClickThroughSuspended(true);
        Assert.False(proxy.Visible);
        Assert.False(proxy.HasHitRegions);
        Assert.NotEqual(0, Win32Interop.GetWindowLongPtr(proxy.Handle, Win32Interop.GwlExStyle) & Win32Interop.WsExTransparent);
        proxy.SetMenuSuspended(true);
        proxy.SetMenuSuspended(false);
        Assert.False(proxy.Visible);
        Assert.False(proxy.HasHitRegions);

        var moved = new Rectangle(135, 170, 200, 180);
        proxy.SetStageBounds(moved, 1.5f);
        proxy.UpdateHitRegions([new HitRegionRect("body", PetCharacterId.Whale, HitZoneType.DragBody, 10, 15, 40, 40)]);
        nint band = alwaysOnTop ? Win32Interop.HwndTopmost : Win32Interop.HwndNotTopmost;
        Assert.True(Win32Interop.SetWindowPos(visual.Handle, band, moved.X, moved.Y, moved.Width, moved.Height,
            Win32Interop.SwpNoActivate | Win32Interop.SwpNoOwnerZOrder));
        proxy.SetAlwaysOnTop(alwaysOnTop);
        nint foregroundBefore = GetForegroundWindow();
        proxy.SetClickThroughSuspended(false);
        Assert.Equal(foregroundBefore, GetForegroundWindow());
        Assert.True(proxy.Visible);
        Assert.True(proxy.HasHitRegions);
        nint style = Win32Interop.GetWindowLongPtr(proxy.Handle, Win32Interop.GwlExStyle);
        Assert.Equal(0, style & Win32Interop.WsExTransparent);
        Assert.NotEqual(0, style & Win32Interop.WsExNoActivate);
        Assert.Equal(alwaysOnTop, (style & Win32Interop.WsExTopmost) != 0);
        Assert.True(GetWindowRect(proxy.Handle, out var rect));
        Assert.Equal(moved, Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom));

        const uint previousWindow = 3;
        nint aboveVisual = GetWindow(visual.Handle, previousWindow);
        while (aboveVisual != 0 && aboveVisual != proxy.Handle)
        {
            aboveVisual = GetWindow(aboveVisual, previousWindow);
        }
        Assert.Equal(proxy.Handle, aboveVisual);

        var events = new List<HitInteractionEvent>();
        proxy.InteractionOccurred += events.Add;
        SendMessage(proxy.Handle, Win32Interop.WmLeftButtonDown, 0, (23 << 16) | 15);
        Assert.True(proxy.HasActivePress);
        proxy.SimulateTrackMoveForTesting(new Point(moved.X + 26, moved.Y + 30));
        SendMessage(proxy.Handle, Win32Interop.WmLeftButtonUp, 0, (30 << 16) | 26);
        Assert.False(proxy.HasActivePress);
        Assert.Equal(new[] { HitInteractionKind.DragStarted, HitInteractionKind.DragDelta, HitInteractionKind.DragEnded },
            events.Select(e => e.Kind));
        Assert.All(events, e => Assert.Equal(HitZoneType.DragBody, e.ZoneType));
        Assert.Equal((150, 193), (events[0].ScreenX, events[0].ScreenY));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HoverVanishKeepsGrabWindowThenFadesToInvisibleAndClickThroughWithinFourSeconds(bool reducedMotion)
    {
        var hover = new PetApplicationContext.HoverVanishState();

        Assert.False(hover.IsClickThrough);
        Assert.Equal(1.0f, hover.Opacity, 3);

        hover.Update(0.05f, cursorOverVisiblePet: false, interactionProtected: false, hoverEnabled: true, reducedMotion);
        hover.Update(1.10f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion);
        Assert.Equal(0f, hover.HoverSeconds, 4);
        Assert.False(hover.IsClickThrough);
        Assert.Equal(1.0f, hover.Opacity, 3);

        hover.Update(0.18f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion);
        Assert.False(hover.IsClickThrough);
        Assert.Equal(1.0f, hover.Opacity, 3);
        hover.Update(0.18f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion);
        Assert.False(hover.IsClickThrough);
        Assert.Equal(1.0f, hover.Opacity, 3);

        hover.Update(0.30f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion);
        Assert.True(hover.IsClickThrough);
        Assert.True(hover.HoverSeconds <= 1.5f);

        float elapsed = hover.HoverSeconds;
        while (elapsed < 1.40f)
        {
            hover.Update(0.05f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion);
            elapsed += 0.05f;
        }
        Assert.True(elapsed <= 1.5f);
        Assert.Equal(0.0f, hover.Opacity, 4);
        Assert.True(hover.IsClickThrough);
    }

    [Fact]
    public void HoverVanishProtectsDragAndMenuAndImmediatelyRestoresHitProxyWhenCursorLeaves()
    {
        var hover = new PetApplicationContext.HoverVanishState();

        hover.Update(0.50f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        hover.Update(0.20f, cursorOverVisiblePet: true, interactionProtected: true, hoverEnabled: true, reducedMotion: false);
        Assert.Equal(0f, hover.HoverSeconds, 4);
        Assert.Equal(1.0f, hover.Opacity, 4);
        Assert.False(hover.IsClickThrough);

        for (int i = 0; i < 60; i++)
        {
            hover.Update(0.05f, cursorOverVisiblePet: true, interactionProtected: true, hoverEnabled: true, reducedMotion: false);
        }
        Assert.Equal(1.0f, hover.Opacity, 4);
        Assert.False(hover.IsClickThrough);

        hover.ResetHold(1.0f);
        hover.Update(0.45f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        Assert.Equal(1.0f, hover.Opacity, 4);
        Assert.False(hover.IsClickThrough);

        for (int i = 0; i < 45; i++)
        {
            hover.Update(0.05f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        }
        Assert.Equal(0.0f, hover.Opacity, 4);
        Assert.True(hover.IsClickThrough);

        hover.Update(0.05f, cursorOverVisiblePet: false, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        Assert.False(hover.IsClickThrough);
        Assert.Equal(0f, hover.HoverSeconds, 4);
        Assert.InRange(hover.Opacity, 0.15f, 0.30f);

        hover.Update(0.10f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        Assert.False(hover.IsClickThrough);
        Assert.True(hover.Opacity > 0.50f);

        hover.Update(0.15f, cursorOverVisiblePet: false, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        Assert.False(hover.IsClickThrough);
        Assert.Equal(1.0f, hover.Opacity, 4);
    }

    [Theory]
    [InlineData("Whale DeskPet")]
    [InlineData("Astra DeskPet")]
    public void TrayTooltipUsesSimplePromptAndContextStartsDraggableWithoutClickTimer(string petName) => OnSta(() =>
    {
        using var icon = new NotifyIcon { Text = PetApplicationContext.BuildTrayText(petName) };
        Assert.Equal($"{petName} · Double-click to shuffle · Right-click menu", icon.Text);
        Assert.True(icon.Text.Length < 64);
        icon.Text = PetApplicationContext.BuildTrayText(new string('W', 80));
        Assert.Equal(63, icon.Text.Length);
        Assert.EndsWith("Double-click to shuffle · Right-click menu", icon.Text);

        Assert.Null(typeof(PetApplicationContext).GetField("_trayClickTimer",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic));
        Assert.Null(typeof(PetApplicationContext).GetNestedType("StageMoveMode",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public));

        string tempPath = Path.Combine(Path.GetTempPath(), $"starwhale-tray-simple-{Guid.NewGuid():N}.json");
        try
        {
            using var ctx = new PetApplicationContext(new AppConfig(), tempPath, smokeTestMs: 60_000);
            var stageHostField = typeof(PetApplicationContext).GetField("_stageHost",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var hitProxyField = typeof(NativeStageHost).GetField("_hitProxy",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var host = (NativeStageHost)stageHostField.GetValue(ctx)!;
            var proxy = (HitProxyWindow)hitProxyField.GetValue(host)!;

            Assert.True(proxy.Visible);
            Assert.True(proxy.HasHitRegions);
            Assert.Equal(0, Win32Interop.GetWindowLongPtr(proxy.Handle, Win32Interop.GwlExStyle) & Win32Interop.WsExTransparent);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    });

    [Fact]
    public void LowFpsRightButtonHoldAndTailHitRegionOuterEdgeAllWorkWithoutBlockingOrDroppingMenu() => OnSta(() =>
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"starwhale-hover-regressions-{Guid.NewGuid():N}.json");
        try
        {
            using var ctx = new PetApplicationContext(new AppConfig { Scale = 1.0f }, tempPath, smokeTestMs: 60_000);
            var stageHostField = typeof(PetApplicationContext).GetField("_stageHost",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var hitProxyField = typeof(NativeStageHost).GetField("_hitProxy",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var opacityField = typeof(PetApplicationContext).GetField("_currentStageOpacity",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var regionsField = typeof(PetApplicationContext).GetField("_lastHitRegions",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

            var host = (NativeStageHost)stageHostField.GetValue(ctx)!;
            var proxy = (HitProxyWindow)hitProxyField.GetValue(host)!;
            var placement = host.CurrentPlacement;
            float dpi = MathF.Max(0.5f, placement.DpiScale);
            float stageW = StageDirector.SingleStageDipWidth;
            float stageH = 348f;

            var centerPt = new Point(
                placement.WindowScreenX + (int)MathF.Round(stageW * 0.53f * dpi),
                placement.WindowScreenY + (int)MathF.Round(170f * dpi));
            var outsidePt = new Point(placement.WindowScreenX - 40, placement.WindowScreenY - 40);

            Assert.False(ctx.AdvanceHoverState(0.05f, true, outsidePt, placement, Point.Empty, stageW, stageH, dpi));
            Assert.False(ctx.AdvanceHoverState(1.10f, true, centerPt, placement, Point.Empty, stageW, stageH, dpi));
            Assert.True(proxy.Visible);
            Assert.Equal(1.0f, (float)opacityField.GetValue(ctx)!, 4);

            for (int i = 0; i < 3; i++)
            {
                bool ct = ctx.AdvanceHoverState(0.10f, true, centerPt, placement, Point.Empty, stageW, stageH, dpi);
                Assert.False(ct);
            }
            Assert.Equal(1.0f, (float)opacityField.GetValue(ctx)!, 4);
            for (int i = 0; i < 4; i++)
            {
                ctx.AdvanceHoverState(0.10f, true, centerPt, placement, Point.Empty, stageW, stageH, dpi);
            }
            Assert.False(proxy.Visible);
            for (int i = 0; i < 7; i++)
            {
                ctx.AdvanceHoverState(0.10f, true, centerPt, placement, Point.Empty, stageW, stageH, dpi);
            }
            Assert.Equal(0f, (float)opacityField.GetValue(ctx)!, 4);
            Assert.False(proxy.Visible);

            bool ctAfterLeave = ctx.AdvanceHoverState(0.10f, true, outsidePt, placement, Point.Empty, stageW, stageH, dpi);
            Assert.False(ctAfterLeave);
            Assert.True(proxy.Visible);
            ctx.AdvanceHoverState(0.10f, true, outsidePt, placement, Point.Empty, stageW, stageH, dpi);
            ctx.AdvanceHoverState(0.10f, true, outsidePt, placement, Point.Empty, stageW, stageH, dpi);
            Assert.Equal(1.0f, (float)opacityField.GetValue(ctx)!, 4);

            var regions = (IReadOnlyList<HitRegionRect>)regionsField.GetValue(ctx)!;
            var head = Assert.Single(regions, r => r.ZoneType == HitZoneType.PetHead);
            int headLocalX = (int)MathF.Round((head.X + head.Width * 0.5f) * dpi);
            int headLocalY = (int)MathF.Round((head.Y + head.Height * 0.5f) * dpi);
            var headScreenPt = new Point(placement.WindowScreenX + headLocalX, placement.WindowScreenY + headLocalY);
            int headLParam = (headLocalY << 16) | (headLocalX & 0xFFFF);

            Assert.False(ctx.AdvanceHoverState(0.05f, true, headScreenPt, placement, Point.Empty, stageW, stageH, dpi));
            Assert.False(ctx.AdvanceHoverState(0.55f, true, headScreenPt, placement, Point.Empty, stageW, stageH, dpi));
            var proxyEvents = new List<HitInteractionEvent>();
            proxy.InteractionOccurred += proxyEvents.Add;
            SendMessage(proxy.Handle, Win32Interop.WmRightButtonDown, Win32Interop.VkRightButton, headLParam);
            Assert.True(proxy.HasActivePress);

            Assert.False(ctx.AdvanceHoverState(0.25f, true, headScreenPt, placement, Point.Empty, stageW, stageH, dpi));
            Assert.True(proxy.Visible);
            Assert.Equal(1.0f, (float)opacityField.GetValue(ctx)!, 4);

            SendMessage(proxy.Handle, Win32Interop.WmRightButtonUp, 0, headLParam);
            Assert.False(proxy.HasActivePress);
            Assert.Contains(proxyEvents, e => e.Kind == HitInteractionKind.ContextMenu);

            float anchorX = stageW * 0.53f + 8f;
            var tail = Assert.Single(regions, r => r.ZoneType == HitZoneType.TouchTailOrEar);
            float tailDipX = tail.X + tail.Width - 2f;
            float tailDipY = tail.Y + tail.Height * 0.5f;
            Assert.True(tailDipX > anchorX + 99f, $"Tail hit region should extend beyond {anchorX + 99f:F1}; actual {tailDipX:F1}.");
            Assert.True(PetApplicationContext.IsCursorOverVisiblePet(tailDipX, tailDipY, stageW, stageH, 1.0f, null, regions));

            var tailScreenPt = new Point(
                placement.WindowScreenX + (int)MathF.Round(tailDipX * dpi),
                placement.WindowScreenY + (int)MathF.Round(tailDipY * dpi));
            ctx.AdvanceHoverState(0.10f, true, outsidePt, placement, Point.Empty, stageW, stageH, dpi);
            for (int i = 0; i < 25; i++)
            {
                ctx.AdvanceHoverState(0.10f, true, tailScreenPt, placement, Point.Empty, stageW, stageH, dpi);
            }
            Assert.False(proxy.Visible);
            Assert.Equal(0f, (float)opacityField.GetValue(ctx)!, 4);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    });

    [Fact]
    public void HoverBoundsAndCompactScaleRemainAvailable() => OnSta(() =>
    {
        var config = new AppConfig();
        Assert.False(PetApplicationContext.IsCursorOverVisiblePet(28f, 60f, 368f, 348f, 1.0f));
        Assert.False(PetApplicationContext.IsCursorOverVisiblePet(200f, 42f, 368f, 348f, 1.0f));
        Assert.False(PetApplicationContext.IsCursorOverVisiblePet(184f, 344f, 368f, 348f, 1.0f));
        Assert.True(PetApplicationContext.IsCursorOverVisiblePet(168f, 58f, 368f, 348f, 1.0f));
        Assert.True(PetApplicationContext.IsCursorOverVisiblePet(200f, 130f, 368f, 348f, 1.0f));
        Assert.True(PetApplicationContext.IsCursorOverVisiblePet(200f, 280f, 368f, 348f, 1.0f));
        Assert.True(PetApplicationContext.IsCursorOverVisiblePet(65f, 280f, 368f, 348f, 1.0f));

        var companion = new CompanionService(config);
        using var settings = new PetSettingsForm(config, companion, CreateSettingsCallbacks(config, companion));
        settings.Show();
        var scaleBar = FindDescendants<PetSettingsForm.SegmentedScaleBar>(settings).Single();
        scaleBar.SelectIndex(0);
        Assert.Equal(0.65f, config.Scale, 3);
        Assert.Equal(0.65f, scaleBar.SelectedScale, 3);
        Assert.Equal(4, FindDescendants<PetSettingsForm.ModernToggleSwitch>(settings).Count());
        var allButtons = FindDescendants<Button>(settings).Select(b => b.Text).ToList();
        Assert.DoesNotContain(allButtons, t => t.Contains("Chair spin") || t.Contains("Late-night nap") || t.Contains("Sip bubble tea"));
    });

    [Fact]
    public void LegacyDirtyConfigNormalizesToDraggableHoverVanishWhilePreservingExplicitPrivacyPause()
    {
        string pathWithPause = Path.GetTempFileName();
        string pathWithoutPause = Path.GetTempFileName();
        try
        {
            File.WriteAllText(pathWithPause, """{"OfficeClickThrough":true,"HoverSeeThrough":false,"PrivacyPaused":true,"EdgeAutoHide":true,"Opacity":0.45,"Scale":0.8}""");
            var loadedPaused = AppConfig.Load(pathWithPause);
            Assert.Equal(AppConfig.CurrentSchemaVersion, loadedPaused.ConfigSchemaVersion);
            Assert.False(loadedPaused.OfficeClickThrough);
            Assert.True(loadedPaused.HoverSeeThrough);
            Assert.True(loadedPaused.PrivacyPaused);
            Assert.False(loadedPaused.EdgeAutoHide);
            Assert.Equal(1.0f, loadedPaused.Opacity);
            Assert.Equal(0.8f, loadedPaused.Scale, 3);

            File.WriteAllText(pathWithoutPause, """{"OfficeClickThrough":true,"HoverSeeThrough":false,"EdgeAutoHide":true,"Opacity":0.45,"Scale":0.9}""");
            var loadedDefault = AppConfig.Load(pathWithoutPause);
            Assert.Equal(AppConfig.CurrentSchemaVersion, loadedDefault.ConfigSchemaVersion);
            Assert.False(loadedDefault.OfficeClickThrough);
            Assert.False(loadedDefault.PrivacyPaused);
            Assert.True(loadedDefault.HoverSeeThrough);
            Assert.Equal(1.0f, loadedDefault.Opacity);
            Assert.Equal(0.9f, loadedDefault.Scale, 3);

            loadedDefault.OfficeClickThrough = true;
            loadedDefault.PrivacyPaused = true;
            loadedDefault.Save(pathWithoutPause);
            var reloaded = AppConfig.Load(pathWithoutPause);
            Assert.Equal(AppConfig.CurrentSchemaVersion, reloaded.ConfigSchemaVersion);
            Assert.True(reloaded.OfficeClickThrough);
            Assert.True(reloaded.PrivacyPaused);
            Assert.Equal(1.0f, reloaded.Opacity);
        }
        finally
        {
            File.Delete(pathWithPause);
            File.Delete(pathWithoutPause);
        }
    }

    [Theory]
    [InlineData(Keys.Enter, true)]
    [InlineData(Keys.Enter, false)]
    [InlineData(Keys.Space, true)]
    [InlineData(Keys.Space, false)]
    public void SettingsFormDemoKeyboardConfirmWorksInBothPulseOrdersAndOrdinaryKeyInterrupts(
        Keys confirmKey, bool pulseBeforeKeyDown) => OnSta(() =>
    {
        var config = new AppConfig();
        var director = new StageDirector(config);
        director.SyncExternalActionPool(PetCharacterId.Whale, ["sip_tea"], _ => 5.0f);
        var agg = new BoundedInputAggregator();
        var callbacks = new PetSettingsCallbacks
        {
            LaunchOtherCharacter = () => { },
            SetScale = scale => config.Scale = scale,
            SetAlwaysOnTop = state => config.AlwaysOnTop = state,
            SetShowKeycapLabels = state => config.ShowKeycapLabels = state,
            SetReducedMotion = state => config.ReducedMotion = state,
            TogglePomodoro = director.Companion.TogglePomodoro,
            ResetPomodoro = director.Companion.ResetPomodoro,
            ToggleWaterReminder = state => config.WaterReminderEnabled = state,
            TriggerRandomIdleActionDemo = () => director.QueueMenuDemo(PendingMenuDemoKind.RandomIdleAction)
        };

        using var form = new PetSettingsForm(config, director.Companion, callbacks);
        form.Show();
        const uint wmActivate = 0x0006;
        SendMessage(form.Handle, wmActivate, 1, 0);
        var randomBtn = FindDescendants<Button>(form).Single(b => b.Text == "Play a random action");
        form.ActiveControl = randomBtn;
        Assert.Same(randomBtn, form.ActiveControl);

        long nowMs = Environment.TickCount64;
        var tabPulse = MenuKeyPulse(Keys.Tab, nowMs);
        Assert.True(form.IsDemoConfirmPulse(tabPulse));
        agg.Enqueue(tabPulse with { IsMenuConfirmOrNav = true });

        long drainMs;
        if (pulseBeforeKeyDown)
        {
            var confirmPulse = MenuKeyPulse(confirmKey, nowMs + 1);
            Assert.True(form.IsDemoConfirmPulse(confirmPulse));
            agg.Enqueue(confirmPulse with { IsMenuConfirmOrNav = true });
            TriggerFocusedButtonByKeyboard(form, randomBtn, confirmKey);
            drainMs = nowMs + 1;
        }
        else
        {
            TriggerFocusedButtonByKeyboard(form, randomBtn, confirmKey);
            SendMessage(form.Handle, wmActivate, 0, 0);
            long lateNowMs = Environment.TickCount64;
            var confirmPulse = MenuKeyPulse(confirmKey, lateNowMs);
            Assert.True(form.IsDemoConfirmPulse(confirmPulse));
            agg.Enqueue(confirmPulse with { IsMenuConfirmOrNav = true });
            drainMs = lateNowMs;
        }

        var summary = agg.DrainFrame(drainMs);
        Assert.Equal(2, summary.TotalKeyPulses);
        Assert.Equal(0, summary.NonMenuKeyPulses);
        var frame1 = director.Step(0.016f, summary, Day, 0, false);
        Assert.Equal(2, frame1.Hud.TodayKeystrokes);
        var frame2 = director.Step(0.016f, default, Day.AddMilliseconds(16), 0, false);
        Assert.Equal(CharacterActivity.IdleAction, frame2.PrimaryPose.Activity);
        Assert.Equal("sip_tea", frame2.PrimaryPose.ExternalActionId);

        SendMessage(form.Handle, wmActivate, 0, 0);
        Assert.False(form.IsDemoConfirmPulse(MenuKeyPulse(Keys.Tab, drainMs + 480)));
        var outsideEnter = MenuKeyPulse(Keys.Enter, drainMs + 500);
        Assert.False(form.IsDemoConfirmPulse(outsideEnter));
        var letterPulse = MenuKeyPulse(Keys.A, drainMs + 520);
        Assert.False(form.IsDemoConfirmPulse(letterPulse));
        agg.Enqueue(letterPulse with { IsMenuConfirmOrNav = false });
        var afterOrdinary = director.Step(0.016f, agg.DrainFrame(drainMs + 520), Day.AddSeconds(1), 0, false);
        Assert.Equal(CharacterActivity.Typing, afterOrdinary.PrimaryPose.Activity);
        Assert.Equal(IdleActionKind.None, afterOrdinary.PrimaryPose.IdleAction);
    });

    [Fact]
    public void HideShowPauseClickThroughResetAndSingleInstanceSettingsFormWorkEndToEnd() => OnSta(() =>
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"starwhale-menu6-test-{Guid.NewGuid():N}.json");
        try
        {
            var config = new AppConfig();
            config.Save(tempPath);
            using var ctx = new PetApplicationContext(config, tempPath);

            var host = (NativeStageHost)typeof(PetApplicationContext)
                .GetField("_stageHost", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(ctx)!;
            var proxy = (HitProxyWindow)typeof(NativeStageHost)
                .GetField("_hitProxy", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(host)!;
            var timer = (System.Windows.Forms.Timer)typeof(PetApplicationContext)
                .GetField("_frameTimer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(ctx)!;
            var menu = (PetContextMenu)typeof(PetApplicationContext)
                .GetField("_menu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(ctx)!;
            var director = (StageDirector)typeof(PetApplicationContext)
                .GetField("_director", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(ctx)!;
            var aggregator = (BoundedInputAggregator)typeof(PetApplicationContext)
                .GetField("_aggregator", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(ctx)!;
            var opacityField = typeof(PetApplicationContext)
                .GetField("_currentStageOpacity", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var exitingField = typeof(PetApplicationContext)
                .GetField("_exiting", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

            var menuItems = menu.Items.OfType<ToolStripMenuItem>().ToArray();
            Assert.Equal(6, menuItems.Length);
            Assert.False(ctx.IsStageHidden);
            Assert.True(timer.Enabled);
            Assert.Equal(16, timer.Interval);
            Assert.True(proxy.Visible);

            director.Companion.TogglePomodoro(true);
            int pomodoroBeforeHide = director.Companion.GetHudSnapshot(false).PomodoroRemainingSeconds;
            ctx.SetStageHidden(true);
            Assert.True(ctx.IsStageHidden);
            Assert.True(host.IsStageHidden);
            Assert.False(proxy.Visible);
            Assert.True(timer.Enabled);
            Assert.Equal(200, timer.Interval);
            menu.RefreshMenuState();
            Assert.Equal("Show pet", menuItems[1].Text);

            long simMs = 10_000;
            for (int batch = 0; batch < 30; batch++)
            {
                for (int k = 0; k < 10; k++)
                {
                    aggregator.Enqueue(new AnonymousInputPulse(InputZoneKind.LeftKeys, simMs + k * 5, KeyIndex: 14 + (k % 8)));
                }
                simMs += 200;
                ctx.StepHiddenBackgroundLogic(0.20f, simMs);
            }
            Assert.Equal(300, config.TodayStats.TotalKeystrokes);
            int pomodoroAfterHide = director.Companion.GetHudSnapshot(false).PomodoroRemainingSeconds;
            Assert.True(pomodoroAfterHide <= pomodoroBeforeHide - 5,
                $"The focus timer should continue while hidden: before={pomodoroBeforeHide}, after={pomodoroAfterHide}.");
            director.Companion.TogglePomodoro(false);

            ctx.HandleTrayMouseDoubleClick(MouseButtons.Left);
            Assert.False(ctx.IsStageHidden);
            Assert.False(host.IsStageHidden);
            Assert.True(proxy.Visible);
            Assert.True(timer.Enabled);
            Assert.Equal(16, timer.Interval);
            Assert.Equal("Hide pet", menuItems[1].Text);

            ctx.SetStageHidden(true);
            Assert.True(ctx.IsStageHidden);
            ctx.HandleResetCornerPosition();
            Assert.False(ctx.IsStageHidden);
            Assert.True(proxy.Visible);
            Assert.True(timer.Enabled);

            ctx.HandleTogglePrivacyPaused();
            Assert.True(config.PrivacyPaused);
            Assert.True(menuItems[2].Checked);
            Assert.Equal("Resume input reactions", menuItems[2].Text);
            ctx.HandleTogglePrivacyPaused();
            Assert.False(config.PrivacyPaused);
            Assert.False(menuItems[2].Checked);
            Assert.Equal("Pause input reactions", menuItems[2].Text);

            ctx.HandleToggleClickThrough();
            Assert.True(config.OfficeClickThrough);
            Assert.False(proxy.Visible);
            Assert.True(menuItems[3].Checked);
            Assert.Equal("Disable click-through", menuItems[3].Text);
            ctx.HandleToggleClickThrough();
            Assert.False(config.OfficeClickThrough);
            Assert.True(proxy.Visible);
            Assert.False(menuItems[3].Checked);
            Assert.Equal("Enable click-through", menuItems[3].Text);

            var form1 = ctx.ShowOrActivateSettingsForm();
            Assert.NotNull(form1);
            Assert.True(form1!.Visible);
            Assert.Equal(config.AlwaysOnTop, form1.TopMost);
            var form2 = ctx.ShowOrActivateSettingsForm();
            Assert.Same(form1, form2);

            var placement = host.CurrentPlacement;
            float dpi = host.CurrentDpiScale;
            float stageW = StageDirector.SingleStageDipWidth;
            float stageH = 348f;
            var centerPt = new Point(
                placement.WindowScreenX + (int)MathF.Round(stageW * 0.53f * dpi),
                placement.WindowScreenY + (int)MathF.Round(170f * dpi));
            for (int i = 0; i < 30; i++)
            {
                bool ct = ctx.AdvanceHoverState(0.10f, true, centerPt, placement, Point.Empty, stageW, stageH, dpi);
                Assert.False(ct);
            }
            Assert.True(proxy.Visible);
            Assert.Equal(1.0f, (float)opacityField.GetValue(ctx)!, 4);

            form1.ScaleSegmentedBar.SelectIndex(3);
            Assert.Equal(1.2f, config.Scale, 3);

            form1.AlwaysOnTopToggle.Checked = false;
            Assert.False(config.AlwaysOnTop);
            Assert.False(form1.TopMost);

            bool beforeWater = config.WaterReminderEnabled;
            form1.WaterReminderToggle.Checked = !beforeWater;
            Assert.Equal(!beforeWater, config.WaterReminderEnabled);

            ctx.SetStageHidden(true);
            var randomActionBtn = FindDescendants<Button>(form1).Single(b => b.Text == "Play a random action");
            randomActionBtn.PerformClick();
            Assert.False(ctx.IsStageHidden);

            ctx.SetStageHidden(true);
            int keystrokesBeforeHiddenExit = config.TodayStats.TotalKeystrokes;
            aggregator.Enqueue(new AnonymousInputPulse(InputZoneKind.LeftKeys, simMs + 50, KeyIndex: 14));
            ctx.RequestFarewellAndExit();
            Assert.True((bool)exitingField.GetValue(ctx)!);
            Assert.True(form1.IsDisposed || !form1.Visible);
            var persistedAfterExit = AppConfig.Load(tempPath);
            Assert.Equal(keystrokesBeforeHiddenExit + 1, persistedAfterExit.TodayStats.TotalKeystrokes);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    });

    private static HitInteractionEvent Pat() =>
        new(HitInteractionKind.Click, HitZoneType.PetHead, PetCharacterId.Whale, 190, 140, 0, 0, 190, 140);

    private static PetSettingsCallbacks CreateSettingsCallbacks(AppConfig config, CompanionService companion) => new()
    {
        LaunchOtherCharacter = () => { },
        SetScale = scale => config.Scale = scale,
        SetAlwaysOnTop = state => config.AlwaysOnTop = state,
        SetShowKeycapLabels = state => config.ShowKeycapLabels = state,
        SetReducedMotion = state => config.ReducedMotion = state,
        TogglePomodoro = companion.TogglePomodoro,
        ResetPomodoro = companion.ResetPomodoro,
        ToggleWaterReminder = state => config.WaterReminderEnabled = state,
        TriggerRandomIdleActionDemo = () => { }
    };

    private static IEnumerable<T> FindDescendants<T>(Control root) where T : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is T matched) yield return matched;
            foreach (var nested in FindDescendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    private static AnonymousInputPulse MenuKeyPulse(Keys key, long nowMs)
    {
        int index = RawInputActivityMonitor.MapKeyIndex(0, (ushort)key, false);
        return new AnonymousInputPulse(KeyboardLayout63.Keys[index].Zone, nowMs, KeyIndex: index);
    }

    private static bool PressMenuKey(PetContextMenu menu, Keys key)
    {
        const int wmKeyDown = 0x0100;
        var message = Message.Create(menu.Handle, wmKeyDown, (nint)key, 0);
        return menu.PreProcessMessage(ref message);
    }

    private static void TriggerFocusedButtonByKeyboard(PetSettingsForm form, Button button, Keys key)
    {
        const int wmKeyDown = 0x0100;
        const int wmKeyUp = 0x0101;
        var downMsg = Message.Create(button.Handle, wmKeyDown, (nint)key, 0);
        if (!form.PreProcessMessage(ref downMsg))
        {
            SendMessage(button.Handle, wmKeyDown, (nint)key, 0);
            SendMessage(button.Handle, wmKeyUp, (nint)key, 0);
        }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out Win32Interop.Rect rect);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    private static void OnSta(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = ExceptionDispatchInfo.Capture(exception); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
