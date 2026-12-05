using SkiaSharp;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Rendering;
using Xunit;

namespace StarWhaleDeskPet.Tests;

public sealed class EarTailAnimationTests
{
    private const float StageWidth = 368f;
    private const float StageHeight = 348f;
    private static readonly DateTime Daytime = new(2026, 12, 5, 15, 30, 0);
    private static readonly string AssetsRoot = Path.Combine(AppContext.BaseDirectory, "Assets");

    [Theory]
    [InlineData(PetCharacterId.Whale, "normal")]
    [InlineData(PetCharacterId.Whale, "typing_left")]
    [InlineData(PetCharacterId.Whale, "typing_right")]
    [InlineData(PetCharacterId.Whale, "sweat")]
    [InlineData(PetCharacterId.Whale, "startled")]
    [InlineData(PetCharacterId.Whale, "cheer")]
    [InlineData(PetCharacterId.Whale, "sleep")]
    [InlineData(PetCharacterId.Whale, "long_idle")]
    [InlineData(PetCharacterId.Astra, "normal")]
    [InlineData(PetCharacterId.Astra, "typing_left")]
    [InlineData(PetCharacterId.Astra, "typing_right")]
    [InlineData(PetCharacterId.Astra, "typing_both")]
    [InlineData(PetCharacterId.Astra, "sweat")]
    [InlineData(PetCharacterId.Astra, "startled")]
    [InlineData(PetCharacterId.Astra, "cheer")]
    [InlineData(PetCharacterId.Astra, "sleep")]
    [InlineData(PetCharacterId.Astra, "long_idle")]
    public void CompiledRig_HasZeroRegionOverlap_AndZeroTriangleBleedIntoFaceAndEyes(PetCharacterId id, string spriteKey)
    {
        var compiled = Assert.IsType<EarTailSoftMesh.CompiledRig>(EarTailSoftMesh.GetCompiledRig(id, spriteKey));
        Assert.Equal(0, compiled.OverlapCount);

        if (EyeGazeMesh.GetEyes(id, spriteKey) is { } eyes)
        {
            var leftEyeRect = new SKRect(
                eyes.Left.X - eyes.Left.Rx - 6f, eyes.Left.Y - eyes.Left.Ry - 6f,
                eyes.Left.X + eyes.Left.Rx + 6f, eyes.Left.Y + eyes.Left.Ry + 6f);
            var rightEyeRect = new SKRect(
                eyes.Right.X - eyes.Right.Rx - 6f, eyes.Right.Y - eyes.Right.Ry - 6f,
                eyes.Right.X + eyes.Right.Rx + 6f, eyes.Right.Y + eyes.Right.Ry + 6f);

            Assert.False(compiled.HasAnyDeformingTriangleIntersecting(leftEyeRect),
                $"{id}/{spriteKey} soft mesh overlaps the left eye region.");
            Assert.False(compiled.HasAnyDeformingTriangleIntersecting(rightEyeRect),
                $"{id}/{spriteKey} soft mesh overlaps the right eye region.");
        }

        SKRect faceLock = id == PetCharacterId.Whale
            ? new SKRect(138f, 278f, 362f, 435f)
            : new SKRect(184f, 238f, 418f, 430f);
        Assert.False(compiled.HasAnyDeformingTriangleIntersecting(faceLock),
            $"{id}/{spriteKey} soft mesh overlaps the protected face region.");

        if (id == PetCharacterId.Whale && spriteKey != "sleep")
        {
            var topHatLock = new SKRect(240f, 52f, 396f, 224f);
            Assert.False(compiled.HasAnyDeformingTriangleIntersecting(topHatLock),
                $"{id}/{spriteKey} soft mesh overlaps the protected hat region.");
        }

        if (id == PetCharacterId.Astra && spriteKey != "sleep")
        {
            var ahogeLock = new SKRect(256f, 36f, 352f, 118f);
            Assert.False(compiled.HasAnyDeformingTriangleIntersecting(ahogeLock),
                $"{id}/{spriteKey} soft mesh overlaps the protected forelock.");
        }
    }

    [Theory]
    [InlineData(PetCharacterId.Whale, "normal")]
    [InlineData(PetCharacterId.Whale, "typing_left")]
    [InlineData(PetCharacterId.Whale, "typing_right")]
    [InlineData(PetCharacterId.Whale, "sweat")]
    [InlineData(PetCharacterId.Whale, "startled")]
    [InlineData(PetCharacterId.Whale, "cheer")]
    [InlineData(PetCharacterId.Whale, "sleep")]
    [InlineData(PetCharacterId.Whale, "long_idle")]
    [InlineData(PetCharacterId.Astra, "normal")]
    [InlineData(PetCharacterId.Astra, "typing_left")]
    [InlineData(PetCharacterId.Astra, "typing_right")]
    [InlineData(PetCharacterId.Astra, "typing_both")]
    [InlineData(PetCharacterId.Astra, "sweat")]
    [InlineData(PetCharacterId.Astra, "startled")]
    [InlineData(PetCharacterId.Astra, "cheer")]
    [InlineData(PetCharacterId.Astra, "sleep")]
    [InlineData(PetCharacterId.Astra, "long_idle")]
    public void AllCompiledRigs_MaintainStrictlyPositiveTriangleArea_AcrossExtremeAndProbePoses(PetCharacterId id, string spriteKey)
    {
        using var mesh = new EarTailSoftMesh();
        var neutral = BuildNeutralPose(id);

        var probe = neutral with { TailWagPhase = 0.05f, TailWagAmplitude = 0.90f, TailFlickImpulse = 0f };
        float probeMin = mesh.ComputeMinSignedDoubleArea(id, spriteKey, probe);
        Assert.True(probeMin > 10f, $"{id}/{spriteKey} a regular tail pose inverted or pinched a triangle:minArea2={probeMin:F2}");

        for (int step = 0; step < 16; step++)
        {
            float phase = step * MathF.Tau / 16f;
            var extremePos = neutral with
            {
                LeftEarAngleDeg = 12f,
                LeftEarBend = 1.1f,
                RightEarAngleDeg = -12f,
                RightEarBend = -1.1f,
                TailWagPhase = phase,
                TailWagAmplitude = 1.40f,
                TailFlickImpulse = 1.25f
            };
            var extremeNeg = neutral with
            {
                LeftEarAngleDeg = -12f,
                LeftEarBend = -1.1f,
                RightEarAngleDeg = 12f,
                RightEarBend = 1.1f,
                TailWagPhase = phase,
                TailWagAmplitude = 1.40f,
                TailFlickImpulse = -1.25f
            };

            float minPos = mesh.ComputeMinSignedDoubleArea(id, spriteKey, extremePos);
            float minNeg = mesh.ComputeMinSignedDoubleArea(id, spriteKey, extremeNeg);
            Assert.True(minPos > 5f, $"{id}/{spriteKey} phase {phase:F2} inverted the mesh at the positive extreme: minArea2={minPos:F2}");
            Assert.True(minNeg > 5f, $"{id}/{spriteKey} phase {phase:F2} inverted the mesh at the negative extreme: minArea2={minNeg:F2}");
        }
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void SoftMesh_MovesLeftEarRightEarAndTailIndependently_LocksFaceAndEyes_AndNeverClipsCanvasEdge(PetCharacterId id)
    {
        using var assets = LoadAssets();
        using var renderer = new StageRenderer(assets);

        var neutralPose = BuildNeutralPose(id);
        byte[] baseline = Render(renderer, neutralPose);

        var leftExtremePose = neutralPose with { LeftEarAngleDeg = -9.5f, LeftEarBend = -0.65f };
        var rightExtremePose = neutralPose with { RightEarAngleDeg = -9.5f, RightEarBend = -0.65f };
        var tailPosPose = neutralPose with { TailWagPhase = 1.45f, TailWagAmplitude = 1.18f, TailFlickImpulse = 0.65f };
        var tailNegPose = neutralPose with { TailWagPhase = 4.55f, TailWagAmplitude = 1.18f, TailFlickImpulse = -0.65f };

        byte[] leftPx = Render(renderer, leftExtremePose);
        byte[] rightPx = Render(renderer, rightExtremePose);
        byte[] tailPosPx = Render(renderer, tailPosPose);
        byte[] tailNegPx = Render(renderer, tailNegPose);

        Assert.True(CountDiffPixels(baseline, leftPx, minChannelDelta: 12) > 40, $"{id} too few pixels changed in the left ear.");
        Assert.True(CountDiffPixels(baseline, rightPx, minChannelDelta: 12) > 40, $"{id} too few pixels changed in the right ear.");
        Assert.True(CountDiffPixels(baseline, tailPosPx, minChannelDelta: 12) > 80, $"{id} too few pixels changed during positive tail motion.");
        Assert.True(CountDiffPixels(tailPosPx, tailNegPx, minChannelDelta: 12) > 100, $"{id} too little difference between opposite tail phases.");

        var leftDiffBounds = ComputeDiffBounds(baseline, leftPx, minChannelDelta: 12);
        var rightDiffBounds = ComputeDiffBounds(baseline, rightPx, minChannelDelta: 12);
        var tailDiffBounds = ComputeDiffBounds(tailPosPx, tailNegPx, minChannelDelta: 1);

        Assert.True(leftDiffBounds.Right < 182, $"{id} left ear moved into the right half:right={leftDiffBounds.Right}");
        Assert.True(rightDiffBounds.Left > 215, $"{id} right ear moved into the left half:left={rightDiffBounds.Left}");
        Assert.True(tailDiffBounds.Left > 240, $"{id} tail motion reached across the torso:left={tailDiffBounds.Left}");

        SKRect faceDipLock = id == PetCharacterId.Whale
            ? new SKRect(142f, 138f, 218f, 200f)
            : new SKRect(156f, 136f, 240f, 198f);

        Assert.Equal(0, CountDiffPixelsInRect(leftPx, rightPx, faceDipLock, minChannelDelta: 1));
        Assert.Equal(0, CountDiffPixelsInRect(tailPosPx, tailNegPx, faceDipLock, minChannelDelta: 1));
        Assert.Equal(0, CountDiffPixelsInRect(leftPx, tailPosPx, faceDipLock, minChannelDelta: 1));

        foreach (byte[] candidate in new[] { leftPx, rightPx, tailPosPx, tailNegPx })
        {
            Assert.Equal(0, CountDiffPixelsInRect(baseline, candidate, faceDipLock, minChannelDelta: 4));
            AssertBorderTransparent(candidate);
        }
    }

    [Fact]
    public void AstraCheer_WithoutVisibleTail_DoesNotDeformHairWhenTailParametersChange()
    {
        using var assets = LoadAssets();
        using var renderer = new StageRenderer(assets);

        var cheerNeutral = BuildNeutralPose(PetCharacterId.Astra) with { Expression = CharacterExpression.Cheer };
        byte[] baseline = Render(renderer, cheerNeutral);
        byte[] withTailOnly = Render(renderer, cheerNeutral with
        {
            TailWagPhase = 1.5f,
            TailWagAmplitude = 1.2f,
            TailFlickImpulse = 0.8f
        });

        Assert.True(baseline.AsSpan().SequenceEqual(withTailOnly));

        byte[] withEars = Render(renderer, cheerNeutral with { LeftEarAngleDeg = -8.5f, RightEarAngleDeg = 7.5f });
        Assert.True(CountDiffPixels(baseline, withEars) > 60);
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void EarRhythm_TriggersIrregularTwitchesIn3p5To8p5s_AndSupportsAllPatternsWithSpringRebound(PetCharacterId id)
    {
        for (int seed = 1; seed <= 25; seed++)
        {
            var probe = new CharacterController(id, new Random(seed));
            Assert.InRange(
                probe.EarTailAnimator.NextEarTwitchCooldownSec,
                OrganicEarTailAnimator.EarTwitchMinIntervalSec,
                OrganicEarTailAnimator.EarTwitchMaxIntervalSec);
        }

        var controller = new CharacterController(id, new Random(42)) { IsPrimaryTyper = true };
        var seenPatterns = new HashSet<EarTwitchPattern>();
        float maxAsymmetryDeg = 0f;

        for (int i = 0; i < 90 * 30; i++)
        {
            var pose = controller.Update(1f / 30f, Daytime, 23, 6, 0);
            var pattern = controller.EarTailAnimator.ActiveEarPattern;
            if (pattern != EarTwitchPattern.None)
            {
                seenPatterns.Add(pattern);
            }
            maxAsymmetryDeg = MathF.Max(maxAsymmetryDeg, MathF.Abs(pose.LeftEarAngleDeg - pose.RightEarAngleDeg));
        }

        Assert.True(seenPatterns.Count >= 3, $"{id} too few ear motion patterns in 90 seconds:{string.Join(",", seenPatterns)}");
        Assert.True(maxAsymmetryDeg > 2.2f, $"{id} ears did not exhibit independent staggered motion:maxDiff={maxAsymmetryDeg:F2}°");

        controller.OnJellyPoke(HitZoneType.PetHead, 0.2f);
        Assert.Equal(EarTwitchPattern.HappyFlutter, controller.EarTailAnimator.ActiveEarPattern);
        float peakHappyDeg = 0f;
        for (int i = 0; i < 20; i++)
        {
            var pose = controller.Update(0.025f, Daytime, 23, 6, 0);
            peakHappyDeg = MathF.Max(peakHappyDeg, MathF.Max(MathF.Abs(pose.LeftEarAngleDeg), MathF.Abs(pose.RightEarAngleDeg)));
        }
        Assert.True(peakHappyDeg > 3.5f, $"{id} interaction ear flutter had too little amplitude:{peakHappyDeg:F2}°");
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void TailRhythm_AlternatesGentleWagRestPauseAndPlayfulFlick_NotConstantSpeed(PetCharacterId id)
    {
        var controller = new CharacterController(id, new Random(77)) { IsPrimaryTyper = true };
        var seenModes = new HashSet<TailRhythmMode>();
        float minAmp = float.MaxValue;
        float maxAmp = 0f;
        float maxFlick = 0f;

        for (int i = 0; i < 65 * 30; i++)
        {
            var pose = controller.Update(1f / 30f, Daytime, 23, 6, 0);
            seenModes.Add(controller.EarTailAnimator.ActiveTailMode);
            minAmp = MathF.Min(minAmp, pose.TailWagAmplitude);
            maxAmp = MathF.Max(maxAmp, pose.TailWagAmplitude);
            maxFlick = MathF.Max(maxFlick, MathF.Abs(pose.TailFlickImpulse));
        }

        Assert.Contains(TailRhythmMode.GentleWag, seenModes);
        Assert.Contains(TailRhythmMode.RestPause, seenModes);
        Assert.Contains(TailRhythmMode.PlayfulFlick, seenModes);
        Assert.True(maxAmp - minAmp > 0.45f,
            $"{id} tail motion lacked pauses and variation:min={minAmp:F3}, max={maxAmp:F3}");
        Assert.True(maxFlick > 0.12f, $"{id} expected occasional tail flicks:maxFlick={maxFlick:F3}");
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void ExternalActionFarewellAndReducedMotion_SmoothlyZeroOutEarTailWeights(PetCharacterId id)
    {
        using var assets = LoadAssets();
        using var renderer = new StageRenderer(assets);
        var controller = new CharacterController(id, new Random(13)) { IsPrimaryTyper = true };
        controller.SetExternalActionPool(["sip_tea"], _ => 3.5f);

        controller.OnJellyPoke(HitZoneType.PetHead, 0f);
        var activeBefore = controller.Update(0.05f, Daytime, 23, 6, 0);
        Assert.Equal(1f, activeBefore.EarTailBlend, 3);
        Assert.True(activeBefore.TailWagAmplitude > 0.5f);

        Assert.True(controller.TriggerExternalActionDemo("sip_tea"));
        var midFadeIn = controller.Update(0.11f, Daytime, 23, 6, 0);
        Assert.InRange(midFadeIn.ExternalActionBlend, 0.35f, 0.65f);
        Assert.Equal(1f - midFadeIn.ExternalActionBlend, midFadeIn.EarTailBlend, 3);

        var fullExternal = controller.Update(0.18f, Daytime, 23, 6, 0);
        Assert.Equal(1f, fullExternal.ExternalActionBlend, 3);
        Assert.Equal(0f, fullExternal.EarTailBlend, 4);
        Assert.Equal(0f, fullExternal.LeftEarAngleDeg, 4);
        Assert.Equal(0f, fullExternal.RightEarAngleDeg, 4);
        Assert.Equal(0f, fullExternal.LeftEarBend, 4);
        Assert.Equal(0f, fullExternal.RightEarBend, 4);
        Assert.Equal(0f, fullExternal.TailWagAmplitude, 4);
        Assert.Equal(0f, fullExternal.TailFlickImpulse, 4);

        var keyInterrupt = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 10, true, [29]);
        controller.ApplyInput(keyInterrupt, Daytime);
        bool sawMidRecovery = false;
        CharacterVisualPose recovered = fullExternal;
        float prevBlend = fullExternal.EarTailBlend;
        for (int i = 0; i < 12; i++)
        {
            recovered = controller.Update(0.03f, Daytime, 23, 6, 0);
            Assert.Equal(1f - recovered.ExternalActionBlend, recovered.EarTailBlend, 3);
            Assert.True(recovered.EarTailBlend >= prevBlend - 0.0001f,
                $"{id} EarTailBlend regressed after input interrupted a clip:prev={prevBlend:F4}, curr={recovered.EarTailBlend:F4}");
            prevBlend = recovered.EarTailBlend;
            if (recovered.EarTailBlend is > 0.15f and < 0.85f)
            {
                sawMidRecovery = true;
            }
        }
        Assert.True(sawMidRecovery, $"{id} No smooth fade-out was observed after input interrupted the clip.");
        Assert.Equal(1f, recovered.EarTailBlend, 3);
        Assert.True(recovered.TailWagAmplitude > 0.5f);

        var farewellCtrl = new CharacterController(id, new Random(13));
        farewellCtrl.TriggerFarewell();
        var farewellPose = farewellCtrl.Update(0.05f, Daytime, 23, 6, 0);
        Assert.Equal(0f, farewellPose.EarTailBlend);
        Assert.Equal(0f, farewellPose.TailWagAmplitude);
        Assert.Equal(0f, farewellPose.LeftEarAngleDeg);
        Assert.Equal(0f, farewellPose.RightEarAngleDeg);

        var extremePose = BuildNeutralPose(id) with
        {
            LeftEarAngleDeg = -9.5f,
            RightEarAngleDeg = 9.5f,
            TailWagPhase = 1.6f,
            TailWagAmplitude = 1.2f,
            TailFlickImpulse = 0.7f
        };
        byte[] reducedExtreme = Render(renderer, extremePose, reducedMotion: true);
        byte[] reducedNeutral = Render(renderer, BuildNeutralPose(id), reducedMotion: true);
        Assert.True(reducedExtreme.AsSpan().SequenceEqual(reducedNeutral));
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void TypingAlertDecay_IsFrameRateInvariant_Between30FpsAnd60Fps(PetCharacterId id)
    {
        var anim30 = new OrganicEarTailAnimator(id, new Random(555));
        var anim60 = new OrganicEarTailAnimator(id, new Random(555));
        for (int i = 0; i < 10; i++)
        {
            anim30.OnTypingOrClickPulse(isKeyPulse: true, isMouseClick: false, leftSideBias: true);
            anim60.OnTypingOrClickPulse(isKeyPulse: true, isMouseClick: false, leftSideBias: true);
        }
        for (int i = 0; i < 45; i++) anim30.Update(1f / 30f, CharacterActivity.Typing, 0f, false, false, 0f);
        for (int i = 0; i < 90; i++) anim60.Update(1f / 60f, CharacterActivity.Typing, 0f, false, false, 0f);

        EarTailSnapshot end30 = default;
        EarTailSnapshot end60 = default;
        for (int i = 0; i < 24; i++) end30 = anim30.Update(1f / 30f, CharacterActivity.Idle, 0.5f, false, false, 0f);
        for (int i = 0; i < 48; i++) end60 = anim60.Update(1f / 60f, CharacterActivity.Idle, 0.5f, false, false, 0f);

        Assert.InRange(MathF.Abs(end30.LeftEarAngleDeg - end60.LeftEarAngleDeg), 0f, 0.25f);
        Assert.InRange(MathF.Abs(end30.RightEarAngleDeg - end60.RightEarAngleDeg), 0f, 0.25f);
        Assert.Equal(anim30.TypingAlertLevel, anim60.TypingAlertLevel, 3);
        Assert.InRange(anim30.TypingAlertLevel, 0.52f, 0.55f);

        var ctrl200 = new CharacterController(id, new Random(555)) { IsPrimaryTyper = true };
        var keyPulse = new FrameInputSummary(1, 0, 0, 0, false, 0.5f, 0.5f, 1, 10, true, [29]);
        for (int i = 0; i < 6; i++)
        {
            ctrl200.ApplyInput(keyPulse, Daytime);
            ctrl200.Update(0.05f, Daytime, 23, 6, 0);
        }
        for (int i = 0; i < 20 && ctrl200.Activity == CharacterActivity.Typing; i++)
        {
            ctrl200.Update(0.05f, Daytime, 23, 6, 0);
        }
        Assert.Equal(CharacterActivity.Idle, ctrl200.Activity);
        float alertAtIdleStart = ctrl200.EarTailAnimator.TypingAlertLevel;
        for (int i = 0; i < 4; i++)
        {
            ctrl200.Update(0.20f, Daytime, 23, 6, 0);
        }
        float expectedAfter0p8 = MathF.Max(0f, alertAtIdleStart - 0.58f * 0.80f);
        Assert.Equal(expectedAfter0p8, ctrl200.EarTailAnimator.TypingAlertLevel, 3);

        var anim200 = new OrganicEarTailAnimator(id, new Random(555));
        anim200.OnAffectionOrPoke(touchedTailOrEar: false);
        Assert.Equal(1f, anim200.TypingAlertLevel, 4);
        for (int i = 0; i < 4; i++)
        {
            anim200.Update(0.05f, CharacterActivity.Idle, 0.5f, false, false, 0f, wallDt: 0.20f);
        }
        Assert.Equal(0.536f, anim200.TypingAlertLevel, 3);
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void NonFiniteDeltaTime_DoesNotPoisonControllerOrEarTailSprings(PetCharacterId id)
    {
        var controller = new CharacterController(id, new Random(99)) { IsPrimaryTyper = true };
        var nanPose = controller.Update(float.NaN, Daytime, 23, 6, 0);
        var infPose = controller.Update(float.PositiveInfinity, Daytime, 23, 6, 0);
        var nextPose = controller.Update(0.016f, Daytime, 23, 6, 0);

        foreach (var pose in new[] { nanPose, infPose, nextPose })
        {
            Assert.True(float.IsFinite(pose.LeftEarAngleDeg));
            Assert.True(float.IsFinite(pose.RightEarAngleDeg));
            Assert.True(float.IsFinite(pose.LeftEarBend));
            Assert.True(float.IsFinite(pose.RightEarBend));
            Assert.True(float.IsFinite(pose.TailWagPhase));
            Assert.True(float.IsFinite(pose.TailWagAmplitude));
            Assert.True(float.IsFinite(pose.TailFlickImpulse));
            Assert.True(float.IsFinite(pose.EarTailBlend));
        }
    }

    private static AssetManager LoadAssets()
    {
        var assets = new AssetManager();
        assets.LoadFromDirectory(AssetsRoot);
        return assets;
    }

    private static CharacterVisualPose BuildNeutralPose(PetCharacterId id) => new(
        CharacterId: id,
        Activity: CharacterActivity.Idle,
        Expression: CharacterExpression.Normal,
        IdleAction: IdleActionKind.None,
        IdleActionProgress: 0f,
        OffsetXDip: 0f,
        OffsetYDip: 0f,
        ScaleX: 1f,
        ScaleY: 1f,
        TiltDeg: 0f,
        ChairOffsetXDip: 0f,
        ChairTiltDeg: 0f,
        ShowSwivelChair: false,
        LeftHandCycle: -1f,
        RightHandCycle: -1f,
        MouseRatioX: 0.5f,
        MouseRatioY: 0.5f,
        Opacity: 1f,
        FarewellProgress: 0f,
        KnockRipplePhase: 0f,
        IsSweating: false,
        IsSleeping: false,
        IsSlacking: false,
        Bubble: null,
        TailWagPhase: 0f,
        TailWagAmplitude: 0f,
        LeftEarAngleDeg: 0f,
        LeftEarBend: 0f,
        RightEarAngleDeg: 0f,
        RightEarBend: 0f,
        TailFlickImpulse: 0f,
        EarTailBlend: 1f);

    private static byte[] Render(StageRenderer renderer, CharacterVisualPose pose, bool reducedMotion = false)
    {
        var frame = new StageFrameState(StageMode.Single, pose.CharacterId, pose, default, false, false, 0, 0, 0, 0, false);
        renderer.RenderFrame(frame, 0f, StageWidth, StageHeight, 1f, 1f, true, reducedMotion, out var span, out _, out _);
        return span.ToArray();
    }

    private static int CountDiffPixels(byte[] a, byte[] b, int minChannelDelta = 1)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            if (PixelExceedsDelta(a, b, i, minChannelDelta))
            {
                count++;
            }
        }
        return count;
    }

    private static int CountDiffPixelsInRect(byte[] a, byte[] b, SKRect rect, int minChannelDelta = 1)
    {
        int w = (int)StageWidth;
        int x0 = Math.Clamp((int)MathF.Floor(rect.Left), 0, w - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling(rect.Right), 0, w);
        int y0 = Math.Clamp((int)MathF.Floor(rect.Top), 0, (int)StageHeight - 1);
        int y1 = Math.Clamp((int)MathF.Ceiling(rect.Bottom), 0, (int)StageHeight);

        int count = 0;
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int i = (y * w + x) * 4;
                if (PixelExceedsDelta(a, b, i, minChannelDelta))
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static SKRectI ComputeDiffBounds(byte[] a, byte[] b, int minChannelDelta = 1)
    {
        int w = (int)StageWidth;
        int h = (int)StageHeight;
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (PixelExceedsDelta(a, b, i, minChannelDelta))
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }
        return maxX >= minX ? new SKRectI(minX, minY, maxX, maxY) : SKRectI.Empty;
    }

    private static bool PixelExceedsDelta(byte[] a, byte[] b, int i, int minChannelDelta) =>
        Math.Abs(a[i] - b[i]) >= minChannelDelta ||
        Math.Abs(a[i + 1] - b[i + 1]) >= minChannelDelta ||
        Math.Abs(a[i + 2] - b[i + 2]) >= minChannelDelta ||
        Math.Abs(a[i + 3] - b[i + 3]) >= minChannelDelta;

    private static void AssertBorderTransparent(byte[] bgra)
    {
        int w = (int)StageWidth;
        int h = (int)StageHeight;
        for (int x = 0; x < w; x++)
        {
            Assert.Equal(0, bgra[x * 4 + 3]);
            Assert.Equal(0, bgra[((h - 1) * w + x) * 4 + 3]);
        }
        for (int y = 0; y < h; y++)
        {
            Assert.Equal(0, bgra[(y * w) * 4 + 3]);
            Assert.Equal(0, bgra[(y * w + (w - 1)) * 4 + 3]);
        }
    }
}
