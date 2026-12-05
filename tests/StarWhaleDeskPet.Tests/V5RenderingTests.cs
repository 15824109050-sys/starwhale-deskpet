using System.Security.Cryptography;
using SkiaSharp;
using StarWhaleDeskPet.App;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;
using StarWhaleDeskPet.Rendering;
using Xunit;

namespace StarWhaleDeskPet.Tests;

public sealed class V5RenderingTests
{
    private const float Width = 368f;
    private const float Height = 348f;
    private const float DeskY = 254f;
    private static readonly DateTime Day = new(2026, 12, 4, 14, 0, 0);
    private static readonly string Assets = Path.Combine(AppContext.BaseDirectory, "Assets");

    [Theory]
    [InlineData(PetCharacterId.Whale, "normal")]
    [InlineData(PetCharacterId.Whale, "sweat")]
    [InlineData(PetCharacterId.Whale, "startled")]
    [InlineData(PetCharacterId.Astra, "normal")]
    [InlineData(PetCharacterId.Astra, "sweat")]
    [InlineData(PetCharacterId.Astra, "startled")]
    [InlineData(PetCharacterId.Astra, "cheer")]
    [InlineData(PetCharacterId.Astra, "long_idle")]
    public void EyeGazeChangesBothEyesWithoutChangingOnePixelOutsideTheirEllipses(PetCharacterId id, string sprite)
    {
        using var assets = new AssetManager();
        assets.LoadFromDirectory(Assets);
        var pose = PoseFor(id, sprite) with { TiltDeg = -3.2f, ScaleY = 0.97f, ScaleX = 1f / 0.97f, TailWagPhase = 1.2f };
        Assert.Equal(sprite, AssetManager.ResolveSpriteKey(pose));
        var eyePair = Assert.IsType<EyeGazeMesh.EyePair>(EyeGazeMesh.GetEyes(id, sprite));
        const float dpi = 1.25f;
        float radians = pose.TiltDeg * MathF.PI / 180f;
        (float sin, float cos) = MathF.SinCos(radians);
        float anchorX = Width * 0.53f + 8f;
        float anchorY = StageRenderer.CharacterAnchorY(DeskY, 1f, pose, DangoHandRenderer.UsesDangoHands(sprite));
        byte[] neutral = Render(assets, pose, dpi: dpi);

        foreach (float xGaze in new[] { -1f, 1f })
        foreach (float yGaze in new[] { -1f, 1f })
        {
            byte[] extreme = Render(assets, pose with { EyeGazeX = xGaze, EyeGazeY = yGaze }, dpi: dpi);
            int leftChanges = 0, rightChanges = 0;
            int pink = 0, gold = 0;
            for (int y = 0; y < Height * dpi; y++)
            for (int x = 0; x < Width * dpi; x++)
            {
                int at = (y * (int)(Width * dpi) + x) * 4;
                if (neutral.AsSpan(at, 4).SequenceEqual(extreme.AsSpan(at, 4))) continue;

                float dx = (x + 0.5f) / dpi - anchorX;
                float dy = (y + 0.5f) / dpi - anchorY;
                float u = ((dx * cos + dy * sin) / (pose.ScaleX * 216f) + 0.5f) * 640f;
                float v = ((dy * cos - dx * sin) / (pose.ScaleY * 216f) + 1f) * 640f;
                bool left = Inside(eyePair.Left, u, v);
                bool right = Inside(eyePair.Right, u, v);
                Assert.True(left || right, $"{id}/{sprite} ({xGaze}, {yGaze}) changed pixel ({x}, {y}) outside the allowed area, source ({u:F2}, {v:F2}).");
                if (left)
                {
                    leftChanges++;
                    if (extreme[at + 2] > extreme[at + 1] + 28 && extreme[at] > extreme[at + 1] + 28) pink++;
                }
                if (right)
                {
                    rightChanges++;
                    if (extreme[at + 2] > extreme[at] + 65 && extreme[at + 1] > extreme[at] + 30) gold++;
                }
            }

            Assert.True(leftChanges > 25 && rightChanges > 25, $"{id}/{sprite}  eye pixel differences: {leftChanges}/{rightChanges}.");
            if (id == PetCharacterId.Astra) Assert.True(pink > 10 && gold > 10);
        }
    }

    [Theory]
    [InlineData(PetCharacterId.Whale, "sleep")]
    [InlineData(PetCharacterId.Whale, "milk_tea")]
    [InlineData(PetCharacterId.Whale, "cheer")]
    [InlineData(PetCharacterId.Whale, "farewell")]
    [InlineData(PetCharacterId.Whale, "long_idle")]
    [InlineData(PetCharacterId.Astra, "sleep")]
    [InlineData(PetCharacterId.Astra, "milk_tea")]
    [InlineData(PetCharacterId.Astra, "farewell")]
    public void FramesWithGazeDisabledKeepTheOriginalEyePixels(PetCharacterId id, string sprite)
    {
        using var assets = new AssetManager();
        assets.LoadFromDirectory(Assets);
        var pose = PoseFor(id, sprite);
        Assert.True(Render(assets, pose).AsSpan().SequenceEqual(Render(assets, pose with { EyeGazeX = -1f, EyeGazeY = 1f })));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void PrivacyAndReducedMotionBlockGazeAtControllerAndRenderer(bool paused, bool reduced)
    {
        using var assets = new AssetManager();
        assets.LoadFromDirectory(Assets);
        var controller = new CharacterController(PetCharacterId.Astra) { ReducedMotion = reduced, IsPrimaryTyper = true };
        controller.SetEyeGazeTarget(2f, -2f);
        var open = new CharacterController(PetCharacterId.Astra);
        open.SetEyeGazeTarget(2f, -2f);
        var first = open.Update(0.016f, Day, 23, 6, 0);
        var second = open.Update(0.016f, Day, 23, 6, 0);
        Assert.InRange(first.EyeGazeX, 0.05f, 0.5f);
        Assert.InRange(second.EyeGazeX, first.EyeGazeX, 1f);
        Assert.InRange(second.EyeGazeY, -1f, first.EyeGazeY);

        var pose = controller.Update(0.016f, Day, 23, 6, 0, paused);
        Assert.Equal((0f, 0f), (pose.EyeGazeX, pose.EyeGazeY));
        byte[] neutral = Render(assets, pose, reduced: reduced, privacy: paused);
        Assert.True(neutral.AsSpan().SequenceEqual(Render(assets, pose with { EyeGazeX = 1f, EyeGazeY = -1f },
            reduced: reduced, privacy: paused)));
    }

    [Fact]
    public void MissingFrameUsesTheGazeCalibrationOfTheActualSprite()
    {
        using var missing = new AssetManager();
        string temp = Directory.CreateTempSubdirectory("starwhale-gaze-").FullName;
        string whale = Path.Combine(temp, "whale");
        string normal = Path.Combine(whale, "normal.png");
        try
        {
            Directory.CreateDirectory(whale);
            File.Copy(Path.Combine(Assets, "whale", "normal.png"), normal);
            missing.LoadFromDirectory(temp);
            var fallback = PoseFor(PetCharacterId.Whale, "cheer") with { EyeGazeX = 1f, EyeGazeY = -1f };
            var defaultPose = fallback with { Expression = CharacterExpression.Normal };
            Assert.True(Render(missing, defaultPose).AsSpan().SequenceEqual(Render(missing, fallback)));
            Assert.False(Render(missing, fallback).AsSpan().SequenceEqual(Render(missing, fallback with { EyeGazeX = 0f, EyeGazeY = 0f })));
        }
        finally
        {
            File.Delete(normal);
            if (Directory.Exists(whale)) Directory.Delete(whale);
            Directory.Delete(temp);
        }
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void DangoHandsRenderZeroBlackEdgePixelsOnWhiteKeyboardAndSquashOnContact(PetCharacterId id)
    {
        using var assets = new AssetManager();
        assets.LoadFromDirectory(Assets);
        var basePose = new CharacterController(id).Update(0.016f, Day, 23, 6, 0) with
        {
            Activity = CharacterActivity.Typing,
            ScaleX = 1f,
            ScaleY = 1f,
            TiltDeg = 0f
        };

        var testPoses = new[]
        {
            basePose,
            basePose with { LeftHandCycle = CharacterController.HandContactCycle, LeftHandKeyIndex = 15 },  // Q
            basePose with { LeftHandCycle = CharacterController.HandContactCycle, LeftHandKeyIndex = 33 },  // G
            basePose with { LeftHandCycle = CharacterController.HandContactCycle, LeftHandKeyIndex = 56 },  // Alt
            basePose with { RightHandCycle = CharacterController.HandContactCycle, RightHandKeyIndex = 13 }, // Backspace
            basePose with { RightHandCycle = CharacterController.HandContactCycle, RightHandKeyIndex = 40 }, // Enter
            basePose with { LeftHandCycle = CharacterController.HandContactCycle, RightHandCycle = CharacterController.HandContactCycle, LeftHandKeyIndex = 30, RightHandKeyIndex = 36 }
        };

        foreach (var pose in testPoses)
        {
            byte[] bgra = Render(assets, pose);
            int mochiCreamPixels = 0;
            for (int y = 238; y < 316; y++)
            for (int x = 104; x < 316; x++)
            {
                int at = (y * (int)Width + x) * 4;
                byte b = bgra[at], g = bgra[at + 1], r = bgra[at + 2], a = bgra[at + 3];
                if (a == 0) continue;

                if (y >= 253)
                {
                    int invA = 255 - a;
                    int wr = r + (255 * invA + 127) / 255;
                    int wg = g + (255 * invA + 127) / 255;
                    int wb = b + (255 * invA + 127) / 255;
                    Assert.False(wr < 44 && wg < 44 && wb < 50,
                        $"{id} key=({pose.LeftHandKeyIndex},{pose.RightHandKeyIndex}) has a dark fringe at ({x},{y}): RGB=({wr},{wg},{wb}).");
                }

                if (a > 230 && r >= 242 && g >= 216 && b >= 216 && r >= b + 2)
                {
                    mochiCreamPixels++;
                }
            }
                Assert.True(mochiCreamPixels >= 60, $"{id} has too few visible cream-colored paw pixels ({mochiCreamPixels}).");
            }

            var desk = new DeskAndKeyboardRenderer();
            int MeasureHandSpanOnWhite(CharacterVisualPose handPose)
            {
                using var handBmp = new SKBitmap(new SKImageInfo((int)Width, (int)Height, SKColorType.Bgra8888, SKAlphaType.Premul));
                using var handCanvas = new SKCanvas(handBmp);
                handCanvas.Clear(SKColors.White);
                float centerX = Width * 0.53f;
                float anchorX = centerX + 8f;
                float anchorY = StageRenderer.CharacterAnchorY(DeskY, 1f, handPose, hasForeground: true);
                DangoHandRenderer.DrawBothHands(handCanvas, desk, handPose, 216f, centerX, DeskY, anchorX, anchorY, 1f, 255);
                var px = handBmp.Pixels;
                int maxPalmWidth = 0;
                for (int y = 0; y < (int)Height; y++)
                {
                    int rowMinX = int.MaxValue, rowMaxX = int.MinValue;
                    for (int x = 0; x < (int)Width; x++)
                    {
                        var c = px[y * (int)Width + x];
                        if (c.Red == 255 && c.Green == 255 && c.Blue == 255) continue;
                        Assert.False(c.Red < 45 && c.Green < 45 && c.Blue < 52,
                            $"{id} has a dark paw fringe at ({x},{y}): RGB=({c.Red},{c.Green},{c.Blue}).");
                        if (x > 195 && c.Red >= 242 && c.Green >= 216 && c.Red > c.Blue + 2)
                        {
                            rowMinX = Math.Min(rowMinX, x);
                            rowMaxX = Math.Max(rowMaxX, x);
                        }
                    }
                    if (rowMaxX >= rowMinX)
                    {
                        maxPalmWidth = Math.Max(maxPalmWidth, rowMaxX - rowMinX + 1);
                    }
                }
                return maxPalmWidth;
            }

        _ = MeasureHandSpanOnWhite(basePose);
        int airSpan = MeasureHandSpanOnWhite(basePose with { LeftHandCycle = 0.20f, LeftHandKeyIndex = 30 });
        int contactSpan = MeasureHandSpanOnWhite(basePose with { LeftHandCycle = CharacterController.HandContactCycle, LeftHandKeyIndex = 30 });
        Assert.True(contactSpan > airSpan, $"{id} The paw did not widen on contact: contact={contactSpan}, air={airSpan}.");

        float stageCenterX = Width * 0.53f;
        float stageAnchorX = stageCenterX + 8f;
        float stageAnchorY = StageRenderer.CharacterAnchorY(DeskY, 1f, basePose, hasForeground: true);
        (float leftCuffPx, float leftCuffPy, float rightCuffPx, float rightCuffPy) = id == PetCharacterId.Whale
            ? (294f, 564f, 182f, 560f)
            : (385f, 548f, 228f, 542f);
        SKPoint leftCuffRoot = DangoHandRenderer.SpritePixelToStageDip(leftCuffPx, leftCuffPy, 216f, basePose, stageAnchorX, stageAnchorY);
        SKPoint rightCuffRoot = DangoHandRenderer.SpritePixelToStageDip(rightCuffPx, rightCuffPy, 216f, basePose, stageAnchorX, stageAnchorY);

        void AssertNoSleeveBridgeToTargetKey(bool leftHand, int targetKeyIndex)
        {
            var strikePose = leftHand
                ? basePose with { LeftHandCycle = CharacterController.HandContactCycle, LeftHandKeyIndex = targetKeyIndex }
                : basePose with { RightHandCycle = CharacterController.HandContactCycle, RightHandKeyIndex = targetKeyIndex };

            using var whiteBmp = new SKBitmap(new SKImageInfo((int)Width, (int)Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var whiteCanvas = new SKCanvas(whiteBmp);
            whiteCanvas.Clear(SKColors.White);
            DangoHandRenderer.DrawBothHands(whiteCanvas, desk, strikePose, 216f, stageCenterX, DeskY, stageAnchorX, stageAnchorY, 1f, 255);
            var whitePx = whiteBmp.Pixels;

            double sumX = 0, sumY = 0;
            int pawCount = 0;
            int scanMinX = leftHand ? 225 : 88;
            int scanMaxX = leftHand ? 330 : 200;
            for (int y = 256; y < 332; y++)
            for (int x = scanMinX; x < scanMaxX; x++)
            {
                var c = whitePx[y * (int)Width + x];
                if (c.Red >= 242 && c.Green >= 214 && c.Red > c.Blue + 3)
                {
                    sumX += x;
                    sumY += y;
                    pawCount++;
                }
            }
            Assert.True(pawCount >= 25, $"{id} key={targetKeyIndex} did not show a paw over the target ({pawCount} pixels).");
            var pawCentroid = new SKPoint((float)(sumX / pawCount), (float)(sumY / pawCount));
            SKPoint expectedKeyCenter = desk.GetKeyStageCenter(targetKeyIndex, stageCenterX, DeskY, 1f);
            float keyHitError = SKPoint.Distance(pawCentroid, expectedKeyCenter);
            Assert.True(keyHitError <= 2.4f,
                $"{id} key={targetKeyIndex} paw center ({pawCentroid.X:F1},{pawCentroid.Y:F1}) is {keyHitError:F2} DIP from target ({expectedKeyCenter.X:F1},{expectedKeyCenter.Y:F1}).");

            SKPoint cuffRoot = leftHand ? leftCuffRoot : rightCuffRoot;
            int midX = (int)MathF.Round((cuffRoot.X + pawCentroid.X) * 0.5f);
            int midY = (int)MathF.Round((cuffRoot.Y + pawCentroid.Y) * 0.5f);

            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                var mc = whitePx[(midY + dy) * (int)Width + (midX + dx)];
                Assert.True(mc.Red == 255 && mc.Green == 255 && mc.Blue == 255,
                    $"{id} key={targetKeyIndex} has a visible bridge pixel at ({midX + dx},{midY + dy}): RGB=({mc.Red},{mc.Green},{mc.Blue}).");
            }

            byte[] stageBgra = Render(assets, strikePose);
            byte[] idleBgra = Render(assets, basePose);
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                int idx = ((midY + dy) * (int)Width + (midX + dx)) * 4;
                byte b = stageBgra[idx], g = stageBgra[idx + 1], r = stageBgra[idx + 2], a = stageBgra[idx + 3];
                byte ib = idleBgra[idx], ig = idleBgra[idx + 1], ir = idleBgra[idx + 2];
                Assert.True(a > 200, $"{id} has a transparent gap at ({midX + dx},{midY + dy}), alpha={a}.");
                int diff = Math.Abs(r - ir) + Math.Abs(g - ig) + Math.Abs(b - ib);
                Assert.True(diff <= 18,
                    $"{id} key={targetKeyIndex} has a bridge pixel at ({midX + dx},{midY + dy}): RGB=({r},{g},{b}) vs idle=({ir},{ig},{ib}).");
            }
        }

        AssertNoSleeveBridgeToTargetKey(leftHand: true, targetKeyIndex: 0);
        AssertNoSleeveBridgeToTargetKey(leftHand: false, targetKeyIndex: 13);

        var escStrikeBgra = Render(assets, basePose with
        {
            LeftHandCycle = CharacterController.HandContactCycle,
            LeftHandKeyIndex = 0
        });
        int rightCuffSkinLeftover = 0;
        int cuffScanMinX = id == PetCharacterId.Whale ? 186 : 216;
        int cuffScanMaxX = id == PetCharacterId.Whale ? 206 : 235;
        for (int y = 244; y <= 250; y++)
        for (int x = cuffScanMinX; x <= cuffScanMaxX; x++)
        {
            int idx = (y * (int)Width + x) * 4;
            byte b = escStrikeBgra[idx], g = escStrikeBgra[idx + 1], r = escStrikeBgra[idx + 2], a = escStrikeBgra[idx + 3];
            if (a > 200 && r > 218 && g > 176 && r > b + 16)
            {
                rightCuffSkinLeftover++;
            }
        }
        Assert.Equal(0, rightCuffSkinLeftover);

        string charFolder = id == PetCharacterId.Whale ? "whale" : "astra";
        foreach (string sitKey in new[] { "normal", "sweat" })
        {
            using var rawSrc = Decode(charFolder, sitKey);
            using var fgMask = Decode(charFolder, sitKey + "_fg");
            var loadedImg = Assert.IsType<SKImage>(assets.GetSprite(id, sitKey, out _));
            using var loadedBmp = new SKBitmap(new SKImageInfo(640, 640, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            Assert.True(loadedImg.ReadPixels(loadedBmp.Info, loadedBmp.GetPixels(), loadedBmp.RowBytes, 0, 0));

            byte[] rawBytes = rawSrc.Bytes;
            byte[] fgBytes = fgMask.Bytes;
            byte[] loadedBytes = loadedBmp.Bytes;

            for (int y = 0; y < 576; y++)
            {
                int rowOffset = y * 640 * 4;
                Assert.True(
                    rawBytes.AsSpan(rowOffset, 640 * 4).SequenceEqual(loadedBytes.AsSpan(rowOffset, 640 * 4)),
                    $"{id}/{sitKey} changed the source sleeve or chest ornament above the cutoff at y={y}.");
            }

            int cuffBottomY = id == PetCharacterId.Whale ? (sitKey == "normal" ? 591 : 576) : 576;
            int erasedOpaquePixels = 0;
            for (int y = 576; y < 640; y++)
            for (int x = 0; x < 640; x++)
            {
                int p = (y * 640 + x) * 4;
                bool protectedCenter = (id == PetCharacterId.Whale && x is > 214 and < 262)
                                    || (id == PetCharacterId.Astra && x is > 255 and < 355);
                bool shouldErase = y >= cuffBottomY && x is >= 96 and < 436 && !protectedCenter && fgBytes[p + 3] > 16;
                if (shouldErase)
                {
                    if (rawBytes[p + 3] > 32) erasedOpaquePixels++;
                    Assert.Equal(0, loadedBytes[p + 3]);
                }
                else
                {
                    Assert.True(rawBytes.AsSpan(p, 4).SequenceEqual(loadedBytes.AsSpan(p, 4)),
                        $"{id}/{sitKey}  changed a pixel outside the cleanup mask at ({x},{y}).");
                }
            }
            Assert.True(erasedOpaquePixels >= 150, $"{id}/{sitKey}  has too few removed opaque finger pixels ({erasedOpaquePixels}).");
        }
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void EntranceRapidPatsAndDragExtremesKeepHeadOnCanvasAndKeycapsClear(PetCharacterId id)
    {
        using var assets = new AssetManager();
        assets.LoadFromDirectory(Assets);
        var controller = new CharacterController(id, new Random(12)) { IsPrimaryTyper = true };
        using var keyboard = new SKBitmap(new SKImageInfo((int)Width, (int)Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(keyboard);
        canvas.Clear(SKColors.Transparent);
        new DeskAndKeyboardRenderer().DrawKeyboardAndMouse(canvas, id, Width * 0.53f, DeskY, 1f, 0.5f, 0.5f, false);
        var expected = keyboard.Bytes;

        controller.TriggerEntrance();
        CharacterVisualPose entrance = default;
        for (int i = 0; i < 11; i++) entrance = controller.Update(0.05f, Day, 23, 6, 0);
        Assert.Equal(CharacterActivity.Entrance, entrance.Activity);
        Assert.InRange(entrance.OffsetYDip, 0f, 12f);
        VerifyFrame(entrance, "normal");

        for (int i = 0; i < 15; i++) controller.Update(0.05f, Day, 23, 6, 0);
        for (int i = 0; i < 10; i++)
        {
            controller.OnJellyPoke(HitZoneType.PetHead, i % 2 == 0 ? -1f : 1f);
            var pose = controller.Update(0.016f, Day, 23, 6, 0);
            Assert.Equal(0f, pose.OffsetYDip);
            Assert.InRange(pose.ScaleX * pose.ScaleY, 0.95f, 1.05f);
            VerifyFrame(pose, "cheer");
        }

        for (int i = 0; i < 50; i++) controller.Update(0.05f, Day, 23, 6, 0);
        controller.OnDragStart();
        foreach (float side in new[] { -1f, 1f })
        {
            CharacterVisualPose dragged = default;
            for (int i = 0; i < 18; i++)
            {
                controller.OnDragDelta(side * 140f, 140f);
                dragged = controller.Update(0.016f, Day, 23, 6, 0);
            }
            Assert.InRange(dragged.TiltDeg * -side, 4.5f, 5.6f);
            foreach (var (left, right) in new[] { (-1f, -1f), (0.16f, -1f), (-1f, 0.16f) })
            {
                var pose = dragged with { LeftHandCycle = left, RightHandCycle = right };
                VerifyFrame(pose, AssetManager.ResolveSpriteKey(pose));
            }
        }
        controller.OnDragRelease();
        var released = controller.Update(0.016f, Day, 23, 6, 0);
        Assert.InRange(released.TiltDeg, -3.8f, 3.8f);
        Assert.InRange(released.ScaleY, 0.92f, 1.06f);
        VerifyFrame(released, "normal");

        void VerifyFrame(CharacterVisualPose pose, string key)
        {
            Assert.Equal(key, AssetManager.ResolveSpriteKey(pose));
            var actual = Render(assets, pose);
            for (int y = 267; y < 314; y++)
            {
                int start = (y * (int)Width + 113) * 4;
                Assert.True(expected.AsSpan(start, 188 * 4).SequenceEqual(actual.AsSpan(start, 188 * 4)),
                    $"{id}/{key}/{pose.Activity} obstructs the keyboard base at row {y}.");
            }

            float anchorY = StageRenderer.CharacterAnchorY(DeskY, 1f, pose, DangoHandRenderer.UsesDangoHands(key));
            float tilt = pose.TiltDeg * MathF.PI / 180f;
            float LowestY(float y, float absX) => anchorY + y * pose.ScaleY * MathF.Cos(tilt) -
                absX * pose.ScaleX * MathF.Abs(MathF.Sin(tilt));
            Assert.True(LowestY(-216f, 108f) > 0f);
            Assert.True(LowestY(-12f, 33f) > DeskY - 8f, $"{id}/{key}/{pose.Activity}  has a bust cutoff above the keyboard.");
            if (key == "normal")
            {
                int splitX = id == PetCharacterId.Whale ? 180 : 204;
                int dangoLeft = CountDangoPixels(actual, 140, splitX, 238, 266);
                int dangoRight = CountDangoPixels(actual, splitX, 252, 238, 266);
                Assert.True(dangoLeft >= 20 && dangoRight >= 20,
                    $"{id}  has too few idle paw pixels: L={dangoLeft}, R={dangoRight}.");
            }

            static int CountDangoPixels(byte[] px, int x0, int x1, int y0, int y1)
            {
                int n = 0;
                for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int i = (y * (int)Width + x) * 4;
                    if (px[i + 3] > 230 && px[i + 2] >= 244 && px[i + 1] >= 216 && px[i + 2] > px[i] + 4) n++;
                }
                return n;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AffectionRendersPinkHeartsAndTheLabelInBothMotionModes(bool reduced)
    {
        using var bitmap = new SKBitmap(368, 348);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        var renderer = new EffectsAndBubbleRenderer();
        renderer.SpawnAffectionBurst(PetCharacterId.Whale, 180f, 75f, 1f, 100, 2, reduced);
        renderer.Update(0.28f, default, 0f, 0f, reduced);
        renderer.DrawParticles(canvas);

        var pixels = bitmap.Pixels;
        bool Pink(SKColor c) => c.Alpha > 100 && c.Red > 225 && c.Green < 178 && c.Blue > 135;
        Assert.True(pixels.Count(Pink) > 10);
        Assert.True(bitmap.GetPixel(254, reduced ? 105 : 100).Alpha > 140);
        bool yellowStar = pixels.Any(c => c.Alpha > 100 && c.Red > 248 && c.Green is >= 205 and < 230 && c.Blue < 125);
        Assert.Equal(!reduced, yellowStar);
    }

    [Fact]
    public void BadgeStaysHiddenInNormalModeAndRespectsPrivacyThenPomodoroPriority()
    {
        var hud = new CompanionHudSnapshot(6424, 180, false, false, 0, false, 100);
        SKColor[] Badge(CompanionHudSnapshot snapshot, bool office = false)
        {
            using var bitmap = new SKBitmap(368, 348);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            new EffectsAndBubbleRenderer().DrawCompanionBadge(canvas, snapshot, PetCharacterId.Astra, 184, 340, 1, null, office);
            return bitmap.Pixels;
        }

        Assert.DoesNotContain(Badge(hud), c => c.Alpha != 0);
        Assert.DoesNotContain(Badge(hud, office: true), c => c.Alpha != 0);

        var pomodoro = hud with { PomodoroActive = true, PomodoroRemainingSeconds = 65 };
        var paused = hud with { PrivacyPaused = true };
        Assert.Contains(Badge(pomodoro), c => c.Alpha > 160);
        Assert.True(Badge(pomodoro).AsSpan().SequenceEqual(Badge(pomodoro with { TodayKeystrokes = 0, Happiness = 60 })));
        Assert.True(Badge(paused).AsSpan().SequenceEqual(Badge(paused with { PomodoroActive = true, Happiness = 100 })));
    }

    [Fact]
    public void WhalePngPreservesTheV4CheerOutsideNoiseAndStoresBothHandsSeparatelyFromClothes()
    {
        using var cheer = Decode("whale", "cheer");
        for (int y = 340; y <= 360; y++)
        for (int x = 605; x < 640; x++)
            Assert.Equal(SKColors.Transparent.Alpha, cheer.GetPixel(x, y).Alpha);
        Assert.Equal("D826CA50F89C6D5C43AE193C2DC43BE46CF9F2B0CB78A13E38E77A7197D94B0A",
            Convert.ToHexString(SHA256.HashData(cheer.Bytes)));

        foreach (var name in new[] { "normal", "typing_left", "typing_right", "sweat" })
        {
            using var foreground = Decode("whale", name + "_fg");
            using var source = Decode("whale", name);
            Assert.Equal(0, foreground.GetPixel(228, 577).Alpha);
            int left = 0, right = 0;
            for (int y = 500; y < 624; y++)
            for (int x = 90; x < 370; x++)
            {
                var fg = foreground.GetPixel(x, y);
                if (fg.Alpha != 255) continue;
                Assert.Equal(source.GetPixel(x, y), fg);
                if (fg.Red > 190 && fg.Red > fg.Blue + 5)
                {
                    if (x < 220) left++;
                    if (x > 255) right++;
                }
            }
            Assert.True(left > 400 && right > 400, $"{name} {left}/{right}");
        }

        using var normal = Decode("whale", "normal_fg");
        Assert.Equal(0, normal.GetPixel(239, 577).Alpha);
        int tips = 0;
        for (int y = 607; y <= 618; y++)
        for (int x = 270; x <= 305; x++)
            if (normal.GetPixel(x, y).Alpha > 200) tips++;
        Assert.True(tips >= 230, $"Visible fingertip pixels: {tips}.");
    }

    [Fact]
    public void AstraPngPreservesV4AlphaAndProtectedFeaturesWhileLighteningHairOnEveryFrame()
    {
        using var alphaHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Assets, "astra"), "*.png").Order(StringComparer.Ordinal))
        {
            string key = Path.GetFileNameWithoutExtension(file);
            if (key.EndsWith("_fg", StringComparison.Ordinal)) continue;
            using var bitmap = Decode("astra", key);
            byte[] rgba = bitmap.Bytes;
            var alpha = new byte[640 * 640];
            for (int i = 0; i < alpha.Length; i++) alpha[i] = rgba[i * 4 + 3];
            alphaHash.AppendData(alpha);

            var hair = key == "sleep" ? bitmap.GetPixel(270, 350) : bitmap.GetPixel(285, 224);
            int low = Math.Min(hair.Red, hair.Green);
            Assert.True(hair.Blue >= 220 && low >= 138 && (hair.Blue - low) / (float)hair.Blue < 0.41f, $"{key}: {hair}");
        }
        Assert.Equal("1D5DE95F301A0F04A4D5278D57B17E04D3F0ACEAF814E039DBEC5098FFFF6F11",
            Convert.ToHexString(alphaHash.GetHashAndReset()));

        using var protectedHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, x, y, right, bottom) in new[]
        {
            ("normal", 265, 505, 341, 549), ("normal", 215, 312, 274, 361), ("normal", 330, 310, 389, 359),
            ("long_idle", 222, 436, 285, 505), ("long_idle", 232, 421, 267, 440), ("milk_tea", 251, 426, 344, 567)
        })
        {
            using var source = Decode("astra", name);
            var rgba = source.Bytes;
            for (int row = y; row < bottom; row++)
                protectedHash.AppendData(rgba.AsSpan((row * 640 + x) * 4, (right - x) * 4));
        }
        Assert.Equal("36A69A893B7C88385C76D91A98E2C70E551E3C150A2354C574DF6D91BF631880",
            Convert.ToHexString(protectedHash.GetHashAndReset()));
    }

    [Fact]
    public void AstraForegroundHandsArePetiteLikeWhaleAndMatchSourcePixels()
    {
        foreach (string name in new[] { "normal", "typing_left", "typing_right", "typing_both", "sweat" })
        {
            using var fg = Decode("astra", name + "_fg");
            using var src = Decode("astra", name);
            int leftMinX = int.MaxValue, leftMaxX = int.MinValue;
            int rightMinX = int.MaxValue, rightMaxX = int.MinValue;
            int leftSkin = 0, rightSkin = 0;

            for (int y = 535; y < 615; y++)
            for (int x = 180; x < 440; x++)
            {
                var p = fg.GetPixel(x, y);
                if (p.Alpha == 0) continue;
                if (p.Alpha == 255) Assert.Equal(src.GetPixel(x, y), p);

                bool isSkin = p.Alpha > 200 && p.Red > 215 && p.Green > 175 && p.Red > p.Blue + 12;
                if (!isSkin) continue;
                if (x < 308)
                {
                    leftSkin++;
                    leftMinX = Math.Min(leftMinX, x);
                    leftMaxX = Math.Max(leftMaxX, x);
                }
                else
                {
                    rightSkin++;
                    rightMinX = Math.Min(rightMinX, x);
                    rightMaxX = Math.Max(rightMaxX, x);
                }
            }

            if (name == "normal")
            {
                Assert.True(leftSkin > 180, $"{name} leftSkin={leftSkin}");
                Assert.InRange(leftMaxX - leftMinX + 1, 24, 56);
            }
            else
            {
                Assert.True(leftSkin > 180 && rightSkin > 180, $"{name} skin={leftSkin}/{rightSkin}");
                Assert.InRange(leftMaxX - leftMinX + 1, 24, 56);
                Assert.InRange(rightMaxX - rightMinX + 1, 24, 56);
            }
        }
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void MouseWiggleAndGlobalClicksStayCalmWithoutBobbleheadOscillation(PetCharacterId id)
    {
        var ctrl = new CharacterController(id, new Random(17)) { IsPrimaryTyper = true };
        for (int i = 0; i < 40; i++) ctrl.Update(0.02f, Day, 23, 6, 0);

        float maxAbsTilt = 0f;
        float minScaleY = float.MaxValue, maxScaleY = float.MinValue;
        for (int frame = 0; frame < 90; frame++)
        {
            float ratioX = (frame / 4) % 2 == 0 ? 0.05f : 0.95f;
            int clicks = frame % 12 == 0 ? 1 : 0;
            var moveAndClick = new FrameInputSummary(0, 0, 0, clicks, true, ratioX, 0.5f, 0, 0, true);
            ctrl.ApplyInput(moveAndClick, Day);
            ctrl.SetEyeGazeTarget((ratioX - 0.5f) * 2f, 0f);
            var pose = ctrl.Update(0.016f, Day, 23, 6, 0);
            maxAbsTilt = MathF.Max(maxAbsTilt, MathF.Abs(pose.TiltDeg));
            minScaleY = MathF.Min(minScaleY, pose.ScaleY);
            maxScaleY = MathF.Max(maxScaleY, pose.ScaleY);
        }

        Assert.InRange(maxAbsTilt, 0f, 0.85f);
        Assert.InRange(maxScaleY - minScaleY, 0f, 0.025f);
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void TypingStrikesMoveHandsTowardTargetKeysAndFloat3DKeycaps(PetCharacterId id)
    {
        using var assets = new AssetManager();
        assets.LoadFromDirectory(Assets);
        using var renderer = new StageRenderer(assets);

        var idlePose = new CharacterController(id).Update(0.016f, Day, 23, 6, 0) with { ScaleX = 1f, ScaleY = 1f };
        var strikeQ = idlePose with
        {
            Activity = CharacterActivity.Typing,
            LeftHandCycle = CharacterController.HandContactCycle,
            LeftHandKeyIndex = 15 // Q
        };
        var strikeG = strikeQ with { LeftHandKeyIndex = 33 }; // G

        var hud = new CompanionHudSnapshot(10, 60, false, false, 0, false, 80);
        using var rendererQ = new StageRenderer(assets);
        using var rendererG = new StageRenderer(assets);
        var handOnlyQ = new StageFrameState(StageMode.Single, id, strikeQ, hud, false, false, 0, 0, 0, 0, false, null);
        var handOnlyG = new StageFrameState(StageMode.Single, id, strikeG, hud, false, false, 0, 0, 0, 0, false, null);
        rendererQ.RenderFrame(handOnlyQ, 0f, Width, Height, 1f, 1f, true, false, out var pxHandQSpan, out _, out _);
        byte[] pxHandQ = pxHandQSpan.ToArray();
        rendererG.RenderFrame(handOnlyG, 0f, Width, Height, 1f, 1f, true, false, out var pxHandGSpan, out _, out _);
        byte[] pxHandG = pxHandGSpan.ToArray();

        Assert.True(DangoCenterX(pxHandQ) - DangoCenterX(pxHandG) >= 12f);

        static float DangoCenterX(byte[] pixels)
        {
            int count = 0, sumX = 0;
            for (int y = 256; y < 322; y++)
            for (int x = 190; x < 322; x++)
            {
                int pixel = (y * (int)Width + x) * 4;
                if (pixels[pixel + 3] < 230 || pixels[pixel + 2] < 242 || pixels[pixel + 1] < 214 ||
                    pixels[pixel + 2] <= pixels[pixel] + 4) continue;
                count++;
                sumX += x;
            }
            Assert.True(count >= 25, $"Only {count} paw pixels were visible.");
            return sumX / (float)count;
        }

        var frameWithProjection = new StageFrameState(StageMode.Single, id, strikeG, hud, false, false, 1, 1, 0, 0, false, [33]);
        var hover = new PetApplicationContext.HoverVanishState();
        hover.ResetHold(1f);
        int MaxAlpha(float stageOpacity, bool clickThrough, out int regionCount)
        {
            var regions = renderer.RenderFrame(frameWithProjection, 0.016f, Width, Height, 1f, 1f, true, false, out var pixels, out _, out _,
                stageOpacity: stageOpacity,
                officeClickThrough: clickThrough);
            regionCount = regions.Count;
            if (stageOpacity <= 0f)
            {
                Assert.Equal(-1, pixels.IndexOfAnyExcept((byte)0));
            }
            int max = 0;
            for (int i = 3; i < pixels.Length; i += 4) max = Math.Max(max, pixels[i]);
            return max;
        }

        Assert.Equal(255, MaxAlpha(hover.Opacity, hover.IsClickThrough, out int fullRegions));
        Assert.True(fullRegions > 0);
        hover.Update(0.016f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        Assert.False(hover.IsClickThrough);
        hover.Update(0.88f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        Assert.True(hover.IsClickThrough);
        Assert.InRange(MaxAlpha(hover.Opacity, hover.IsClickThrough, out _), 100, 155);
        hover.Update(0.55f, cursorOverVisiblePet: true, interactionProtected: false, hoverEnabled: true, reducedMotion: false);
        Assert.Equal(0f, hover.Opacity);
        Assert.Equal(0, MaxAlpha(hover.Opacity, hover.IsClickThrough, out int vanishedRegions));
        Assert.True(vanishedRegions > 0);
    }

    [Theory]
    [InlineData(PetCharacterId.Whale)]
    [InlineData(PetCharacterId.Astra)]
    public void KeyboardAndMouseFacePet180DegreesWithAccurateOrientation(PetCharacterId id)
    {
        var desk = new DeskAndKeyboardRenderer();

        SKRect spaceRect = desk.GetKeyLocalRect(KeyboardLayout63.SpaceKeyIndex);
        SKRect leftCtrlRect = desk.GetKeyLocalRect(54);
        SKRect keyARect = desk.GetKeyLocalRect(29);
        SKRect keyEnterRect = desk.GetKeyLocalRect(40);
        SKRect keyEscRect = desk.GetKeyLocalRect(0);
        SKRect keyBackRect = desk.GetKeyLocalRect(13);

        Assert.Equal(spaceRect.MidY, leftCtrlRect.MidY, 2);
        Assert.True(spaceRect.MidY < keyARect.MidY - 12f, "The space bar should be in the row closest to the pet.");
        Assert.True(keyARect.MidY < keyEscRect.MidY - 12f, "Escape should be in the row farthest from the pet.");
        Assert.Equal(keyEscRect.MidY, keyBackRect.MidY, 2);

        SKRect keyRightArrowRect = desk.GetKeyLocalRect(62);
        Assert.True(keyEscRect.MidX > keyBackRect.MidX + 120f, "Escape should be to the right of Backspace in the viewer's perspective.");
        Assert.True(leftCtrlRect.MidX > keyRightArrowRect.MidX + 120f, "Control should be to the right of the arrow keys.");
        Assert.True(keyARect.MidX > keyEnterRect.MidX + 80f, "A should be to the right of Enter.");

        using var bmp = new SKBitmap(new SKImageInfo((int)Width, (int)Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        float centerX = Width * 0.53f;
        desk.DrawKeyboardAndMouse(canvas, id, centerX, DeskY, 1f, 0.5f, 0.5f, showKeyLabels: true);

        int mouseCx = (int)MathF.Round(centerX - 130f);
        int mouseCy = (int)MathF.Round(DeskY + 26f);
        var px = bmp.Pixels;

        if (id == PetCharacterId.Astra)
        {
            int pinkTop = 0, pinkBottom = 0, goldTop = 0, goldBottom = 0;
            for (int y = mouseCy - 24; y <= mouseCy + 24; y++)
            for (int x = mouseCx - 16; x <= mouseCx + 16; x++)
            {
                var c = px[y * (int)Width + x];
                if (c.Alpha < 180) continue;
                bool isPinkPad = c.Red > 230 && c.Blue > 195 && c.Red > c.Green + 32;
                bool isGoldWheel = c.Red > 235 && c.Green > 200 && c.Blue < 175;
                if (y < mouseCy)
                {
                    if (isPinkPad) pinkTop++;
                    if (isGoldWheel) goldTop++;
                }
                else
                {
                    if (isPinkPad) pinkBottom++;
                    if (isGoldWheel) goldBottom++;
                }
            }
            Assert.True(pinkTop >= 12 && pinkBottom == 0, $"Astra paw pads should face the palm:top={pinkTop}, bottom={pinkBottom}.");
            Assert.True(goldBottom >= 6 && goldTop == 0, $"The Astra scroll wheel should face the fingertips: top={goldTop}, bottom={goldBottom}.");
        }
        else
        {
            int topFinPixels = 0, bottomBrightWheel = 0;
            for (int y = mouseCy - 23; y <= mouseCy - 18; y++)
            for (int x = mouseCx - 10; x <= mouseCx + 10; x++)
            {
                var c = px[y * (int)Width + x];
                if (c.Alpha > 180 && c.Blue > c.Red + 40) topFinPixels++;
            }
            for (int y = mouseCy + 4; y <= mouseCy + 14; y++)
            for (int x = mouseCx - 5; x <= mouseCx + 5; x++)
            {
                var c = px[y * (int)Width + x];
                if (c.Alpha > 220 && c.Red > 238 && c.Green > 244 && c.Blue > 248) bottomBrightWheel++;
            }
            Assert.True(topFinPixels >= 8, $"The Whale tail charm should face the palm: top={topFinPixels}.");
            Assert.True(bottomBrightWheel >= 6, $"The Whale scroll wheel should face the fingertips: bottom={bottomBrightWheel}.");
        }
    }

    private static SKBitmap Decode(string character, string key) =>
        SKBitmap.Decode(Path.Combine(Assets, character, key + ".png"), new SKImageInfo(640, 640, SKColorType.Rgba8888, SKAlphaType.Unpremul))
        ?? throw new InvalidOperationException($"{character}/{key}.png could not be decoded.");

    private static bool Inside(EyeGazeMesh.Eye eye, float x, float y)
    {
        float u = (x - eye.X) / eye.Rx;
        float v = (y - eye.Y) / eye.Ry;
        return u * u + v * v <= 1f;
    }

    private static CharacterVisualPose PoseFor(PetCharacterId id, string key)
    {
        var idle = new CharacterController(id).Update(0.016f, Day, 23, 6, 0) with { ScaleX = 1f, ScaleY = 1f };
        return key switch
        {
            "sweat" => idle with { Expression = CharacterExpression.Sweat },
            "startled" => idle with { Activity = CharacterActivity.Startled },
            "cheer" => idle with { Expression = CharacterExpression.Cheer },
            "long_idle" => idle with { Activity = CharacterActivity.LongIdle },
            "sleep" => idle with { Activity = CharacterActivity.Sleep },
            "farewell" => idle with { Activity = CharacterActivity.Farewell },
            "milk_tea" => idle with { Activity = CharacterActivity.IdleAction, IdleAction = IdleActionKind.SipMilkTea },
            _ => idle
        };
    }

    private static byte[] Render(AssetManager assets, in CharacterVisualPose pose, float dpi = 1f, bool reduced = false,
        bool privacy = false)
    {
        using var renderer = new StageRenderer(assets);
        var hud = new CompanionHudSnapshot(0, 0, false, false, 0, privacy);
        var frame = new StageFrameState(StageMode.Single, pose.CharacterId, pose, hud, false, false, 0, 0, 0, 0, false);
        renderer.RenderFrame(frame, 0.016f, Width, Height, 1f, dpi, false, reduced, out var pixels, out _, out _);
        return pixels.ToArray();
    }
}
