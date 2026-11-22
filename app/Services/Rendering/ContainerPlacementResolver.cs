using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Gives each root its external box in photo-long-edge du. Structural sides
/// are measured once against their declared photo/canvas span. Explicit canvas
/// composition can add side whitespace; overlays never change the canvas.
/// </summary>
public sealed class ContainerPlacementResolver(ContainerLayoutEngine engine)
{
    private readonly ContainerLayoutEngine _engine = engine ?? throw new ArgumentNullException(nameof(engine));

    public ContainerCompositionLayout Resolve(
        ContainerLayoutDocument document,
        RasterImageSize photoPixels,
        ILayoutLeafMeasurer measurer)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(measurer);
        if (photoPixels.Width <= 0 || photoPixels.Height <= 0)
        {
            throw new ContainerLayoutException("photo", "Target photo dimensions must be positive.");
        }

        Validate(document);
        var k          = Math.Max(photoPixels.Width, photoPixels.Height) / 1000d;
        var photoSize  = new DuSize(photoPixels.Width / k, photoPixels.Height / k);
        var infoBars   = document.InfoBars.ToDictionary(bar => bar.Id, StringComparer.Ordinal);
        var placements = document.Placements.ToDictionary(placement => placement.Id, StringComparer.Ordinal);
        var sides      = new Dictionary<CanvasSide, MeasuredSide>();
        // Horizontal sides always follow the photo width. Their thicknesses
        // therefore determine the canvas height before full-height sidebars
        // are measured, without a layout feedback loop or repeated leaf work.
        MeasureSide(CanvasSide.Top, photoSize.Width);
        MeasureSide(CanvasSide.Bottom, photoSize.Width);
        var canvasHeight = photoSize.Height + sides[CanvasSide.Top].Extent + sides[CanvasSide.Bottom].Extent;
        var pixelHeight =
            CanvasPixels(photoPixels.Height + (sides[CanvasSide.Top].Extent + sides[CanvasSide.Bottom].Extent) * k,
                "canvas.height");
        foreach (var side in new[] { CanvasSide.Left, CanvasSide.Right })
        {
            var edge = document.Frame.GetSide(side);
            var fullHeight = edge.Kind == FrameSideType.InfoBar
                             && ((FrameContainerPlacement)placements[edge.PlacementId!]).Span == LayoutFrameSpan.Canvas;
            MeasureSide(side, fullHeight ? canvasHeight : photoSize.Height);
        }

        var pixelWidth =
            CanvasPixels(photoPixels.Width + (sides[CanvasSide.Left].Extent + sides[CanvasSide.Right].Extent) * k,
                "canvas.width");
        if (document.Canvas.MinimumAspectRatio is { } ratio)
        {
            var requiredWidth = CanvasPixels(ratio * pixelHeight, "canvas.minimumAspectRatio");
            if (pixelWidth < requiredWidth)
            {
                var side   = document.Canvas.WidthExpansionSide;
                var target = sides[side];
                if (target.Placement!.EmptyBehavior == LayoutEmptyBehavior.Collapse &&
                    !target.Measurement!.HasLayoutContent)
                {
                    throw new ContainerLayoutException("canvas.widthExpansionSide",
                        "A collapsed placement cannot receive canvas whitespace.");
                }

                var opposite = sides[side == CanvasSide.Left ? CanvasSide.Right : CanvasSide.Left].Extent;
                var extent   = (requiredWidth - photoPixels.Width - opposite * k) / k;
                if (extent > target.Placement.Thickness.Maximum)
                {
                    // A fractional maximum may already reach the required
                    // final integer pixel width; never exceed the stated max.
                    extent = target.Placement.Thickness.Maximum;
                    if (CanvasPixels(photoPixels.Width + (extent + opposite) * k, "canvas.width") < requiredWidth)
                    {
                        throw new ContainerLayoutException($"placements[{target.Placement.Id}].thickness.maximum",
                            "The side maximum cannot satisfy the minimum canvas aspect ratio.");
                    }
                }

                sides[side] = target with { Extent = Math.Max(target.Extent, extent) };
                pixelWidth  = requiredWidth;
            }
        }

        var photo = new DuRect(sides[CanvasSide.Left].Extent, sides[CanvasSide.Top].Extent, photoSize.Width,
            photoSize.Height);
        var canvas = new DuRect(0, 0,
            photoSize.Width + sides[CanvasSide.Left].Extent + sides[CanvasSide.Right].Extent, canvasHeight);
        var arranged = new List<ContainerPlacementLayout>();
        foreach (var side in Enum.GetValues<CanvasSide>())
        {
            var measured = sides[side];
            if (measured.Placement is not { } placement)
            {
                continue;
            }

            var fullHeight = placement.Span == LayoutFrameSpan.Canvas;
            var bounds = side switch
            {
                CanvasSide.Top => new DuRect(photo.X, 0, photo.Width, measured.Extent),
                CanvasSide.Right => new DuRect(photo.X + photo.Width, fullHeight ? 0 : photo.Y,
                    measured.Extent, fullHeight ? canvas.Height : photo.Height),
                CanvasSide.Bottom => new DuRect(photo.X, photo.Y + photo.Height, photo.Width, measured.Extent),
                CanvasSide.Left => new DuRect(0, fullHeight ? 0 : photo.Y,
                    measured.Extent, fullHeight ? canvas.Height : photo.Height),
                _ => throw new ArgumentOutOfRangeException(nameof(side)),
            };
            arranged.Add(Arrange(placement, measured.Measurement!, bounds, bounds.Intersect(canvas), false));
        }

        foreach (var placement in document.Placements.OfType<OverlayContainerPlacement>())
        {
            var path = $"placements[{placement.Id}]";
            var reference = placement.Reference.Kind switch
            {
                LayoutOverlayReferenceKind.Photo => photo,
                LayoutOverlayReferenceKind.Canvas => canvas,
                LayoutOverlayReferenceKind.FramePlacement => arranged
                    .Single(item => item.Id == placement.Reference.PlacementId).Bounds,
                _ => throw new ContainerLayoutException(path, "Unknown overlay reference."),
            };
            if (reference.Width <= 0 || reference.Height <= 0)
            {
                throw new ContainerLayoutException(path, "Overlay reference has no effective area.");
            }

            var width = OverlayConstraint(placement.Width, reference, photoSize,
                placement.Inset.Left + placement.Inset.Right, path + ".width");
            var height = OverlayConstraint(placement.Height, reference, photoSize,
                placement.Inset.Top + placement.Inset.Bottom, path + ".height");
            var measured = _engine.Measure(infoBars[placement.InfoBarId].Root,
                new LayoutMeasureContext(photoSize, width, height), measurer);
            var outerWidth = OverlayExtent(placement.Width,
                measured.DesiredSize.Width + placement.Inset.Left + placement.Inset.Right,
                reference, photoSize, true, path + ".width");
            var outerHeight = OverlayExtent(placement.Height,
                measured.DesiredSize.Height + placement.Inset.Top + placement.Inset.Bottom,
                reference, photoSize, false, path + ".height");
            if (placement.EmptyBehavior == LayoutEmptyBehavior.Collapse && !measured.HasLayoutContent)
            {
                outerWidth = outerHeight = 0;
            }

            var (anchorX, anchorY) = Anchor(placement.Anchor);
            var offsetX = placement.OffsetXLength is { } xLength
                ? ResolveOffset(xLength, reference, photoSize, path + ".offset.x")
                : placement.OffsetX;
            var offsetY = placement.OffsetYLength is { } yLength
                ? ResolveOffset(yLength, reference, photoSize, path + ".offset.y")
                : placement.OffsetY;
            var bounds = new DuRect(reference.X + (reference.Width - outerWidth) * anchorX + offsetX,
                reference.Y + (reference.Height - outerHeight) * anchorY + offsetY, outerWidth, outerHeight);
            var clip = placement.Clip == LayoutOverlayClip.Reference ? reference.Intersect(canvas) : canvas;
            arranged.Add(Arrange(placement, measured, bounds, bounds.Intersect(clip), true));
        }

        return new ContainerCompositionLayout(canvas, photo, arranged.AsReadOnly(),
            new RasterImageSize(pixelWidth, pixelHeight));

        void MeasureSide(CanvasSide side, double alongLength)
        {
            var edge = document.Frame.GetSide(side);
            var path = $"frame.{side.ToString().ToLowerInvariant()}";
            if (edge.Kind == FrameSideType.InfoBar)
            {
                var original    = (FrameContainerPlacement)placements[edge.PlacementId!];
                var placement   = original with { Thickness = ResolveBounds(original.Thickness, photoSize, path) };
                var horizontal  = side is CanvasSide.Top or CanvasSide.Bottom;
                var inset       = placement.Inset;
                var alongInset  = horizontal ? inset.Left + inset.Right : inset.Top + inset.Bottom;
                var normalInset = horizontal ? inset.Top + inset.Bottom : inset.Left + inset.Right;
                var along       = Math.Max(0, alongLength - alongInset);
                var thickness   = placement.Thickness;
                var normal = thickness.Mode == LayoutAxisSizeMode.Fixed
                    ? AxisConstraint.Definite(Math.Max(0, ResolveFixed(thickness, photoSize, path) - normalInset))
                    : AxisConstraint.Intrinsic(0, Math.Max(0, thickness.Maximum - normalInset));
                var context = new LayoutMeasureContext(photoSize,
                    horizontal ? AxisConstraint.Definite(along) : normal,
                    horizontal ? normal : AxisConstraint.Definite(along));
                var measured = _engine.Measure(infoBars[placement.InfoBarId].Root, context, measurer);
                var natural  = (horizontal ? measured.DesiredSize.Height : measured.DesiredSize.Width) + normalInset;
                var extent = thickness.Mode == LayoutAxisSizeMode.Fixed
                    ? ResolveFixed(thickness, photoSize, path)
                    : Math.Clamp(natural, thickness.Minimum, thickness.Maximum);
                if (placement.EmptyBehavior == LayoutEmptyBehavior.Collapse && !measured.HasLayoutContent)
                {
                    extent = 0;
                }

                sides.Add(side, new MeasuredSide(extent, placement, measured));
            }
            else
            {
                sides.Add(side, new MeasuredSide(edge.Kind == FrameSideType.Border
                    ? ResolveLength(edge.Thickness!, photoSize, path)
                    : 0, null, null));
            }
        }
    }

    private static int CanvasPixels(double extent, string path)
    {
        // Start from the original integer photo dimensions, rather than their
        // du round-trip, so a seven-pixel photo cannot accidentally become eight.
        var pixels = Math.Ceiling(extent);
        if (!double.IsFinite(pixels) || pixels <= 0 || pixels > int.MaxValue)
        {
            throw new ContainerLayoutException(path, "Final canvas dimensions exceed the supported pixel range.");
        }

        return (int)pixels;
    }

    private ContainerPlacementLayout Arrange(ContainerPlacement placement, ContainerMeasurement measurement,
        DuRect bounds, DuRect clip, bool isOverlay)
    {
        var inset = placement.Inset;
        var inner = new DuRect(bounds.X + Math.Min(inset.Left, bounds.Width),
            bounds.Y + Math.Min(inset.Top, bounds.Height),
            Math.Max(0, bounds.Width - inset.Left - inset.Right),
            Math.Max(0, bounds.Height - inset.Top - inset.Bottom));
        return new ContainerPlacementLayout(placement.Id, placement.InfoBarId, bounds, clip,
            _engine.Arrange(measurement, inner, clip), isOverlay);
    }

    private static AxisConstraint OverlayConstraint(LayoutAxisSize size, DuRect reference, DuSize photoSize,
        double inset, string path)
    {
        size = ResolveBounds(size, photoSize, path, reference);
        var extent = size.Mode == LayoutAxisSizeMode.Fixed ? ResolveFixed(size, photoSize, path, reference)
            : size.Mode == LayoutAxisSizeMode.Fill ? (path.EndsWith(".width", StringComparison.Ordinal)
                ? reference.Width
                : reference.Height)
            : (double?)null;
        return extent is { } value
            ? AxisConstraint.Definite(Math.Max(0, Math.Clamp(value, size.Minimum, size.Maximum) - inset))
            : AxisConstraint.Intrinsic(0, Math.Max(0, size.Maximum - inset));
    }

    private static double OverlayExtent(LayoutAxisSize size, double natural, DuRect reference, DuSize photoSize,
        bool horizontal, string path)
    {
        size = ResolveBounds(size, photoSize, path, reference);
        return Math.Clamp(size.Mode switch
        {
            LayoutAxisSizeMode.Fixed => ResolveFixed(size, photoSize, path, reference),
            LayoutAxisSizeMode.Fill => horizontal ? reference.Width : reference.Height,
            _ => natural,
        }, size.Minimum, size.Maximum);
    }

    private static LayoutAxisSize ResolveBounds(LayoutAxisSize size, DuSize photoSize, string path,
        DuRect? parent = null)
    {
        var minimum = size.MinimumLength is { } min
            ? ResolveLength(min, photoSize, path + ".minimum", parent)
            : size.Minimum;
        var maximum = size.MaximumLength is { } max
            ? ResolveLength(max, photoSize, path + ".maximum", parent)
            : size.Maximum;
        if (!double.IsFinite(minimum) || minimum < 0 || double.IsNaN(maximum) || maximum < minimum)
        {
            throw new ContainerLayoutException(path, "Resolved extent limits require 0 <= min <= max.");
        }

        return size with { Minimum = minimum, Maximum = maximum, MinimumLength = null, MaximumLength = null };
    }

    private static double ResolveFixed(LayoutAxisSize size, DuSize photoSize, string path, DuRect? parent = null)
    {
        size = ResolveBounds(size, photoSize, path, parent);
        var extent = ResolveLength(size.Length!, photoSize, path, parent);
        if (extent < size.Minimum || extent > size.Maximum)
        {
            throw new ContainerLayoutException(path, "Resolved fixed extent must satisfy its limits.");
        }

        return extent;
    }

    private static double ResolveOffset(LayoutLength length, DuRect reference, DuSize photoSize, string path)
    {
        if (!double.IsFinite(length.Value) || !Enum.IsDefined(length.Reference))
        {
            throw new ContainerLayoutException(path, "Offset must be finite with a supported reference.");
        }

        var basis = length.Reference switch
        {
            LayoutLengthReference.Du => 1,
            LayoutLengthReference.PhotoWidth => photoSize.Width,
            LayoutLengthReference.PhotoHeight => photoSize.Height,
            LayoutLengthReference.ParentWidth => reference.Width,
            LayoutLengthReference.ParentHeight => reference.Height,
            _ => throw new ContainerLayoutException(path, "Unsupported offset reference."),
        };
        var value = length.Value * basis;
        if (!double.IsFinite(value))
        {
            throw new ContainerLayoutException(path, "Resolved offset must be finite.");
        }

        return value;
    }

    private static double ResolveLength(LayoutLength length, DuSize photoSize, string path, DuRect? parent = null)
    {
        if (!double.IsFinite(length.Value) || length.Value < 0)
        {
            throw new ContainerLayoutException(path, "Length must be non-negative and finite.");
        }

        var value = length.Reference switch
        {
            LayoutLengthReference.Du => length.Value,
            LayoutLengthReference.PhotoWidth => length.Value * photoSize.Width,
            LayoutLengthReference.PhotoHeight => length.Value * photoSize.Height,
            LayoutLengthReference.ParentWidth when parent is { } box => length.Value * box.Width,
            LayoutLengthReference.ParentHeight when parent is { } box => length.Value * box.Height,
            _ => throw new ContainerLayoutException(path, "This length cannot depend on the parent or final canvas."),
        };
        if (!double.IsFinite(value))
        {
            throw new ContainerLayoutException(path, "Resolved length is not finite.");
        }

        return value;
    }

    private static (double X, double Y) Anchor(OverlayAnchor anchor) => anchor switch
    {
        OverlayAnchor.TopLeft => (0, 0),
        OverlayAnchor.TopCenter => (0.5, 0),
        OverlayAnchor.TopRight => (1, 0),
        OverlayAnchor.CenterLeft => (0, 0.5),
        OverlayAnchor.Center => (0.5, 0.5),
        OverlayAnchor.CenterRight => (1, 0.5),
        OverlayAnchor.BottomLeft => (0, 1),
        OverlayAnchor.BottomCenter => (0.5, 1),
        OverlayAnchor.BottomRight => (1, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(anchor)),
    };

    private static void Validate(ContainerLayoutDocument document)
    {
        if (document.Canvas is null)
        {
            throw new ContainerLayoutException("canvas", "Canvas composition policy is required.");
        }

        if (document.Canvas.MinimumAspectRatio is { } ratio && (!double.IsFinite(ratio) || ratio <= 0))
        {
            throw new ContainerLayoutException("canvas.minimumAspectRatio",
                "Minimum aspect ratio must be positive and finite.");
        }

        if (document.Canvas.WidthExpansionSide is not (CanvasSide.Left or CanvasSide.Right))
        {
            throw new ContainerLayoutException("canvas.widthExpansionSide",
                "Canvas width can expand only into a left or right content placement.");
        }

        var bars    = new HashSet<string>(StringComparer.Ordinal);
        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        var nodes   = new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance);
        foreach (var bar in document.InfoBars)
        {
            Identity(bar.Id, "infoBars");
            if (!bars.Add(bar.Id))
            {
                throw new ContainerLayoutException("infoBars", "Duplicate InfoBar identity.");
            }

            Visit(bar.Root, $"infoBars[{bar.Id}].root");
        }

        var placements = new Dictionary<string, ContainerPlacement>(StringComparer.Ordinal);
        foreach (var placement in document.Placements)
        {
            var path = $"placements[{placement.Id}]";
            Identity(placement.Id, path);
            if (!placements.TryAdd(placement.Id, placement) || !bars.Contains(placement.InfoBarId))
            {
                throw new ContainerLayoutException(path, "Duplicate placement or unknown InfoBar.");
            }

            ValidateInsets(placement.Inset, path);
            if (!Enum.IsDefined(placement.EmptyBehavior))
            {
                throw new ContainerLayoutException(path, "Unknown placement empty policy.");
            }

            if (placement is FrameContainerPlacement frame)
            {
                if (!Enum.IsDefined(frame.Span))
                {
                    throw new ContainerLayoutException(path + ".span", "Unknown structural placement span.");
                }

                ValidateSize(frame.Thickness, path + ".thickness");
                if (frame.Thickness.Mode == LayoutAxisSizeMode.Fill
                    || new[] { frame.Thickness.Length, frame.Thickness.MinimumLength, frame.Thickness.MaximumLength }
                        .Any(length =>
                            length?.Reference is LayoutLengthReference.ParentWidth
                                or LayoutLengthReference.ParentHeight))
                {
                    throw new ContainerLayoutException(path,
                        "Frame thickness cannot use fill or parent-relative lengths.");
                }
            }
            else if (placement is OverlayContainerPlacement overlay)
            {
                ValidateSize(overlay.Width, path + ".width");
                ValidateSize(overlay.Height, path + ".height");
                if (!double.IsFinite(overlay.OffsetX) || !double.IsFinite(overlay.OffsetY)
                                                      || !Enum.IsDefined(overlay.Anchor) ||
                                                      !Enum.IsDefined(overlay.Clip) ||
                                                      !Enum.IsDefined(overlay.Reference.Kind))
                {
                    throw new ContainerLayoutException(path, "Invalid overlay positioning policy.");
                }

                if (overlay.OffsetXLength is { } x)
                {
                    _ = ResolveOffset(x, new DuRect(0, 0, 1, 1), new DuSize(1, 1), path + ".offset.x");
                }

                if (overlay.OffsetYLength is { } y)
                {
                    _ = ResolveOffset(y, new DuRect(0, 0, 1, 1), new DuSize(1, 1), path + ".offset.y");
                }

                if (overlay.Reference.Kind != LayoutOverlayReferenceKind.FramePlacement &&
                    overlay.Reference.PlacementId is not null)
                {
                    throw new ContainerLayoutException(path,
                        "Only a structural reference accepts a placement identity.");
                }
            }
            else
            {
                throw new ContainerLayoutException(path, "Unknown placement kind.");
            }
        }

        var uses = placements.Keys.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        foreach (var side in Enum.GetValues<CanvasSide>())
        {
            var edge = document.Frame.GetSide(side);
            var path = $"frame.{side}";
            if (edge.Kind == FrameSideType.InfoBar)
            {
                if (edge.Thickness is not null || edge.PlacementId is null
                                               || !placements.TryGetValue(edge.PlacementId, out var placement) ||
                                               placement is not FrameContainerPlacement)
                {
                    throw new ContainerLayoutException(path, "Frame side must reference a structural placement only.");
                }

                if (placement is FrameContainerPlacement { Span: LayoutFrameSpan.Canvas }
                    && side is CanvasSide.Top or CanvasSide.Bottom)
                {
                    throw new ContainerLayoutException($"placements[{placement.Id}].span",
                        "Canvas span is supported only for left and right placements.");
                }

                uses[edge.PlacementId]++;
            }
            else if (edge.Kind == FrameSideType.Border)
            {
                if (edge.Thickness is null || edge.PlacementId is not null)
                {
                    throw new ContainerLayoutException(path, "Border requires only a thickness.");
                }

                _ = ResolveLength(edge.Thickness, new DuSize(1, 1), path);
            }
            else if (edge.Kind != FrameSideType.None || edge.Thickness is not null || edge.PlacementId is not null)
            {
                throw new ContainerLayoutException(path, "Invalid empty frame side.");
            }
        }

        foreach (var placement in document.Placements)
        {
            var path = $"placements[{placement.Id}]";
            if (placement is FrameContainerPlacement && uses[placement.Id] != 1)
            {
                throw new ContainerLayoutException(path,
                    "A structural placement must be owned by exactly one frame side.");
            }

            if (placement is OverlayContainerPlacement
                {
                    Reference.Kind: LayoutOverlayReferenceKind.FramePlacement
                } overlay
                && (overlay.Reference.PlacementId is null
                    || !placements.TryGetValue(overlay.Reference.PlacementId, out var target) ||
                    target is not FrameContainerPlacement))
            {
                throw new ContainerLayoutException(path, "Overlay reference must identify a structural placement.");
            }
        }

        if (document.Canvas.MinimumAspectRatio is not null)
        {
            var target = document.Frame.GetSide(document.Canvas.WidthExpansionSide);
            if (target.Kind != FrameSideType.InfoBar || target.PlacementId is null
                                                     || placements[target.PlacementId] is not FrameContainerPlacement
                                                     {
                                                         Thickness.Mode: LayoutAxisSizeMode.Content
                                                     })
            {
                throw new ContainerLayoutException("canvas.widthExpansionSide",
                    "Minimum aspect ratio requires a content-sized structural placement on the selected side.");
            }
        }

        return;

        void Visit(LayoutNode node, string path)
        {
            Identity(node.Id, path);
            if (!nodes.Add(node) || !nodeIds.Add(node.Id))
            {
                throw new ContainerLayoutException(path, "Node cycle, duplicate ownership or duplicate node identity.");
            }

            if (node is LayoutContainer container)
            {
                foreach (var child in container.Children)
                {
                    Visit(child.Node, path + "/" + child.Node.Id);
                }
            }
        }
    }

    private static void Identity(string id, string path)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl))
        {
            throw new ContainerLayoutException(path, "Identity must be non-empty and contain no control characters.");
        }
    }

    private static void ValidateInsets(DuInsets inset, string path)
    {
        if (new[] { inset.Left, inset.Top, inset.Right, inset.Bottom, inset.Horizontal, inset.Vertical }
            .Any(value => !double.IsFinite(value) || value < 0))
        {
            throw new ContainerLayoutException(path, "Insets must be finite and non-negative.");
        }
    }

    private static void ValidateSize(LayoutAxisSize size, string path)
    {
        if (!Enum.IsDefined(size.Mode)
            || size.MinimumLength is null && (!double.IsFinite(size.Minimum) || size.Minimum < 0)
            || size.MaximumLength is null && (double.IsNaN(size.Maximum) || size.Maximum < 0
                                                                         || size.MinimumLength is null &&
                                                                         size.Maximum < size.Minimum)
            || !double.IsFinite(size.Weight) || size.Weight <= 0
            || (size.Mode == LayoutAxisSizeMode.Fixed) != (size.Length is not null))
        {
            throw new ContainerLayoutException(path, "Invalid axis size or limits.");
        }

        foreach (var bound in new[] { size.MinimumLength, size.MaximumLength })
        {
            if (bound is not null &&
                (!double.IsFinite(bound.Value) || bound.Value < 0 || !Enum.IsDefined(bound.Reference)))
            {
                throw new ContainerLayoutException(path, "Invalid relative extent bound.");
            }
        }

        if (size.Length is { } length &&
            (!double.IsFinite(length.Value) || length.Value < 0 || !Enum.IsDefined(length.Reference)))
        {
            throw new ContainerLayoutException(path, "Invalid fixed length.");
        }

        if (size.Length is { Reference: LayoutLengthReference.Du } fixedLength
            && size.MinimumLength is null && size.MaximumLength is null
            && (fixedLength.Value < size.Minimum || fixedLength.Value > size.Maximum))
        {
            throw new ContainerLayoutException(path, "Fixed extent must satisfy its limits.");
        }
    }

    private sealed record MeasuredSide(
        double Extent,
        FrameContainerPlacement? Placement,
        ContainerMeasurement? Measurement);
}
