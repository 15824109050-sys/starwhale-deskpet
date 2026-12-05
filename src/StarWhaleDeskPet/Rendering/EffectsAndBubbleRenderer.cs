using SkiaSharp;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.Rendering;

public sealed class EffectsAndBubbleRenderer
{
    private enum ParticleKind { Bubble, Star, Sweat, Confetti, Heart, AffectionStar }

    private const float AffectionLabelDuration = 1.55f;
    private readonly record struct AffectionLabel(float X, float Y, float Scale, string Text,
        SKColor Outline, bool ReducedMotion, float Age = 0f);

    private static readonly SKColor[] HeartColors = [new(255, 126, 179), new(255, 92, 147), new(255, 168, 206)];
    private static readonly SKColor[] AffectionStarColors = [new(255, 216, 107), new(223, 170, 255), new(156, 232, 255)];
    private AffectionLabel? _affectionLabel;

    private struct Particle
    {
        public ParticleKind Kind;
        public float X;
        public float Y;
        public float Vx;
        public float Vy;
        public float Size;
        public float Age;
        public float Lifetime;
        public float Rotation;
        public float Spin;
        public float Sway;
        public SKColor Color;
    }

    private readonly List<Particle> _particles = new(96);
    private readonly Random _random = new();
    private float _ambientTime;
    private float _sweatCooldown;
    private float _ambientEmitCooldown;

    private static readonly SKTypeface ChineseTypeface =
        SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
        ?? SKTypeface.FromFamilyName("Arial")
        ?? SKTypeface.Default;

    private static readonly SKTypeface ChineseRegular =
        SKTypeface.FromFamilyName("Segoe UI")
        ?? SKTypeface.FromFamilyName("Arial")
        ?? SKTypeface.Default;

    public void SpawnTypingBurst(PetCharacterId theme, float originX, float originY, int count, bool reducedMotion)
    {
        if (reducedMotion || _particles.Count > 85) return;

        int n = Math.Min(count, 4);
        for (int i = 0; i < n; i++)
        {
            if (theme == PetCharacterId.Whale)
            {
                _particles.Add(new Particle
                {
                    Kind = ParticleKind.Bubble,
                    X = originX + ((float)_random.NextDouble() - 0.5f) * 140f,
                    Y = originY - 8f,
                    Vx = ((float)_random.NextDouble() - 0.5f) * 28f,
                    Vy = -45f - (float)_random.NextDouble() * 48f,
                    Size = 4f + (float)_random.NextDouble() * 5.5f,
                    Lifetime = 0.85f + (float)_random.NextDouble() * 0.45f,
                    Color = new SKColor(140, 224, 255, 220)
                });
            }
            else
            {
                _particles.Add(new Particle
                {
                    Kind = ParticleKind.Star,
                    X = originX + ((float)_random.NextDouble() - 0.5f) * 140f,
                    Y = originY - 10f,
                    Vx = ((float)_random.NextDouble() - 0.5f) * 44f,
                    Vy = -50f - (float)_random.NextDouble() * 56f,
                    Size = 5f + (float)_random.NextDouble() * 5f,
                    Lifetime = 0.75f + (float)_random.NextDouble() * 0.4f,
                    Spin = ((float)_random.NextDouble() - 0.5f) * 260f,
                    Color = _random.Next(2) == 0 ? new SKColor(255, 212, 118, 240) : new SKColor(222, 166, 255, 240)
                });
            }
        }
    }

    public void SpawnAffectionBurst(PetCharacterId theme, float centerX, float headTopY, float unitScale,
        int happiness, int gain, bool reducedMotion)
    {
        int count = reducedMotion ? 2 : 9;
        int trim = Math.Max(0, _particles.Count + count - 96);
        if (trim > 0) _particles.RemoveRange(0, trim);

        for (int i = 0; i < count; i++)
        {
            bool heart = reducedMotion || i % 3 != 2;
            int side = i % 2 == 0 ? -1 : 1;
            float distance = reducedMotion ? 36f : 26f + i * 5.6f;
            float height = reducedMotion ? 48f : 18f + i % 5 * 15f;
            _particles.Add(new Particle
            {
                Kind = heart ? ParticleKind.Heart : ParticleKind.AffectionStar,
                X = centerX + side * distance * unitScale,
                Y = headTopY + height * unitScale,
                Vx = reducedMotion ? 0f : side * (7f + i * 1.1f) * unitScale,
                Vy = reducedMotion ? 0f : (-22f - i % 4 * 7f) * unitScale,
                Size = (reducedMotion ? 6.2f : 5.4f + i % 3 * 1.8f) * unitScale,
                Lifetime = reducedMotion ? 1.1f : 0.95f + i % 3 * 0.2f,
                Spin = reducedMotion ? 0f : side * (26f + 2f * i),
                Sway = reducedMotion ? 0f : 4.5f * unitScale,
                Color = heart ? HeartColors[(i + i / 3) % 3] : AffectionStarColors[i / 3]
            });
        }

        SKColor outline = happiness == 100 ? new(238, 170, 88)
            : theme == PetCharacterId.Whale ? new(255, 152, 194) : new(199, 153, 237);
        _affectionLabel = new AffectionLabel(centerX + 74f * unitScale, headTopY + 34f * unitScale, unitScale,
            gain > 0 ? $"Happiness +{gain}" : "Happiness MAX", outline, reducedMotion);
    }

    public void SpawnFireworks(float centerX, float centerY, bool reducedMotion)
    {
        if (reducedMotion) return;

        SKColor[] palette =
        [
            new(124, 224, 255), new(255, 212, 116), new(220, 152, 255),
            new(255, 148, 198), new(162, 246, 206)
        ];

        for (int i = 0; i < 24; i++)
        {
            float angle = (float)(i / 24.0 * Math.PI * 2.0 + _random.NextDouble() * 0.25);
            float speed = 65f + (float)_random.NextDouble() * 95f;
            _particles.Add(new Particle
            {
                Kind = i % 3 == 0 ? ParticleKind.Star : ParticleKind.Confetti,
                X = centerX,
                Y = centerY,
                Vx = MathF.Cos(angle) * speed,
                Vy = MathF.Sin(angle) * speed - 35f,
                Size = 4.5f + (float)_random.NextDouble() * 4.5f,
                Lifetime = 1.05f + (float)_random.NextDouble() * 0.45f,
                Spin = ((float)_random.NextDouble() - 0.5f) * 340f,
                Color = palette[i % palette.Length]
            });
        }
    }

    public void Update(float dt, in StageFrameState frame, float primaryX, float primaryHeadY, bool reducedMotion)
    {
        _ambientTime += dt;
        if (_affectionLabel is { } label)
        {
            float age = label.Age + dt;
            _affectionLabel = age < AffectionLabelDuration ? label with { Age = age } : null;
        }

        if (frame.PrimaryPose.IsSweating && !reducedMotion)
        {
            _sweatCooldown -= dt;
            if (_sweatCooldown <= 0f)
            {
                _sweatCooldown = 0.22f;
                float side = _random.Next(2) == 0 ? -1f : 1f;
                _particles.Add(new Particle
                {
                    Kind = ParticleKind.Sweat,
                    X = primaryX + side * (46f + (float)_random.NextDouble() * 16f),
                    Y = primaryHeadY + ((float)_random.NextDouble() - 0.5f) * 26f,
                    Vx = side * (36f + (float)_random.NextDouble() * 30f),
                    Vy = -35f - (float)_random.NextDouble() * 25f,
                    Size = 6.5f,
                    Lifetime = 0.55f,
                    Color = new SKColor(136, 224, 255, 235)
                });
            }
        }

        if (frame.PrimaryPose.Activity == CharacterActivity.IdleAction &&
            frame.PrimaryPose.IdleAction == IdleActionKind.HappyHop &&
            !reducedMotion)
        {
            _ambientEmitCooldown -= dt;
            if (_ambientEmitCooldown <= 0f)
            {
                _ambientEmitCooldown = 0.22f;
                SpawnTypingBurst(frame.PrimaryCharacter, primaryX, primaryHeadY + 25f, 2, false);
            }
        }

        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Age += dt;
            if (p.Age >= p.Lifetime)
            {
                _particles.RemoveAt(i);
                continue;
            }

            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            if (p.Kind is ParticleKind.Sweat or ParticleKind.Confetti)
            {
                p.Vy += 210f * dt;
            }
            else if (p.Kind == ParticleKind.Bubble)
            {
                p.X += MathF.Sin(_ambientTime * 6f + i) * 14f * dt;
            }

            p.Rotation += p.Spin * dt;
            _particles[i] = p;
        }
    }

    public void DrawKnockGlassRipples(SKCanvas canvas, PetCharacterId theme, float centerX, float centerY, float unitScale, float phase)
    {
        bool isWhale = theme == PetCharacterId.Whale;
        for (int i = 0; i < 3; i++)
        {
            float local = (phase * 1.15f - i * 0.32f) % 1.0f;
            if (local < 0f) continue;

            float r = (10f + local * 42f) * unitScale;
            byte a = (byte)((1f - local) * 220f);
            using var ring = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (2.6f - local * 1.2f) * unitScale,
                Color = isWhale
                    ? new SKColor(132, 224, 255, a)
                    : new SKColor(255, 210, 132, a)
            };
            canvas.DrawCircle(centerX, centerY, r, ring);
        }
    }

    public void DrawParticles(SKCanvas canvas)
    {
        foreach (var p in _particles)
        {
            float t = Math.Clamp(p.Age / p.Lifetime, 0f, 1f);
            float alphaF = t < 0.15f ? (t / 0.15f) : (1f - (t - 0.15f) / 0.85f);
            byte a = (byte)Math.Clamp(alphaF * p.Color.Alpha, 0f, 255f);
            var col = new SKColor(p.Color.Red, p.Color.Green, p.Color.Blue, a);

            switch (p.Kind)
            {
                case ParticleKind.Bubble:
                {
                    using var fill = new SKPaint { IsAntialias = true, Color = new SKColor(col.Red, col.Green, col.Blue, (byte)(a * 0.4f)) };
                    using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, Color = col };
                    using var hi = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, a) };
                    canvas.DrawCircle(p.X, p.Y, p.Size, fill);
                    canvas.DrawCircle(p.X, p.Y, p.Size, ring);
                    canvas.DrawCircle(p.X - p.Size * 0.32f, p.Y - p.Size * 0.32f, p.Size * 0.25f, hi);
                    break;
                }
                case ParticleKind.Star:
                    canvas.Save();
                    canvas.Translate(p.X, p.Y);
                    canvas.RotateDegrees(p.Rotation);
                    DrawFourPointStar(canvas, 0, 0, p.Size, col);
                    canvas.Restore();
                    break;
                case ParticleKind.Heart:
                case ParticleKind.AffectionStar:
                {
                    float ease = Math.Clamp(MathF.Min(t * 7f, (1f - t) * 3f), 0f, 1f);
                    ease = ease * ease * (3f - 2f * ease);
                    float size = p.Size * (p.Sway == 0f ? 1f : 0.64f + ease * 0.36f);
                    float x = p.X + p.Sway * MathF.Sin(p.Age * 7f + p.X * 0.06f);
                    float y = MathF.Max(size + 1f, p.Y);
                    canvas.Save();
                    canvas.Translate(x, y);
                    canvas.RotateDegrees(p.Rotation);
                    if (p.Kind == ParticleKind.Heart) DrawHeart(canvas, 0f, 0f, size, col);
                    else DrawFourPointStar(canvas, 0f, 0f, size, col);
                    canvas.Restore();
                    break;
                }
                case ParticleKind.Sweat:
                {
                    using var drop = new SKPaint { IsAntialias = true, Color = col };
                    using var path = new SKPath();
                    path.MoveTo(p.X, p.Y - p.Size);
                    path.QuadTo(p.X + p.Size * 0.75f, p.Y + p.Size * 0.3f, p.X, p.Y + p.Size * 0.85f);
                    path.QuadTo(p.X - p.Size * 0.75f, p.Y + p.Size * 0.3f, p.X, p.Y - p.Size);
                    path.Close();
                    canvas.DrawPath(path, drop);
                    break;
                }
                case ParticleKind.Confetti:
                {
                    canvas.Save();
                    canvas.Translate(p.X, p.Y);
                    canvas.RotateDegrees(p.Rotation);
                    using var paint = new SKPaint { IsAntialias = true, Color = col };
                    canvas.DrawRoundRect(new SKRect(-p.Size * 0.6f, -p.Size * 0.3f, p.Size * 0.6f, p.Size * 0.3f), 1.5f, 1.5f, paint);
                    canvas.Restore();
                    break;
                }
            }
        }

        if (_affectionLabel is { } label) DrawAffectionLabel(canvas, label);
    }

    private static void DrawAffectionLabel(SKCanvas canvas, AffectionLabel label)
    {
        float s = label.Scale;
        float t = label.Age / AffectionLabelDuration;
        float x = label.X;
        float y = MathF.Max(11f * s, label.Y - (label.ReducedMotion ? 4f : 29f) * s * t);
        byte alpha = (byte)(255f * Math.Clamp((1f - t) * 3f, 0f, 1f));
        using var font = new SKFont(ChineseTypeface, 10.6f * s);
        float width = font.MeasureText(label.Text) + 27f * s;
        var rect = new SKRect(x - width * 0.5f, y - 9.5f * s, x + width * 0.5f, y + 9.5f * s);
        using var fill = new SKPaint { IsAntialias = true, Color = new SKColor(255, 247, 252, alpha) };
        using var border = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = s,
            Color = label.Outline.WithAlpha(alpha) };
        using var text = new SKPaint { IsAntialias = true, Color = new SKColor(118, 55, 106, alpha) };
        canvas.DrawRoundRect(rect, 9.5f * s, 9.5f * s, fill);
        canvas.DrawRoundRect(rect, 9.5f * s, 9.5f * s, border);
        DrawHeart(canvas, rect.Left + 10f * s, y, 4.1f * s, HeartColors[1].WithAlpha(alpha));
        canvas.DrawText(label.Text, rect.Left + 19f * s, y + 3.8f * s, font, text);
    }

    public void DrawSleepingZzz(
        SKCanvas canvas, PetCharacterId character, float centerX, float deskY, float unitScale, bool reducedMotion)
    {
        bool whale = character == PetCharacterId.Whale;
        var color = whale ? new SKColor(152, 222, 255) : new SKColor(214, 156, 255);
        var outline = whale ? new SKColor(36, 72, 128) : new SKColor(88, 42, 158);
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.5f * unitScale);
        using var glow = new SKPaint { IsAntialias = true, MaskFilter = blur };
        using var stroke = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.7f * unitScale,
            StrokeJoin = SKStrokeJoin.Round
        };
        using var fill = new SKPaint { IsAntialias = true };
        using var font = new SKFont(ChineseTypeface, 12f * unitScale);

        for (int i = 0; i < 3; i++)
        {
            float phase = reducedMotion ? 0f : MathF.Sin(_ambientTime * 2.4f - i * 0.7f);
            float x = centerX + (84f + i * 17f) * unitScale;
            float y = deskY + (-152f - i * 23f + phase * 3.5f) * unitScale;
            font.Size = (12f + i * 5f) * unitScale;
            string text = i == 2 ? "Z" : "z";
            x -= font.MeasureText(text) * 0.5f;
            glow.Color = outline.WithAlpha((byte)(145f + phase * 25f));
            stroke.Color = outline.WithAlpha(225);
            fill.Color = color;
            canvas.DrawText(text, x, y, font, glow);
            canvas.DrawText(text, x, y, font, stroke);
            canvas.DrawText(text, x, y, font, fill);
        }
    }

    public void DrawSpeechBubble(
        SKCanvas canvas,
        PetCharacterId speaker,
        in SpeechBubbleState bubble,
        float anchorX,
        float anchorTopY,
        float stageWidth,
        float unitScale)
    {
        float fade = Math.Clamp(Math.Min(bubble.RemainingSeconds / 0.35f, (bubble.TotalSeconds - bubble.RemainingSeconds) / 0.16f + 0.05f), 0f, 1f);
        byte alpha = (byte)(fade * 255f);
        if (alpha < 8) return;

        bool isWhale = speaker == PetCharacterId.Whale;

        if (bubble.IsComicStamp)
        {
            if (bubble.IsVerticalStamp)
            {
                string[] chars = bubble.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                float stepY = 27f * unitScale;
                using var stampFont = new SKFont(ChineseTypeface, 22f * unitScale);
                float baseX = 44f * unitScale;
                float baseY = 118f * unitScale;

                using var whiteOuter = new SKPaint
                {
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 6f * unitScale,
                    StrokeJoin = SKStrokeJoin.Round,
                    Color = new SKColor(255, 255, 255, alpha)
                };
                using var inkFill = new SKPaint
                {
                    IsAntialias = true,
                    Color = isWhale
                        ? new SKColor(44, 74, 134, alpha)
                        : new SKColor(78, 44, 136, alpha)
                };

                for (int i = 0; i < chars.Length; i++)
                {
                    float w = stampFont.MeasureText(chars[i]);
                    float y = baseY + i * stepY;
                    canvas.Save();
                    canvas.Translate(baseX, y);
                    canvas.RotateDegrees(i % 2 == 0 ? -4.5f : 3.5f);
                    canvas.DrawText(chars[i], -w * 0.5f, 0, stampFont, whiteOuter);
                    canvas.DrawText(chars[i], -w * 0.5f, 0, stampFont, inkFill);
                    canvas.Restore();
                }
                return;
            }

            using var hStampFont = new SKFont(ChineseTypeface, 19f * unitScale);
            float hw = hStampFont.MeasureText(bubble.Text);
            float hx = Math.Clamp(anchorX - hw * 0.85f, 16f, stageWidth - hw - 16f);
            float hy = Math.Max(26f * unitScale, anchorTopY - 4f * unitScale);

            canvas.Save();
            canvas.Translate(hx + hw * 0.5f, hy);
            canvas.RotateDegrees(isWhale ? -6f : 5f);

            using var hWhiteOuter = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 6f * unitScale,
                StrokeJoin = SKStrokeJoin.Round,
                Color = new SKColor(255, 255, 255, alpha)
            };
            using var hColorFill = new SKPaint
            {
                IsAntialias = true,
                Color = isWhale
                    ? new SKColor(46, 128, 224, alpha)
                    : new SKColor(126, 72, 224, alpha)
            };

            canvas.DrawText(bubble.Text, -hw * 0.5f, 0, hStampFont, hWhiteOuter);
            canvas.DrawText(bubble.Text, -hw * 0.5f, 0, hStampFont, hColorFill);
            canvas.Restore();
            return;
        }

        float fontSize = 11.8f * unitScale;
        using var font = new SKFont(ChineseRegular, fontSize);
        float maxTextW = Math.Min(185f * unitScale, stageWidth - 36f);
        var lines = WrapText(bubble.Text, font, maxTextW);

        float lineH = fontSize * 1.38f;
        float textW = 0f;
        foreach (string line in lines)
        {
            textW = Math.Max(textW, font.MeasureText(line));
        }

        float padX = 11f * unitScale;
        float padY = 7f * unitScale;
        float boxW = textW + padX * 2f;
        float boxH = lines.Count * lineH + padY * 2f;

        float bx = Math.Clamp(anchorX - boxW * 0.5f, 8f, Math.Max(8f, stageWidth - boxW - 8f));
        float by = Math.Max(6f, anchorTopY - boxH - 6f * unitScale);
        var rect = new SKRect(bx, by, bx + boxW, by + boxH);

        using var bgPaint = new SKPaint
        {
            IsAntialias = true,
            Color = isWhale
                ? new SKColor(242, 250, 255, (byte)(fade * 242))
                : new SKColor(250, 244, 255, (byte)(fade * 242))
        };
        using var borderPaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f * unitScale,
            Color = isWhale
                ? new SKColor(78, 152, 226, alpha)
                : new SKColor(156, 108, 232, alpha)
        };
        using var textPaint = new SKPaint
        {
            IsAntialias = true,
            Color = isWhale
                ? new SKColor(28, 56, 104, alpha)
                : new SKColor(62, 36, 114, alpha)
        };

        canvas.DrawRoundRect(rect, 11f * unitScale, 11f * unitScale, bgPaint);
        canvas.DrawRoundRect(rect, 11f * unitScale, 11f * unitScale, borderPaint);

        float tipX = Math.Clamp(anchorX, rect.Left + 14f, rect.Right - 14f);
        using var tail = new SKPath();
        tail.MoveTo(tipX - 5f * unitScale, rect.Bottom - 1f);
        tail.LineTo(tipX, rect.Bottom + 6f * unitScale);
        tail.LineTo(tipX + 5f * unitScale, rect.Bottom - 1f);
        tail.Close();
        canvas.DrawPath(tail, bgPaint);
        canvas.DrawLine(tipX - 5f * unitScale, rect.Bottom, tipX, rect.Bottom + 6f * unitScale, borderPaint);
        canvas.DrawLine(tipX, rect.Bottom + 6f * unitScale, tipX + 5f * unitScale, rect.Bottom, borderPaint);

        float ty = rect.Top + padY + fontSize * 0.92f;
        foreach (string line in lines)
        {
            canvas.DrawText(line, rect.Left + padX, ty, font, textPaint);
            ty += lineH;
        }
    }

    public void DrawCompanionBadge(SKCanvas canvas, in CompanionHudSnapshot hud, PetCharacterId theme, float centerX, float bottomY, float unitScale, string? privacyHotkeyLabel = null, bool officeClickThrough = false)
    {
        string text;
        if (hud.PrivacyPaused)
        {
            text = string.IsNullOrEmpty(privacyHotkeyLabel)
                ? "Input paused (resume from menu)"
                : $"Input paused (resume with {privacyHotkeyLabel})";
        }
        else if (hud.PomodoroActive)
        {
            int mm = hud.PomodoroRemainingSeconds / 60;
            int ss = hud.PomodoroRemainingSeconds % 60;
            string phase = hud.PomodoroIsBreak ? "Break" : "Focus";
            text = $"{phase} {mm:D2}:{ss:D2}";
        }
        else
        {
            return;
        }

        using var font = new SKFont(ChineseRegular, 10.2f * unitScale);
        float tw = font.MeasureText(text);
        float bw = tw + 18f * unitScale;
        float bh = 18.5f * unitScale;
        var rect = new SKRect(centerX - bw * 0.5f, bottomY - bh, centerX + bw * 0.5f, bottomY);

        bool isWhale = theme == PetCharacterId.Whale;
        SKColor bgCol = hud.PrivacyPaused
            ? new SKColor(58, 52, 74, 215)
            : (isWhale ? new SKColor(28, 58, 108, 205) : new SKColor(56, 36, 108, 205));
        SKColor borderCol = hud.PrivacyPaused
            ? new SKColor(255, 178, 128, 220)
            : (isWhale ? new SKColor(126, 216, 255, 205) : new SKColor(244, 204, 118, 215));

        using var bg = new SKPaint { IsAntialias = true, Color = bgCol };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.3f, Color = borderCol };
        using var txt = new SKPaint { IsAntialias = true, Color = new SKColor(248, 252, 255, 240) };

        canvas.DrawRoundRect(rect, bh * 0.5f, bh * 0.5f, bg);
        canvas.DrawRoundRect(rect, bh * 0.5f, bh * 0.5f, stroke);
        canvas.DrawText(text, rect.Left + 9f * unitScale, rect.MidY + 3.6f * unitScale, font, txt);
    }

    private static void DrawHeart(SKCanvas canvas, float x, float y, float r, SKColor color)
    {
        using var path = new SKPath();
        path.MoveTo(x, y - r * 0.37f);
        path.CubicTo(x - r * 0.61f, y - r * 1.39f, x - r * 1.63f, y - r * 0.33f, x - r * 0.79f, y + r * 0.41f);
        path.CubicTo(x - r * 0.52f, y + r * 0.66f, x - r * 0.21f, y + r * 0.86f, x, y + r);
        path.CubicTo(x + r * 0.21f, y + r * 0.86f, x + r * 0.52f, y + r * 0.66f, x + r * 0.79f, y + r * 0.41f);
        path.CubicTo(x + r * 1.63f, y - r * 0.33f, x + r * 0.61f, y - r * 1.39f, x, y - r * 0.37f);
        path.Close();
        using var rim = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = MathF.Max(1.1f, r * 0.22f),
            StrokeJoin = SKStrokeJoin.Round,
            Color = SKColors.White.WithAlpha((byte)(color.Alpha * 0.90f))
        };
        canvas.DrawPath(path, rim);
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        canvas.DrawPath(path, paint);
        paint.Color = SKColors.White.WithAlpha((byte)(color.Alpha * 0.86f));
        canvas.DrawCircle(x - r * 0.52f, y - r * 0.39f, r * 0.18f, paint);
    }

    private static void DrawFourPointStar(SKCanvas canvas, float cx, float cy, float r, SKColor color)
    {
        using var path = new SKPath();
        float inner = r * 0.28f;
        path.MoveTo(cx, cy - r);
        path.QuadTo(cx + inner * 0.5f, cy - inner * 0.5f, cx + r, cy);
        path.QuadTo(cx + inner * 0.5f, cy + inner * 0.5f, cx, cy + r);
        path.QuadTo(cx - inner * 0.5f, cy + inner * 0.5f, cx - r, cy);
        path.QuadTo(cx - inner * 0.5f, cy - inner * 0.5f, cx, cy - r);
        path.Close();

        using var fill = new SKPaint { IsAntialias = true, Color = color };
        canvas.DrawPath(path, fill);
    }

    private static List<string> WrapText(string text, SKFont font, float maxWidth)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text)) return lines;

        var current = "";
        foreach (char ch in text)
        {
            if (ch == '\n')
            {
                lines.Add(current);
                current = "";
                continue;
            }

            string candidate = current + ch;
            if (current.Length > 0 && font.MeasureText(candidate) > maxWidth)
            {
                lines.Add(current);
                current = ch.ToString();
            }
            else
            {
                current = candidate;
            }
        }

        if (current.Length > 0) lines.Add(current);
        return lines;
    }
}
