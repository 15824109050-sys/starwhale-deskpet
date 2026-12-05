using SkiaSharp;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.Rendering;

internal static class DangoHandRenderer
{
    internal static bool UsesDangoHands(string spriteKey) =>
        spriteKey is "normal" or "sweat";

    internal static void DrawBothHands(
        SKCanvas canvas,
        DeskAndKeyboardRenderer desk,
        in CharacterVisualPose pose,
        float spriteSize,
        float primaryCenterX,
        float deskY,
        float anchorX,
        float anchorY,
        float userScale,
        byte alpha)
    {
        if (alpha == 0) return;

        bool activeTyping = pose.Activity is CharacterActivity.Typing or CharacterActivity.Startled;
        bool leftStriking = activeTyping
            && pose.LeftHandCycle is >= 0f and <= 1f
            && KeyboardLayout63.IsValidIndex(pose.LeftHandKeyIndex);
        bool rightStriking = activeTyping
            && pose.RightHandCycle is >= 0f and <= 1f
            && KeyboardLayout63.IsValidIndex(pose.RightHandKeyIndex);

        DrawSingleDangoHand(
            canvas, desk, pose, isLeft: true, leftStriking, pose.LeftHandCycle, pose.LeftHandKeyIndex,
            spriteSize, primaryCenterX, deskY, anchorX, anchorY, userScale, alpha);
        DrawSingleDangoHand(
            canvas, desk, pose, isLeft: false, rightStriking, pose.RightHandCycle, pose.RightHandKeyIndex,
            spriteSize, primaryCenterX, deskY, anchorX, anchorY, userScale, alpha);
    }

    private static void DrawSingleDangoHand(
        SKCanvas canvas,
        DeskAndKeyboardRenderer desk,
        in CharacterVisualPose pose,
        bool isLeft,
        bool isStriking,
        float handCycle,
        int keyIndex,
        float spriteSize,
        float primaryCenterX,
        float deskY,
        float anchorX,
        float anchorY,
        float userScale,
        byte alpha)
    {
        bool isWhale = pose.CharacterId == PetCharacterId.Whale;
        bool isWhaleSweat = isWhale && (pose.IsSweating || pose.Expression == CharacterExpression.Sweat);

        (float restPx, float restPy) = (isWhale, isLeft) switch
        {
            (true, true) => (294f, isWhaleSweat ? 572f : 588f),
            (true, false) => (182f, isWhaleSweat ? 565f : 581f),
            (false, true) => (385f, 571f),
            _ => (228f, 562f)
        };

        SKPoint restPaw = SpritePixelToStageDip(restPx, restPy, spriteSize, pose, anchorX, anchorY);
        SKPoint pawCenter = restPaw;
        float squashX = 1f;
        float squashY = 1f;
        float pawTiltDeg = pose.TiltDeg + (isLeft ? -2.0f : 4.0f);
        float contactShadowStrength = 0.20f;
        float shadowOffsetY = 0f;

        if (isStriking)
        {
            SKPoint keyCenter = desk.GetKeyStageCenter(keyIndex, primaryCenterX, deskY, userScale);
            float rawDx = keyCenter.X - restPaw.X;
            float rawDy = keyCenter.Y - restPaw.Y;

            float targetDx = Math.Clamp(rawDx, -128f * userScale, 128f * userScale);
            float targetDy = Math.Clamp(rawDy, 2.0f * userScale, 76f * userScale);

            float reach = ComputeStrikeReach(handCycle);
            float arcPhase = MathF.Sin(reach * MathF.PI);
            float jumpDist = MathF.Sqrt(targetDx * targetDx + targetDy * targetDy);
            float arcLift = -Math.Clamp(4.4f * userScale + jumpDist * 0.11f, 4.4f * userScale, 9.8f * userScale) * arcPhase;
            pawCenter = new SKPoint(
                restPaw.X + targetDx * reach,
                restPaw.Y + targetDy * reach + arcLift);

            float contactDist = (handCycle - CharacterController.HandContactCycle) / 0.13f;
            float contactPulse = MathF.Exp(-contactDist * contactDist);
            float airStretch = MathF.Max(0f, arcPhase * (1f - contactPulse));
            squashX = 1f + 0.18f * contactPulse - 0.05f * airStretch;
            squashY = 1f - 0.16f * contactPulse + 0.05f * airStretch;

            float flightTilt = Math.Clamp(
                MathF.Atan2(-targetDx, MathF.Max(10f * userScale, targetDy)) * (180f / MathF.PI) * 0.34f,
                -11f, 11f);
            pawTiltDeg = flightTilt * (1f - 0.45f * contactPulse) + 3.5f * contactPulse;

            contactShadowStrength = 0.13f * (1f - 0.45f * airStretch) + 0.21f * contactPulse;
            shadowOffsetY = -arcLift * 0.22f;
        }

        SKColor strokeColor = isWhale
            ? new SKColor(52, 86, 148, alpha)
            : new SKColor(88, 58, 152, alpha);
        float strokeWidth = 1.75f * userScale;

        DrawMochiPawBall(
            canvas, pawCenter, pawTiltDeg, squashX, squashY,
            contactShadowStrength, shadowOffsetY, isWhale, userScale, alpha, strokeColor, strokeWidth);
    }

    private static void DrawMochiPawBall(
        SKCanvas canvas,
        SKPoint center,
        float tiltDeg,
        float squashX,
        float squashY,
        float contactShadowStrength,
        float shadowOffsetY,
        bool isWhale,
        float userScale,
        byte alpha,
        SKColor strokeColor,
        float strokeWidth)
    {
        float rx = 8.8f * userScale * squashX;
        float ry = 7.0f * userScale * squashY;

        byte shadowAlpha = (byte)Math.Clamp(alpha * contactShadowStrength, 0f, 88f);
        if (shadowAlpha > 2)
        {
            SKColor shadowColor = isWhale
                ? new SKColor(116, 158, 216, shadowAlpha)
                : new SKColor(144, 120, 214, shadowAlpha);
            using var shadowPaint = new SKPaint
            {
                IsAntialias = true,
                Color = shadowColor
            };
            float sx = rx * 0.94f;
            float sy = ry * 0.34f;
            float cy = center.Y + ry * 0.80f + shadowOffsetY;
            canvas.DrawOval(new SKRect(center.X - sx, cy - sy, center.X + sx, cy + sy), shadowPaint);
        }

        canvas.Save();
        canvas.Translate(center.X, center.Y);
        canvas.RotateDegrees(tiltDeg);

        using var pawPath = new SKPath();
        pawPath.MoveTo(0f, -ry);
        pawPath.CubicTo(rx * 0.78f, -ry, rx, -ry * 0.42f, rx, ry * 0.14f);
        pawPath.CubicTo(rx, ry * 0.78f, rx * 0.58f, ry, 0f, ry);
        pawPath.CubicTo(-rx * 0.58f, ry, -rx, ry * 0.78f, -rx, ry * 0.14f);
        pawPath.CubicTo(-rx, -ry * 0.42f, -rx * 0.78f, -ry, 0f, -ry);
        pawPath.Close();

        SKColor innerCream = isWhale
            ? new SKColor(255, 250, 247, alpha)
            : new SKColor(255, 249, 247, alpha);
        SKColor edgeBlush = isWhale
            ? new SKColor(255, 226, 230, alpha)
            : new SKColor(255, 222, 231, alpha);

        using var pawShader = SKShader.CreateRadialGradient(
            new SKPoint(-rx * 0.18f, -ry * 0.25f),
            MathF.Max(rx, ry) * 1.25f,
            [innerCream, edgeBlush],
            [0.15f, 1.0f],
            SKShaderTileMode.Clamp);
        using var fill = new SKPaint { IsAntialias = true, Shader = pawShader };
        canvas.DrawPath(pawPath, fill);

        using var blushPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(255, 194, 212, (byte)(alpha * 0.42f))
        };
        canvas.DrawOval(new SKRect(-rx * 0.48f, ry * 0.08f, rx * 0.48f, ry * 0.68f), blushPaint);

        using var highlight = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(255, 255, 255, (byte)(alpha * 0.78f))
        };
        canvas.DrawOval(new SKRect(-rx * 0.50f, -ry * 0.62f, -rx * 0.08f, -ry * 0.24f), highlight);

        using var border = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round,
            StrokeWidth = strokeWidth,
            Color = strokeColor
        };
        canvas.DrawPath(pawPath, border);

        canvas.Restore();
    }

    private static float ComputeStrikeReach(float cycle)
    {
        float c = Math.Clamp(cycle, 0f, 1f);
        if (c <= CharacterController.HandContactCycle)
        {
            float t = c / CharacterController.HandContactCycle;
            float smooth = t * t * (3f - 2f * t);
            return 0.35f * smooth + 0.65f * (1f - MathF.Pow(1f - t, 2.2f));
        }

        float back = (c - CharacterController.HandContactCycle) / (1f - CharacterController.HandContactCycle);
        float easeBack = back * back * (3f - 2f * back);
        return 1f - easeBack;
    }

    internal static SKPoint SpritePixelToStageDip(
        float px, float py, float spriteSize, in CharacterVisualPose pose, float anchorX, float anchorY)
    {
        float lx = (px / 640f - 0.5f) * spriteSize * pose.ScaleX;
        float ly = (py / 640f - 1f) * spriteSize * pose.ScaleY;
        float rad = pose.TiltDeg * MathF.PI / 180f;
        (float sin, float cos) = MathF.SinCos(rad);
        return new SKPoint(anchorX + lx * cos - ly * sin, anchorY + lx * sin + ly * cos);
    }
}
