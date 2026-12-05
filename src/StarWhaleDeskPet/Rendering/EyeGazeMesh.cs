using SkiaSharp;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.Rendering;

internal sealed class EyeGazeMesh
{
    internal readonly record struct Eye(float X, float Y, float Rx, float Ry);
    internal readonly record struct EyePair(Eye Left, Eye Right);

    // Eye ellipses are measured on 640 by 640 source sprites and ordered from the viewer's perspective.
    internal static EyePair? GetEyes(PetCharacterId character, string spriteKey) => (character, spriteKey) switch
    {
        (PetCharacterId.Whale, "normal") => new(new(194, 350, 28, 21), new(309, 349, 28, 22)),
        (PetCharacterId.Whale, "typing_left") => new(new(194, 347, 29, 21), new(311, 346, 29, 22)),
        (PetCharacterId.Whale, "typing_right") => new(new(195, 352, 28, 21), new(312, 351, 29, 21)),
        (PetCharacterId.Whale, "sweat") => new(new(169, 352, 22, 23), new(284, 343, 27, 24)),
        (PetCharacterId.Whale, "startled") => new(new(190, 360, 27, 25), new(302, 360, 29, 24)),
        (PetCharacterId.Astra, "normal") => new(new(247, 337, 29, 21), new(360, 335, 30, 21)),
        (PetCharacterId.Astra, "typing_left") => new(new(244, 337, 29, 22), new(359, 332, 30, 23)),
        (PetCharacterId.Astra, "typing_right") => new(new(248, 333, 30, 22), new(364, 324, 31, 22)),
        (PetCharacterId.Astra, "typing_both") => new(new(245, 332, 30, 23), new(358, 324, 31, 22)),
        (PetCharacterId.Astra, "sweat") => new(new(244, 327, 29, 20), new(358, 324, 29, 21)),
        (PetCharacterId.Astra, "startled") => new(new(241, 329, 29, 23), new(354, 328, 31, 23)),
        (PetCharacterId.Astra, "cheer") => new(new(262, 329, 29, 22), new(379, 317, 30, 23)),
        (PetCharacterId.Astra, "long_idle") => new(new(230, 331, 20, 19), new(338, 324, 27, 21)),
        _ => null
    };

    private const int Rings = 10;
    private const int Segments = 24;
    private static readonly (SKPoint Source, float Weight)[] Grid = BuildGrid();
    private static readonly ushort[] Indices = BuildIndices();
    private readonly SKPoint[] _positions = new SKPoint[Grid.Length];
    private readonly SKPoint[] _textures = new SKPoint[Grid.Length];

    internal void Draw(SKCanvas canvas, SKImage sprite, SKRect rect, EyePair eyes, float gazeX, float gazeY,
        SKSamplingOptions sampling, float blinkAmount = 0f)
    {
        float dx = Math.Clamp(gazeX, -1f, 1f) * 0.28f;
        float dy = Math.Clamp(gazeY, -1f, 1f) * 0.26f;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length > 0.28f)
        {
            float limit = 0.28f / length;
            dx *= limit;
            dy *= limit;
        }

        float clampedBlink = Math.Clamp(blinkAmount, 0f, 1f);
        using var shader = sprite.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, sampling);
        using var paint = new SKPaint { Shader = shader };
        DrawEye(canvas, rect, eyes.Left, dx, dy, clampedBlink, paint);
        DrawEye(canvas, rect, eyes.Right, dx, dy, clampedBlink, paint);
    }

    private void DrawEye(SKCanvas canvas, SKRect rect, Eye eye, float dx, float dy, float blink, SKPaint paint)
    {
        for (int i = 0; i < Grid.Length; i++)
        {
            var (source, weight) = Grid[i];
            float texY = source.Y - blink * weight * 0.58f;
            float posY = source.Y + dy * weight + blink * weight * 0.14f;
            _textures[i] = new SKPoint(eye.X + eye.Rx * source.X, eye.Y + eye.Ry * Math.Clamp(texY, -1f, 1f));
            _positions[i] = new SKPoint(
                rect.Left + (eye.X + eye.Rx * (source.X + dx * weight)) * rect.Width / 640f,
                rect.Top + (eye.Y + eye.Ry * posY) * rect.Height / 640f);
        }

        using var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, _positions, _textures, null, Indices);
        canvas.DrawVertices(vertices, SKBlendMode.Src, paint);
    }

    private static (SKPoint Source, float Weight)[] BuildGrid()
    {
        var grid = new (SKPoint, float)[1 + Rings * Segments];
        grid[0] = (SKPoint.Empty, 1f);
        for (int ring = 1; ring <= Rings; ring++)
        {
            float radius = (float)ring / Rings;
            if (ring == 5) radius = 0.52f;
            float t = Math.Clamp((radius - 0.52f) / 0.48f, 0f, 1f);
            float weight = ring == Rings ? 0f : 1f - t * t * (3f - 2f * t);
            for (int segment = 0; segment < Segments; segment++)
            {
                float angle = segment * MathF.Tau / Segments;
                grid[Vertex(ring, segment)] = (new SKPoint(radius * MathF.Cos(angle), radius * MathF.Sin(angle)), weight);
            }
        }
        return grid;
    }

    private static ushort[] BuildIndices()
    {
        var indices = new List<ushort>(Segments * (6 * Rings - 3));
        for (int segment = 0; segment < Segments; segment++)
        {
            int next = (segment + 1) % Segments;
            indices.AddRange([0, Vertex(1, segment), Vertex(1, next)]);
            for (int ring = 1; ring < Rings; ring++)
            {
                ushort inner = Vertex(ring, segment), outer = Vertex(ring + 1, segment);
                ushort innerNext = Vertex(ring, next), outerNext = Vertex(ring + 1, next);
                indices.AddRange([inner, outer, outerNext, inner, outerNext, innerNext]);
            }
        }
        return indices.ToArray();
    }

    private static ushort Vertex(int ring, int segment) => (ushort)(1 + (ring - 1) * Segments + segment);
}
