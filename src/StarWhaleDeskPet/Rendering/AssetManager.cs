using SkiaSharp;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.Rendering;

public sealed class AssetManager : IDisposable
{
    private readonly Dictionary<(PetCharacterId, string), SKImage> _images = new();
    private readonly ActionClipLibrary _actionLibrary = new();

    public static bool CanMirrorHorizontally(PetCharacterId characterId) => false;

    public void LoadFromDirectory(string assetsRoot)
    {
        Dispose();

        LoadCharacterSet(PetCharacterId.Whale, Path.Combine(assetsRoot, "whale"));
        LoadCharacterSet(PetCharacterId.Astra, Path.Combine(assetsRoot, "astra"));
    }

    private void LoadCharacterSet(PetCharacterId id, string dir)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        _actionLibrary.ScanCharacterDirectory(id, dir);

        string[] keys =
        [
            "normal", "typing_left", "typing_right", "typing_both", "sweat",
            "milk_tea", "long_idle", "sleep", "startled", "cheer", "farewell"
        ];
        foreach (string key in keys)
        {
            string file = Path.Combine(dir, key + ".png");
            if (!File.Exists(file)) continue;

            if (DangoHandRenderer.UsesDangoHands(key))
            {
                string fgMaskFile = Path.Combine(dir, key + "_fg.png");
                var cleaned = LoadSittingSpriteWithoutOldFingers(id, key, file, fgMaskFile);
                if (cleaned is not null)
                {
                    _images[(id, key)] = cleaned;
                }
                continue;
            }

            using var data = SKData.Create(file);
            if (data is null) continue;
            var img = SKImage.FromEncodedData(data);
            if (img is not null)
            {
                _images[(id, key)] = img;
            }
        }
    }

    private static unsafe SKImage? LoadSittingSpriteWithoutOldFingers(
        PetCharacterId id, string key, string spriteFile, string fgMaskFile)
    {
        var info = new SKImageInfo(640, 640, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bmp = SKBitmap.Decode(spriteFile, info);
        if (bmp is null) return null;

        using var fgBmp = File.Exists(fgMaskFile) ? SKBitmap.Decode(fgMaskFile, info) : null;
        if (fgBmp is null)
        {
            return SKImage.FromBitmap(bmp);
        }

        bool isWhale = id == PetCharacterId.Whale;
        uint* srcPtr = (uint*)bmp.GetPixels();
        uint* fgPtr = (uint*)fgBmp.GetPixels();

        int cuffBottomY = isWhale
            ? (key == "normal" ? 591 : 576)
            : 576;

        for (int y = Math.Max(576, cuffBottomY); y < 640; y++)
        {
            for (int x = 96; x < 436; x++)
            {
                if (isWhale && x is > 214 and < 262) continue;
                if (!isWhale && x is > 255 and < 355) continue;

                int idx = y * 640 + x;
                if ((byte)(fgPtr[idx] >> 24) > 16)
                {
                    srcPtr[idx] = 0;
                }
            }
        }

        return SKImage.FromBitmap(bmp);
    }

    public static string ResolveSpriteKey(in CharacterVisualPose pose)
    {
        bool left = pose.LeftHandCycle is >= 0f and <= 1f;
        bool right = pose.RightHandCycle is >= 0f and <= 1f;

        switch (pose.Activity)
        {
            case CharacterActivity.Sleep: return "sleep";
            case CharacterActivity.LongIdle: return "long_idle";
            case CharacterActivity.Farewell: return "farewell";
            case CharacterActivity.Startled:
                if (!left && !right) return "startled";
                break;
            case CharacterActivity.IdleAction:
                return pose.IdleAction switch
                {
                    IdleActionKind.SipMilkTea => "milk_tea",
                    IdleActionKind.KnockGlass or IdleActionKind.StretchAndSway or IdleActionKind.HappyHop => "cheer",
                    _ => "normal"
                };
        }

        if (pose.Activity != CharacterActivity.Startled)
        {
            if (pose.Expression == CharacterExpression.Cheer) return "cheer";
            if (pose.Expression == CharacterExpression.Startled) return "startled";
            if (pose.IsSweating || pose.Expression == CharacterExpression.Sweat) return "sweat";
        }

        return "normal";
    }

    public SKImage? GetSprite(in CharacterVisualPose pose) => GetSprite(pose.CharacterId, ResolveSpriteKey(pose), out _);

    internal SKImage? GetSprite(PetCharacterId id, string spriteKey, out string actualKey)
    {
        if (_images.TryGetValue((id, spriteKey), out var exact))
        {
            actualKey = spriteKey;
            return exact;
        }

        actualKey = "normal";
        return _images.GetValueOrDefault((id, actualKey));
    }

    public IReadOnlyList<ActionClipEntry> GetActionCatalog(PetCharacterId id) => _actionLibrary.GetCatalog(id);

    public IReadOnlyList<ActionClipEntry> GetPlayableActionCatalog(PetCharacterId id) =>
        _actionLibrary.GetPlayableWebpCatalog(id);

    public string[] GetExternalActionIds(PetCharacterId id) => _actionLibrary.GetActionIds(id);

    public ActionClipData? GetOrLoadActionClip(PetCharacterId id, string actionId) =>
        _actionLibrary.GetOrLoadClip(id, actionId);

    internal int CachedActionClipCount => _actionLibrary.CachedClipCount;
    internal long CachedActionClipBytes => _actionLibrary.CachedBytes;
    internal int ActionClipDecodeAttempts => _actionLibrary.DecodeAttemptCount;

    public SKImage? TryGetForegroundHandsBitmap(PetCharacterId id, string spriteKey) => null;

    public bool HasLoadedAssets => _images.Count > 0;

    public void Dispose()
    {
        foreach (var img in _images.Values)
        {
            img.Dispose();
        }
        _images.Clear();
        _actionLibrary.Dispose();
    }
}
