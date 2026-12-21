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
    private static readonly CanvasSide[] VerticalSides = [CanvasSide.Left, CanvasSide.Right];

    private readonly ContainerLayoutEngine _engine = engine ?? throw new ArgumentNullException(nameof(engine));

    public ContainerCompositionLayout Resolve(
        ContainerLayoutDocument document,
        RasterImageSize photoPixels,
        ILayoutLeafMeasurer measurer,
        double? targetCanvasAspectRatio = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Resolve(ValidatedLayoutDocument.Validate(document), photoPixels, measurer, targetCanvasAspectRatio);
    }

    public ContainerCompositionLayout Resolve(
        ValidatedLayoutDocument validated,
        RasterImageSize photoPixels,
        ILayoutLeafMeasurer measurer,
        double? targetCanvasAspectRatio = null)
    {
        ArgumentNullException.ThrowIfNull(validated);
        ArgumentNullException.ThrowIfNull(measurer);
        if (photoPixels.Width <= 0 || photoPixels.Height <= 0)
        {
            throw new ContainerLayoutException("photo", "Target photo dimensions must be positive.");
        }

        var document   = validated.Document;
        var k          = Math.Max(photoPixels.Width, photoPixels.Height) / 1000d;
        var photoSize  = new DuSize(photoPixels.Width / k, photoPixels.Height / k);
        var infoBars   = validated.InfoBars;
        var placements = validated.Placements;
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
        foreach (var side in VerticalSides)
        {
            var edge = document.Frame.GetSide(side);
            var fullHeight = edge.Kind == FrameSideType.InfoBar
                             && ((FrameContainerPlacement)placements[edge.PlacementId!]).Span == LayoutFrameSpan.Canvas;
            MeasureSide(side, fullHeight ? canvasHeight : photoSize.Height);
        }

        var pixelWidth =
            CanvasPixels(photoPixels.Width + (sides[CanvasSide.Left].Extent + sides[CanvasSide.Right].Extent) * k,
                "canvas.width");
        var     paddingSource            = CanvasPaddingAppliedSource.None;
        double? appliedTemplateMinAspect = null;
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

                sides[side]              = target with { Extent = Math.Max(target.Extent, extent) };
                pixelWidth               = requiredWidth;
                paddingSource            = CanvasPaddingAppliedSource.TemplateMinimumAspect;
                appliedTemplateMinAspect = ratio;
            }
        }

        var innerCanvasWidth  = photoSize.Width + sides[CanvasSide.Left].Extent + sides[CanvasSide.Right].Extent;
        var innerCanvasHeight = canvasHeight;
        var outerPadLeftPx    = 0;
        var outerPadTopPx     = 0;

        // 模板补白优先；仅在未触发模板 minimumAspectRatio 补白且用户要求成片补白时，前置计算外装裱对称偏移。
        if (paddingSource == CanvasPaddingAppliedSource.None && targetCanvasAspectRatio is { } targetRatio)
        {
            if (!double.IsFinite(targetRatio) || targetRatio <= 0d)
            {
                throw new ContainerLayoutException("outputContext.targetCanvasAspectRatio",
                    "Target canvas aspect ratio must be positive and finite.");
            }

            var finalW       = pixelWidth;
            var finalH       = pixelHeight;
            var currentRatio = (double)pixelWidth / pixelHeight;
            if (currentRatio < targetRatio)
            {
                finalW = Math.Max(pixelWidth, CanvasPixels(pixelHeight * targetRatio, "canvas.targetAspectRatio"));
            }
            else if (currentRatio > targetRatio)
            {
                finalH = Math.Max(pixelHeight, CanvasPixels(pixelWidth / targetRatio, "canvas.targetAspectRatio"));
            }

            if (finalW > pixelWidth || finalH > pixelHeight)
            {
                outerPadLeftPx = (finalW - pixelWidth) / 2;
                outerPadTopPx  = (finalH - pixelHeight) / 2;
                pixelWidth     = finalW;
                pixelHeight    = finalH;
                paddingSource  = CanvasPaddingAppliedSource.OuterMatSymmetric;
            }
        }

        var padLeftDu   = outerPadLeftPx / k;
        var padTopDu    = outerPadTopPx / k;
        var innerCanvas = new DuRect(padLeftDu, padTopDu, innerCanvasWidth, innerCanvasHeight);
        var outerCanvas = paddingSource == CanvasPaddingAppliedSource.OuterMatSymmetric
            ? new DuRect(0, 0, pixelWidth / k, pixelHeight / k)
            : new DuRect(0, 0, innerCanvasWidth, innerCanvasHeight);
        var photo = new DuRect(innerCanvas.X + sides[CanvasSide.Left].Extent,
            innerCanvas.Y + sides[CanvasSide.Top].Extent, photoSize.Width, photoSize.Height);
        var arranged = new List<ContainerPlacementLayout>();
        foreach (var side in ContainerLayoutValidation.AllCanvasSides)
        {
            var measured = sides[side];
            if (measured.Placement is not { } placement)
            {
                continue;
            }

            var fullHeight = placement.Span == LayoutFrameSpan.Canvas;
            var bounds = side switch
            {
                CanvasSide.Top => new DuRect(photo.X, innerCanvas.Y, photo.Width, measured.Extent),
                CanvasSide.Right => new DuRect(photo.X + photo.Width, fullHeight ? innerCanvas.Y : photo.Y,
                    measured.Extent, fullHeight ? innerCanvas.Height : photo.Height),
                CanvasSide.Bottom => new DuRect(photo.X, photo.Y + photo.Height, photo.Width, measured.Extent),
                CanvasSide.Left => new DuRect(innerCanvas.X, fullHeight ? innerCanvas.Y : photo.Y,
                    measured.Extent, fullHeight ? innerCanvas.Height : photo.Height),
                _ => throw new ArgumentOutOfRangeException(nameof(side)),
            };
            arranged.Add(Arrange(placement, measured.Measurement!, bounds, bounds.Intersect(innerCanvas), false));
        }

        foreach (var placement in validated.Overlays)
        {
            var path = $"placements[{placement.Id}]";
            var reference = placement.Reference.Kind switch
            {
                LayoutOverlayReferenceKind.Photo => photo,
                LayoutOverlayReferenceKind.Canvas => innerCanvas,
                LayoutOverlayReferenceKind.FramePlacement => arranged
                    .Single(item => item.Id == placement.Reference.PlacementId).Bounds,
                _ => throw new ContainerLayoutException(path, "Unknown overlay reference."),
            };
            if (reference.Width <= 0 || reference.Height <= 0)
            {
                throw new ContainerLayoutException(path, "Overlay reference has no effective area.");
            }

            var widthAxis =
                ResolveOverlayAxis(placement.Width, reference, photoSize, horizontal: true, path + ".width");
            var heightAxis = ResolveOverlayAxis(placement.Height, reference, photoSize, horizontal: false,
                path + ".height");
            var width  = OverlayConstraint(widthAxis, reference, placement.Inset.Left + placement.Inset.Right);
            var height = OverlayConstraint(heightAxis, reference, placement.Inset.Top + placement.Inset.Bottom);
            var measured = _engine.Measure(infoBars[placement.InfoBarId],
                new LayoutMeasureContext(photoSize, width, height), measurer);
            var outerWidth = OverlayExtent(widthAxis,
                measured.DesiredSize.Width + placement.Inset.Left + placement.Inset.Right, reference, horizontal: true);
            var outerHeight = OverlayExtent(heightAxis,
                measured.DesiredSize.Height + placement.Inset.Top + placement.Inset.Bottom, reference,
                horizontal: false);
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
            var clip = placement.Clip == LayoutOverlayClip.Reference ? reference.Intersect(innerCanvas) : innerCanvas;
            arranged.Add(Arrange(placement, measured, bounds, bounds.Intersect(clip), true));
        }

        return new ContainerCompositionLayout(outerCanvas, photo, arranged.AsReadOnly(),
            new RasterImageSize(pixelWidth, pixelHeight), paddingSource, appliedTemplateMinAspect,
            outerPadLeftPx, outerPadTopPx);

        void MeasureSide(CanvasSide side, double alongLength)
        {
            var edge = document.Frame.GetSide(side);
            var path = $"frame.{side.ToString().ToLowerInvariant()}";
            if (edge.Kind == FrameSideType.InfoBar)
            {
                var original  = (FrameContainerPlacement)placements[edge.PlacementId!];
                var thickness = ResolveBounds(original.Thickness, photoSize, path);
                var placement = original with { Thickness = thickness };
                var fixedExtent = thickness.Mode == LayoutAxisSizeMode.Fixed
                    ? ResolveFixedFromBounds(thickness, photoSize, path)
                    : (double?)null;
                var horizontal  = side is CanvasSide.Top or CanvasSide.Bottom;
                var inset       = placement.Inset;
                var alongInset  = horizontal ? inset.Left + inset.Right : inset.Top + inset.Bottom;
                var normalInset = horizontal ? inset.Top + inset.Bottom : inset.Left + inset.Right;
                var along       = Math.Max(0, alongLength - alongInset);
                var normal = fixedExtent is { } resolvedFixed
                    ? AxisConstraint.Definite(Math.Max(0, resolvedFixed - normalInset))
                    : AxisConstraint.Intrinsic(0, Math.Max(0, thickness.Maximum - normalInset));
                var context = new LayoutMeasureContext(photoSize,
                    horizontal ? AxisConstraint.Definite(along) : normal,
                    horizontal ? normal : AxisConstraint.Definite(along));
                var measured = _engine.Measure(infoBars[placement.InfoBarId], context, measurer);
                var natural  = (horizontal ? measured.DesiredSize.Height : measured.DesiredSize.Width) + normalInset;
                var extent   = fixedExtent ?? Math.Clamp(natural, thickness.Minimum, thickness.Maximum);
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

    private static ResolvedOverlayAxisSpec ResolveOverlayAxis(
        LayoutAxisSize size, DuRect reference, DuSize photoSize, bool horizontal, string path)
    {
        var bounds = ResolveBounds(size, photoSize, path, reference);
        var fixedExtent = bounds.Mode == LayoutAxisSizeMode.Fixed
            ? ResolveFixedFromBounds(bounds, photoSize, path, reference)
            : (double?)null;
        return new ResolvedOverlayAxisSpec(bounds, fixedExtent, horizontal);
    }

    private static AxisConstraint OverlayConstraint(
        ResolvedOverlayAxisSpec resolved, DuRect reference, double inset)
    {
        var bounds = resolved.Bounds;
        var extent = resolved.FixedExtent
                     ?? (bounds.Mode == LayoutAxisSizeMode.Fill
                         ? (resolved.Horizontal ? reference.Width : reference.Height)
                         : (double?)null);
        return extent is { } value
            ? AxisConstraint.Definite(Math.Max(0, Math.Clamp(value, bounds.Minimum, bounds.Maximum) - inset))
            : AxisConstraint.Intrinsic(0, Math.Max(0, bounds.Maximum - inset));
    }

    private static double OverlayExtent(
        ResolvedOverlayAxisSpec resolved, double natural, DuRect reference, bool horizontal)
    {
        var bounds = resolved.Bounds;
        return Math.Clamp(bounds.Mode switch
        {
            LayoutAxisSizeMode.Fixed => resolved.FixedExtent!.Value,
            LayoutAxisSizeMode.Fill => horizontal ? reference.Width : reference.Height,
            _ => natural,
        }, bounds.Minimum, bounds.Maximum);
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

    private static double ResolveFixedFromBounds(LayoutAxisSize bounds, DuSize photoSize, string path,
        DuRect? parent = null)
    {
        var extent = ResolveLength(bounds.Length!, photoSize, path, parent);
        if (extent < bounds.Minimum || extent > bounds.Maximum)
        {
            throw new ContainerLayoutException(path, "Resolved fixed extent must satisfy its limits.");
        }

        return extent;
    }

    private static double ResolveOffset(LayoutLength length, DuRect reference, DuSize photoSize, string path)
    {
        ContainerLayoutValidation.ValidateOffsetLength(length, path);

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

    private readonly record struct ResolvedOverlayAxisSpec(
        LayoutAxisSize Bounds,
        double? FixedExtent,
        bool Horizontal);

    private sealed record MeasuredSide(
        double Extent,
        FrameContainerPlacement? Placement,
        ContainerMeasurement? Measurement);
}
