using System.Runtime.InteropServices;
using SkiaSharp;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Rendering;
using Xunit;

namespace StarWhaleDeskPet.Tests;

public sealed class V4RenderingTests
{
    private static readonly DateTime Daytime = new(2026, 12, 4, 14, 0, 0);

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void SpriteResolver_LoadsEveryCharacterFrameAndMatchingForeground(PetCharacterId id)
    {
        using var assets = LoadAssets();
        var idle = new CharacterController(id).Update(0.016f, Daytime, 23, 6, 0);
        var typing = idle with { Activity = CharacterActivity.Typing };
        var action = idle with { Activity = CharacterActivity.IdleAction };
        (CharacterVisualPose Pose, string Key, bool HasHands)[] cases =
        [
            (idle, "normal", true),
            (typing with { LeftHandCycle = 0.16f }, "normal", true),
            (typing with { RightHandCycle = 0.16f }, "normal", true),
            (typing with { LeftHandCycle = 0.16f, RightHandCycle = 0.16f }, "normal", true),
            (typing with { Expression = CharacterExpression.Sweat, IsSweating = true, LeftHandCycle = 0.16f }, "sweat", true),
            (typing with { Expression = CharacterExpression.Cheer, IsSweating = true }, "cheer", false),
            (typing with { Expression = CharacterExpression.Startled }, "startled", false),
            (typing with { Activity = CharacterActivity.Startled }, "startled", false),
            (typing with { Activity = CharacterActivity.Startled, LeftHandCycle = 0.16f }, "normal", true),
            (typing with { Activity = CharacterActivity.Startled, LeftHandCycle = 0.16f, RightHandCycle = 0.16f }, "normal", true),
            (action with { IdleAction = IdleActionKind.SipMilkTea }, "milk_tea", false),
            (action with { IdleAction = IdleActionKind.LookAround }, "normal", true),
            (action with { IdleAction = IdleActionKind.KnockGlass }, "cheer", false),
            (action with { IdleAction = IdleActionKind.StretchAndSway }, "cheer", false),
            (action with { IdleAction = IdleActionKind.HappyHop }, "cheer", false),
            (idle with { Activity = CharacterActivity.LongIdle }, "long_idle", false),
            (idle with { Activity = CharacterActivity.Sleep }, "sleep", false),
            (idle with { Activity = CharacterActivity.Farewell }, "farewell", false)
        ];

        var distinctSprites = new Dictionary<string, SKImage>();
        foreach (var (pose, key, hasHands) in cases)
        {
            string resolved = AssetManager.ResolveSpriteKey(pose);
            Assert.Equal(key, resolved);
            Assert.DoesNotContain(resolved, new[] { "typing_left", "typing_right", "typing_both" });
            var sprite = Assert.IsType<SKImage>(assets.GetSprite(pose));
            Assert.Equal((640, 640), (sprite.Width, sprite.Height));
            distinctSprites[key] = sprite;
            Assert.Null(assets.TryGetForegroundHandsBitmap(id, key));
            Assert.Equal(hasHands, DangoHandRenderer.UsesDangoHands(key));
        }
        Assert.Equal(distinctSprites.Count, distinctSprites.Values.Distinct().Count());
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void ForegroundHands_LeaveTheKeyBedVisible(PetCharacterId id)
    {
        using var assets = LoadAssets();
        using var renderer = new StageRenderer(assets);
        using var keyboard = new SKBitmap(new SKImageInfo(368, 348, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(keyboard);
        canvas.Clear(SKColors.Transparent);
        new DeskAndKeyboardRenderer().DrawKeyboardAndMouse(canvas, id, 368f * 0.53f, 254f, 1f, 0.5f, 0.5f, true);
        var expected = new byte[368 * 348 * 4];
        Marshal.Copy(keyboard.GetPixels(), expected, 0, expected.Length);

        var idle = new CharacterController(id).Update(0.016f, Daytime, 23, 6, 0);
        var poses = new[]
        {
            idle,
            idle with { LeftHandCycle = 0.16f },
            idle with { RightHandCycle = 0.16f },
            idle with { LeftHandCycle = 0.16f, RightHandCycle = 0.16f },
            idle with { Expression = CharacterExpression.Sweat }
        };
        foreach (var pose in poses)
        {
            var actual = Render(renderer, pose with { ScaleX = 1f, ScaleY = 1f });
            for (int y = 266; y < 314; y++)
            {
                int start = (y * 368 + 108) * 4;
                Assert.True(expected.AsSpan(start, 195 * 4).SequenceEqual(actual.AsSpan(start, 195 * 4)),
                    $"{id} {AssetManager.ResolveSpriteKey(pose)} overlaps keyboard pixels on line {y}.");
            }
        }
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void AlternatingKeysAt20Ms_ShowBothIndividualStrikeFrames(PetCharacterId id)
    {
        var controller = new CharacterController(id) { IsPrimaryTyper = true };
        var left = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 100, true, [29]);
        var right = left with { LeftKeyPulses = 0, RightKeyPulses = 1, PressedKeyIndices = [36] };
        int leftContacts = 0;
        int rightContacts = 0;
        for (int i = 0; i < 48; i++)
        {
            controller.ApplyInput(i % 2 == 0 ? left : right, Daytime);
            var pose = controller.Update(0.02f, Daytime, 23, 6, 0);
            Assert.Equal("normal", AssetManager.ResolveSpriteKey(pose));
            if (MathF.Abs(pose.LeftHandCycle - CharacterController.HandContactCycle) < 0.0001f) leftContacts++;
            if (MathF.Abs(pose.RightHandCycle - CharacterController.HandContactCycle) < 0.0001f) rightContacts++;
        }
        Assert.True(leftContacts > 1);
        Assert.True(rightContacts > 1);
    }

    [Fact]
    public void ExternalSipTea_PlaysWithoutLegacyStaticFallback_AndRandomPoolDoesNotRepeat()
    {
        var controller = new CharacterController(PetCharacterId.Astra, new Random(42)) { IsPrimaryTyper = true };
        controller.SetExternalActionPool(["sip_tea", "heart_pose", "eat_snack", "shy_cover"], _ => 5.2f);
        controller.Say("Previous bubble");
        Assert.True(controller.TriggerExternalActionDemo("sip_tea"));
        var demo = controller.Update(5.19f, Daytime, 23, 6, 125_000);
        Assert.Equal(CharacterActivity.IdleAction, demo.Activity);
        Assert.Equal("sip_tea", demo.ExternalActionId);
        Assert.Equal(IdleActionKind.None, demo.IdleAction);
        Assert.Null(demo.Bubble);
        controller.Say("Water and eye break");
        Assert.Equal("Water and eye break", controller.Update(0.005f, Daytime, 23, 6, 125_000).Bubble?.Text);
        Assert.Equal(CharacterActivity.Idle, controller.Update(0.02f, Daytime, 23, 6, 125_000).Activity);

        var actions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 50; i++)
        {
            var previous = controller.CurrentExternalActionId;
            Assert.True(controller.TriggerRandomIdleActionDemo());
            Assert.NotEqual(previous, controller.CurrentExternalActionId);
            actions.Add(controller.CurrentExternalActionId!);
        }
        Assert.Contains("sip_tea", actions);
        Assert.Equal(4, actions.Count);

        var automatic = Enumerable.Range(0, 20)
            .Select(seed =>
            {
                var c = new CharacterController(PetCharacterId.Whale, new Random(seed)) { IsPrimaryTyper = true };
                c.SetExternalActionPool(["sip_tea", "heart_pose"], _ => 5.0f);
                c.Update(126f, Daytime, 23, 6, 0);
                return c.Update(0.05f, Daytime, 23, 6, 3_000);
            });
        Assert.Contains(automatic, pose => pose.ExternalActionId == "sip_tea" && pose.IdleAction == IdleActionKind.None);
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void TailMesh_AnimatesTailInIdleTypingAndSleep_AndLocksPixelsInReducedMotion(PetCharacterId id)
    {
        using var assets = LoadAssets();
        using var renderer = new StageRenderer(assets);
        var controller = new CharacterController(id, new Random(20261205)) { IsPrimaryTyper = true };
        var idle = controller.Update(0.05f, Daytime, 23, 6, 0);
        Assert.InRange(idle.TailWagAmplitude, 0.25f, 1.25f);
        Assert.True(idle.TailWagPhase > 0f);
        float idlePhaseStep = idle.TailWagPhase;

        var input = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 10, true, [29]);
        CharacterVisualPose typing = idle;
        float typingPhaseDelta = 0f;
        for (int i = 0; i < 6; i++)
        {
            controller.ApplyInput(input, Daytime);
            var next = controller.Update(0.05f, Daytime, 23, 6, 0);
            typingPhaseDelta = (next.TailWagPhase - typing.TailWagPhase + MathF.Tau) % MathF.Tau;
            typing = next;
        }
        Assert.True(typing.TailWagAmplitude > idle.TailWagAmplitude,
            $"{id} typing should have greater tail amplitude:typing={typing.TailWagAmplitude:F3}, idle={idle.TailWagAmplitude:F3}");
        Assert.True(typingPhaseDelta > idlePhaseStep,
            $"{id} typing should have faster tail motion:typingDelta={typingPhaseDelta:F4}, idleStep={idlePhaseStep:F4}");

        var sleep = idle with
        {
            Activity = CharacterActivity.Sleep,
            Expression = CharacterExpression.Sleep,
            IsSleeping = true,
            TailWagAmplitude = 0.35f,
            LeftEarAngleDeg = 0f,
            LeftEarBend = 0f,
            RightEarAngleDeg = 0f,
            RightEarBend = 0f,
            TailFlickImpulse = 0f
        };
        var sleepWithReminder = sleep with { Bubble = new SpeechBubbleState("Focus break reminder", 3f, 3f) };
        var sleepNoBubblePx = Render(renderer, sleepWithReminder with { Bubble = null }, reducedMotion: true);
        var sleepWithBubblePx = Render(renderer, sleepWithReminder, reducedMotion: true);
        Assert.False(sleepNoBubblePx.AsSpan().SequenceEqual(sleepWithBubblePx));

        foreach (var pose in new[] { idle, typing, sleep })
        {
            var a = Render(renderer, pose with { TailWagPhase = 0.3f });
            var b = Render(renderer, pose with { TailWagPhase = 2.6f });
            Assert.False(a.AsSpan().SequenceEqual(b));
            for (int y = 85; y < 220; y++)
            {
                int start = (y * 368 + 125) * 4;
                Assert.True(a.AsSpan(start, 100 * 4).SequenceEqual(b.AsSpan(start, 100 * 4)));
            }
            var reducedA = Render(renderer, pose with { TailWagPhase = 0.3f }, reducedMotion: true);
            var reducedB = Render(renderer, pose with { TailWagPhase = 2.6f }, reducedMotion: true);
            Assert.True(reducedA.AsSpan().SequenceEqual(reducedB));
        }

        controller.ReducedMotion = true;
        var reducedPose = controller.Update(0.05f, Daytime, 23, 6, 0);
        Assert.Equal(0f, reducedPose.TailWagAmplitude);
        Assert.Equal(0f, reducedPose.LeftEarAngleDeg);
        Assert.Equal(0f, reducedPose.RightEarAngleDeg);
        Assert.Equal(0f, reducedPose.EarTailBlend);
    }

    [Theory]
    [InlineData(PetCharacterId.Astra, 214, 156, 255)]
    [InlineData(PetCharacterId.Whale, 152, 222, 255)]
    public void SleepingZzz_UsesTheCharacterPaletteOnAllThreeSteps(PetCharacterId id, byte red, byte green, byte blue)
    {
        using var bitmap = new SKBitmap(368, 348);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        new EffectsAndBubbleRenderer().DrawSleepingZzz(canvas, id, 190f, 254f, 1f, reducedMotion: true);

        var fill = new SKColor(red, green, blue);
        Assert.Contains(fill, bitmap.Pixels);
        for (int i = 0; i < 3; i++)
        {
            int center = 274 + 17 * i;
            int baseline = 102 - 23 * i;
            Assert.Contains(Enumerable.Range(baseline - 18, 19), y =>
                Enumerable.Range(center - 7, 15).Any(x => bitmap.GetPixel(x, y) == fill));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(KeyboardLayout63.SpaceKeyIndex)]
    public void FloatingProjection_UsesCharacterThemePaletteWithoutPink_AndHonorsOpacity(int key)
    {
        using var bitmap = new SKBitmap(368, 348);
        using var canvas = new SKCanvas(bitmap);
        var desk = new DeskAndKeyboardRenderer();
        desk.OnKeyPulses([key], mouseClicked: false, reducedMotion: false);
        desk.Update(0.18f);

        canvas.Clear(SKColors.Transparent);
        desk.DrawFloatingProjections(canvas, 190f, 254f, 1f, showKeyLabels: false, stageOpacity: 1f, PetCharacterId.Whale);
        var whaleUnlabeled = bitmap.Pixels;
        Assert.Contains(whaleUnlabeled, c => c.Alpha > 140 && c.Blue > c.Red + 30 && c.Green > c.Red);
        Assert.DoesNotContain(whaleUnlabeled, c => c.Alpha > 100 && c.Red > 235 && c.Green < 200 && c.Blue > c.Green);

        canvas.Clear(SKColors.Transparent);
        desk.DrawFloatingProjections(canvas, 190f, 254f, 1f, showKeyLabels: true, stageOpacity: 1f, PetCharacterId.Whale);
        Assert.False(whaleUnlabeled.AsSpan().SequenceEqual(bitmap.Pixels));

        canvas.Clear(SKColors.Transparent);
        desk.DrawFloatingProjections(canvas, 190f, 254f, 1f, showKeyLabels: false, stageOpacity: 1f, PetCharacterId.Astra);
        var astraUnlabeled = bitmap.Pixels;
        Assert.False(whaleUnlabeled.AsSpan().SequenceEqual(astraUnlabeled));
        Assert.Contains(astraUnlabeled, c => c.Alpha > 140 && c.Blue > c.Green + 20 && c.Red > 170);
        Assert.Contains(astraUnlabeled, c => c.Alpha > 80 && c.Red > 220 && c.Green > 180 && c.Green > c.Blue);
        Assert.DoesNotContain(astraUnlabeled, c => c.Alpha > 100 && c.Red > 235 && c.Green < 190 && c.Blue > c.Green);

        canvas.Clear(SKColors.Transparent);
        desk.DrawFloatingProjections(canvas, 190f, 254f, 1f, showKeyLabels: true, stageOpacity: 0f, PetCharacterId.Astra);
        Assert.DoesNotContain(bitmap.Pixels, c => c.Alpha != 0);
    }

    [Fact]
    public void StageDirector_PreservesSameFrameReminderBubble_WhenEnteringExternalAction()
    {
        var cfg = new AppConfig
        {
            ActiveCharacter = PetCharacterId.Astra,
            PomodoroEnabled = true,
            PomodoroWorkMinutes = 1,
            PomodoroBreakMinutes = 1
        };
        var director = new StageDirector(cfg, new Random(19));
        director.SyncExternalActionPool(PetCharacterId.Astra, ["sip_tea"], _ => 5.0f);
        var night = new DateTime(2026, 12, 4, 23, 30, 0);
        var empty = new FrameInputSummary(0, 0, 0, 0, false, 0.5f, 0.5f, 0, 0, false);

        for (int i = 0; i < 30; i++) director.Step(0.05f, empty, night, 0, false);

        director.QueueExternalActionDemo("sip_tea");
        director.Step(58.45f, empty, night, 0, false);
        var sameFrameActionAndPomodoro = director.Step(0.10f, empty, night, 65_000, false);
        Assert.Equal(CharacterActivity.IdleAction, sameFrameActionAndPomodoro.PrimaryPose.Activity);
        Assert.Equal("sip_tea", sameFrameActionAndPomodoro.PrimaryPose.ExternalActionId);
        Assert.NotNull(sameFrameActionAndPomodoro.PrimaryPose.Bubble);
    }

    private static AssetManager LoadAssets()
    {
        var assets = new AssetManager();
        assets.LoadFromDirectory(Path.Combine(AppContext.BaseDirectory, "Assets"));
        return assets;
    }

    private static byte[] Render(StageRenderer renderer, CharacterVisualPose pose, bool reducedMotion = false)
    {
        var frame = new StageFrameState(StageMode.Single, pose.CharacterId, pose, default, false, false, 0, 0, 0, 0, false);
        renderer.RenderFrame(frame, 0f, 368f, 348f, 1f, 1f, true, reducedMotion, out var pixels, out _, out _);
        return pixels.ToArray();
    }
}
