using SkiaSharp;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.Rendering;

public sealed class DeskAndKeyboardRenderer
{
    private struct KeyVisualState
    {
        public float Press;
        public float Glow;
    }

    private struct KeyGeometry
    {
        public SKRect LocalRect;
        public SKPoint Center;
    }

    private struct FloatingKeyProjection
    {
        public int KeyIndex;
        public float Age;
    }

    private readonly KeyVisualState[] _keys = new KeyVisualState[KeyboardLayout63.Keys.Length];
    private readonly KeyGeometry[] _geometries = new KeyGeometry[KeyboardLayout63.Keys.Length];
    private readonly List<FloatingKeyProjection> _projections = new(24);

    private const float FirstKeyRowTop = 11.0f;
    private const float KeyboardAngle = 4.5f;
    private const float KeyboardSkewX = -0.22f;
    private const float KeyboardOffsetX = 13f;
    private static readonly SKMatrix KeyboardTransform = SKMatrix.CreateTranslation(KeyboardOffsetX, 0f)
        .PreConcat(SKMatrix.CreateRotationDegrees(KeyboardAngle))
        .PreConcat(SKMatrix.CreateSkew(KeyboardSkewX, 0f));
    private const float ProjectionLifetime = 0.72f;
    private float _mouseClickGlow;
    private float _ambientPhase;
    private float _smoothedMouseX = 0.5f;
    private float _smoothedMouseY = 0.5f;
    private float _lastDt = 0.016f;

    private static readonly SKTypeface KeyLabelTypeface =
        SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
        ?? SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
        ?? SKTypeface.Default;

    public DeskAndKeyboardRenderer()
    {
        PrecomputeKeyGeometries();
    }

    private void PrecomputeKeyGeometries()
    {
        const float kbInnerLeft = -104f;
        const float kbInnerRight = 104f;
        const float rowH = 8.1f;
        const float rowGap = 1.2f;
        const float colGap = 1.85f;

        for (int row = 0; row < 5; row++)
        {
            var rowKeys = KeyboardLayout63.Keys.Where(k => k.Row == row).ToArray();
            float totalUnits = rowKeys.Sum(k => k.WidthUnits);
            float availW = (kbInnerRight - kbInnerLeft) - colGap * (rowKeys.Length - 1);
            int visualRow = 4 - row;
            float y = FirstKeyRowTop + visualRow * (rowH + rowGap);
            float x = kbInnerLeft;

            for (int i = rowKeys.Length - 1; i >= 0; i--)
            {
                var spec = rowKeys[i];
                float w = availW * (spec.WidthUnits / totalUnits);
                var rect = new SKRect(x, y, x + w, y + rowH);
                _geometries[spec.Index] = new KeyGeometry
                {
                    LocalRect = rect,
                    Center = new SKPoint(rect.MidX, rect.MidY)
                };
                x += w + colGap;
            }
        }
    }

    internal SKRect GetKeyLocalRect(int keyIndex)
    {
        int clamped = KeyboardLayout63.IsValidIndex(keyIndex) ? keyIndex : KeyboardLayout63.SpaceKeyIndex;
        return _geometries[clamped].LocalRect;
    }

    public void OnKeyPulses(int[]? pressedKeyIndices, bool mouseClicked, bool reducedMotion)
    {
        if (mouseClicked) _mouseClickGlow = 1f;
        if (pressedKeyIndices is null) return;

        foreach (int idx in pressedKeyIndices)
        {
            if (KeyboardLayout63.IsValidIndex(idx)) TriggerKey(idx, reducedMotion);
        }
    }

    public void Update(float dt)
    {
        _lastDt = Math.Clamp(dt, 0.001f, 0.05f);
        _ambientPhase += dt;
        _mouseClickGlow = MathF.Max(0f, _mouseClickGlow - dt * 4.5f);

        for (int i = 0; i < _keys.Length; i++)
        {
            _keys[i].Press = MathF.Max(0f, _keys[i].Press - dt * 9.0f);
            _keys[i].Glow = MathF.Max(0f, _keys[i].Glow - dt * 3.4f);
        }

        for (int i = _projections.Count - 1; i >= 0; i--)
        {
            var p = _projections[i];
            p.Age += dt;
            if (p.Age >= ProjectionLifetime)
            {
                _projections.RemoveAt(i);
            }
            else
            {
                _projections[i] = p;
            }
        }

    }

    public void DrawCozyChairCushion(
        SKCanvas canvas, PetCharacterId theme, float roleCenterX, float deskY, float unitScale,
        float chairTiltDeg, float opacity)
    {
        bool isWhale = theme == PetCharacterId.Whale;
        byte alpha = (byte)(Math.Clamp(opacity, 0f, 1f) * 255f);
        var top = isWhale ? new SKColor(213, 242, 255, alpha) : new SKColor(244, 224, 255, alpha);
        var bottom = isWhale ? new SKColor(133, 184, 230, alpha) : new SKColor(180, 143, 226, alpha);
        using var gradient = SKShader.CreateLinearGradient(
            new SKPoint(0, -108f), new SKPoint(0, 0f), [top, bottom], SKShaderTileMode.Clamp);
        using var fill = new SKPaint { IsAntialias = true, Shader = gradient };
        using var seam = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.7f,
            Color = isWhale ? new SKColor(90, 133, 182, alpha) : new SKColor(127, 91, 177, alpha)
        };

        canvas.Save();
        canvas.Translate(roleCenterX, deskY - 10f * unitScale);
        canvas.Scale(unitScale);
        canvas.ClipRect(new SKRect(-100, -140, 100, 0), antialias: true);
        canvas.RotateDegrees(chairTiltDeg);
        var back = new SKRect(-73f, -114f, 73f, 1f);
        canvas.DrawRoundRect(back, 34f, 34f, fill);
        canvas.DrawRoundRect(back, 34f, 34f, seam);
        seam.Color = new SKColor(255, 255, 255, (byte)(alpha * 0.48f));
        canvas.DrawRoundRect(new SKRect(-68f, -109f, 68f, -4f), 30f, 30f, seam);
        canvas.Restore();
    }

    public void DrawChairBack(SKCanvas canvas, PetCharacterId theme, float centerX, float deskY, float unitScale, float bobOffset)
    {
        canvas.Save();
        canvas.Translate(centerX, deskY - 72f * unitScale + bobOffset * 0.2f);
        canvas.Scale(unitScale);

        if (theme == PetCharacterId.Whale)
        {
            using var aura = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateRadialGradient(
                    new SKPoint(0, 8), 88f,
                    [new SKColor(156, 218, 255, 72), new SKColor(96, 168, 238, 24), new SKColor(96, 168, 238, 0)],
                    [0f, 0.65f, 1f],
                    SKShaderTileMode.Clamp)
            };
            canvas.DrawCircle(0, 8, 88f, aura);

            using var ripple = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f,
                Color = new SKColor(178, 228, 255, 115)
            };
            canvas.Save();
            canvas.RotateDegrees(MathF.Sin(_ambientPhase * 0.8f) * 3.5f);
            canvas.DrawOval(new SKRect(-82, -46, 82, 50), ripple);
            canvas.Restore();
        }
        else
        {
            using var aura = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateRadialGradient(
                    new SKPoint(0, 8), 90f,
                    [new SKColor(172, 132, 248, 72), new SKColor(118, 86, 216, 22), new SKColor(118, 86, 216, 0)],
                    [0f, 0.65f, 1f],
                    SKShaderTileMode.Clamp)
            };
            canvas.DrawCircle(0, 8, 90f, aura);

            using var ringGlow = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.8f,
                Color = new SKColor(246, 208, 116, 150)
            };
            canvas.Save();
            canvas.RotateDegrees(MathF.Sin(_ambientPhase * 0.9f) * 5f);
            canvas.DrawOval(new SKRect(-86, -44, 86, 48), ringGlow);
            canvas.Restore();
        }

        canvas.Restore();
    }

    public SKRect DrawKeyboardAndMouse(
        SKCanvas canvas,
        PetCharacterId theme,
        float centerX,
        float deskY,
        float unitScale,
        float mouseRatioX,
        float mouseRatioY,
        bool showKeyLabels)
    {
        bool isWhale = theme == PetCharacterId.Whale;
        canvas.Save();
        canvas.Translate(centerX, deskY);
        canvas.Scale(unitScale);

        using var shadowPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(24, 30, 52, 50),
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6.5f)
        };
        canvas.Save();
        canvas.RotateDegrees(KeyboardAngle, -14f, 50f);
        canvas.DrawOval(new SKRect(-150, 36, 122, 64), shadowPaint);
        canvas.Restore();

        float mouseBlend = 1f - MathF.Exp(-12f * _lastDt);
        _smoothedMouseX += (Math.Clamp(mouseRatioX, 0f, 1f) - _smoothedMouseX) * mouseBlend;
        _smoothedMouseY += (Math.Clamp(mouseRatioY, 0f, 1f) - _smoothedMouseY) * mouseBlend;
        float mx = -130f + (_smoothedMouseX - 0.5f) * 10f;
        float my = 26f + (_smoothedMouseY - 0.5f) * 8f;
        DrawCustomMouse(canvas, theme, mx, my);

        canvas.Save();
        ApplyKeyboardTransform(canvas);

        var sideRect = new SKRect(-110f, -2.0f, 110f, 62.0f);
        var topRect = new SKRect(-110f, -5.4f, 110f, 58.6f);

        using var sidePaint = new SKPaint
        {
            IsAntialias = true,
            Color = isWhale ? new SKColor(116, 154, 212) : new SKColor(118, 90, 188)
        };
        using var topPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(-110, -10), new SKPoint(110, 62),
                isWhale
                    ? [new SKColor(246, 251, 255), new SKColor(220, 238, 255)]
                    : [new SKColor(246, 240, 255), new SKColor(228, 214, 252)],
                SKShaderTileMode.Clamp)
        };
        using var outerStroke = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            Color = isWhale ? new SKColor(68, 96, 154) : new SKColor(92, 62, 148)
        };

        canvas.DrawRoundRect(sideRect, 9f, 9f, sidePaint);
        canvas.DrawRoundRect(sideRect, 9f, 9f, outerStroke);
        canvas.DrawRoundRect(topRect, 9f, 9f, topPaint);
        canvas.DrawRoundRect(topRect, 9f, 9f, outerStroke);

        DrawAll63Keys(canvas, theme, showKeyLabels);

        canvas.Restore();
        canvas.Restore();

        var keyboardBounds = KeyboardTransform.MapRect(SKRect.Union(topRect, sideRect));
        keyboardBounds.Inflate(1f, 1f);
        return new SKRect(
            centerX - 152f * unitScale,
            deskY + keyboardBounds.Top * unitScale,
            centerX + MathF.Max(126f, keyboardBounds.Right) * unitScale,
            deskY + keyboardBounds.Bottom * unitScale);
    }

    private void DrawAll63Keys(SKCanvas canvas, PetCharacterId theme, bool showKeyLabels)
    {
        bool isWhale = theme == PetCharacterId.Whale;

        using var keyStroke = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.0f,
            Color = isWhale ? new SKColor(88, 118, 168, 200) : new SKColor(102, 76, 156, 200)
        };
        using var sideShadow = new SKPaint
        {
            IsAntialias = true,
            Color = isWhale ? new SKColor(156, 188, 228, 190) : new SKColor(168, 146, 214, 190)
        };
        using var latinFont = new SKFont(KeyLabelTypeface, 5.7f);
        using var wideFont = new SKFont(KeyLabelTypeface, 4.7f);

        for (int i = 0; i < KeyboardLayout63.Keys.Length; i++)
        {
            var spec = KeyboardLayout63.Keys[i];
            var baseRect = _geometries[i].LocalRect;
            float press = _keys[i].Press;
            float glow = _keys[i].Glow;
            float dy = press * 2.0f;

            var underRect = new SKRect(baseRect.Left, baseRect.Top + 1.5f + dy * 0.4f, baseRect.Right, baseRect.Bottom + 1.5f);
            canvas.DrawRoundRect(underRect, 2.3f, 2.3f, sideShadow);

            var capRect = new SKRect(baseRect.Left, baseRect.Top + dy, baseRect.Right, baseRect.Bottom + dy);
            using var keyFill = new SKPaint { IsAntialias = true, Color = ResolveKeyFill(isWhale, spec.Accent) };
            canvas.DrawRoundRect(capRect, 2.3f, 2.3f, keyFill);
            canvas.DrawRoundRect(capRect, 2.3f, 2.3f, keyStroke);

            if (glow > 0.02f)
            {
                SKColor glowTop = isWhale
                    ? new SKColor(236, 250, 255, (byte)(glow * 175))
                    : new SKColor(246, 238, 255, (byte)(glow * 175));
                SKColor glowBottom = isWhale
                    ? new SKColor(146, 214, 255, (byte)(glow * 196))
                    : new SKColor(204, 174, 255, (byte)(glow * 196));
                SKColor glowEdge = isWhale
                    ? new SKColor(68, 158, 234, (byte)(glow * 218))
                    : new SKColor(238, 190, 108, (byte)(glow * 218));

                using var gradient = SKShader.CreateLinearGradient(
                    new SKPoint(0, capRect.Top), new SKPoint(0, capRect.Bottom),
                    [glowTop, glowBottom],
                    SKShaderTileMode.Clamp);
                using var highlight = new SKPaint { IsAntialias = true, Shader = gradient };
                using var edge = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1f,
                    Color = glowEdge
                };
                canvas.DrawRoundRect(capRect, 2.3f, 2.3f, highlight);
                canvas.DrawRoundRect(capRect, 2.3f, 2.3f, edge);
            }

            if (showKeyLabels)
            {
                if (spec.Index == KeyboardLayout63.SpaceKeyIndex)
                {
                    using var barPaint = new SKPaint
                    {
                        IsAntialias = true,
                        Style = SKPaintStyle.Stroke,
                        StrokeWidth = 1.15f,
                        StrokeCap = SKStrokeCap.Round,
                        Color = isWhale ? new SKColor(92, 126, 174, 165) : new SKColor(118, 86, 168, 165)
                    };
                    canvas.DrawLine(capRect.MidX - 9.5f, capRect.MidY, capRect.MidX + 9.5f, capRect.MidY, barPaint);
                }
                else
                {
                    string capLabel = FormatCompactKeycapLabel(spec);
                    var font = capLabel.Length > 1 ? wideFont : latinFont;
                    float tw = font.MeasureText(capLabel);
                    using var txtPaint = new SKPaint
                    {
                        IsAntialias = true,
                        Color = isWhale ? new SKColor(66, 92, 138, 185) : new SKColor(88, 62, 136, 185)
                    };
                    canvas.DrawText(capLabel, capRect.MidX - tw * 0.5f, capRect.MidY + font.Size * 0.35f, font, txtPaint);
                }
            }
        }
    }

    private static string FormatCompactKeycapLabel(in KeyCapSpec spec) => spec.Label switch
    {
        "Back" => "Bk",
        "Shift" => "Sh",
        "Caps" => "Cp",
        "Enter" => "Ent",
        "Ctrl" => "Ct",
        "Alt" => "Al",
        _ => spec.Label
    };

    private static SKColor ResolveKeyFill(bool isWhale, KeyCapAccent accent)
    {
        if (isWhale)
        {
            return accent switch
            {
                KeyCapAccent.Modifier => new SKColor(220, 238, 255),
                KeyCapAccent.AccentA  => new SKColor(186, 230, 252),
                KeyCapAccent.AccentB  => new SKColor(172, 218, 252),
                KeyCapAccent.Space    => new SKColor(202, 236, 255),
                KeyCapAccent.Arrow    => new SKColor(186, 230, 252),
                _                     => new SKColor(253, 254, 255)
            };
        }

        return accent switch
        {
            KeyCapAccent.Modifier => new SKColor(232, 218, 255),
            KeyCapAccent.AccentA  => new SKColor(216, 198, 255),
            KeyCapAccent.AccentB  => new SKColor(255, 228, 176),
            KeyCapAccent.Space    => new SKColor(228, 208, 255),
            KeyCapAccent.Arrow    => new SKColor(216, 198, 255),
            _                     => new SKColor(253, 251, 255)
        };
    }

    public SKPoint GetKeyStageCenter(int keyIndex, float centerX, float deskY, float unitScale)
    {
        int clamped = KeyboardLayout63.IsValidIndex(keyIndex) ? keyIndex : KeyboardLayout63.SpaceKeyIndex;
        var geom = _geometries[clamped];
        var center = KeyboardTransform.MapPoint(geom.Center.X, geom.Center.Y + _keys[clamped].Press * 2.0f);
        return new SKPoint(centerX + center.X * unitScale, deskY + center.Y * unitScale);
    }

    public void DrawFloatingProjections(
        SKCanvas canvas, float centerX, float deskY, float unitScale, bool showKeyLabels, float stageOpacity,
        PetCharacterId theme = PetCharacterId.Whale)
    {
        if (_projections.Count == 0 || stageOpacity <= 0f) return;

        bool isWhale = theme == PetCharacterId.Whale;
        canvas.Save();
        canvas.Translate(centerX, deskY);
        canvas.Scale(unitScale);
        ApplyKeyboardTransform(canvas);
        using var latinFont = new SKFont(KeyLabelTypeface, 11.4f);
        using var wideFont = new SKFont(KeyLabelTypeface, 8.2f);
        using var trailBlur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2.6f);
        using var softGlowBlur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4.2f);
        using var effectPaint = new SKPaint { IsAntialias = true };
        using var outerStroke = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.65f,
            StrokeJoin = SKStrokeJoin.Round
        };
        using var innerHighlight = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 0.9f
        };
        using var beam = new SKPath();

        foreach (var projection in _projections)
        {
            int index = projection.KeyIndex;
            var geometry = _geometries[index];
            var spec = KeyboardLayout63.Keys[index];
            bool isSpace = index == KeyboardLayout63.SpaceKeyIndex;
            float originX = geometry.Center.X;
            float originY = geometry.Center.Y + _keys[index].Press * 2f;
            float t = Math.Clamp(projection.Age / ProjectionLifetime, 0f, 1f);
            float easeOut = 1f - MathF.Pow(1f - t, 2.5f);
            float popScale = t < 0.12f
                ? 0.86f + (t / 0.12f) * 0.22f
                : 1.08f - Math.Min(1f, (t - 0.12f) / 0.30f) * 0.06f;

            float alpha = Math.Min(1f, t / 0.08f) * MathF.Pow(1f - t, 0.92f) * stageOpacity;
            float driftX = ((index % 3) - 1) * 2.2f * easeOut;
            float x = originX + driftX;
            float liftY = originY - 12.5f - easeOut * 22.5f;
            float halfWidth = Math.Max(11.2f, Math.Min(28f, geometry.LocalRect.Width * 0.74f)) * popScale;
            float halfHeight = (isSpace ? 7.6f : 9.2f) * popScale;

            float baseHalfWidth = Math.Max(6.5f, Math.Min(halfWidth * 0.68f, geometry.LocalRect.Width * 0.46f));
            float beamTopY = liftY + halfHeight * 0.55f;
            beam.Rewind();
            beam.MoveTo(x - halfWidth * 0.92f, beamTopY);
            beam.LineTo(x + halfWidth * 0.92f, beamTopY);
            beam.LineTo(originX + baseHalfWidth, originY + 2f);
            beam.LineTo(originX - baseHalfWidth, originY + 2f);
            beam.Close();
            SKColor beamTop = isWhale
                ? new SKColor(126, 212, 255, (byte)(alpha * 218))
                : new SKColor(198, 162, 255, (byte)(alpha * 218));
            SKColor beamBottom = isWhale
                ? new SKColor(180, 234, 255, (byte)(alpha * 98))
                : new SKColor(255, 218, 138, (byte)(alpha * 112));
            using var beamGradient = SKShader.CreateLinearGradient(
                new SKPoint(x, beamTopY), new SKPoint(originX, originY + 2f),
                [beamTop, beamBottom],
                SKShaderTileMode.Clamp);
            effectPaint.Shader = beamGradient;
            effectPaint.Color = SKColors.White;
            effectPaint.MaskFilter = trailBlur;
            canvas.DrawPath(beam, effectPaint);
            effectPaint.MaskFilter = null;
            effectPaint.Shader = null;

            var glowRect = new SKRect(x - halfWidth - 2f, liftY - halfHeight - 1.5f, x + halfWidth + 2f, liftY + halfHeight + 3.5f);
            effectPaint.Color = isWhale
                ? new SKColor(118, 206, 255, (byte)(alpha * 140))
                : new SKColor(204, 168, 255, (byte)(alpha * 140));
            effectPaint.MaskFilter = softGlowBlur;
            canvas.DrawRoundRect(glowRect, 5.5f, 5.5f, effectPaint);
            effectPaint.MaskFilter = null;

            canvas.Save();
            float tilt = ((index % 2 == 0) ? -2.2f : 2.2f) * (0.4f + 0.6f * easeOut);
            canvas.Translate(x, liftY);
            canvas.RotateDegrees(tilt);

            var topCap = new SKRect(-halfWidth * 0.90f, -halfHeight, halfWidth * 0.90f, halfHeight * 0.78f);
            var bottomBase = new SKRect(-halfWidth, -halfHeight * 0.72f, halfWidth, halfHeight + 2.6f);

            SKColor skirtTop = isWhale
                ? new SKColor(194, 230, 255, (byte)(alpha * 250))
                : new SKColor(226, 206, 255, (byte)(alpha * 250));
            SKColor skirtBottom = isWhale
                ? new SKColor(142, 194, 242, (byte)(alpha * 250))
                : new SKColor(186, 154, 238, (byte)(alpha * 250));
            using var skirtGrad = SKShader.CreateLinearGradient(
                new SKPoint(0, bottomBase.Top), new SKPoint(0, bottomBase.Bottom),
                [skirtTop, skirtBottom],
                SKShaderTileMode.Clamp);
            effectPaint.Shader = skirtGrad;
            effectPaint.Color = SKColors.White;
            canvas.DrawRoundRect(bottomBase, 4.6f, 4.6f, effectPaint);
            effectPaint.Shader = null;

            outerStroke.Color = isWhale
                ? new SKColor(48, 86, 148, (byte)(alpha * 245))
                : new SKColor(82, 54, 138, (byte)(alpha * 245));
            canvas.DrawRoundRect(bottomBase, 4.6f, 4.6f, outerStroke);

            SKColor capTop = isWhale
                ? new SKColor(250, 254, 255, (byte)(alpha * 255))
                : new SKColor(253, 250, 255, (byte)(alpha * 255));
            SKColor capBottom = isWhale
                ? new SKColor(220, 242, 255, (byte)(alpha * 255))
                : new SKColor(238, 226, 255, (byte)(alpha * 255));
            using var topGrad = SKShader.CreateLinearGradient(
                new SKPoint(0, topCap.Top), new SKPoint(0, topCap.Bottom),
                [capTop, capBottom],
                SKShaderTileMode.Clamp);
            effectPaint.Shader = topGrad;
            effectPaint.Color = SKColors.White;
            canvas.DrawRoundRect(topCap, 3.8f, 3.8f, effectPaint);
            effectPaint.Shader = null;

            innerHighlight.Color = isWhale
                ? new SKColor(158, 212, 248, (byte)(alpha * 215))
                : new SKColor(246, 208, 138, (byte)(alpha * 218));
            canvas.DrawRoundRect(topCap, 3.8f, 3.8f, innerHighlight);

            if (showKeyLabels)
            {
                var font = spec.Label.Length > 1 ? wideFont : latinFont;
                float width = font.MeasureText(spec.Label);
                float textX = -width * 0.5f;
                float textY = topCap.MidY + font.Size * 0.36f;
                effectPaint.Color = isWhale
                    ? new SKColor(36, 68, 118, (byte)(alpha * 255))
                    : new SKColor(64, 42, 114, (byte)(alpha * 255));
                canvas.DrawText(spec.Label, textX, textY, font, effectPaint);
            }

            canvas.Restore();
        }

        canvas.Restore();
    }

    internal static void ClipAboveKeycaps(SKCanvas canvas, float centerX, float deskY, float scale)
    {
        float angle = KeyboardAngle * MathF.PI / 180f;
        float rise = MathF.Tan(angle);
        float pivotX = centerX + KeyboardOffsetX * scale;
        float rowY = deskY + (FirstKeyRowTop - 0.5f) * scale / MathF.Cos(angle);
        float span = 400f * scale;
        using var clip = new SKPath();
        clip.MoveTo(pivotX - span, rowY - span);
        clip.LineTo(pivotX + span, rowY - span);
        clip.LineTo(pivotX + span, rowY + rise * span);
        clip.LineTo(pivotX - span, rowY - rise * span);
        clip.Close();
        canvas.ClipPath(clip, antialias: true);
    }

    private static void ApplyKeyboardTransform(SKCanvas canvas) => canvas.Concat(KeyboardTransform);

    private void DrawCustomMouse(SKCanvas canvas, PetCharacterId theme, float mx, float my)
    {
        bool isWhale = theme == PetCharacterId.Whale;
        canvas.Save();
        canvas.Translate(mx, my);
        canvas.RotateDegrees(12.5f);

        float bounce = 1f - _mouseClickGlow * 0.08f;
        canvas.Scale(bounce, bounce);

        var bodyRect = new SKRect(-13, -19, 13, 18);
        using var bodyFill = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, -19), new SKPoint(0, 18),
                isWhale
                    ? [new SKColor(170, 214, 250), new SKColor(220, 242, 255)]
                    : [new SKColor(206, 176, 246), new SKColor(248, 228, 255)],
                SKShaderTileMode.Clamp)
        };
        using var stroke = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.9f,
            Color = isWhale ? new SKColor(68, 96, 154) : new SKColor(92, 62, 148)
        };

        canvas.DrawRoundRect(bodyRect, 12, 12, bodyFill);
        canvas.DrawRoundRect(bodyRect, 12, 12, stroke);

        canvas.DrawLine(0, 2, 0, 17, stroke);
        using var wheelPaint = new SKPaint
        {
            IsAntialias = true,
            Color = _mouseClickGlow > 0.1f
                ? SKColors.White
                : (isWhale ? new SKColor(248, 252, 255) : new SKColor(255, 222, 148))
        };
        canvas.DrawRoundRect(new SKRect(-2.1f, 4.5f, 2.1f, 12.5f), 2, 2, wheelPaint);
        canvas.DrawRoundRect(new SKRect(-2.1f, 4.5f, 2.1f, 12.5f), 2, 2, stroke);

        if (isWhale)
        {
            using var finPaint = new SKPaint { IsAntialias = true, Color = new SKColor(138, 204, 250) };
            canvas.DrawOval(new SKRect(-6.5f, -22.5f, 0, -15.5f), finPaint);
            canvas.DrawOval(new SKRect(0, -22.5f, 6.5f, -15.5f), finPaint);
        }
        else
        {
            using var padPaint = new SKPaint { IsAntialias = true, Color = new SKColor(255, 178, 220, 220) };
            canvas.DrawCircle(0, -8.5f, 4f, padPaint);
            canvas.DrawCircle(-5f, -3.6f, 1.9f, padPaint);
            canvas.DrawCircle(0, -2.1f, 1.9f, padPaint);
            canvas.DrawCircle(5f, -3.6f, 1.9f, padPaint);
        }

        if (_mouseClickGlow > 0.05f)
        {
            using var glow = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2.2f,
                Color = isWhale
                    ? new SKColor(126, 228, 255, (byte)(_mouseClickGlow * 225))
                    : new SKColor(255, 208, 134, (byte)(_mouseClickGlow * 230))
            };
            canvas.DrawRoundRect(new SKRect(-16, -22, 16, 21), 14, 14, glow);
        }

        canvas.Restore();
    }

    private void TriggerKey(int idx, bool reducedMotion)
    {
        _keys[idx].Press = 1f;
        _keys[idx].Glow = 1f;
        if (reducedMotion) return;

        if (_projections.Count == 18) _projections.RemoveAt(0);
        _projections.Add(new FloatingKeyProjection { KeyIndex = idx });
    }

}
