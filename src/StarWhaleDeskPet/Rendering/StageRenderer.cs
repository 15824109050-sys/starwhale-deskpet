using System.Runtime.InteropServices;
using SkiaSharp;
using StarWhaleDeskPet.Core;
using StarWhaleDeskPet.Native;

namespace StarWhaleDeskPet.Rendering;

/// <summary>Composites the pet, keyboard, foreground art, and shadow, and reports stage hit regions.</summary>
public sealed class StageRenderer : IDisposable
{
    private static readonly SKSamplingOptions SpriteSampling = new(SKFilterMode.Linear, SKMipmapMode.None);

    private readonly AssetManager _assets;
    private readonly EarTailSoftMesh _earTailMesh = new();
    private readonly EyeGazeMesh _eyeGaze = new();
    private readonly DeskAndKeyboardRenderer _desk = new();
    private readonly EffectsAndBubbleRenderer _effects = new();

    private SKSurface? _surface;
    private byte[] _pixelBuffer = [];
    private int _bufferWidth;
    private int _bufferHeight;

    public StageRenderer(AssetManager assets)
    {
        _assets = assets;
    }

    public IReadOnlyList<HitRegionRect> RenderFrame(
        StageFrameState frame,
        float dt,
        float stageDipWidth,
        float stageDipHeight,
        float userScale,
        float dpiScale,
        bool showKeyLabels,
        bool reducedMotion,
        out ReadOnlySpan<byte> bgraPremulSpan,
        out int pixelWidth,
        out int pixelHeight,
        int? targetPixelWidth = null,
        int? targetPixelHeight = null,
        string? privacyHotkeyLabel = null,
        float stageOpacity = 1f,
        bool officeClickThrough = false)
    {
        pixelWidth = Math.Max(64, targetPixelWidth ?? (int)MathF.Round(stageDipWidth * dpiScale, MidpointRounding.AwayFromZero));
        pixelHeight = Math.Max(64, targetPixelHeight ?? (int)MathF.Round(stageDipHeight * dpiScale, MidpointRounding.AwayFromZero));
        EnsureSurface(pixelWidth, pixelHeight);

        float primaryCenterX = stageDipWidth * 0.53f;
        float deskY = stageDipHeight - 94f * userScale;
        var pose = frame.PrimaryPose;

        if (frame.KeyBurstCount > 0 || frame.MouseClicked)
        {
            _desk.OnKeyPulses(frame.PressedKeyIndices, frame.MouseClicked, reducedMotion);

            if (frame.KeyBurstCount > 0)
            {
                _effects.SpawnTypingBurst(frame.PrimaryCharacter, primaryCenterX, deskY, frame.KeyBurstCount, reducedMotion);
            }
        }

        if (frame.TriggerFireworksBurst)
        {
            _effects.SpawnFireworks(primaryCenterX - 74f * userScale, deskY - 178f * userScale, reducedMotion);
            _effects.SpawnFireworks(primaryCenterX + 74f * userScale, deskY - 178f * userScale, reducedMotion);
        }

        _desk.Update(dt);
        _effects.Update(dt, frame, primaryCenterX + pose.OffsetXDip * userScale, deskY - 122f * userScale, reducedMotion);

        var canvas = _surface!.Canvas;
        canvas.Save();
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(dpiScale);

        var hitRegions = new List<HitRegionRect>(6);
        bool isFarewell = pose.Activity == CharacterActivity.Farewell;
        float anchorX = primaryCenterX + (8f + pose.OffsetXDip) * userScale;
        string spriteKey = AssetManager.ResolveSpriteKey(pose);
        var sprite = _assets.GetSprite(pose.CharacterId, spriteKey, out string actualKey);
        ActionClipData? externalClip = !isFarewell && !string.IsNullOrEmpty(pose.ExternalActionId) && pose.ExternalActionBlend > 0.001f
            ? _assets.GetOrLoadActionClip(pose.CharacterId, pose.ExternalActionId)
            : null;
        float externalBlend = externalClip is not null ? Math.Clamp(pose.ExternalActionBlend, 0f, 1f) : 0f;

        bool usesDangoHands = sprite is not null && DangoHandRenderer.UsesDangoHands(actualKey);
        float anchorY = CharacterAnchorY(deskY, userScale, pose, usesDangoHands || externalBlend > 0.001f);
        float normalAnchorY = CharacterAnchorY(deskY, userScale, pose with { OffsetYDip = 0f, IsSweating = false, Expression = CharacterExpression.Normal }, hasForeground: true);
        var eyes = !reducedMotion && !frame.Hud.PrivacyPaused && !isFarewell && sprite is not null && externalBlend < 0.995f &&
            (MathF.Abs(pose.EyeGazeX) > 0.001f || MathF.Abs(pose.EyeGazeY) > 0.001f || pose.EyeBlinkAmount > 0.01f)
            ? EyeGazeMesh.GetEyes(pose.CharacterId, actualKey)
            : null;
        float spriteSize = 216f * userScale;
        var spriteRect = new SKRect(-spriteSize * 0.5f, -spriteSize, spriteSize * 0.5f, 0f);
        var primaryBounds = new SKRect(
            anchorX - spriteSize * 0.44f * pose.ScaleX, anchorY - spriteSize * 0.94f * pose.ScaleY,
            anchorX + spriteSize * 0.44f * pose.ScaleX, anchorY - spriteSize * 0.08f * pose.ScaleY);

        for (int i = 0; i < Math.Min(frame.AffectionBurstCount, 3); i++)
        {
            float burstX = anchorX + (i == 0 ? 0f : i == 1 ? -16f : 16f) * userScale;
            _effects.SpawnAffectionBurst(frame.PrimaryCharacter, burstX, primaryBounds.Top, userScale,
                frame.Hud.Happiness, frame.LastAffectionGain, reducedMotion);
        }

        // Apply farewell and hover fading to the whole composited stage.
        float clampedStageOpacity = float.IsFinite(stageOpacity) ? Math.Clamp(stageOpacity, 0f, 1f) : 1f;
        float combinedLayerOpacity = (isFarewell ? Math.Clamp(pose.Opacity, 0f, 1f) : 1f) * clampedStageOpacity;
        bool useStageLayerFade = isFarewell || clampedStageOpacity < 0.999f;
        using var fade = useStageLayerFade ? new SKPaint { Color = SKColors.White.WithAlpha(ToAlpha(combinedLayerOpacity)) } : null;
        if (fade is not null) canvas.SaveLayer(fade);
        using var spritePaint = new SKPaint
        {
            IsAntialias = true,
            Color = SKColors.White.WithAlpha(isFarewell ? (byte)255 : ToAlpha(pose.Opacity))
        };

        if (pose.ShowSwivelChair)
        {
            float chairX = primaryCenterX + (8f + pose.ChairOffsetXDip) * userScale;
            _desk.DrawCozyChairCushion(canvas, frame.PrimaryCharacter, chairX, deskY, userScale, pose.ChairTiltDeg, 1f);
        }
        else
        {
            _desk.DrawChairBack(canvas, frame.PrimaryCharacter, primaryCenterX, deskY, userScale, pose.OffsetYDip);
        }

        byte baseCharacterAlpha = isFarewell ? (byte)255 : ToAlpha(pose.Opacity);
        bool isCrossfadingExternal = externalClip is not null && externalBlend > 0.001f && externalBlend < 0.995f;
        using var crossfadeGroupPaint = isCrossfadingExternal
            ? new SKPaint { Color = SKColors.White.WithAlpha(baseCharacterAlpha) }
            : null;
        if (crossfadeGroupPaint is not null)
        {
            // Blend premultiplied layers as (1-t)*A + t*B so overlapping opaque pixels remain opaque.
            canvas.SaveLayer(crossfadeGroupPaint);
        }

        if (externalBlend < 0.995f)
        {
            byte normalAlpha = isCrossfadingExternal
                ? ToAlpha(1f - externalBlend)
                : ToAlpha((baseCharacterAlpha / 255f) * (1f - externalBlend));
            spritePaint.Color = SKColors.White.WithAlpha(normalAlpha);
            canvas.Save();
            using var entranceFade = eyes.HasValue && spritePaint.Color.Alpha < 255
                ? new SKPaint { Color = spritePaint.Color } : null;
            if (entranceFade is not null)
            {
                canvas.SaveLayer(entranceFade);
                spritePaint.Color = SKColors.White;
            }
            ApplyCharacterTransform(canvas, pose, anchorX, anchorY);
            if (sprite is null)
            {
                spritePaint.Color = (pose.CharacterId == PetCharacterId.Whale
                    ? new SKColor(92, 162, 236)
                    : new SKColor(156, 112, 236)).WithAlpha((byte)(spritePaint.Color.Alpha * 0.86f));
                canvas.DrawOval(spriteRect, spritePaint);
            }
            else if (!reducedMotion && !isFarewell &&
                _earTailMesh.Draw(
                    canvas, sprite, spriteRect, pose.CharacterId, actualKey, pose,
                    ComputeEarTailGate(pose, externalBlend), SpriteSampling, spritePaint))
            {
            }
            else
            {
                canvas.DrawImage(sprite, spriteRect, SpriteSampling, spritePaint);
            }
            if (eyes is { } pair && sprite is not null)
            {
                _eyeGaze.Draw(canvas, sprite, spriteRect, pair, pose.EyeGazeX, pose.EyeGazeY, SpriteSampling, pose.EyeBlinkAmount);
            }
            if (entranceFade is not null)
            {
                canvas.Restore();
                spritePaint.Color = entranceFade.Color;
            }
            canvas.Restore();
        }

        // Center transparent clips on the normal sprite anchor and cross-fade for 0.22 seconds at the edges.
        if (externalClip is not null && externalBlend > 0.001f)
        {
            var actionFrame = externalClip.SampleFrame(pose.ExternalActionElapsedSec);
            byte actionAlpha = isCrossfadingExternal
                ? ToAlpha(externalBlend)
                : ToAlpha((baseCharacterAlpha / 255f) * externalBlend);
            using var actionPaint = new SKPaint
            {
                IsAntialias = true,
                BlendMode = isCrossfadingExternal ? SKBlendMode.Plus : SKBlendMode.SrcOver,
                Color = SKColors.White.WithAlpha(actionAlpha)
            };
            canvas.Save();
            canvas.Translate(primaryCenterX + 8f * userScale, normalAnchorY);
            canvas.DrawImage(actionFrame, spriteRect, SpriteSampling, actionPaint);
            canvas.Restore();
        }

        if (crossfadeGroupPaint is not null)
        {
            canvas.Restore();
        }

        var kbRect = _desk.DrawKeyboardAndMouse(
            canvas, frame.PrimaryCharacter, primaryCenterX, deskY, userScale,
            pose.MouseRatioX, pose.MouseRatioY, showKeyLabels);

        // Fade out the separately rendered paws in sync with the clip.
        byte dangoHandsAlpha = ToAlpha((baseCharacterAlpha / 255f) * (1f - externalBlend));
        if (usesDangoHands && dangoHandsAlpha > 0)
        {
            DangoHandRenderer.DrawBothHands(
                canvas, _desk, pose, spriteSize, primaryCenterX, deskY, anchorX, anchorY,
                userScale, dangoHandsAlpha);
        }

        if (pose.Activity == CharacterActivity.IdleAction && pose.IdleAction == IdleActionKind.KnockGlass)
        {
            _effects.DrawKnockGlassRipples(
                canvas, frame.PrimaryCharacter, primaryCenterX + 20f * userScale, deskY - 76f * userScale,
                userScale, pose.KnockRipplePhase);
        }

        _effects.DrawParticles(canvas);
        if (pose.IsSleeping)
        {
            _effects.DrawSleepingZzz(canvas, pose.CharacterId, anchorX, deskY, userScale, reducedMotion);
        }
        if (pose.Bubble is { } primaryBubble)
        {
            _effects.DrawSpeechBubble(
                canvas, frame.PrimaryCharacter, primaryBubble, anchorX, primaryBounds.Top + 10f * userScale,
                stageDipWidth, userScale);
        }

        _effects.DrawCompanionBadge(
            canvas, frame.Hud, frame.PrimaryCharacter, primaryCenterX + 8f * userScale,
            stageDipHeight - 8f * userScale, userScale, privacyHotkeyLabel, officeClickThrough);

        _desk.DrawFloatingProjections(canvas, primaryCenterX, deskY, userScale, showKeyLabels, 1f, frame.PrimaryCharacter);
        if (fade is not null) canvas.Restore();

        if (!isFarewell)
        {
            AddCharacterHitZones(hitRegions, frame.PrimaryCharacter, primaryBounds);
            if (!kbRect.IsEmpty)
            {
                hitRegions.Add(new HitRegionRect(
                    "keyboard",
                    frame.PrimaryCharacter,
                    HitZoneType.Keyboard,
                    kbRect.Left, kbRect.Top, kbRect.Width, kbRect.Height));
            }
        }

        canvas.Restore();
        canvas.Flush();

        var info = new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        GCHandle handle = GCHandle.Alloc(_pixelBuffer, GCHandleType.Pinned);
        try
        {
            _surface.ReadPixels(info, handle.AddrOfPinnedObject(), pixelWidth * 4, 0, 0);
        }
        finally
        {
            handle.Free();
        }

        bgraPremulSpan = _pixelBuffer.AsSpan(0, pixelWidth * pixelHeight * 4);
        return hitRegions;
    }

    internal SKPoint GetFaceCenter(in CharacterVisualPose pose, float stageWidth, float stageHeight, float userScale)
    {
        var sprite = _assets.GetSprite(pose.CharacterId, AssetManager.ResolveSpriteKey(pose), out var actualKey);
        var eyes = EyeGazeMesh.GetEyes(pose.CharacterId, actualKey);
        float x = eyes is { } pair ? (pair.Left.X + pair.Right.X) * 0.5f : 260f;
        float y = eyes is { } samePair ? (samePair.Left.Y + samePair.Right.Y) * 0.5f : 350f;
        float localX = (x / 640f - 0.5f) * 216f * userScale * pose.ScaleX;
        float localY = (y / 640f - 1f) * 216f * userScale * pose.ScaleY;
        float radians = pose.TiltDeg * MathF.PI / 180f;
        (float sin, float cos) = MathF.SinCos(radians);
        float centerX = stageWidth * 0.53f + (8f + pose.OffsetXDip) * userScale;
        bool usesDangoHands = sprite is not null && DangoHandRenderer.UsesDangoHands(actualKey);
        float anchorY = CharacterAnchorY(stageHeight - 94f * userScale, userScale, pose, usesDangoHands);
        return new SKPoint(centerX + localX * cos - localY * sin, anchorY + localX * sin + localY * cos);
    }

    internal static float CharacterAnchorY(float deskY, float userScale, in CharacterVisualPose pose, bool hasForeground)
    {
        float baseDrop = 8f;
        if (hasForeground)
        {
            bool whaleSweat = pose.CharacterId == PetCharacterId.Whale
                && (pose.IsSweating || pose.Expression == CharacterExpression.Sweat);
            baseDrop = pose.CharacterId == PetCharacterId.Astra
                ? 16.5f
                : (whaleSweat ? 15.5f : 10f);
        }
        return deskY + (baseDrop + pose.OffsetYDip) * userScale;
    }

    private static void ApplyCharacterTransform(SKCanvas canvas, in CharacterVisualPose pose, float x, float y)
    {
        canvas.Translate(x, y);
        canvas.RotateDegrees(pose.TiltDeg);
        canvas.Scale(pose.ScaleX, pose.ScaleY);
    }

    private static float ComputeEarTailGate(in CharacterVisualPose pose, float externalBlend)
    {
        float poseBlend = Math.Clamp(pose.EarTailBlend, 0f, 1f);
        float maxAllowed = 1f - Math.Clamp(externalBlend, 0f, 1f);
        if (poseBlend <= 0.001f || maxAllowed <= 0.001f)
        {
            return 0f;
        }
        return poseBlend > maxAllowed + 0.001f ? maxAllowed : 1f;
    }

    private static byte ToAlpha(float opacity) => (byte)(Math.Clamp(opacity, 0f, 1f) * 255f);

    private static void AddCharacterHitZones(List<HitRegionRect> regions, PetCharacterId characterId, SKRect bounds)
    {
        float w = bounds.Width;
        float h = bounds.Height;

        regions.Add(new HitRegionRect(
            "main_head", characterId, HitZoneType.PetHead,
            bounds.Left + w * 0.14f, bounds.Top + h * 0.06f, w * 0.72f, h * 0.36f));

        regions.Add(new HitRegionRect(
            "main_cheek", characterId, HitZoneType.PokeCheek,
            bounds.Left + w * 0.22f, bounds.Top + h * 0.42f, w * 0.56f, h * 0.20f));

        regions.Add(new HitRegionRect(
            "main_tail", characterId, HitZoneType.TouchTailOrEar,
            bounds.Right - w * 0.22f, bounds.Top + h * 0.54f, w * 0.34f, h * 0.38f));

        regions.Add(new HitRegionRect(
            "main_body", characterId, HitZoneType.DragBody,
            bounds.Left + w * 0.08f, bounds.Top + h * 0.28f, w * 0.84f, h * 0.70f));
    }

    private void EnsureSurface(int width, int height)
    {
        if (_surface is not null && _bufferWidth == width && _bufferHeight == height)
        {
            return;
        }

        _surface?.Dispose();
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        _surface = SKSurface.Create(info);
        _bufferWidth = width;
        _bufferHeight = height;

        int requiredBytes = width * height * 4;
        if (_pixelBuffer.Length < requiredBytes)
        {
            _pixelBuffer = new byte[requiredBytes];
        }
    }

    public void Dispose()
    {
        _earTailMesh.Dispose();
        _surface?.Dispose();
        _surface = null;
    }
}
