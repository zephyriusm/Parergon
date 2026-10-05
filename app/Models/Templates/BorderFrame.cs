using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

/// <summary>
/// A template frame has four structural sides. A side can be a border, an
/// information bar placement, or intentionally absent.
/// </summary>
public sealed class FrameDefinition {
    public required FrameSideSpec Top { get; init; }

    public required FrameSideSpec Right { get; init; }

    public required FrameSideSpec Bottom { get; init; }

    public required FrameSideSpec Left { get; init; }

    public FrameSideSpec GetSide(CanvasSide side) {
        return side switch {
            CanvasSide.Top => Top,
            CanvasSide.Right => Right,
            CanvasSide.Bottom => Bottom,
            CanvasSide.Left => Left,
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, null),
        };
    }
}

/// <summary>
/// Template intent for one structural frame side. Pixel bounds belong to the
/// later layout-resolution phase and are deliberately absent here.
/// </summary>
public sealed class FrameSideSpec {
    /// <summary>
    /// Explicit in v5 template JSON. Legacy versions require manual migration
    /// and are never interpreted by this model.
    /// </summary>
    public required FrameSideType Type { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FrameSizing Sizing { get; init; }

    /// <summary>
    /// Border percentages resolve against the source image long edge because
    /// they are visual dimensions. Information-bar percentages resolve against
    /// their physical thickness axis by default: image height for top/bottom
    /// and image width for left/right. A v6 canvas can select longEdge for
    /// InfoBar thickness instead. Border sides may omit it and inherit the built-in
    /// zero default. Fixed information bars require a positive value; content
    /// sizing treats an omitted value as zero minimum thickness. None sides
    /// carry no size.
    /// </summary>
    public decimal? Percent { get; init; }

    /// <summary>
    /// Border-specific color. It falls back to the built-in border color when
    /// omitted and is invalid for non-border side types.
    /// </summary>
    public ArgbColor? Color { get; init; }

    /// <summary>
    /// Information-bar-specific logical identifier. Placement belongs to this
    /// side; the referenced InfoBar defines only content and styling.
    /// </summary>
    public string? InfoBarId { get; init; }
}
