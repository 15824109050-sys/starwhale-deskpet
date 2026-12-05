using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet.Native;

/// <summary>
/// Stage hit regions in DIPs, derived from the render layout and passed to the no-activate Win32 hit window.
/// </summary>
public readonly record struct HitRegionRect(
    string Id,
    PetCharacterId CharacterId,
    HitZoneType ZoneType,
    float X,
    float Y,
    float Width,
    float Height);

public enum HitInteractionKind
{
    Click = 0,
    DoubleClick = 1,
    HeadRub = 2,
    DragStarted = 3,
    DragDelta = 4,
    DragEnded = 5,
    ContextMenu = 6
}

public readonly record struct HitInteractionEvent(
    HitInteractionKind Kind,
    HitZoneType ZoneType,
    PetCharacterId CharacterId,
    float LocalDipX,
    float LocalDipY,
    float DeltaDipX,
    float DeltaDipY,
    int ScreenX,
    int ScreenY);

public readonly record struct ScreenAnchorPlacement(
    string DeviceName,
    int WindowScreenX,
    int WindowScreenY,
    int WindowPixelWidth,
    int WindowPixelHeight,
    float DpiScale,
    float MarginRightDip,
    float MarginBottomDip);

/// <summary>
/// Host contract for the layered visual window and no-activate native hit window.
/// </summary>
public interface INativeStageHost : IDisposable
{
    event Action<HitInteractionEvent>? InteractionOccurred;
    event Action<ScreenAnchorPlacement>? PlacementChanged;

    float CurrentDpiScale { get; }
    ScreenAnchorPlacement CurrentPlacement { get; }
    bool IsStageHidden { get; }

    void InitializeStage(float stageDipWidth, float stageDipHeight, string? preferredDeviceName, float marginRightDip, float marginBottomDip, bool alwaysOnTop);
    void ResizeStage(float stageDipWidth, float stageDipHeight);
    void SetAlwaysOnTop(bool alwaysOnTop);
    void SetMenuSuspended(bool suspended);
    void SetClickThrough(bool clickThrough);
    void SetStageHidden(bool hidden);
    void SetVisualOffset(int offsetPixelX, int offsetPixelY);
    void MoveToScreenCorner(string? preferredDeviceName, float marginRightDip, float marginBottomDip);

    void PresentPremultipliedBgra(ReadOnlySpan<byte> bgraPremulPixels, int pixelWidth, int pixelHeight);

    /// <summary>
    /// Updates no-activate hit rectangles in DIPs relative to the stage origin.
    /// </summary>
    void UpdateHitRegions(IReadOnlyList<HitRegionRect> dipRegions);
}

/// <summary>
/// Raw Input monitor contract with a GetLastInputInfo fallback.
/// </summary>
public interface IAnonymousInputSource : IDisposable
{
    event Action<AnonymousInputPulse>? PulseReceived;

    bool IsRawInputActive { get; }
    bool IsPrivacyPaused { get; }

    void Start();
    void SetPrivacyPaused(bool paused);
    long GetSystemIdleMilliseconds();
}
