using System.Collections.Concurrent;
using SkiaSharp;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.Rendering;

internal sealed class EarTailSoftMesh : IDisposable
{
    internal const int MeshCells = 48;
    internal const int MeshStride = MeshCells + 1;
    internal const float ReferenceSize = 640f;

    internal readonly record struct RegionSpec(
        float PivotX,
        float PivotY,
        float TipX,
        float TipY,
        float PerpMin,
        float PerpMax,
        float FadePerp,
        float RampLen,
        float MinX = float.NaN,
        float MaxX = float.NaN,
        float MinY = float.NaN,
        float MaxY = float.NaN,
        float GuardFade = 28f,
        float AngleSign = 1f,
        float MaxArcDeg = 6.0f,
        float TipBendDeg = 2.6f,
        float AxialPressPx = 4.0f,
        float WaveLagRad = 1.4f,
        float PerpWavePx = 2.8f)
    {
        internal float Length => MathF.Max(1f, float.Hypot(TipX - PivotX, TipY - PivotY));
        internal float DirX => (TipX - PivotX) / Length;
        internal float DirY => (TipY - PivotY) / Length;
        internal float NormX => -DirY;
        internal float NormY => DirX;
    }

    internal readonly record struct CharacterRig(
        RegionSpec? LeftEar,
        RegionSpec? RightEar,
        RegionSpec? Tail);

    internal readonly record struct ActiveVertex(
        int Index,
        float BaseX,
        float BaseY,
        float ClampedRelX,
        float ClampedRelY,
        float Weight,
        float AlongNorm);

    internal sealed class CompiledRig
    {
        public CharacterRig Spec { get; }
        public ActiveVertex[] LeftEarVertices { get; }
        public ActiveVertex[] RightEarVertices { get; }
        public ActiveVertex[] TailVertices { get; }
        public bool[] ActiveMask { get; }
        public int OverlapCount { get; }

        public CompiledRig(
            CharacterRig spec,
            ActiveVertex[] leftEarVertices,
            ActiveVertex[] rightEarVertices,
            ActiveVertex[] tailVertices,
            bool[] activeMask,
            int overlapCount)
        {
            Spec = spec;
            LeftEarVertices = leftEarVertices;
            RightEarVertices = rightEarVertices;
            TailVertices = tailVertices;
            ActiveMask = activeMask;
            OverlapCount = overlapCount;
        }

        internal bool HasAnyDeformingTriangleIntersecting(SKRect pixelRect)
        {
            float cell = ReferenceSize / MeshCells;
            for (int row = 0; row < MeshCells; row++)
            {
                float y0 = row * cell;
                float y1 = (row + 1) * cell;
                if (y1 <= pixelRect.Top || y0 >= pixelRect.Bottom) continue;

                for (int col = 0; col < MeshCells; col++)
                {
                    float x0 = col * cell;
                    float x1 = (col + 1) * cell;
                    if (x1 <= pixelRect.Left || x0 >= pixelRect.Right) continue;

                    int tl = row * MeshStride + col;
                    int tr = tl + 1;
                    int bl = tl + MeshStride;
                    int br = bl + 1;
                    if (ActiveMask[tl] || ActiveMask[tr] || ActiveMask[bl] || ActiveMask[br])
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    private static readonly SKPoint[] BaseUv = BuildBaseUv();
    private static readonly ushort[] MeshIndices = BuildGridIndices(MeshCells, MeshCells);
    private static readonly ConcurrentDictionary<(PetCharacterId, string), CompiledRig?> RigCache = new();

    private readonly SKPoint[] _positions = new SKPoint[MeshStride * MeshStride];
    private readonly SKPoint[] _textures = new SKPoint[MeshStride * MeshStride];

    private SKImage? _cachedImage;
    private SKSamplingOptions _cachedSampling;
    private SKShader? _cachedShader;

    internal static CharacterRig? GetRig(PetCharacterId character, string spriteKey) => (character, spriteKey) switch
    {
        (PetCharacterId.Whale, "normal" or "typing_left" or "typing_right" or "cheer") => new(
            LeftEar: new RegionSpec(
                PivotX: 94f, PivotY: 344f, TipX: 22f, TipY: 352f,
                PerpMin: -32f, PerpMax: 46f, FadePerp: 28f, RampLen: 0.78f,
                MaxX: 96f, MinY: 282f, MaxY: 384f, GuardFade: 28f,
                AngleSign: 1f, MaxArcDeg: 5.6f, TipBendDeg: 2.2f, AxialPressPx: 3.2f),
            RightEar: new RegionSpec(
                PivotX: 412f, PivotY: 346f, TipX: 512f, TipY: 358f,
                PerpMin: -46f, PerpMax: 36f, FadePerp: 30f, RampLen: 0.78f,
                MinX: 408f, MinY: 290f, MaxY: 382f, GuardFade: 30f,
                AngleSign: -1f, MaxArcDeg: 5.2f, TipBendDeg: 2.0f, AxialPressPx: 3.2f),
            Tail: new RegionSpec(
                PivotX: 482f, PivotY: 574f, TipX: 582f, TipY: 442f,
                PerpMin: -118f, PerpMax: 118f, FadePerp: 56f, RampLen: 0.74f,
                MinX: 462f, MinY: 382f, GuardFade: 56f,
                AngleSign: 1f, MaxArcDeg: 5.2f, TipBendDeg: 2.4f, WaveLagRad: 1.35f, PerpWavePx: 2.8f)),

        (PetCharacterId.Whale, "startled") => new(
            LeftEar: new RegionSpec(
                PivotX: 90f, PivotY: 355f, TipX: 22f, TipY: 362f,
                PerpMin: -32f, PerpMax: 44f, FadePerp: 28f, RampLen: 0.78f,
                MaxX: 92f, MinY: 296f, MaxY: 394f, GuardFade: 28f,
                AngleSign: 1f, MaxArcDeg: 5.6f, TipBendDeg: 2.2f, AxialPressPx: 3.2f),
            RightEar: new RegionSpec(
                PivotX: 410f, PivotY: 355f, TipX: 506f, TipY: 368f,
                PerpMin: -44f, PerpMax: 36f, FadePerp: 30f, RampLen: 0.78f,
                MinX: 406f, MinY: 300f, MaxY: 392f, GuardFade: 30f,
                AngleSign: -1f, MaxArcDeg: 5.2f, TipBendDeg: 2.0f, AxialPressPx: 3.2f),
            Tail: new RegionSpec(
                PivotX: 484f, PivotY: 576f, TipX: 590f, TipY: 456f,
                PerpMin: -118f, PerpMax: 118f, FadePerp: 56f, RampLen: 0.74f,
                MinX: 466f, MinY: 392f, GuardFade: 56f,
                AngleSign: 1f, MaxArcDeg: 5.2f, TipBendDeg: 2.4f, WaveLagRad: 1.35f, PerpWavePx: 2.8f)),

        (PetCharacterId.Whale, "sweat") => new(
            LeftEar: new RegionSpec(
                PivotX: 72f, PivotY: 348f, TipX: 22f, TipY: 356f,
                PerpMin: -30f, PerpMax: 38f, FadePerp: 26f, RampLen: 0.78f,
                MaxX: 74f, MinY: 298f, MaxY: 386f, GuardFade: 26f,
                AngleSign: 1f, MaxArcDeg: 5.4f, TipBendDeg: 2.0f, AxialPressPx: 3.0f),
            RightEar: new RegionSpec(
                PivotX: 388f, PivotY: 338f, TipX: 454f, TipY: 346f,
                PerpMin: -36f, PerpMax: 32f, FadePerp: 26f, RampLen: 0.78f,
                MinX: 386f, MaxX: 458f, MinY: 292f, MaxY: 374f, GuardFade: 26f,
                AngleSign: -1f, MaxArcDeg: 5.0f, TipBendDeg: 1.8f, AxialPressPx: 2.8f),
            Tail: new RegionSpec(
                PivotX: 486f, PivotY: 566f, TipX: 578f, TipY: 306f,
                PerpMin: -120f, PerpMax: 124f, FadePerp: 58f, RampLen: 0.78f,
                MinX: 466f, MinY: 220f, GuardFade: 60f,
                AngleSign: 1f, MaxArcDeg: 2.9f, TipBendDeg: 1.3f, WaveLagRad: 1.35f, PerpWavePx: 1.6f)),

        (PetCharacterId.Whale, "long_idle") => new(
            LeftEar: new RegionSpec(
                PivotX: 90f, PivotY: 350f, TipX: 22f, TipY: 358f,
                PerpMin: -32f, PerpMax: 42f, FadePerp: 28f, RampLen: 0.78f,
                MaxX: 92f, MinY: 290f, MaxY: 390f, GuardFade: 28f,
                AngleSign: 1f, MaxArcDeg: 5.4f, TipBendDeg: 2.0f, AxialPressPx: 3.0f),
            RightEar: new RegionSpec(
                PivotX: 416f, PivotY: 350f, TipX: 510f, TipY: 362f,
                PerpMin: -42f, PerpMax: 34f, FadePerp: 30f, RampLen: 0.78f,
                MinX: 412f, MinY: 296f, MaxY: 386f, GuardFade: 30f,
                AngleSign: -1f, MaxArcDeg: 5.2f, TipBendDeg: 2.0f, AxialPressPx: 3.0f),
            Tail: new RegionSpec(
                PivotX: 484f, PivotY: 576f, TipX: 588f, TipY: 452f,
                PerpMin: -118f, PerpMax: 118f, FadePerp: 56f, RampLen: 0.74f,
                MinX: 466f, MinY: 388f, GuardFade: 56f,
                AngleSign: 1f, MaxArcDeg: 5.2f, TipBendDeg: 2.4f, WaveLagRad: 1.35f, PerpWavePx: 2.8f)),

        (PetCharacterId.Whale, "sleep") => new(
            LeftEar: null,
            RightEar: null,
            Tail: new RegionSpec(
                PivotX: 486f, PivotY: 566f, TipX: 590f, TipY: 448f,
                PerpMin: -114f, PerpMax: 116f, FadePerp: 54f, RampLen: 0.74f,
                MinX: 466f, MinY: 376f, GuardFade: 54f,
                AngleSign: 1f, MaxArcDeg: 4.8f, TipBendDeg: 2.2f, WaveLagRad: 1.30f, PerpWavePx: 2.4f)),

        (PetCharacterId.Astra, "normal" or "typing_left" or "typing_right" or "typing_both" or "startled") => new(
            LeftEar: new RegionSpec(
                PivotX: 166f, PivotY: 158f, TipX: 104f, TipY: 68f,
                PerpMin: -98f, PerpMax: 90f, FadePerp: 40f, RampLen: 0.74f,
                MaxX: 232f, MaxY: 200f, GuardFade: 38f,
                AngleSign: 1f, MaxArcDeg: 5.8f, TipBendDeg: 2.4f, AxialPressPx: 4.0f),
            RightEar: new RegionSpec(
                PivotX: 434f, PivotY: 156f, TipX: 484f, TipY: 66f,
                PerpMin: -90f, PerpMax: 98f, FadePerp: 40f, RampLen: 0.74f,
                MinX: 368f, MaxY: 198f, GuardFade: 38f,
                AngleSign: -1f, MaxArcDeg: 5.8f, TipBendDeg: 2.4f, AxialPressPx: 4.0f),
            Tail: new RegionSpec(
                PivotX: 496f, PivotY: 594f, TipX: 602f, TipY: 534f,
                PerpMin: -114f, PerpMax: 114f, FadePerp: 54f, RampLen: 0.70f,
                MinX: 476f, MinY: 410f, GuardFade: 60f,
                AngleSign: 1f, MaxArcDeg: 5.4f, TipBendDeg: 2.4f, WaveLagRad: 1.50f, PerpWavePx: 2.4f)),

        (PetCharacterId.Astra, "sweat") => new(
            LeftEar: new RegionSpec(
                PivotX: 162f, PivotY: 154f, TipX: 98f, TipY: 64f,
                PerpMin: -98f, PerpMax: 90f, FadePerp: 40f, RampLen: 0.74f,
                MaxX: 228f, MaxY: 196f, GuardFade: 38f,
                AngleSign: 1f, MaxArcDeg: 5.6f, TipBendDeg: 2.3f, AxialPressPx: 3.8f),
            RightEar: new RegionSpec(
                PivotX: 430f, PivotY: 148f, TipX: 482f, TipY: 54f,
                PerpMin: -90f, PerpMax: 98f, FadePerp: 40f, RampLen: 0.74f,
                MinX: 364f, MaxY: 194f, GuardFade: 38f,
                AngleSign: -1f, MaxArcDeg: 5.6f, TipBendDeg: 2.3f, AxialPressPx: 3.8f),
            Tail: new RegionSpec(
                PivotX: 496f, PivotY: 594f, TipX: 602f, TipY: 534f,
                PerpMin: -114f, PerpMax: 114f, FadePerp: 54f, RampLen: 0.70f,
                MinX: 476f, MinY: 410f, GuardFade: 60f,
                AngleSign: 1f, MaxArcDeg: 5.4f, TipBendDeg: 2.4f, WaveLagRad: 1.50f, PerpWavePx: 2.4f)),

        (PetCharacterId.Astra, "cheer") => new(
            LeftEar: new RegionSpec(
                PivotX: 172f, PivotY: 150f, TipX: 110f, TipY: 58f,
                PerpMin: -98f, PerpMax: 90f, FadePerp: 40f, RampLen: 0.74f,
                MaxX: 238f, MaxY: 194f, GuardFade: 38f,
                AngleSign: 1f, MaxArcDeg: 5.8f, TipBendDeg: 2.4f, AxialPressPx: 4.0f),
            RightEar: new RegionSpec(
                PivotX: 448f, PivotY: 146f, TipX: 496f, TipY: 52f,
                PerpMin: -90f, PerpMax: 98f, FadePerp: 40f, RampLen: 0.74f,
                MinX: 378f, MaxY: 192f, GuardFade: 38f,
                AngleSign: -1f, MaxArcDeg: 5.8f, TipBendDeg: 2.4f, AxialPressPx: 4.0f),
            Tail: null),

        (PetCharacterId.Astra, "long_idle") => new(
            LeftEar: new RegionSpec(
                PivotX: 168f, PivotY: 152f, TipX: 108f, TipY: 62f,
                PerpMin: -98f, PerpMax: 90f, FadePerp: 40f, RampLen: 0.74f,
                MaxX: 234f, MaxY: 196f, GuardFade: 38f,
                AngleSign: 1f, MaxArcDeg: 5.6f, TipBendDeg: 2.3f, AxialPressPx: 3.8f),
            RightEar: new RegionSpec(
                PivotX: 432f, PivotY: 148f, TipX: 482f, TipY: 58f,
                PerpMin: -90f, PerpMax: 98f, FadePerp: 40f, RampLen: 0.74f,
                MinX: 366f, MaxY: 194f, GuardFade: 38f,
                AngleSign: -1f, MaxArcDeg: 5.6f, TipBendDeg: 2.3f, AxialPressPx: 3.8f),
            Tail: null),

        (PetCharacterId.Astra, "sleep") => new(
            LeftEar: null,
            RightEar: null,
            Tail: new RegionSpec(
                PivotX: 518f, PivotY: 560f, TipX: 610f, TipY: 488f,
                PerpMin: -110f, PerpMax: 110f, FadePerp: 52f, RampLen: 0.70f,
                MinX: 494f, MinY: 392f, GuardFade: 56f,
                AngleSign: 1f, MaxArcDeg: 5.4f, TipBendDeg: 2.4f, WaveLagRad: 1.45f, PerpWavePx: 2.4f)),

        _ => null
    };

    internal static CompiledRig? GetCompiledRig(PetCharacterId character, string spriteKey) =>
        RigCache.GetOrAdd((character, spriteKey), static key => CompileRig(GetRig(key.Item1, key.Item2)));

    internal static bool HasActiveDeformation(in CharacterRig spec, in CharacterVisualPose pose, float suppressionFactor)
    {
        if (suppressionFactor <= 0.001f) return false;
        bool leftActive = spec.LeftEar is not null &&
            (MathF.Abs(pose.LeftEarAngleDeg) > 0.01f || MathF.Abs(pose.LeftEarBend) > 0.002f);
        bool rightActive = spec.RightEar is not null &&
            (MathF.Abs(pose.RightEarAngleDeg) > 0.01f || MathF.Abs(pose.RightEarBend) > 0.002f);
        bool tailActive = spec.Tail is not null &&
            (pose.TailWagAmplitude > 0.001f || MathF.Abs(pose.TailFlickImpulse) > 0.002f);
        return leftActive || rightActive || tailActive;
    }

    internal bool Draw(
        SKCanvas canvas,
        SKImage image,
        SKRect rect,
        PetCharacterId characterId,
        string spriteKey,
        in CharacterVisualPose pose,
        float suppressionFactor,
        SKSamplingOptions sampling,
        SKPaint paint)
    {
        var compiled = GetCompiledRig(characterId, spriteKey);
        if (compiled is null || !HasActiveDeformation(compiled.Spec, pose, suppressionFactor))
        {
            return false;
        }

        EnsureCachedTextureAndShader(image, sampling);
        PopulateDeformedPositions(compiled, rect, pose, suppressionFactor);

        using var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, _positions, _textures, null, MeshIndices);
        paint.Shader = _cachedShader;
        canvas.DrawVertices(vertices, SKBlendMode.Src, paint);
        paint.Shader = null;
        return true;
    }

    internal float ComputeMinSignedDoubleArea(
        PetCharacterId characterId,
        string spriteKey,
        in CharacterVisualPose pose,
        float suppressionFactor = 1f)
    {
        var compiled = GetCompiledRig(characterId, spriteKey)
            ?? throw new InvalidOperationException($"No soft mesh profile found for {characterId}/{spriteKey}.");
        PopulateDeformedPositions(compiled, new SKRect(0f, 0f, ReferenceSize, ReferenceSize), pose, suppressionFactor);

        float minArea2 = float.PositiveInfinity;
        for (int row = 0; row < MeshCells; row++)
        {
            for (int col = 0; col < MeshCells; col++)
            {
                int tl = row * MeshStride + col;
                int tr = tl + 1;
                int bl = tl + MeshStride;
                int br = bl + 1;

                float a1 = SignedDoubleArea(_positions[tl], _positions[tr], _positions[bl]);
                float a2 = SignedDoubleArea(_positions[tr], _positions[br], _positions[bl]);
                if (a1 < minArea2) minArea2 = a1;
                if (a2 < minArea2) minArea2 = a2;
            }
        }
        return minArea2;
    }

    private void PopulateDeformedPositions(
        CompiledRig compiled,
        SKRect rect,
        in CharacterVisualPose pose,
        float suppressionFactor)
    {
        float scaleX = rect.Width / ReferenceSize;
        float scaleY = rect.Height / ReferenceSize;

        for (int i = 0; i < BaseUv.Length; i++)
        {
            var uv = BaseUv[i];
            _positions[i] = new SKPoint(rect.Left + uv.X * rect.Width, rect.Top + uv.Y * rect.Height);
        }

        float gate = float.IsFinite(suppressionFactor) ? Math.Clamp(suppressionFactor, 0f, 1f) : 0f;

        if (compiled.Spec.LeftEar is { } leftSpec &&
            (MathF.Abs(pose.LeftEarAngleDeg) > 0.01f || MathF.Abs(pose.LeftEarBend) > 0.002f))
        {
            ApplyEarDeformation(
                compiled.LeftEarVertices, leftSpec,
                pose.LeftEarAngleDeg * gate, pose.LeftEarBend * gate,
                rect, scaleX, scaleY);
        }

        if (compiled.Spec.RightEar is { } rightSpec &&
            (MathF.Abs(pose.RightEarAngleDeg) > 0.01f || MathF.Abs(pose.RightEarBend) > 0.002f))
        {
            ApplyEarDeformation(
                compiled.RightEarVertices, rightSpec,
                pose.RightEarAngleDeg * gate, pose.RightEarBend * gate,
                rect, scaleX, scaleY);
        }

        if (compiled.Spec.Tail is { } tailSpec &&
            (pose.TailWagAmplitude > 0.001f || MathF.Abs(pose.TailFlickImpulse) > 0.002f))
        {
            ApplyTailDeformation(
                compiled.TailVertices, tailSpec,
                pose.TailWagPhase,
                pose.TailWagAmplitude * gate,
                pose.TailFlickImpulse * gate,
                rect, scaleX, scaleY);
        }
    }

    private void EnsureCachedTextureAndShader(SKImage image, SKSamplingOptions sampling)
    {
        if (ReferenceEquals(_cachedImage, image) && _cachedSampling.Equals(sampling) && _cachedShader is not null)
        {
            return;
        }

        _cachedShader?.Dispose();
        _cachedImage = image;
        _cachedSampling = sampling;
        _cachedShader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, sampling);

        float imgWidth = image.Width;
        float imgHeight = image.Height;
        for (int i = 0; i < BaseUv.Length; i++)
        {
            var uv = BaseUv[i];
            _textures[i] = new SKPoint(uv.X * imgWidth, uv.Y * imgHeight);
        }
    }

    private void ApplyEarDeformation(
        ActiveVertex[] verts,
        in RegionSpec spec,
        float angleDeg,
        float bendAndPress,
        SKRect rect,
        float scaleX,
        float scaleY)
    {
        float clampedAngle = Math.Clamp(angleDeg, -spec.MaxArcDeg * 1.2f, spec.MaxArcDeg * 1.2f);
        float clampedBend = Math.Clamp(bendAndPress, -1.1f, 1.1f);
        float baseRad = clampedAngle * spec.AngleSign * (MathF.PI / 180f);
        float tipBendRad = clampedBend * spec.TipBendDeg * spec.AngleSign * (MathF.PI / 180f);
        float dirX = spec.DirX;
        float dirY = spec.DirY;
        float pressDist = clampedBend * spec.AxialPressPx;

        for (int i = 0; i < verts.Length; i++)
        {
            var v = verts[i];
            float s = v.AlongNorm;
            float theta = (baseRad + tipBendRad * (s * s)) * v.Weight;
            (float sin, float cos) = MathF.SinCos(theta);

            float dRotX = (v.ClampedRelX * cos - v.ClampedRelY * sin) - v.ClampedRelX;
            float dRotY = (v.ClampedRelX * sin + v.ClampedRelY * cos) - v.ClampedRelY;

            float axialShift = pressDist * Smoothstep(0f, 1f, s) * v.Weight;
            float px = v.BaseX + dRotX + dirX * axialShift;
            float py = v.BaseY + dRotY + dirY * axialShift;

            _positions[v.Index] = new SKPoint(rect.Left + px * scaleX, rect.Top + py * scaleY);
        }
    }

    private void ApplyTailDeformation(
        ActiveVertex[] verts,
        in RegionSpec spec,
        float phase,
        float amplitude,
        float flickImpulse,
        SKRect rect,
        float scaleX,
        float scaleY)
    {
        float amp = Math.Clamp(amplitude, 0f, 1.40f);
        float flick = Math.Clamp(flickImpulse, -1.25f, 1.25f);
        float maxRad = spec.MaxArcDeg * spec.AngleSign * (MathF.PI / 180f);
        float tipCurlRad = spec.TipBendDeg * spec.AngleSign * (MathF.PI / 180f);
        float normX = spec.NormX;
        float normY = spec.NormY;

        for (int i = 0; i < verts.Length; i++)
        {
            var v = verts[i];
            float s = v.AlongNorm;
            float tipFactor = s * s;

            float localPhase = phase - s * spec.WaveLagRad;
            float primarySwing = MathF.Sin(localPhase) * maxRad * amp;
            float harmonicCurl = MathF.Sin(localPhase * 2f - 0.55f) * 0.22f * tipCurlRad * amp * tipFactor;
            float flickWhip = flick * tipCurlRad * 0.85f * MathF.Sin(Math.Clamp(s, 0f, 1.15f) * 1.65f);

            float theta = (primarySwing + harmonicCurl + flickWhip) * v.Weight;
            (float sin, float cos) = MathF.SinCos(theta);

            float dRotX = (v.ClampedRelX * cos - v.ClampedRelY * sin) - v.ClampedRelX;
            float dRotY = (v.ClampedRelX * sin + v.ClampedRelY * cos) - v.ClampedRelY;

            float waveShift = (MathF.Sin(localPhase - 0.45f) * amp + flick * 0.50f)
                * spec.PerpWavePx * tipFactor * v.Weight;
            float px = v.BaseX + dRotX + normX * waveShift;
            float py = v.BaseY + dRotY + normY * waveShift;

            _positions[v.Index] = new SKPoint(rect.Left + px * scaleX, rect.Top + py * scaleY);
        }
    }

    internal static (float Weight, float AlongNorm) EvaluateRegionWeight(in RegionSpec spec, float px, float py)
    {
        float rx = px - spec.PivotX;
        float ry = py - spec.PivotY;
        float length = spec.Length;
        float dirX = (spec.TipX - spec.PivotX) / length;
        float dirY = (spec.TipY - spec.PivotY) / length;
        float normX = -dirY;
        float normY = dirX;

        float along = rx * dirX + ry * dirY;
        float perp = rx * normX + ry * normY;
        float s = along / length;

        float w = Smoothstep(0f, spec.RampLen, s);
        w *= Smoothstep(spec.PerpMin, spec.PerpMin + spec.FadePerp, perp);
        w *= 1f - Smoothstep(spec.PerpMax - spec.FadePerp, spec.PerpMax, perp);

        if (!float.IsNaN(spec.MinX)) w *= Smoothstep(spec.MinX, spec.MinX + spec.GuardFade, px);
        if (!float.IsNaN(spec.MaxX)) w *= 1f - Smoothstep(spec.MaxX - spec.GuardFade, spec.MaxX, px);
        if (!float.IsNaN(spec.MinY)) w *= Smoothstep(spec.MinY, spec.MinY + spec.GuardFade, py);
        if (!float.IsNaN(spec.MaxY)) w *= 1f - Smoothstep(spec.MaxY - spec.GuardFade, spec.MaxY, py);

        return (Math.Clamp(w, 0f, 1f), Math.Clamp(s, 0f, 1.25f));
    }

    private static ActiveVertex CreateActiveVertex(int index, float px, float py, float weight, float alongNorm, in RegionSpec spec)
    {
        float length = spec.Length;
        float dirX = (spec.TipX - spec.PivotX) / length;
        float dirY = (spec.TipY - spec.PivotY) / length;
        float normX = -dirY;
        float normY = dirX;

        float rx = px - spec.PivotX;
        float ry = py - spec.PivotY;
        float clampedAlong = Math.Clamp(rx * dirX + ry * dirY, 0f, length * 1.12f);
        float clampedPerp = Math.Clamp(rx * normX + ry * normY, spec.PerpMin, spec.PerpMax);
        float clampedRelX = clampedAlong * dirX + clampedPerp * normX;
        float clampedRelY = clampedAlong * dirY + clampedPerp * normY;

        return new ActiveVertex(index, px, py, clampedRelX, clampedRelY, weight, alongNorm);
    }

    private static CompiledRig? CompileRig(CharacterRig? rig)
    {
        if (rig is not { } spec) return null;

        var left = new List<ActiveVertex>(160);
        var right = new List<ActiveVertex>(160);
        var tail = new List<ActiveVertex>(220);
        var activeMask = new bool[BaseUv.Length];
        int overlapCount = 0;

        for (int i = 0; i < BaseUv.Length; i++)
        {
            float px = BaseUv[i].X * ReferenceSize;
            float py = BaseUv[i].Y * ReferenceSize;

            (float lw, float ls) = spec.LeftEar is { } l ? EvaluateRegionWeight(l, px, py) : (0f, 0f);
            (float rw, float rs) = spec.RightEar is { } r ? EvaluateRegionWeight(r, px, py) : (0f, 0f);
            (float tw, float ts) = spec.Tail is { } t ? EvaluateRegionWeight(t, px, py) : (0f, 0f);

            int hits = (lw > 0.0005f ? 1 : 0) + (rw > 0.0005f ? 1 : 0) + (tw > 0.0005f ? 1 : 0);
            if (hits > 1) overlapCount++;
            if (hits == 0) continue;

            activeMask[i] = true;
            if (lw >= rw && lw >= tw && lw > 0.0005f && spec.LeftEar is { } lSpec)
            {
                left.Add(CreateActiveVertex(i, px, py, lw, ls, lSpec));
            }
            else if (rw >= lw && rw >= tw && rw > 0.0005f && spec.RightEar is { } rSpec)
            {
                right.Add(CreateActiveVertex(i, px, py, rw, rs, rSpec));
            }
            else if (tw > 0.0005f && spec.Tail is { } tSpec)
            {
                tail.Add(CreateActiveVertex(i, px, py, tw, ts, tSpec));
            }
        }

        return new CompiledRig(spec, [.. left], [.. right], [.. tail], activeMask, overlapCount);
    }

    private static float SignedDoubleArea(SKPoint a, SKPoint b, SKPoint c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static float Smoothstep(float edge0, float edge1, float x)
    {
        float denom = MathF.Max(1e-5f, edge1 - edge0);
        float t = Math.Clamp((x - edge0) / denom, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static SKPoint[] BuildBaseUv()
    {
        var uv = new SKPoint[MeshStride * MeshStride];
        for (int row = 0; row <= MeshCells; row++)
        {
            float v = row / (float)MeshCells;
            for (int col = 0; col <= MeshCells; col++)
            {
                uv[row * MeshStride + col] = new SKPoint(col / (float)MeshCells, v);
            }
        }
        return uv;
    }

    private static ushort[] BuildGridIndices(int cols, int rows)
    {
        int stride = cols + 1;
        var indices = new ushort[cols * rows * 6];
        int i = 0;
        for (int row = 0; row < rows; row++)
        {
            for (int col = 0; col < cols; col++)
            {
                int topLeft = row * stride + col;
                int bottomLeft = topLeft + stride;
                indices[i++] = (ushort)topLeft;
                indices[i++] = (ushort)(topLeft + 1);
                indices[i++] = (ushort)bottomLeft;
                indices[i++] = (ushort)(topLeft + 1);
                indices[i++] = (ushort)(bottomLeft + 1);
                indices[i++] = (ushort)bottomLeft;
            }
        }
        return indices;
    }

    public void Dispose()
    {
        _cachedShader?.Dispose();
        _cachedShader = null;
        _cachedImage = null;
    }
}
