using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;
using StarWhaleDeskPet.Rendering;
using Xunit;

namespace StarWhaleDeskPet.Tests;

public sealed class CoreAndRenderingTests
{
    [Fact]
    public void BoundedInputAggregator_RespectsPrivacyPause_AndExcludesRepeatsFromCount()
    {
        var agg = new BoundedInputAggregator();
        agg.Enqueue(new AnonymousInputPulse(InputZoneKind.LeftKeys, 1000, IsRepeat: false, KeyIndex: 1));
        agg.Enqueue(new AnonymousInputPulse(InputZoneKind.LeftKeys, 1050, IsRepeat: true, KeyIndex: 1));
        agg.Enqueue(new AnonymousInputPulse(InputZoneKind.RightKeys, 1100, IsRepeat: false, KeyIndex: 22));
        agg.Enqueue(new AnonymousInputPulse(InputZoneKind.MouseClick, 1120));

        var frame = agg.DrainFrame(1200);
        Assert.Equal(2, frame.LeftKeyPulses);
        Assert.Equal(1, frame.RightKeyPulses);
        Assert.Equal(1, frame.MouseClicks);
        Assert.Equal(2, frame.CountedKeystrokes);
        Assert.NotNull(frame.PressedKeyIndices);
        Assert.Contains(1, frame.PressedKeyIndices!);
        Assert.Contains(22, frame.PressedKeyIndices!);

        agg.Enqueue(new AnonymousInputPulse(InputZoneKind.CenterKeys, 1300, KeyIndex: 57));
        agg.SetPrivacyPaused(true);
        agg.Enqueue(new AnonymousInputPulse(InputZoneKind.RightKeys, 1350, KeyIndex: 20));

        var pausedFrame = agg.DrainFrame(1400);
        Assert.False(pausedFrame.HasAnyActivity);
        Assert.Equal(0, pausedFrame.TotalKeyPulses);
        Assert.Equal(0, pausedFrame.CountedKeystrokes);
    }

    [Fact]
    public void JellyPhysics_PattingStaysGroundedAndPreservesVolume()
    {
        var whale = new CharacterController(PetCharacterId.Whale, new Random(11)) { IsPrimaryTyper = true };
        var now = new DateTime(2026, 12, 4, 14, 0, 0);

        for (int i = 0; i < 30; i++) whale.Update(0.05f, now, 23, 6, 0);

        whale.OnJellyPoke(HitZoneType.PetHead, 0.4f);
        float maxLift = 0f;
        bool sawCompression = false;
        for (int i = 0; i < 45; i++)
        {
            var pose = whale.Update(0.016f, now, 23, 6, 0);
            maxLift = MathF.Max(maxLift, -pose.OffsetYDip);
            if (pose.ScaleY < 0.97f && pose.ScaleX > 1.01f) sawCompression = true;
            Assert.InRange(pose.ScaleX * pose.ScaleY, 0.94f, 1.06f);
        }

        Assert.Equal(0f, maxLift);
        Assert.True(sawCompression, "Expected visible squash-and-stretch compression");

        for (int i = 0; i < 10; i++)
        {
            whale.OnJellyPoke(HitZoneType.DragBody, -0.3f);
            var p = whale.Update(0.016f, now, 23, 6, 0);
            Assert.InRange(p.OffsetYDip, -2.5f, 0f);
            Assert.InRange(p.ScaleY, 0.92f, 1.06f);
            Assert.InRange(p.TiltDeg, -3.8f, 3.8f);
        }
    }

    [Fact]
    public void ContinuousTypingStaysGroundedAndDragReleaseReturnsToUnitScale()
    {
        var ctrl = new CharacterController(PetCharacterId.Whale, new Random(21)) { IsPrimaryTyper = true };
        var now = new DateTime(2026, 12, 4, 15, 0, 0);
        for (int i = 0; i < 30; i++) ctrl.Update(0.05f, now, 23, 6, 0);

        var pulse = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 180, true, [29]);
        float maxTypingLift = 0f;
        for (int frame = 0; frame < 300; frame++)
        {
            if (frame % 9 == 0)
            {
                ctrl.ApplyInput(pulse, now);
            }
            var pose = ctrl.Update(0.016f, now, 23, 6, 0);
            maxTypingLift = MathF.Max(maxTypingLift, -pose.OffsetYDip);
        }
        Assert.Equal(0f, maxTypingLift);

        ctrl.OnDragStart();
        ctrl.OnDragDelta(24f, -18f);
        ctrl.OnDragRelease();

        float minRestScaleY = float.MaxValue;
        float maxRestScaleY = float.MinValue;
        for (int frame = 0; frame < 240; frame++)
        {
            var pose = ctrl.Update(0.016f, now, 23, 6, 0);
            if (frame >= 180)
            {
                minRestScaleY = MathF.Min(minRestScaleY, pose.ScaleY);
                maxRestScaleY = MathF.Max(maxRestScaleY, pose.ScaleY);
            }
        }
        float centerScaleY = (minRestScaleY + maxRestScaleY) * 0.5f;
        Assert.InRange(centerScaleY, 0.985f, 1.015f);
    }

    [Fact]
    public void RapidSameHandKeys_CompleteStrikeBeforeSwitching_AndSpaceNeverOverridesOtherHand()
    {
        var ctrl = new CharacterController(PetCharacterId.Astra, new Random(33)) { IsPrimaryTyper = true };
        var now = new DateTime(2026, 12, 4, 15, 0, 0);
        for (int i = 0; i < 30; i++) ctrl.Update(0.05f, now, 23, 6, 0);

        var aAndSpace = new FrameInputSummary(1, 0, 1, 0, false, 0.5f, 0.5f, 2, 60, true, [29, KeyboardLayout63.SpaceKeyIndex]);
        ctrl.ApplyInput(aAndSpace, now);
        var comboPose = ctrl.Update(0.016f, now, 23, 6, 0);
        Assert.Equal(29, comboPose.LeftHandKeyIndex);
        Assert.Equal(KeyboardLayout63.SpaceKeyIndex, comboPose.RightHandKeyIndex);
        Assert.True(comboPose.LeftHandCycle >= 0f);
        Assert.True(comboPose.RightHandCycle >= 0f);

        for (int i = 0; i < 20; i++) ctrl.Update(0.016f, now, 23, 6, 0);

        var leftArrow = new FrameInputSummary(0, 1, 0, 0, false, 0.5f, 0.5f, 1, 200, true, [60]);
        var rightArrow = new FrameInputSummary(0, 1, 0, 0, false, 0.5f, 0.5f, 1, 200, true, [62]);
        bool reachedContactOnLeftArrow = false;
        bool switchedToRightArrow = false;

        for (int frame = 0; frame < 18; frame++)
        {
            if (frame == 0) ctrl.ApplyInput(leftArrow, now);
            else if (frame == 3) ctrl.ApplyInput(rightArrow, now);
            else if (frame == 6) ctrl.ApplyInput(rightArrow, now);

            var pose = ctrl.Update(0.016f, now, 23, 6, 0);
            if (pose.RightHandKeyIndex == 60 && pose.RightHandCycle >= 0.58f)
            {
                reachedContactOnLeftArrow = true;
            }
            if (reachedContactOnLeftArrow && pose.RightHandKeyIndex == 62 && pose.RightHandCycle >= 0f)
            {
                switchedToRightArrow = true;
            }
        }

        Assert.True(reachedContactOnLeftArrow, "Rapid same-hand strikes must complete contact on the locked key before restarting.");
        Assert.True(switchedToRightArrow, "Pending same-hand key should fire immediately after contact completes.");
    }

    [Fact]
    public void IdleActionTimer_Tracks2MinuteCompanionCycleOnNaturalGapEvenUnderDroppedFrames()
    {
        var ctrl = new CharacterController(PetCharacterId.Whale, new Random(55)) { IsPrimaryTyper = true };
        ctrl.SetExternalActionPool(["sip_tea", "heart_pose"], _ => 5.0f);
        var dayTime = new DateTime(2026, 12, 4, 14, 0, 0);
        Assert.InRange(ctrl.NextRandomActionCooldownSeconds,
            CharacterController.RandomActionMinIntervalSec,
            CharacterController.RandomActionMaxIntervalSec);

        for (int i = 0; i < 30; i++) ctrl.Update(0.05f, dayTime, 23, 6, 0);
        var beforeDue = ctrl.Update(110f, dayTime, 23, 6, 3_000);
        Assert.Equal(CharacterActivity.Idle, beforeDue.Activity);
        Assert.Null(beforeDue.ExternalActionId);

        ctrl.Update(20f, dayTime, 23, 6, 0);
        var pose = ctrl.Update(0.25f, dayTime, 23, 6, 3_000);
        Assert.Equal(CharacterActivity.IdleAction, pose.Activity);
        Assert.NotNull(pose.ExternalActionId);
        Assert.Equal(IdleActionKind.None, pose.IdleAction);
        Assert.InRange(ctrl.NextRandomActionCooldownSeconds,
            CharacterController.RandomActionMinIntervalSec,
            CharacterController.RandomActionMaxIntervalSec);
    }

    [Fact]
    public void RapidSameHandKeys_20msFramesStillDeliverContact_FallbackKeyMatchesHand_AndResumeMouseNeverSleeps()
    {
        var ctrl = new CharacterController(PetCharacterId.Whale, new Random(71)) { IsPrimaryTyper = true };
        var nightTime = new DateTime(2026, 12, 4, 23, 30, 0);
        for (int i = 0; i < 30; i++) ctrl.Update(0.05f, nightTime, 23, 6, 0);

        var leftArrow = new FrameInputSummary(0, 1, 0, 0, false, 0.5f, 0.5f, 1, 180, true, [60]);
        var rightArrow = new FrameInputSummary(0, 1, 0, 0, false, 0.5f, 0.5f, 1, 180, true, [62]);
        bool sawContactOn60 = false;
        bool switchedTo62 = false;
        for (int frame = 0; frame < 12; frame++)
        {
            if (frame == 0) ctrl.ApplyInput(leftArrow, nightTime);
            else if (frame == 2) ctrl.ApplyInput(rightArrow, nightTime);

            var pose = ctrl.Update(0.020f, nightTime, 23, 6, 0);
            if (pose.RightHandKeyIndex == 60 && pose.RightHandCycle >= 0.579f)
            {
                sawContactOn60 = true;
            }
            if (sawContactOn60 && pose.RightHandKeyIndex == 62 && pose.RightHandCycle >= 0f)
            {
                switchedTo62 = true;
            }
        }
        Assert.True(sawContactOn60, "20ms frame cadence must still emit a contact frame on key 60 before switching.");
        Assert.True(switchedTo62, "Pending key 62 should start immediately after key 60 contact frame.");

        for (int i = 0; i < 20; i++) ctrl.Update(0.05f, nightTime, 23, 6, 0);
        var mouseMove = new FrameInputSummary(0, 0, 0, 0, true, 0.65f, 0.45f, 0, 0, true);
        ctrl.ApplyInput(mouseMove, nightTime);
        var afterResume = ctrl.Update(65f, nightTime, 23, 6, 0);
        Assert.NotEqual(CharacterActivity.Sleep, afterResume.Activity);

        var cfg = new AppConfig { ActiveCharacter = PetCharacterId.Whale };
        var director = new StageDirector(cfg, new Random(88));
        var fallbackLeft = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 40, true, PressedKeyIndices: null);
        var frameState = director.Step(0.016f, fallbackLeft, nightTime, 0, false);
        Assert.NotNull(frameState.PressedKeyIndices);
        int resolved = Assert.Single(frameState.PressedKeyIndices!);
        Assert.Equal(resolved, frameState.PrimaryPose.LeftHandKeyIndex);
    }

    [Fact]
    public void LongIdleNeverEntersLegacyStaticSlackOrSleep_AndTypingAlwaysPreservesFirstStrike()
    {
        var ctrl = new CharacterController(PetCharacterId.Whale, new Random(42)) { IsPrimaryTyper = true };
        ctrl.SetExternalActionPool(["sip_tea", "happy_cheer"], _ => 5.0f);
        var dayTime = new DateTime(2026, 12, 4, 14, 0, 0);
        var nightTime = new DateTime(2026, 12, 4, 23, 30, 0);

        for (int i = 0; i < 30; i++) ctrl.Update(0.05f, dayTime, 23, 6, 0);

        var afterDayIdle = ctrl.Update(0.05f, dayTime, 23, 6, 905_000);
        Assert.NotEqual(CharacterActivity.LongIdle, afterDayIdle.Activity);
        Assert.NotEqual(CharacterActivity.Sleep, afterDayIdle.Activity);
        Assert.False(afterDayIdle.ShowSwivelChair);

        ctrl.TriggerExternalActionDemo("sip_tea");
        ctrl.Update(0.3f, dayTime, 23, 6, 0);
        var wakeKey = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 10, true, [17]);
        ctrl.ApplyInput(wakeKey, dayTime);
        var wakePose = ctrl.Update(0.016f, dayTime, 23, 6, 0);
        Assert.Equal(CharacterActivity.Typing, wakePose.Activity);
        Assert.True(wakePose.LeftHandCycle >= 0f, "Expected typing interrupt to preserve first hand strike.");

        for (int i = 0; i < 25; i++) ctrl.Update(0.05f, nightTime, 23, 6, 0);
        var nightIdle = ctrl.Update(0.05f, nightTime, 23, 6, 65_000);
        Assert.NotEqual(CharacterActivity.Sleep, nightIdle.Activity);
        Assert.NotEqual(CharacterActivity.LongIdle, nightIdle.Activity);

        Assert.True(ctrl.TriggerRandomIdleActionDemo());
        string? firstAction = ctrl.CurrentExternalActionId;
        Assert.NotNull(firstAction);
        Assert.True(ctrl.TriggerRandomIdleActionDemo());
        string? secondAction = ctrl.CurrentExternalActionId;
        Assert.NotEqual(firstAction, secondAction);
    }

    [Fact]
    public void FarewellWave_ClearsHitRegions_AndFadesInPlaceOver650Ms()
    {
        string assetsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Assets"));
        using var assets = new AssetManager();
        assets.LoadFromDirectory(assetsDir);
        using var renderer = new StageRenderer(assets);

        var cfg = new AppConfig { ActiveCharacter = PetCharacterId.Whale, ShowKeycapLabels = true };
        var director = new StageDirector(cfg, new Random(7));
        var now = new DateTime(2026, 12, 4, 18, 0, 0);
        var empty = new FrameInputSummary(0, 0, 0, 0, false, 0.5f, 0.5f, 0, 0, false);

        director.RequestFarewell();

        var early = director.Step(0.01f, empty, now, 0, false);
        Assert.False(early.IsFarewellCompleted);
        Assert.Equal(CharacterExpression.Cheer, early.PrimaryPose.Expression);
        Assert.Equal("farewell", AssetManager.ResolveSpriteKey(early.PrimaryPose));
        var earlyRegions = renderer.RenderFrame(early, 0.016f, director.CurrentStageDipWidth, director.CurrentStageDipHeight, 1f, 1.5f, true, false, out _, out _, out _);
        Assert.Empty(earlyRegions);

        var mid = director.Step(0.315f, empty, now, 0, false);
        Assert.False(mid.IsFarewellCompleted);
        Assert.InRange(mid.PrimaryPose.Opacity, 0.499f, 0.501f);
        Assert.Equal(early.PrimaryPose.OffsetXDip, mid.PrimaryPose.OffsetXDip);
        Assert.Null(mid.PrimaryPose.Bubble);

        var almost = director.Step(0.315f, empty, now, 0, false);
        Assert.False(almost.IsFarewellCompleted);
        var end = director.Step(0.01f, empty, now, 0, false);
        Assert.True(end.IsFarewellCompleted);
        Assert.Equal(0f, end.PrimaryPose.Opacity, 5);
        renderer.RenderFrame(end, 0.016f, director.CurrentStageDipWidth, director.CurrentStageDipHeight, 1f, 1f, true, false, out var pixels, out _, out _);
        Assert.Equal(-1, pixels.IndexOfAnyExcept((byte)0));

        var lagDirector = new StageDirector(new AppConfig { ActiveCharacter = PetCharacterId.Astra }, new Random(13));
        lagDirector.RequestFarewell();
        var firstAfterLag = lagDirector.Step(0.95f, empty, now, 0, false);
        Assert.False(firstAfterLag.IsFarewellCompleted);
        Assert.True(firstAfterLag.PrimaryPose.Opacity > 0.85f);
    }

    [Fact]
    public void CompanionService_TriggersMilestonesAndPomodoro_AndFreezesWaterInPrivacyPause()
    {
        var cfg = new AppConfig
        {
            PomodoroEnabled = true,
            PomodoroWorkMinutes = 5,
            PomodoroBreakMinutes = 1,
            WaterReminderEnabled = true,
            WaterReminderMinutes = 15
        };
        var director = new StageDirector(cfg, new Random(9));
        var now = new DateTime(2026, 12, 4, 16, 0, 0);
        var active = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 20, true);
        var empty = new FrameInputSummary(0, 0, 0, 0, false, 0.5f, 0.5f, 0, 0, false);

        var hundredKeys = new FrameInputSummary(50, 50, 0, 0, false, 0.5f, 0.5f, 100, 120, true);
        var msEvents = director.Companion.Tick(1f, hundredKeys, now, PetCharacterId.Astra, false);
        Assert.Contains(msEvents, e => e.CelebrateFireworks && e.Title == "Typing milestone");

        director.Companion.Tick(895f, active, now, PetCharacterId.Whale, isPrivacyPaused: false);
        var pausedEvents = director.Companion.Tick(2000f, empty, now, PetCharacterId.Whale, isPrivacyPaused: true);
        Assert.DoesNotContain(pausedEvents, e => e.Title == "Water and eye break");

        var resumedEvents = director.Companion.Tick(6f, active, now, PetCharacterId.Whale, isPrivacyPaused: false);
        Assert.Contains(resumedEvents, e => e.Title == "Water and eye break");

        int beforeSec = director.Companion.GetHudSnapshot(false).PomodoroRemainingSeconds;
        director.Step(30f, empty, now, 0, false);
        int afterSec = director.Companion.GetHudSnapshot(false).PomodoroRemainingSeconds;
        Assert.Equal(30, beforeSec - afterSec);
    }

    [Fact]
    public void StageRenderer_Renders63KeyNumericKeyboard_AndNeverMirrorsHeterochromia()
    {
        Assert.False(AssetManager.CanMirrorHorizontally(PetCharacterId.Astra));
        Assert.False(AssetManager.CanMirrorHorizontally(PetCharacterId.Whale));
        Assert.Equal(63, KeyboardLayout63.Keys.Length);

        string assetsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Assets"));
        using var assets = new AssetManager();
        assets.LoadFromDirectory(assetsDir);
        Assert.True(assets.HasLoadedAssets);

        using var renderer = new StageRenderer(assets);
        var cfg = new AppConfig { ActiveCharacter = PetCharacterId.Whale, StageMode = StageMode.Single, ShowKeycapLabels = true };
        var director = new StageDirector(cfg, new Random(1));
        var now = new DateTime(2026, 12, 4, 15, 0, 0);
        var typing = new FrameInputSummary(2, 1, 1, 1, true, 0.6f, 0.4f, 4, 240, true, [1, 5, 17, 57]);

        for (int i = 0; i < 30; i++) director.Step(0.05f, typing, now, 0, false);
        var frame = director.Step(0.016f, typing, now, 0, false);

        var regions = renderer.RenderFrame(
            frame, 0.016f,
            director.CurrentStageDipWidth, director.CurrentStageDipHeight,
            1.0f, 1.5f,
            showKeyLabels: true, reducedMotion: false,
            out var pixels, out int pw, out int ph);

        Assert.Equal(pw * ph * 4, pixels.Length);
        Assert.Contains(regions, r => r.ZoneType == HitZoneType.PetHead && r.CharacterId == PetCharacterId.Whale);
        Assert.Contains(regions, r => r.ZoneType == HitZoneType.Keyboard);
        Assert.Equal(0, pixels[3]);
    }

    [Fact]
    public void BubbleText_ContainsZeroMissingGlyphsInSegoeUI()
    {
        using var tf = SkiaSharp.SKTypeface.FromFamilyName("Segoe UI") ?? SkiaSharp.SKTypeface.Default;
        string[] samples =
        [
            "Surfacing!", "The stars are aligned!", "Taking a breather...", "Sip bubble tea", "Space",
            "Knock, knock! Time to look up.",
            "Look left, look right. What are we doing today?",
            "A little starlight bounce!",
            "Input paused (resume with Ctrl+Alt+P)"
        ];
        foreach (string s in samples)
        {
            foreach (char ch in s)
            {
                if (char.IsWhiteSpace(ch)) continue;
                Assert.True(tf.GetGlyph(ch) != 0, $"Character '{ch}' (U+{(int)ch:X4}) missing in {tf.FamilyName}");
            }
        }
    }

    [Fact]
    public void LoadForCharacter_NormalizesLegacyConfigAndAvoidsOverlap()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "StarWhaleCfgTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string legacyPath = Path.Combine(tempDir, "config.json");
            var legacy = new AppConfig { ActiveCharacter = PetCharacterId.Astra, Scale = 1.0f, MarginRightDip = 28f };
            legacy.TodayStats.TotalKeystrokes = 777;
            legacy.Save(legacyPath);

            var gemCfg = AppConfig.LoadForCharacter(PetCharacterId.Astra, Path.Combine(tempDir, "g.json"), legacyPath);
            var whaleCfg = AppConfig.LoadForCharacter(PetCharacterId.Whale, Path.Combine(tempDir, "w.json"), legacyPath);

            Assert.False(gemCfg.PrivacyPaused);
            Assert.False(gemCfg.OfficeClickThrough);
            Assert.True(gemCfg.HoverSeeThrough);
            Assert.Equal(28f, gemCfg.MarginRightDip);
            Assert.Equal(777, gemCfg.TodayStats.TotalKeystrokes);

            Assert.False(whaleCfg.PrivacyPaused);
            Assert.False(whaleCfg.OfficeClickThrough);
            Assert.True(MathF.Abs(whaleCfg.MarginRightDip - gemCfg.MarginRightDip) >= StageDirector.SingleStageDipWidth);
            Assert.Equal(0, whaleCfg.TodayStats.TotalKeystrokes);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
