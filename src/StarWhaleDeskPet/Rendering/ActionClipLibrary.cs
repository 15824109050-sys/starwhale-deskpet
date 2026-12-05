using System.Globalization;
using System.Text.RegularExpressions;
using SkiaSharp;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.Rendering;

public enum ActionClipSourceKind
{
    AnimatedWebp = 0,
    AnimatedGif = 1,
    PngSequence = 2
}

public readonly record struct ActionClipEntry(
    PetCharacterId CharacterId,
    string ActionId,
    string DisplayName,
    string SourcePath,
    ActionClipSourceKind SourceKind);

public sealed class ActionClipData : IDisposable
{
    public string ActionId { get; }
    public string DisplayName { get; }
    public SKImage[] Frames { get; }
    public float[] FrameDurationsSec { get; }
    public float TotalDurationSec { get; }
    public long EstimatedBytes { get; }

    public ActionClipData(string actionId, string displayName, SKImage[] frames, float[] frameDurationsSec)
    {
        ActionId = actionId;
        DisplayName = displayName;
        Frames = frames;
        FrameDurationsSec = frameDurationsSec;
        float total = 0f;
        for (int i = 0; i < frameDurationsSec.Length; i++)
        {
            total += frameDurationsSec[i];
        }
        TotalDurationSec = MathF.Max(0.05f, total);

        long bytes = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            bytes += (long)frames[i].Width * frames[i].Height * 4L;
        }
        EstimatedBytes = bytes;
    }

    public SKImage SampleFrame(float elapsedSec)
    {
        if (Frames.Length == 1) return Frames[0];
        float wrapped = elapsedSec >= 0f ? (elapsedSec % TotalDurationSec) : 0f;
        float acc = 0f;
        for (int i = 0; i < Frames.Length; i++)
        {
            acc += FrameDurationsSec[i];
            if (wrapped < acc)
            {
                return Frames[i];
            }
        }
        return Frames[^1];
    }

    public void Dispose()
    {
        for (int i = 0; i < Frames.Length; i++)
        {
            Frames[i].Dispose();
        }
    }
}

public sealed partial class ActionClipLibrary : IDisposable
{
    private const int DefaultMaxCachedClips = 2;
    private const long DefaultMaxSingleClipBytes = 192L * 1024 * 1024; // 192 MiB maximum decoded size per clip.
    private const long DefaultMaxTotalCacheBytes = 224L * 1024 * 1024;  // 224 MiB total cache budget; evict before allocating to avoid peak memory spikes.
    private const float DefaultSequenceFrameSec = 1f / 16f;
    private const float MinFrameDurationSec = 0.02f;
    private const float FallbackCodecFrameSec = 1f / 15f;

    public static readonly IReadOnlyDictionary<string, string> StandardActionNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["sip_tea"] = "Sip bubble tea",
            ["yawn_stretch"] = "Yawn and stretch",
            ["heart_pose"] = "Heart pose and wink",
            ["eat_snack"] = "Nibble a crunchy snack",
            ["happy_cheer"] = "Cheer with both fists",
            ["listen_music"] = "Listen to music",
            ["look_curious"] = "Look around curiously",
            ["sleepy_nod"] = "Nod off and wake up",
            ["sunglasses_cool"] = "Adjust sunglasses",
            ["hug_pillow"] = "Hug a favorite pillow",
            ["knock_screen"] = "Tap the screen",
            ["take_notes"] = "Take a few notes",
            ["wipe_sweat"] = "Wipe brow and smile",
            ["magic_sparkle"] = "Magic bubbles / starlight",
            ["shy_cover"] = "Hide and peek shyly"
        };

    private sealed class CacheNode
    {
        public required (PetCharacterId, string) Key { get; init; }
        public required ActionClipData Clip { get; init; }
    }

    private readonly Dictionary<PetCharacterId, List<ActionClipEntry>> _catalog = new();
    private readonly Dictionary<PetCharacterId, ActionClipEntry[]> _playableWebpCatalog = new();
    private readonly Dictionary<(PetCharacterId, string), ActionClipEntry> _entryMap = new();
    private readonly Dictionary<(PetCharacterId, string), LinkedListNode<CacheNode>> _cacheLookup = new();
    private readonly HashSet<(PetCharacterId, string)> _failedKeys = new();
    private readonly LinkedList<CacheNode> _lruList = new();
    private readonly int _maxCachedClips;
    private readonly long _maxSingleClipBytes;
    private readonly long _maxTotalCacheBytes;
    private long _cachedBytes;

    public ActionClipLibrary(
        int maxCachedClips = DefaultMaxCachedClips,
        long maxSingleClipBytes = DefaultMaxSingleClipBytes,
        long maxTotalCacheBytes = DefaultMaxTotalCacheBytes)
    {
        _maxCachedClips = Math.Max(1, maxCachedClips);
        _maxSingleClipBytes = Math.Max(4L * 1024 * 1024, maxSingleClipBytes);
        _maxTotalCacheBytes = Math.Max(_maxSingleClipBytes, maxTotalCacheBytes);
    }

    public int CachedClipCount => _lruList.Count;
    public long CachedBytes => _cachedBytes;
    internal int DecodeAttemptCount { get; private set; }

    public static string ResolveDisplayName(string actionId) =>
        StandardActionNames.TryGetValue(actionId, out string? friendly)
            ? friendly
            : actionId;

    public void ScanCharacterDirectory(PetCharacterId id, string characterDir)
    {
        ClearCharacter(id);
        string actionsDir = Path.Combine(characterDir, "actions");
        if (!Directory.Exists(actionsDir))
        {
            return;
        }

        var found = new Dictionary<string, ActionClipEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (string file in SafeEnumerateFiles(actionsDir, "*.webp"))
        {
            string actionId = Path.GetFileNameWithoutExtension(file);
            if (string.IsNullOrWhiteSpace(actionId)) continue;
            found[actionId] = new ActionClipEntry(
                id, actionId, ResolveDisplayName(actionId), file, ActionClipSourceKind.AnimatedWebp);
        }

        foreach (string file in SafeEnumerateFiles(actionsDir, "*.gif"))
        {
            string actionId = Path.GetFileNameWithoutExtension(file);
            if (string.IsNullOrWhiteSpace(actionId) || found.ContainsKey(actionId)) continue;
            found[actionId] = new ActionClipEntry(
                id, actionId, ResolveDisplayName(actionId), file, ActionClipSourceKind.AnimatedGif);
        }

        foreach (string subDir in SafeEnumerateDirectories(actionsDir))
        {
            string actionId = Path.GetFileName(subDir);
            if (string.IsNullOrWhiteSpace(actionId) || found.ContainsKey(actionId)) continue;
            bool hasPng = SafeEnumerateFiles(subDir, "frame_*.png").Count > 0
                || SafeEnumerateFiles(subDir, "*.png").Count > 0;
            if (!hasPng) continue;
            found[actionId] = new ActionClipEntry(
                id, actionId, ResolveDisplayName(actionId), subDir, ActionClipSourceKind.PngSequence);
        }

        var ordered = found.Values
            .OrderBy(static e => e.ActionId, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _catalog[id] = ordered;
        foreach (var entry in ordered)
        {
            _entryMap[(id, entry.ActionId.ToLowerInvariant())] = entry;
        }
    }

    public IReadOnlyList<ActionClipEntry> GetCatalog(PetCharacterId id) =>
        _catalog.TryGetValue(id, out var list) ? list : Array.Empty<ActionClipEntry>();

    public IReadOnlyList<ActionClipEntry> GetPlayableWebpCatalog(PetCharacterId id)
    {
        if (_playableWebpCatalog.TryGetValue(id, out var cached))
        {
            return cached;
        }

        var raw = GetCatalog(id);
        if (raw.Count == 0)
        {
            _playableWebpCatalog[id] = Array.Empty<ActionClipEntry>();
            return Array.Empty<ActionClipEntry>();
        }

        var playable = new List<ActionClipEntry>(raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            var entry = raw[i];
            if (entry.SourceKind == ActionClipSourceKind.AnimatedWebp && ProbeIsAnimatedWebp(entry.SourcePath))
            {
                playable.Add(entry);
            }
        }
        var result = playable.ToArray();
        _playableWebpCatalog[id] = result;
        return result;
    }

    public string[] GetActionIds(PetCharacterId id) =>
        GetPlayableWebpCatalog(id).Select(static e => e.ActionId).ToArray();

    private static bool ProbeIsAnimatedWebp(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return false;
            using var codec = SKCodec.Create(filePath);
            return codec is not null
                && codec.EncodedFormat == SKEncodedImageFormat.Webp
                && codec.Info.Width > 0
                && codec.Info.Height > 0
                && codec.FrameCount >= 2;
        }
        catch
        {
            return false;
        }
    }

    public ActionClipData? GetOrLoadClip(PetCharacterId id, string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return null;
        var key = (id, actionId.ToLowerInvariant());

        if (_cacheLookup.TryGetValue(key, out var node))
        {
            _lruList.Remove(node);
            _lruList.AddFirst(node);
            return node.Value.Clip;
        }

        if (_failedKeys.Contains(key) || !_entryMap.TryGetValue(key, out var entry))
        {
            return null;
        }

        DecodeAttemptCount++;
        ActionClipData? decoded = DecodeEntryWithBudgetSafely(entry);
        if (decoded is null || decoded.EstimatedBytes > _maxSingleClipBytes)
        {
            decoded?.Dispose();
            _failedKeys.Add(key);
            return null;
        }

        EvictToMakeRoom(decoded.EstimatedBytes);
        var newNode = new LinkedListNode<CacheNode>(new CacheNode { Key = key, Clip = decoded });
        _lruList.AddFirst(newNode);
        _cacheLookup[key] = newNode;
        _cachedBytes += decoded.EstimatedBytes;

        return decoded;
    }

    private void EvictToMakeRoom(long incomingBytes)
    {
        while ((_lruList.Count >= _maxCachedClips || _cachedBytes + incomingBytes > _maxTotalCacheBytes)
               && _lruList.Last is { } oldest)
        {
            _lruList.RemoveLast();
            _cacheLookup.Remove(oldest.Value.Key);
            _cachedBytes = Math.Max(0, _cachedBytes - oldest.Value.Clip.EstimatedBytes);
            oldest.Value.Clip.Dispose();
        }
    }

    private static List<string> SafeEnumerateFiles(string dir, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly)
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    private static List<string> SafeEnumerateDirectories(string dir)
    {
        try
        {
            return Directory.EnumerateDirectories(dir, "*", SearchOption.TopDirectoryOnly)
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    private static List<string> ListSequenceFiles(string dir)
    {
        var files = SafeEnumerateFiles(dir, "frame_*.png");
        if (files.Count == 0) files = SafeEnumerateFiles(dir, "*.png");
        files.Sort(CompareNaturalFileNames);
        return files;
    }

    private ActionClipData? DecodeEntryWithBudgetSafely(in ActionClipEntry entry)
    {
        try
        {
            return entry.SourceKind switch
            {
                ActionClipSourceKind.AnimatedWebp or ActionClipSourceKind.AnimatedGif => DecodeCodecAnimation(entry),
                ActionClipSourceKind.PngSequence => DecodePngSequence(entry),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private ActionClipData? DecodeCodecAnimation(in ActionClipEntry entry)
    {
        if (!File.Exists(entry.SourcePath)) return null;
        using var data = SKData.Create(entry.SourcePath);
        if (data is null) return null;

        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0) return null;
        if (entry.SourceKind == ActionClipSourceKind.AnimatedWebp && codec.EncodedFormat != SKEncodedImageFormat.Webp)
        {
            return null;
        }

        int width = codec.Info.Width;
        int height = codec.Info.Height;
        int frameCount = Math.Max(1, codec.FrameCount);
        long estimatedBytes;
        try
        {
            estimatedBytes = checked((long)width * height * 4L * frameCount);
        }
        catch (OverflowException)
        {
            return null;
        }
        if (estimatedBytes <= 0 || estimatedBytes > _maxSingleClipBytes) return null;

        EvictToMakeRoom(estimatedBytes);

        var canvasInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var frameInfos = codec.FrameInfo;
        long frameByteSize = (long)width * height * 4L;
        long allocatedBytes = 0;

        var frames = new List<SKImage>(frameCount);
        var durations = new List<float>(frameCount);

        using var compositeBmp = new SKBitmap(canvasInfo);
        using var compositeCanvas = new SKCanvas(compositeBmp);
        compositeCanvas.Clear(SKColors.Transparent);

        try
        {
            if (frameCount == 1 || frameInfos.Length == 0)
            {
                if (entry.SourceKind == ActionClipSourceKind.AnimatedWebp)
                {
                    return null;
                }
                var result = codec.GetPixels(canvasInfo, compositeBmp.GetPixels());
                if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
                var img = SKImage.FromBitmap(compositeBmp);
                if (img is null) return null;
                frames.Add(img);
                durations.Add(FallbackCodecFrameSec);
                return new ActionClipData(entry.ActionId, entry.DisplayName, frames.ToArray(), durations.ToArray());
            }

            var framesByIndex = new SKImage?[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                if (allocatedBytes + frameByteSize > _maxSingleClipBytes)
                {
                    foreach (var img in frames) img.Dispose();
                    return null;
                }

                var info = i < frameInfos.Length ? frameInfos[i] : default;
                int requiredFrame = info.RequiredFrame;
                int priorFrame = -1;

                if (requiredFrame >= 0 && requiredFrame < i && framesByIndex[requiredFrame] is { } reqImg)
                {
                    compositeCanvas.Clear(SKColors.Transparent);
                    using var copyPaint = new SKPaint { BlendMode = SKBlendMode.Src };
                    compositeCanvas.DrawImage(reqImg, 0, 0, copyPaint);
                    compositeCanvas.Flush();
                    priorFrame = requiredFrame;
                }
                else
                {
                    compositeCanvas.Clear(SKColors.Transparent);
                    compositeCanvas.Flush();
                }

                var options = new SKCodecOptions(i, priorFrame);
                var decodeResult = codec.GetPixels(canvasInfo, compositeBmp.GetPixels(), options);
                if (decodeResult is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                {
                    continue;
                }

                var snapshot = SKImage.FromBitmap(compositeBmp);
                if (snapshot is null) continue;
                framesByIndex[i] = snapshot;
                frames.Add(snapshot);
                allocatedBytes += frameByteSize;

                float durSec = info.Duration > 0
                    ? MathF.Max(MinFrameDurationSec, info.Duration / 1000f)
                    : FallbackCodecFrameSec;
                durations.Add(durSec);
            }

            if (frames.Count == 0 ||
                (entry.SourceKind == ActionClipSourceKind.AnimatedWebp && frames.Count < 2))
            {
                foreach (var img in frames) img.Dispose();
                return null;
            }
            return new ActionClipData(entry.ActionId, entry.DisplayName, frames.ToArray(), durations.ToArray());
        }
        catch
        {
            foreach (var img in frames) img.Dispose();
            return null;
        }
    }

    private ActionClipData? DecodePngSequence(in ActionClipEntry entry)
    {
        if (!Directory.Exists(entry.SourcePath)) return null;
        var files = ListSequenceFiles(entry.SourcePath);
        if (files.Count == 0) return null;

        var encodedFrames = new List<SKData>(files.Count);
        var frames = new List<SKImage>(files.Count);
        var durations = new List<float>(files.Count);
        try
        {
            long estimatedBytes = 0;
            foreach (string file in files)
            {
                var data = SKData.Create(file);
                if (data is null) continue;
                using var codec = SKCodec.Create(data);
                if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
                {
                    data.Dispose();
                    continue;
                }
                estimatedBytes = checked(estimatedBytes + (long)codec.Info.Width * codec.Info.Height * 4L);
                if (estimatedBytes > _maxSingleClipBytes)
                {
                    data.Dispose();
                    return null;
                }
                encodedFrames.Add(data);
            }
            if (encodedFrames.Count == 0) return null;

            EvictToMakeRoom(estimatedBytes);

            long allocatedBytes = 0;
            foreach (var data in encodedFrames)
            {
                var img = SKImage.FromEncodedData(data);
                if (img is null) continue;
                long frameBytes = (long)img.Width * img.Height * 4L;
                if (allocatedBytes + frameBytes > _maxSingleClipBytes)
                {
                    img.Dispose();
                    foreach (var prev in frames) prev.Dispose();
                    return null;
                }
                frames.Add(img);
                durations.Add(DefaultSequenceFrameSec);
                allocatedBytes += frameBytes;
            }
            if (frames.Count == 0) return null;
            return new ActionClipData(entry.ActionId, entry.DisplayName, frames.ToArray(), durations.ToArray());
        }
        catch
        {
            foreach (var img in frames) img.Dispose();
            return null;
        }
        finally
        {
            foreach (var data in encodedFrames) data.Dispose();
        }
    }

    private static int CompareNaturalFileNames(string a, string b)
    {
        string nameA = Path.GetFileNameWithoutExtension(a);
        string nameB = Path.GetFileNameWithoutExtension(b);
        var matchA = TrailingDigitsRegex().Match(nameA);
        var matchB = TrailingDigitsRegex().Match(nameB);
        if (matchA.Success && matchB.Success &&
            string.Equals(nameA[..matchA.Index], nameB[..matchB.Index], StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(matchA.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numA) &&
            int.TryParse(matchB.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numB))
        {
            return numA.CompareTo(numB);
        }
        return StringComparer.OrdinalIgnoreCase.Compare(nameA, nameB);
    }

    [GeneratedRegex(@"\d+$")]
    private static partial Regex TrailingDigitsRegex();

    private void ClearCharacter(PetCharacterId id)
    {
        _playableWebpCatalog.Remove(id);
        if (_catalog.TryGetValue(id, out var existing))
        {
            foreach (var entry in existing)
            {
                var key = (id, entry.ActionId.ToLowerInvariant());
                _entryMap.Remove(key);
                _failedKeys.Remove(key);
                if (_cacheLookup.Remove(key, out var node))
                {
                    _lruList.Remove(node);
                    _cachedBytes = Math.Max(0, _cachedBytes - node.Value.Clip.EstimatedBytes);
                    node.Value.Clip.Dispose();
                }
            }
            _catalog.Remove(id);
        }
    }

    public void Dispose()
    {
        foreach (var node in _lruList)
        {
            node.Clip.Dispose();
        }
        _lruList.Clear();
        _cacheLookup.Clear();
        _failedKeys.Clear();
        _entryMap.Clear();
        _catalog.Clear();
        _cachedBytes = 0;
    }
}
