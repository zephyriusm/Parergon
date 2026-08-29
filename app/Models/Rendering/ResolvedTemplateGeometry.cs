using Watermark.App.Models.Templates;

namespace Watermark.App.Models.Rendering;

/// <summary>
/// Final pixel geometry derived in Managed code. It contains no percentages,
/// canvas references, or visual-scale design values.
/// </summary>
public sealed record ResolvedTemplateGeometry(
    RasterImageSize CanvasSize,
    PixelRect ImageBounds,
    ResolvedFrameSide Top,
    ResolvedFrameSide Right,
    ResolvedFrameSide Bottom,
    ResolvedFrameSide Left,
    IReadOnlyList<ResolvedTemplateOverlay> Overlays,
    IReadOnlyList<ResolvedInfoBarPlacement> InfoBarPlacements);

/// <summary>
/// Final structural side pixels. PlacementId is an opaque render-plan ID, not
/// a template InfoBar identifier.
/// </summary>
public sealed record ResolvedFrameSide(
    FrameSideType Type,
    PixelRect Bounds,
    ArgbColor? Color,
    string? PlacementId);

/// <summary>
/// Final pixel bounds of a template-declared overlay placement.
/// </summary>
public sealed record ResolvedTemplateOverlay(
    string Id,
    PixelRect Bounds,
    string PlacementId);

/// <summary>
/// A reusable InfoBar definition materialized at one concrete placement. The
/// local scale is placement-specific so one definition can safely appear at
/// multiple structural sides or overlays.
/// </summary>
public sealed record ResolvedInfoBarPlacement(
    string PlacementId,
    string InfoBarId,
    EffectiveInfoBar InfoBar,
    PixelRect Bounds,
    int DefaultThicknessPx,
    int ActualThicknessPx,
    double LocalScale);
