using Parergon.App.Models.Templates;

namespace Parergon.App.Models.Rendering.Containers;

/// <summary>
/// Evaluated layout input for contract validation. It is independent of the
/// legacy template JSON and does not introduce another persistent schema.
/// </summary>
public sealed record ContainerLayoutDocument
{
    public IReadOnlyList<LayoutInfoBar> InfoBars
    {
        get;
        init;
    } = [];

    public IReadOnlyList<ContainerPlacement> Placements
    {
        get;
        init;
    } = [];

    public ContainerFrame Frame
    {
        get;
        init;
    } = new();

    public ContainerCanvasPolicy Canvas
    {
        get;
        init;
    } = new();
}

public sealed record ContainerCanvasPolicy
{
    public double? MinimumAspectRatio
    {
        get;
        init;
    }

    public CanvasSide WidthExpansionSide
    {
        get;
        init;
    } = CanvasSide.Left;
}

public sealed record LayoutInfoBar(string Id, LayoutContainer Root);

public abstract record ContainerPlacement(string Id, string InfoBarId)
{
    public DuInsets Inset
    {
        get;
        init;
    }

    public LayoutEmptyBehavior EmptyBehavior
    {
        get;
        init;
    } = LayoutEmptyBehavior.Keep;
}

public sealed record FrameContainerPlacement(string Id, string InfoBarId, LayoutAxisSize Thickness)
    : ContainerPlacement(Id, InfoBarId)
{
    public LayoutFrameSpan Span
    {
        get;
        init;
    } = LayoutFrameSpan.Photo;
}

public enum LayoutFrameSpan
{
    Photo,
    Canvas
}

public sealed record OverlayContainerPlacement(string Id, string InfoBarId) : ContainerPlacement(Id, InfoBarId)
{
    public LayoutAxisSize Width
    {
        get;
        init;
    } = LayoutAxisSize.Content();

    public LayoutAxisSize Height
    {
        get;
        init;
    } = LayoutAxisSize.Content();

    public LayoutOverlayReference Reference
    {
        get;
        init;
    } = LayoutOverlayReference.Photo;

    public OverlayAnchor Anchor
    {
        get;
        init;
    } = OverlayAnchor.BottomRight;

    public double OffsetX
    {
        get;
        init;
    }

    public double OffsetY
    {
        get;
        init;
    }

    public LayoutLength? OffsetXLength
    {
        get;
        init;
    }

    public LayoutLength? OffsetYLength
    {
        get;
        init;
    }

    public LayoutOverlayClip Clip
    {
        get;
        init;
    } = LayoutOverlayClip.Canvas;
}

public enum LayoutOverlayClip
{
    Canvas,
    Reference
}

public enum LayoutOverlayReferenceKind
{
    Photo,
    Canvas,
    FramePlacement
}

public sealed record LayoutOverlayReference(LayoutOverlayReferenceKind Kind, string? PlacementId = null)
{
    public static LayoutOverlayReference Photo
    {
        get;
    } = new(LayoutOverlayReferenceKind.Photo);

    public static LayoutOverlayReference Canvas
    {
        get;
    } = new(LayoutOverlayReferenceKind.Canvas);

    public static LayoutOverlayReference FramePlacement(string placementId) =>
        new(LayoutOverlayReferenceKind.FramePlacement, placementId);
}

public sealed record ContainerFrame
{
    public ContainerFrameEdge Top
    {
        get;
        init;
    } = ContainerFrameEdge.None;

    public ContainerFrameEdge Right
    {
        get;
        init;
    } = ContainerFrameEdge.None;

    public ContainerFrameEdge Bottom
    {
        get;
        init;
    } = ContainerFrameEdge.None;

    public ContainerFrameEdge Left
    {
        get;
        init;
    } = ContainerFrameEdge.None;

    public ContainerFrameEdge GetSide(CanvasSide side) => side switch
    {
        CanvasSide.Top => Top,
        CanvasSide.Right => Right,
        CanvasSide.Bottom => Bottom,
        CanvasSide.Left => Left,
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };
}

public sealed record ContainerFrameEdge(FrameSideType Kind, LayoutLength? Thickness = null, string? PlacementId = null)
{
    public static ContainerFrameEdge None
    {
        get;
    } = new(FrameSideType.None);

    public static ContainerFrameEdge Border(LayoutLength thickness) => new(FrameSideType.Border, thickness);

    public static ContainerFrameEdge InfoBar(string placementId) =>
        new(FrameSideType.InfoBar, PlacementId: placementId);
}

public sealed record ContainerPlacementLayout(
    string Id,
    string InfoBarId,
    DuRect Bounds,
    DuRect Clip,
    LayoutBox Root,
    bool IsOverlay);

public sealed record ContainerCompositionLayout(
    DuRect Canvas,
    DuRect Photo,
    IReadOnlyList<ContainerPlacementLayout> Placements,
    RasterImageSize CanvasPixelSize,
    CanvasPaddingAppliedSource PaddingSource = CanvasPaddingAppliedSource.None,
    double? AppliedTemplateMinimumAspectRatio = null,
    int OuterPadLeftPx = 0,
    int OuterPadTopPx = 0);
