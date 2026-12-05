using System.Buffers.Binary;
using System.Runtime.ExceptionServices;
using SkiaSharp;
using StarWhaleDeskPet.App;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;
using StarWhaleDeskPet.Rendering;
using Xunit;

namespace StarWhaleDeskPet.Tests;

public sealed class ActionPlayerAndScheduleTests
{
    private static readonly string RepoAssets = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "StarWhaleDeskPet", "Assets"));

    [Fact]
    public void CompanionRandomAction_TriggersOn2MinCycleDuringTypingGap_AndCrossfadesOutOnTypingInterrupt()
    {
        var ctrl = new CharacterController(PetCharacterId.Whale, new Random(123)) { IsPrimaryTyper = true };
        var all15Ids = ActionClipLibrary.StandardActionNames.Keys.ToArray();
        Assert.Equal(15, all15Ids.Length);
        ctrl.SetExternalActionPool(all15Ids, _ => 4.0f);

        Assert.InRange(ctrl.NextRandomActionCooldownSeconds,
            CharacterController.RandomActionMinIntervalSec,
            CharacterController.RandomActionMaxIntervalSec);

        var day = new DateTime(2026, 12, 4, 15, 0, 0);
        var keyPulse = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 80, true, [29]);

        for (int i = 0; i < 87; i++)
        {
            ctrl.ApplyInput(keyPulse, day.AddSeconds(i * 1.5));
            var typingPose = ctrl.Update(1.5f, day.AddSeconds(i * 1.5), 23, 6, 0);
            Assert.Null(typingPose.ExternalActionId);
        }
        Assert.Equal(0f, ctrl.NextRandomActionCooldownSeconds, 3);

        for (int i = 0; i < 30; i++) ctrl.Update(0.05f, day.AddMinutes(3), 23, 6, 0);
        var shortGap = ctrl.Update(0.05f, day.AddMinutes(3), 23, 6, 0);
        Assert.Equal(CharacterActivity.Idle, shortGap.Activity);
        Assert.Null(shortGap.ExternalActionId);

        var started = ctrl.Update(2.0f, day.AddMinutes(3), 23, 6, 0);
        Assert.Equal(CharacterActivity.IdleAction, started.Activity);
        Assert.NotNull(started.ExternalActionId);
        Assert.Contains(started.ExternalActionId!, all15Ids);
        string firstId = started.ExternalActionId!;
        Assert.InRange(ctrl.NextRandomActionCooldownSeconds,
            CharacterController.RandomActionMinIntervalSec,
            CharacterController.RandomActionMaxIntervalSec);

        var mid = ctrl.Update(0.05f, day.AddMinutes(3), 23, 6, 0);
        for (int i = 0; i < 5; i++) mid = ctrl.Update(0.05f, day.AddMinutes(3), 23, 6, 0);
        Assert.Equal(firstId, mid.ExternalActionId);
        Assert.Equal(1.0f, mid.ExternalActionBlend, 3);
        Assert.Equal(1.0f, mid.ScaleX, 4);
        Assert.Equal(1.0f, mid.ScaleY, 4);
        Assert.Equal(0f, mid.TiltDeg, 4);

        ctrl.ApplyInput(keyPulse, day.AddMinutes(3).AddSeconds(2));
        var interrupt1 = ctrl.Update(0.05f, day.AddMinutes(3).AddSeconds(2), 23, 6, 0);
        Assert.Equal(CharacterActivity.Typing, interrupt1.Activity);
        Assert.Equal(firstId, interrupt1.ExternalActionId);
        Assert.InRange(interrupt1.ExternalActionBlend, 0.5f, 0.9f);

        CharacterVisualPose afterFadeOut = interrupt1;
        for (int i = 0; i < 6; i++)
        {
            afterFadeOut = ctrl.Update(0.05f, day.AddMinutes(3).AddSeconds(3), 23, 6, 0);
        }
        Assert.Null(afterFadeOut.ExternalActionId);
        Assert.Equal(0f, afterFadeOut.ExternalActionBlend, 4);

        string? prev = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 40; i++)
        {
            Assert.True(ctrl.TriggerRandomIdleActionDemo());
            Assert.NotNull(ctrl.CurrentExternalActionId);
            Assert.NotEqual(prev, ctrl.CurrentExternalActionId);
            prev = ctrl.CurrentExternalActionId;
            seen.Add(prev!);
        }
        Assert.True(seen.Count >= 10, $"Expected wider coverage of the action library; saw only {seen.Count} actions.");
    }

    [Fact]
    public void ActionClipLibrary_DecodesMultiFrameTransparentAnimatedWebpAndPngSequence_WithLruCacheAndRendererAlignment()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"starwhale-actions-{Guid.NewGuid():N}");
        try
        {
            string whaleDir = Path.Combine(tempRoot, "whale");
            string actionsDir = Path.Combine(whaleDir, "actions");
            Directory.CreateDirectory(actionsDir);

            File.Copy(Path.Combine(RepoAssets, "whale", "normal.png"), Path.Combine(whaleDir, "normal.png"));
            File.Copy(Path.Combine(RepoAssets, "whale", "normal_fg.png"), Path.Combine(whaleDir, "normal_fg.png"));

            byte[] animWebp = BuildTestAnimatedWebp(
            [
                (new SKColor(240, 60, 70, 255), 80),
                (new SKColor(60, 220, 90, 255), 100),
                (new SKColor(60, 120, 245, 255), 120)
            ]);
            File.WriteAllBytes(Path.Combine(actionsDir, "sip_tea.webp"), animWebp);
            File.WriteAllBytes(Path.Combine(actionsDir, "heart_pose.webp"), animWebp);
            File.WriteAllBytes(Path.Combine(actionsDir, "eat_snack.webp"), animWebp);
            File.WriteAllBytes(Path.Combine(actionsDir, "happy_cheer.webp"), animWebp);
            File.WriteAllBytes(Path.Combine(actionsDir, "listen_music.webp"), animWebp);

            string seqDir = Path.Combine(actionsDir, "custom_dance");
            Directory.CreateDirectory(seqDir);
            SaveSolidCirclePng(Path.Combine(seqDir, "frame_001.png"), new SKColor(255, 180, 40, 255));
            SaveSolidCirclePng(Path.Combine(seqDir, "frame_002.png"), new SKColor(180, 90, 255, 255));

            File.WriteAllText(Path.Combine(actionsDir, "broken_clip.webp"), "not-a-valid-webp");

            using var assets = new AssetManager();
            assets.LoadFromDirectory(tempRoot);

            var catalog = assets.GetActionCatalog(PetCharacterId.Whale);
            Assert.Equal(7, catalog.Count);
            Assert.Equal(0, assets.CachedActionClipCount); // Catalog enumeration does not decode clips.
            Assert.Contains(catalog, e => e.ActionId == "sip_tea" && e.DisplayName == "Sip bubble tea" && e.SourceKind == ActionClipSourceKind.AnimatedWebp);
            Assert.Contains(catalog, e => e.ActionId == "custom_dance" && e.SourceKind == ActionClipSourceKind.PngSequence);

            var clip = assets.GetOrLoadActionClip(PetCharacterId.Whale, "sip_tea");
            Assert.NotNull(clip);
            Assert.Equal(3, clip!.Frames.Length);
            Assert.InRange(clip.TotalDurationSec, 0.28f, 0.32f);

            var f0 = SampleCenterAndCorner(clip.SampleFrame(0.02f));
            var f1 = SampleCenterAndCorner(clip.SampleFrame(0.11f));
            var f2 = SampleCenterAndCorner(clip.SampleFrame(0.22f));
            Assert.Equal(0, f0.Corner.Alpha);
            Assert.Equal(0, f1.Corner.Alpha);
            Assert.Equal(0, f2.Corner.Alpha);
            Assert.True(f0.Center.Red > 200 && f0.Center.Blue < 110, $"Frame 0 should be red:{f0.Center}");
            Assert.True(f1.Center.Green > 180 && f1.Center.Red < 110, $"Frame 1 should be green:{f1.Center}");
            Assert.True(f2.Center.Blue > 200 && f2.Center.Red < 110, $"Frame 2 should be blue:{f2.Center}");

            var seqClip = assets.GetOrLoadActionClip(PetCharacterId.Whale, "custom_dance");
            Assert.NotNull(seqClip);
            Assert.Equal(2, seqClip!.Frames.Length);

            int attemptsBeforeBroken = assets.ActionClipDecodeAttempts;
            Assert.Null(assets.GetOrLoadActionClip(PetCharacterId.Whale, "broken_clip"));
            Assert.Equal(attemptsBeforeBroken + 1, assets.ActionClipDecodeAttempts);
            for (int r = 0; r < 10; r++)
            {
                Assert.Null(assets.GetOrLoadActionClip(PetCharacterId.Whale, "broken_clip"));
            }
            Assert.Equal(attemptsBeforeBroken + 1, assets.ActionClipDecodeAttempts);

            Assert.NotNull(assets.GetOrLoadActionClip(PetCharacterId.Whale, "heart_pose"));
            Assert.NotNull(assets.GetOrLoadActionClip(PetCharacterId.Whale, "eat_snack"));
            Assert.NotNull(assets.GetOrLoadActionClip(PetCharacterId.Whale, "happy_cheer"));
            Assert.NotNull(assets.GetOrLoadActionClip(PetCharacterId.Whale, "listen_music"));
            Assert.Equal(2, assets.CachedActionClipCount);
            Assert.True(assets.CachedActionClipBytes > 0);

            using var renderer = new StageRenderer(assets);
            var hud = new CompanionHudSnapshot(12, 60, false, false, 0, false, 70);
            var basePose = new CharacterController(PetCharacterId.Whale).Update(0.016f, new DateTime(2026, 12, 4, 15, 0, 0), 23, 6, 0)
                with { ScaleX = 1f, ScaleY = 1f, TiltDeg = 0f, OffsetXDip = 0f, OffsetYDip = 0f };

            var normalFrame = new StageFrameState(StageMode.Single, PetCharacterId.Whale, basePose, hud, false, false, 0, 0, 0, 0, false);
            var actionPose = basePose with
            {
                Activity = CharacterActivity.IdleAction,
                ExternalActionId = "sip_tea",
                ExternalActionElapsedSec = 0.02f,
                ExternalActionBlend = 1.0f
            };
            var actionFrame = normalFrame with { PrimaryPose = actionPose };
            var brokenFallbackFrame = normalFrame with
            {
                PrimaryPose = actionPose with { ExternalActionId = "broken_clip" }
            };

            const int w = 368, h = 348;
            renderer.RenderFrame(normalFrame, 0f, w, h, 1f, 1f, false, true, out var normalSpan, out _, out _);
            byte[] normalBytes = normalSpan.ToArray();
            renderer.RenderFrame(actionFrame, 0f, w, h, 1f, 1f, false, true, out var actionSpan, out _, out _);
            byte[] actionBytes = actionSpan.ToArray();
            renderer.RenderFrame(brokenFallbackFrame, 0f, w, h, 1f, 1f, false, true, out var fallbackSpan, out _, out _);
            byte[] fallbackBytes = fallbackSpan.ToArray();

            int redPixels = 0;
            for (int y = 100; y < 220; y++)
            for (int x = 150; x < 260; x++)
            {
                int idx = (y * w + x) * 4;
                if (actionBytes[idx + 3] > 200 && actionBytes[idx + 2] > 200 && actionBytes[idx] < 110) redPixels++;
            }
            Assert.True(redPixels >= 400, $"The clip was not centered at the character anchor (redPixels={redPixels}).");

            int normalDangoPx = CountWarmSkinPixels(normalBytes, w, 130, 260, 236, 270);
            int actionDangoPx = CountWarmSkinPixels(actionBytes, w, 130, 260, 236, 270);
            Assert.True(normalDangoPx >= 40, $"Idle rendering should include visible paw pixels ({normalDangoPx}).");
            Assert.Equal(0, actionDangoPx);

            Assert.True(normalBytes.AsSpan().SequenceEqual(fallbackBytes));

            var crossfadeFrame = normalFrame with
            {
                PrimaryPose = actionPose with { ExternalActionBlend = 0.5f }
            };
            renderer.RenderFrame(crossfadeFrame, 0f, w, h, 1f, 1f, false, true, out var midSpan, out _, out _);
            byte[] midBytes = midSpan.ToArray();
            int overlapOpaqueCount = 0;
            for (int y = 120; y < 210; y++)
            for (int x = 165; x < 245; x++)
            {
                int idx = (y * w + x) * 4;
                if (normalBytes[idx + 3] == 255 && actionBytes[idx + 3] == 255)
                {
                    Assert.True(midBytes[idx + 3] >= 252,
                        $"An overlapping pixel at ({x},{y}) became translucent at the transition midpoint: alpha={midBytes[idx + 3]}.");
                    overlapOpaqueCount++;
                }
            }
            Assert.True(overlapOpaqueCount >= 200, $"Expected enough opaque overlapping pixels to verify linear blending ({overlapOpaqueCount}).");
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ExternalOnlyPool_NeverFallsBackToLegacyStaticActions_PlaysFullDuration_AndRapidClickSwitchesCleanly()
    {
        var day = new DateTime(2026, 12, 4, 15, 0, 0);
        var night = new DateTime(2026, 12, 4, 23, 30, 0);
        var keyPulse = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 80, true, [29]);

        var ctrlEmpty = new CharacterController(PetCharacterId.Whale, new Random(5)) { IsPrimaryTyper = true };
        Assert.False(ctrlEmpty.TriggerRandomIdleActionDemo());
        Assert.Equal(CharacterActivity.Idle, ctrlEmpty.Activity);
        Assert.Equal(IdleActionKind.None, ctrlEmpty.CurrentIdleAction);
        Assert.Null(ctrlEmpty.CurrentExternalActionId);
        var afterLongDay = ctrlEmpty.Update(1300f, day, 23, 6, 1_300_000);
        Assert.Equal(CharacterActivity.Idle, afterLongDay.Activity);
        Assert.Equal(IdleActionKind.None, afterLongDay.IdleAction);
        var afterLongNight = ctrlEmpty.Update(300f, night, 23, 6, 300_000);
        Assert.Equal(CharacterActivity.Idle, afterLongNight.Activity);
        Assert.Equal(IdleActionKind.None, afterLongNight.IdleAction);

        var ctrlBroken = new CharacterController(PetCharacterId.Whale, new Random(9)) { IsPrimaryTyper = true };
        int resolveCalls = 0;
        ctrlBroken.SetExternalActionPool(["broken_clip"], _ => { resolveCalls++; return null; });
        Assert.False(ctrlBroken.TriggerExternalActionDemo("broken_clip"));
        Assert.Equal(1, resolveCalls);
        Assert.Null(ctrlBroken.CurrentExternalActionId);
        Assert.Equal(CharacterActivity.Idle, ctrlBroken.Activity);
        Assert.Equal(IdleActionKind.None, ctrlBroken.CurrentIdleAction);

        var ctrlPreview = new CharacterController(PetCharacterId.Whale, new Random(11)) { IsPrimaryTyper = true };
        ctrlPreview.SetExternalActionPool(["long_10s", "tiny_2frames"], id => id == "long_10s" ? 10.0f : 0.125f);

        Assert.True(ctrlPreview.TriggerExternalActionDemo("long_10s"));
        var at92s = ctrlPreview.Update(9.2f, day, 23, 6, 0);
        Assert.Equal(CharacterActivity.IdleAction, at92s.Activity);
        Assert.Equal("long_10s", at92s.ExternalActionId);
        Assert.Equal(1.0f, at92s.ExternalActionBlend, 3);
        var at101s = ctrlPreview.Update(0.9f, day.AddSeconds(10), 23, 6, 0);
        Assert.Equal(CharacterActivity.Idle, at101s.Activity);
        Assert.Null(at101s.ExternalActionId);
        Assert.InRange(ctrlPreview.NextRandomActionCooldownSeconds,
            CharacterController.RandomActionMinIntervalSec,
            CharacterController.RandomActionMaxIntervalSec);

        Assert.True(ctrlPreview.TriggerExternalActionDemo("tiny_2frames"));
        var tinyMid = ctrlPreview.Update(0.06f, day.AddSeconds(11), 23, 6, 0);
        Assert.Equal(CharacterActivity.IdleAction, tinyMid.Activity);
        Assert.Equal("tiny_2frames", tinyMid.ExternalActionId);
        Assert.Equal(1.0f, tinyMid.ExternalActionBlend, 3);
        var tinyEnd = ctrlPreview.Update(0.07f, day.AddSeconds(11).AddMilliseconds(130), 23, 6, 0);
        Assert.Equal(CharacterActivity.Idle, tinyEnd.Activity);
        Assert.Null(tinyEnd.ExternalActionId);

        Assert.True(ctrlPreview.TriggerExternalActionDemo("long_10s"));
        ctrlPreview.Update(0.50f, day.AddSeconds(13), 23, 6, 0);
        ctrlPreview.ApplyInput(keyPulse, day.AddSeconds(14));
        var fade1 = ctrlPreview.Update(0.10f, day.AddSeconds(14), 23, 6, 0);
        Assert.InRange(fade1.ExternalActionBlend, 0.45f, 0.65f);
        var fade2 = ctrlPreview.Update(0.10f, day.AddSeconds(14), 23, 6, 0);
        Assert.InRange(fade2.ExternalActionBlend, 0.01f, 0.20f);
        var fade3 = ctrlPreview.Update(0.10f, day.AddSeconds(14), 23, 6, 0);
        Assert.Equal(0f, fade3.ExternalActionBlend, 4);
        Assert.Null(fade3.ExternalActionId);

        var cfg = new AppConfig { ActiveCharacter = PetCharacterId.Astra };
        var director = new StageDirector(cfg, new Random(77));
        director.SyncExternalActionPool(PetCharacterId.Astra, ["sip_tea", "heart_pose", "eat_snack"], _ => 6.0f);
        for (int i = 0; i < 25; i++) director.Step(0.05f, default, day, 0, false);

        var tapHead = new HitInteractionEvent(HitInteractionKind.Click, HitZoneType.PetHead, PetCharacterId.Astra, 180, 120, 0, 0, 180, 120);
        var tapBody = new HitInteractionEvent(HitInteractionKind.Click, HitZoneType.DragBody, PetCharacterId.Astra, 185, 160, 0, 0, 185, 160);

        director.HandleInteraction(tapHead, day);
        var afterSingle = director.Step(0.016f, default, day, 0, false);
        Assert.Null(afterSingle.PrimaryPose.ExternalActionId);
        Assert.Equal(1, afterSingle.AffectionBurstCount);

        director.HandleInteraction(tapBody, day.AddMilliseconds(220));
        var afterRapid1 = director.Step(0.05f, default, day.AddMilliseconds(240), 0, false);
        Assert.Equal(CharacterActivity.IdleAction, afterRapid1.PrimaryPose.Activity);
        Assert.NotNull(afterRapid1.PrimaryPose.ExternalActionId);
        Assert.Equal(1, afterRapid1.AffectionBurstCount);
        string played1 = afterRapid1.PrimaryPose.ExternalActionId!;
        Assert.InRange(director.GetController(PetCharacterId.Astra).NextRandomActionCooldownSeconds,
            CharacterController.RandomActionMinIntervalSec,
            CharacterController.RandomActionMaxIntervalSec);

        director.HandleInteraction(tapHead with { Kind = HitInteractionKind.DoubleClick }, day.AddSeconds(1));
        var afterRapid2 = director.Step(0.05f, default, day.AddSeconds(1.05), 0, false);
        Assert.Equal(CharacterActivity.IdleAction, afterRapid2.PrimaryPose.Activity);
        Assert.NotNull(afterRapid2.PrimaryPose.ExternalActionId);
        Assert.NotEqual(played1, afterRapid2.PrimaryPose.ExternalActionId);

        director.HandleInteraction(tapHead, day.AddSeconds(3));
        director.HandleInteraction(tapHead with { Kind = HitInteractionKind.DragStarted }, day.AddSeconds(3.1));
        director.HandleInteraction(tapHead with { Kind = HitInteractionKind.DragEnded }, day.AddSeconds(3.2));
        director.HandleInteraction(tapHead, day.AddSeconds(3.3));
        var afterDragClick = director.Step(0.05f, default, day.AddSeconds(3.35), 0, false);
        Assert.Null(afterDragClick.PrimaryPose.ExternalActionId);
    }

    [Fact]
    public void SettingsForm_UsesModernControls_ChineseActionNames_AndRemovesLegacyStaticButtons() => OnSta(() =>
    {
        var config = new AppConfig { ActiveCharacter = PetCharacterId.Astra };
        var companion = new CompanionService(config);
        var entries = new ActionClipEntry[]
        {
            new(PetCharacterId.Astra, "heart_pose", ActionClipLibrary.ResolveDisplayName("heart_pose"), "heart_pose.webp", ActionClipSourceKind.AnimatedWebp),
            new(PetCharacterId.Astra, "sip_tea", ActionClipLibrary.ResolveDisplayName("sip_tea"), "sip_tea.webp", ActionClipSourceKind.AnimatedWebp),
            new(PetCharacterId.Astra, "custom_star", ActionClipLibrary.ResolveDisplayName("custom_star"), "custom_star.webp", ActionClipSourceKind.AnimatedWebp)
        };
        string? playedId = null;
        int randomCalls = 0;
        var callbacks = new PetSettingsCallbacks
        {
            LaunchOtherCharacter = () => { },
            SetScale = s => config.Scale = s,
            SetAlwaysOnTop = v => config.AlwaysOnTop = v,
            SetShowKeycapLabels = v => config.ShowKeycapLabels = v,
            SetReducedMotion = v => config.ReducedMotion = v,
            TogglePomodoro = companion.TogglePomodoro,
            ResetPomodoro = companion.ResetPomodoro,
            ToggleWaterReminder = v => config.WaterReminderEnabled = v,
            TriggerRandomIdleActionDemo = () => randomCalls++,
            GetActionCatalog = () => entries,
            TriggerExternalActionDemo = id => playedId = id
        };

        using var form = new PetSettingsForm(config, companion, callbacks);
        form.Show();

        Assert.Empty(FindControls<CheckBox>(form));
        Assert.Equal(4, FindControls<PetSettingsForm.ModernToggleSwitch>(form).Count());
        Assert.Single(FindControls<PetSettingsForm.SegmentedScaleBar>(form));
        var allButtons = FindControls<Button>(form).ToArray();
        Assert.DoesNotContain(allButtons, b => b.Text.Contains("Chair spin") || b.Text.Contains("Nap") || b.Text.Contains("Bubble tea"));

        var badge = form.ActionCountBadge;
        Assert.Equal("3 loaded", badge.Text);
        Assert.Equal("Current 100%", form.ScaleValueBadge.Text);

        var combo = FindControls<ComboBox>(form).Single();
        Assert.True(combo.Enabled);
        Assert.Equal(3, combo.Items.Count);
        Assert.Equal("Heart pose and wink", combo.Items[0]?.ToString());
        Assert.Equal("Sip bubble tea", combo.Items[1]?.ToString());
        Assert.Equal("custom_star", combo.Items[2]?.ToString());
        combo.SelectedIndex = 1;

        var playBtn = allButtons.Single(b => b.Text == "Play selected");
        Assert.True(playBtn.Enabled);
        playBtn.PerformClick();
        Assert.Equal("sip_tea", playedId);

        var randomBtn = allButtons.Single(b => b.Text == "Play a random action");
        randomBtn.PerformClick();
        Assert.Equal(1, randomCalls);

        Assert.Contains(FindControls<Label>(form), l => l.Text.Contains("Double-click for a new action") && l.Text.Contains("every 2 minutes"));

        form.ScaleSegmentedBar.SelectIndex(3);
        Assert.Equal(1.2f, config.Scale, 3);
        Assert.Equal("Current 120%", form.ScaleValueBadge.Text);
        form.ReducedMotionToggle.Toggle();
        Assert.True(config.ReducedMotion);

        config.Scale = 1.38f;
        form.RefreshState();
        Assert.Equal(-1, form.ScaleSegmentedBar.SelectedIndex);
        Assert.Equal(1.38f, form.ScaleSegmentedBar.SelectedScale, 3);
        Assert.Equal("Current 138%", form.ScaleValueBadge.Text);

        config.Scale = 1.5f;
        form.RefreshState();
        Assert.Equal(-1, form.ScaleSegmentedBar.SelectedIndex);
        Assert.Equal(1.5f, form.ScaleSegmentedBar.SelectedScale, 3);
        Assert.Equal("Current 150%", form.ScaleValueBadge.Text);

        entries = [];
        form.RefreshState();
        Assert.Equal("0 loaded", badge.Text);
        Assert.False(combo.Enabled);
        Assert.False(playBtn.Enabled);
    });

    [Fact]
    public void RandomPool_RetriesLastValidClipWhenOtherCandidatesAreBroken()
    {
        var ctrl = new CharacterController(PetCharacterId.Whale, new Random(17));
        ctrl.SetExternalActionPool(
            ["good_clip", "broken_clip"],
            id => id == "good_clip" ? 4.0f : null);

        Assert.True(ctrl.TriggerRandomIdleActionDemo());
        Assert.Equal("good_clip", ctrl.CurrentExternalActionId);

        Assert.True(ctrl.TriggerRandomIdleActionDemo());
        Assert.Equal("good_clip", ctrl.CurrentExternalActionId);

        Assert.True(ctrl.OnRapidClickRandomAction(HitZoneType.DragBody));
        Assert.Equal("good_clip", ctrl.CurrentExternalActionId);
    }

    [Fact]
    public void PlayableWebpCatalog_ExcludesGifPngSequenceAndSingleFrameStaticWebp()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"starwhale-webp-only-{Guid.NewGuid():N}");
        try
        {
            string actionsDir = Path.Combine(tempRoot, "whale", "actions");
            Directory.CreateDirectory(actionsDir);

            byte[] animWebp = BuildTestAnimatedWebp(
            [
                (new SKColor(240, 80, 90, 255), 80),
                (new SKColor(80, 200, 120, 255), 80)
            ]);
            File.WriteAllBytes(Path.Combine(actionsDir, "sip_tea.webp"), animWebp);

            using (var bmp = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul)))
            using (var canvas = new SKCanvas(bmp))
            {
                canvas.Clear(new SKColor(100, 160, 240, 255));
                using var img = SKImage.FromBitmap(bmp);
                using var encoded = img.Encode(SKEncodedImageFormat.Webp, 85);
                File.WriteAllBytes(Path.Combine(actionsDir, "static_only.webp"), encoded.ToArray());
            }

            byte[] twoFrameGif =
            [
                0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x02, 0x00, 0x02, 0x00, 0x80, 0x00, 0x00,
                0xFF, 0x00, 0x00, 0x00, 0x00, 0xFF,
                0x21, 0xF9, 0x04, 0x00, 0x08, 0x00, 0x00, 0x00,
                0x2C, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x02, 0x00, 0x00, 0x02, 0x02, 0x44, 0x01, 0x00,
                0x21, 0xF9, 0x04, 0x00, 0x08, 0x00, 0x00, 0x00,
                0x2C, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x02, 0x00, 0x00, 0x02, 0x02, 0x4C, 0x01, 0x00,
                0x3B
            ];
            File.WriteAllBytes(Path.Combine(actionsDir, "legacy_gif.gif"), twoFrameGif);
            File.WriteAllBytes(Path.Combine(actionsDir, "disguised_gif.webp"), twoFrameGif);
            string seqDir = Path.Combine(actionsDir, "legacy_seq");
            Directory.CreateDirectory(seqDir);
            SaveSolidCirclePng(Path.Combine(seqDir, "frame_001.png"), new SKColor(255, 180, 40, 255));
            SaveSolidCirclePng(Path.Combine(seqDir, "frame_002.png"), new SKColor(180, 90, 255, 255));

            using var assets = new AssetManager();
            assets.LoadFromDirectory(tempRoot);

            var playableCatalog = assets.GetPlayableActionCatalog(PetCharacterId.Whale);
            var randomIds = assets.GetExternalActionIds(PetCharacterId.Whale);
            Assert.Single(playableCatalog);
            Assert.Equal("sip_tea", playableCatalog[0].ActionId);
            Assert.Equal(ActionClipSourceKind.AnimatedWebp, playableCatalog[0].SourceKind);
            Assert.Equal(["sip_tea"], randomIds);

            Assert.NotNull(assets.GetOrLoadActionClip(PetCharacterId.Whale, "sip_tea"));
            Assert.Null(assets.GetOrLoadActionClip(PetCharacterId.Whale, "static_only"));
            Assert.Null(assets.GetOrLoadActionClip(PetCharacterId.Whale, "disguised_gif"));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void HitProxyWindow_ClickThenSecondPressDrag_EmitsDragOnlyAndTriggersZeroRandomActions() => OnSta(() =>
    {
        var cfg = new AppConfig { ActiveCharacter = PetCharacterId.Whale };
        var director = new StageDirector(cfg, new Random(23));
        director.SyncExternalActionPool(PetCharacterId.Whale, ["sip_tea", "heart_pose"], _ => 4.0f);

        using var proxy = new HitProxyWindow();
        proxy.CreateControl();
        proxy.SetStageBounds(new Rectangle(100, 100, 368, 348), 1.0f);
        proxy.UpdateHitRegions([new HitRegionRect("body", PetCharacterId.Whale, HitZoneType.DragBody, 120f, 80f, 160f, 160f)]);

        var events = new List<HitInteractionEvent>();
        var now = new DateTime(2026, 12, 5, 14, 0, 0);
        proxy.InteractionOccurred += evt =>
        {
            events.Add(evt);
            director.HandleInteraction(evt, now);
            now = now.AddMilliseconds(120);
        };

        var startPt = new Point(260, 240);
        proxy.BeginPress(startPt, doubleClick: false);
        proxy.FinishPress(startPt);

        proxy.BeginPress(startPt, doubleClick: true);
        proxy.MoveActivePress(new Point(startPt.X + 24, startPt.Y + 12));
        proxy.FinishPress(new Point(startPt.X + 24, startPt.Y + 12));

        Assert.Contains(events, e => e.Kind == HitInteractionKind.Click);
        Assert.Contains(events, e => e.Kind == HitInteractionKind.DragStarted);
        Assert.Contains(events, e => e.Kind == HitInteractionKind.DragEnded);
        Assert.DoesNotContain(events, e => e.Kind == HitInteractionKind.DoubleClick);

        var ctrl = director.GetController(PetCharacterId.Whale);
        Assert.NotEqual(CharacterActivity.IdleAction, ctrl.Activity);
        Assert.Null(ctrl.CurrentExternalActionId);
    });

    private static (SKColor Center, SKColor Corner) SampleCenterAndCorner(SKImage img)
    {
        using var bmp = SKBitmap.FromImage(img);
        return (bmp.GetPixel(bmp.Width / 2, bmp.Height / 2), bmp.GetPixel(1, 1));
    }

    private static int CountWarmSkinPixels(byte[] bgra, int width, int x0, int x1, int y0, int y1)
    {
        int count = 0;
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int idx = (y * width + x) * 4;
            byte b = bgra[idx], g = bgra[idx + 1], r = bgra[idx + 2], a = bgra[idx + 3];
            if (a >= 230 && r >= 242 && g >= 214 && r > b + 4) count++;
        }
        return count;
    }

    private static void SaveSolidCirclePng(string path, SKColor color)
    {
        using var bmp = CreateCircleBitmap(64, color);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    private static SKBitmap CreateCircleBitmap(int size, SKColor color)
    {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        canvas.DrawCircle(size * 0.5f, size * 0.5f, size * 0.34f, paint);
        return bmp;
    }

    private static byte[] BuildTestAnimatedWebp((SKColor Color, int DurationMs)[] frames)
    {
        const int size = 64;
        using var body = new MemoryStream();
        body.Write("WEBP"u8);

        // VP8X (10 bytes): Animation (0x02) | Alpha (0x10) = 0x12
        byte[] vp8x = new byte[10];
        vp8x[0] = 0x12;
        WriteUInt24LE(vp8x, 4, size - 1);
        WriteUInt24LE(vp8x, 7, size - 1);
        WriteChunk(body, "VP8X", vp8x);

        // ANIM (6 bytes): transparent bg + infinite loop
        WriteChunk(body, "ANIM", new byte[6]);

        foreach (var (color, durationMs) in frames)
        {
            using var bmp = CreateCircleBitmap(size, color);
            using var img = SKImage.FromBitmap(bmp);
            using var encoded = img.Encode(SKEncodedImageFormat.Webp, 100);
            byte[] singleWebp = encoded.ToArray();
            byte[] frameChunks = ExtractWebpImageChunks(singleWebp);

            byte[] anmfPayload = new byte[16 + frameChunks.Length];
            WriteUInt24LE(anmfPayload, 6, size - 1);
            WriteUInt24LE(anmfPayload, 9, size - 1);
            WriteUInt24LE(anmfPayload, 12, durationMs);
            anmfPayload[15] = 0x03; // Dispose to background (bit 0) + Do not blend / replace (bit 1)
            Buffer.BlockCopy(frameChunks, 0, anmfPayload, 16, frameChunks.Length);
            WriteChunk(body, "ANMF", anmfPayload);
        }

        byte[] riffPayload = body.ToArray();
        using var riff = new MemoryStream(8 + riffPayload.Length);
        riff.Write("RIFF"u8);
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(len, (uint)riffPayload.Length);
        riff.Write(len);
        riff.Write(riffPayload);
        return riff.ToArray();
    }

    private static byte[] ExtractWebpImageChunks(byte[] singleWebp)
    {
        using var ms = new MemoryStream();
        int offset = 12; // skip RIFF + size + WEBP
        while (offset + 8 <= singleWebp.Length)
        {
            string tag = System.Text.Encoding.ASCII.GetString(singleWebp, offset, 4);
            int chunkLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(singleWebp.AsSpan(offset + 4, 4));
            int padded = chunkLen + (chunkLen & 1);
            if (tag is "ALPH" or "VP8 " or "VP8L")
            {
                ms.Write(singleWebp, offset, Math.Min(8 + padded, singleWebp.Length - offset));
            }
            offset += 8 + padded;
        }
        return ms.ToArray();
    }

    private static void WriteChunk(Stream stream, string fourCc, byte[] payload)
    {
        stream.Write(System.Text.Encoding.ASCII.GetBytes(fourCc));
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(len, (uint)payload.Length);
        stream.Write(len);
        stream.Write(payload);
        if ((payload.Length & 1) == 1) stream.WriteByte(0);
    }

    private static void WriteUInt24LE(byte[] buf, int offset, int value)
    {
        buf[offset] = (byte)(value & 0xFF);
        buf[offset + 1] = (byte)((value >> 8) & 0xFF);
        buf[offset + 2] = (byte)((value >> 16) & 0xFF);
    }

    private static IEnumerable<T> FindControls<T>(Control root) where T : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is T matched) yield return matched;
            foreach (var nested in FindControls<T>(child)) yield return nested;
        }
    }

    private static void OnSta(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
