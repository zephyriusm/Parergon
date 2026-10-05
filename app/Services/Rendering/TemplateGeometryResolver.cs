using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Converts v5/v6 template percentages into final physical pixels. Geometry
/// values resolve against their own axes. Border thickness uses the source
/// long edge; v6 frames may also select it for structural InfoBar thickness.
/// </summary>
public sealed class TemplateGeometryResolver {
    /// <summary>
    /// Resolves only the physical canvas size. This is intentionally separate
    /// from content placement and InfoBar measurement so composition-only
    /// edits do not rebuild the full Native composition synchronously.
    /// </summary>
    public RasterImageSize ResolveCanvasSize(
        EffectiveTemplate effectiveTemplate,
        RasterImageSize sourceImageSize) {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(effectiveTemplate.Definition);
        ArgumentNullException.ThrowIfNull(effectiveTemplate.Frame);

        ValidateCoordinateSystem(effectiveTemplate);

        var thickness = ResolveFrameThickness(effectiveTemplate, sourceImageSize, null);
        return new RasterImageSize(
            checked(sourceImageSize.Width + thickness.Horizontal),
            checked(sourceImageSize.Height + thickness.Vertical));
    }

    public ResolvedTemplateGeometry Resolve(
        EffectiveTemplate effectiveTemplate,
        RasterImageSize sourceImageSize,
        IReadOnlyDictionary<string, (double Width, double Height)>? contentSizes = null) {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(effectiveTemplate.Definition);
        ArgumentNullException.ThrowIfNull(effectiveTemplate.Frame);

        ValidateCoordinateSystem(effectiveTemplate);

        var infoBars = effectiveTemplate.InfoBars.ToDictionary(
            static infoBar => infoBar.Id,
            StringComparer.Ordinal);
        var longEdge = Math.Max(sourceImageSize.Width, sourceImageSize.Height);
        var thickness = ResolveFrameThickness(effectiveTemplate, sourceImageSize, contentSizes);
        var topThickness = thickness.Top;
        var rightThickness = thickness.Right;
        var bottomThickness = thickness.Bottom;
        var leftThickness = thickness.Left;

        var canvasSize = new RasterImageSize(
            checked(sourceImageSize.Width + leftThickness + rightThickness),
            checked(sourceImageSize.Height + topThickness + bottomThickness));
        var imageBounds = new PixelRect(leftThickness, topThickness, sourceImageSize.Width, sourceImageSize.Height);

        var topBounds = new PixelRect(leftThickness, 0, sourceImageSize.Width, topThickness);
        var rightBounds = new PixelRect(
            checked(leftThickness + sourceImageSize.Width),
            0,
            rightThickness,
            canvasSize.Height);
        var bottomBounds = new PixelRect(
            leftThickness,
            checked(topThickness + sourceImageSize.Height),
            sourceImageSize.Width,
            bottomThickness);
        var leftBounds = new PixelRect(0, 0, leftThickness, canvasSize.Height);

        var placements = new List<ResolvedInfoBarPlacement>();
        var top = ResolveFrameSide(
            effectiveTemplate,
            CanvasSide.Top,
            effectiveTemplate.Frame.Top,
            topBounds,
            sourceImageSize,
            longEdge,
            infoBars,
            placements);
        var right = ResolveFrameSide(
            effectiveTemplate,
            CanvasSide.Right,
            effectiveTemplate.Frame.Right,
            rightBounds,
            sourceImageSize,
            longEdge,
            infoBars,
            placements);
        var bottom = ResolveFrameSide(
            effectiveTemplate,
            CanvasSide.Bottom,
            effectiveTemplate.Frame.Bottom,
            bottomBounds,
            sourceImageSize,
            longEdge,
            infoBars,
            placements);
        var left = ResolveFrameSide(
            effectiveTemplate,
            CanvasSide.Left,
            effectiveTemplate.Frame.Left,
            leftBounds,
            sourceImageSize,
            longEdge,
            infoBars,
            placements);

        var overlays = ResolveOverlays(
            effectiveTemplate,
            imageBounds,
            sourceImageSize,
            infoBars,
            placements);
        return new ResolvedTemplateGeometry(
            canvasSize,
            imageBounds,
            top,
            right,
            bottom,
            left,
            overlays,
            Array.AsReadOnly(placements.ToArray()));
    }

    private static void ValidateCoordinateSystem(EffectiveTemplate effectiveTemplate) {
        if (effectiveTemplate.Canvas.CoordinateSystem != CoordinateSystem.Percent) {
            throw new NotSupportedException(
                $"Coordinate system '{effectiveTemplate.Canvas.CoordinateSystem}' is not supported.");
        }

        if (effectiveTemplate.Canvas.VisualReference != VisualReference.LongEdge) {
            throw new NotSupportedException(
                $"Visual reference '{effectiveTemplate.Canvas.VisualReference}' is not supported.");
        }
    }

    public static bool RequiresContentMeasurement(EffectiveTemplate template) =>
        template.Frame.Left.Sizing == FrameSizing.Content || template.Frame.Right.Sizing == FrameSizing.Content;

    private static FrameThickness ResolveFrameThickness(
        EffectiveTemplate template,
        RasterImageSize sourceSize,
        IReadOnlyDictionary<string, (double Width, double Height)>? contentSizes) {
        var longEdge = Math.Max(sourceSize.Width, sourceSize.Height);
        var reference = template.Canvas.InfoBarSizeReference;
        var top = ResolveThickness(template.Frame.Top, CanvasSide.Top, sourceSize, longEdge, reference);
        var right = ResolveThickness(template.Frame.Right, CanvasSide.Right, sourceSize, longEdge, reference);
        var bottom = ResolveThickness(template.Frame.Bottom, CanvasSide.Bottom, sourceSize, longEdge, reference);
        var left = ResolveThickness(template.Frame.Left, CanvasSide.Left, sourceSize, longEdge, reference);
        var requiredHeight = 0;
        left = Expand(template.Frame.Left, left);
        right = Expand(template.Frame.Right, right);

        // Measure at the source-image scale once. Extra canvas space must not
        // feed back into text or icon scaling.
        var extraHeight = Math.Max(0, checked(requiredHeight - sourceSize.Height - top - bottom));
        top = checked(top + extraHeight / 2);
        bottom = checked(bottom + extraHeight - extraHeight / 2);
        if (template.Canvas.MinimumAspectRatio is { } minimumRatio && RequiresContentMeasurement(template)) {
            var minimumWidth = checked((int)Math.Ceiling((sourceSize.Height + (double)top + bottom) * (double)minimumRatio));
            var extraWidth = Math.Max(0, checked(minimumWidth - sourceSize.Width - left - right));
            if (template.Frame.Left.Sizing == FrameSizing.Content) {
                left = checked(left + extraWidth);
            } else {
                right = checked(right + extraWidth);
            }
        }
        return new FrameThickness(top, right, bottom, left);

        int Expand(EffectiveFrameSide side, int minimumThickness) {
            if (side.Sizing != FrameSizing.Content) {
                return minimumThickness;
            }
            if (side.InfoBarId is { } id && contentSizes?.TryGetValue(id, out var size) == true) {
                if (!double.IsFinite(size.Width) || !double.IsFinite(size.Height) || size.Width < 0 || size.Height < 0) {
                    throw new ArgumentOutOfRangeException(nameof(contentSizes), "Content dimensions must be finite and non-negative.");
                }
                requiredHeight = Math.Max(requiredHeight, checked((int)Math.Ceiling(size.Height)));
                minimumThickness = Math.Max(minimumThickness, checked((int)Math.Ceiling(size.Width)));
            }
            return Math.Max(1, minimumThickness);
        }
    }

    private static ResolvedFrameSide ResolveFrameSide(
        EffectiveTemplate effectiveTemplate,
        CanvasSide side,
        EffectiveFrameSide effectiveSide,
        PixelRect bounds,
        RasterImageSize sourceImageSize,
        int longEdge,
        IReadOnlyDictionary<string, EffectiveInfoBar> infoBars,
        ICollection<ResolvedInfoBarPlacement> placements) {
        ArgumentNullException.ThrowIfNull(effectiveSide);

        return effectiveSide.Type switch {
            FrameSideType.None => new ResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null),
            FrameSideType.Border => bounds.Width == 0 || bounds.Height == 0
                ? new ResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null)
                : new ResolvedFrameSide(
                    FrameSideType.Border,
                    bounds,
                    effectiveSide.Color ?? throw new InvalidOperationException($"{side} border requires a color."),
                    null),
            FrameSideType.InfoBar => ResolveInfoBarFrameSide(
                effectiveTemplate,
                side,
                effectiveSide,
                bounds,
                sourceImageSize,
                longEdge,
                infoBars,
                placements),
            _ => throw new NotSupportedException($"Frame side type '{effectiveSide.Type}' is not supported."),
        };
    }

    private static ResolvedFrameSide ResolveInfoBarFrameSide(
        EffectiveTemplate effectiveTemplate,
        CanvasSide side,
        EffectiveFrameSide effectiveSide,
        PixelRect bounds,
        RasterImageSize sourceImageSize,
        int longEdge,
        IReadOnlyDictionary<string, EffectiveInfoBar> infoBars,
        ICollection<ResolvedInfoBarPlacement> placements) {
        if (string.IsNullOrWhiteSpace(effectiveSide.InfoBarId)
            || !infoBars.TryGetValue(effectiveSide.InfoBarId, out var infoBar)) {
            throw new InvalidOperationException($"{side} information bar references an unknown definition.");
        }

        var defaultThickness = ResolveThickness(
            effectiveSide,
            side,
            sourceImageSize,
            longEdge,
            effectiveTemplate.Canvas.InfoBarSizeReference,
            effectiveSide.TemplatePercent);
        var actualThickness = GetThickness(bounds, side);
        if ((defaultThickness <= 0 && effectiveSide.Sizing != FrameSizing.Content) || actualThickness < 0) {
            throw new InvalidOperationException($"{side} information bar has an invalid physical thickness.");
        }

        if (actualThickness == 0) {
            // A zero runtime size is a valid visibility state. Represent the
            // structural side as None so the Native contract does not receive
            // a zero-sized InfoBar placement, which it intentionally rejects.
            return new ResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        }

        var placementId = $"frame.{side.ToString().ToLowerInvariant()}";
        placements.Add(new ResolvedInfoBarPlacement(
            placementId,
            effectiveSide.InfoBarId,
            infoBar,
            bounds,
            defaultThickness,
            actualThickness,
            effectiveSide.Sizing == FrameSizing.Content ? 1d : actualThickness / (double)defaultThickness));
        return new ResolvedFrameSide(FrameSideType.InfoBar, bounds, null, placementId);
    }

    private static IReadOnlyList<ResolvedTemplateOverlay> ResolveOverlays(
        EffectiveTemplate effectiveTemplate,
        PixelRect imageBounds,
        RasterImageSize sourceImageSize,
        IReadOnlyDictionary<string, EffectiveInfoBar> infoBars,
        ICollection<ResolvedInfoBarPlacement> placements) {
        var overlays = new List<ResolvedTemplateOverlay>(effectiveTemplate.Overlays.Count);
        foreach (var overlay in effectiveTemplate.Overlays) {
            ArgumentNullException.ThrowIfNull(overlay);
            if (!infoBars.TryGetValue(overlay.InfoBarId, out var infoBar)) {
                throw new InvalidOperationException($"Overlay '{overlay.Id}' references an unknown information bar.");
            }

            var width = ResolveAxisPixels(overlay.Width, sourceImageSize.Width, "overlay width");
            var height = ResolveAxisPixels(overlay.Height, sourceImageSize.Height, "overlay height");
            if (width <= 0 || height <= 0) {
                throw new InvalidOperationException($"Overlay '{overlay.Id}' requires positive resolved dimensions.");
            }

            var offsetX = ResolveSignedAxisPixels(overlay.OffsetX, sourceImageSize.Width);
            var offsetY = ResolveSignedAxisPixels(overlay.OffsetY, sourceImageSize.Height);
            var bounds = ResolveOverlayBounds(imageBounds, overlay.Anchor, width, height, offsetX, offsetY);
            var placementId = $"overlay.{overlay.Id}";
            placements.Add(new ResolvedInfoBarPlacement(
                placementId,
                overlay.InfoBarId,
                infoBar,
                bounds,
                height,
                height,
                1d));
            overlays.Add(new ResolvedTemplateOverlay(overlay.Id, bounds, placementId));
        }

        return Array.AsReadOnly(overlays.ToArray());
    }

    internal static PixelRect ResolveOverlayBounds(
        PixelRect container,
        OverlayAnchor anchor,
        int width,
        int height,
        int offsetX,
        int offsetY) {
        var horizontalAnchor = anchor switch {
            OverlayAnchor.TopLeft or OverlayAnchor.CenterLeft or OverlayAnchor.BottomLeft => container.X,
            OverlayAnchor.TopCenter or OverlayAnchor.Center or OverlayAnchor.BottomCenter => checked(container.X + ((container.Width - width) / 2)),
            OverlayAnchor.TopRight or OverlayAnchor.CenterRight or OverlayAnchor.BottomRight => checked(container.X + container.Width - width),
            _ => throw new NotSupportedException($"Overlay anchor '{anchor}' is not supported."),
        };
        var verticalAnchor = anchor switch {
            OverlayAnchor.TopLeft or OverlayAnchor.TopCenter or OverlayAnchor.TopRight => container.Y,
            OverlayAnchor.CenterLeft or OverlayAnchor.Center or OverlayAnchor.CenterRight => checked(container.Y + ((container.Height - height) / 2)),
            OverlayAnchor.BottomLeft or OverlayAnchor.BottomCenter or OverlayAnchor.BottomRight => checked(container.Y + container.Height - height),
            _ => throw new NotSupportedException($"Overlay anchor '{anchor}' is not supported."),
        };

        return new PixelRect(
            checked(horizontalAnchor + offsetX),
            checked(verticalAnchor + offsetY),
            width,
            height);
    }

    private static int ResolveThickness(
        EffectiveFrameSide side,
        CanvasSide canvasSide,
        RasterImageSize sourceImageSize,
        int longEdge,
        InfoBarSizeReference? sizeReference,
        decimal? percentOverride = null) {
        var percent = percentOverride ?? side.Percent;
        return side.Type switch {
            FrameSideType.None => 0,
            FrameSideType.Border => ResolveAxisPixels(percent, longEdge, "border thickness"),
            FrameSideType.InfoBar => ResolveAxisPixels(
                percent,
                sizeReference == InfoBarSizeReference.LongEdge ? longEdge
                    : IsHorizontalSide(canvasSide) ? sourceImageSize.Height : sourceImageSize.Width,
                "information-bar thickness"),
            _ => throw new NotSupportedException($"Frame side type '{side.Type}' is not supported."),
        };
    }

    private static int ResolveThickness(
        FrameSideSpec side,
        CanvasSide canvasSide,
        RasterImageSize sourceImageSize,
        int longEdge) {
        ArgumentNullException.ThrowIfNull(side);
        return side.Type switch {
            FrameSideType.None => 0,
            FrameSideType.Border => ResolveAxisPixels(side.Percent ?? 0m, longEdge, "border thickness"),
            FrameSideType.InfoBar => ResolveAxisPixels(
                side.Percent ?? throw new InvalidOperationException("Information-bar thickness is required."),
                IsHorizontalSide(canvasSide) ? sourceImageSize.Height : sourceImageSize.Width,
                "information-bar thickness"),
            _ => throw new NotSupportedException($"Frame side type '{side.Type}' is not supported."),
        };
    }

    private static int GetThickness(PixelRect bounds, CanvasSide side) {
        return IsHorizontalSide(side) ? bounds.Height : bounds.Width;
    }

    private static bool IsHorizontalSide(CanvasSide side) {
        return side is CanvasSide.Top or CanvasSide.Bottom;
    }

    private static int ResolveAxisPixels(decimal percent, int referenceLength, string measurementName) {
        if (percent < 0) {
            throw new ArgumentOutOfRangeException(nameof(percent), $"{measurementName} percent cannot be negative.");
        }

        return decimal.ToInt32(decimal.Round(
            percent * referenceLength / 100m,
            0,
            MidpointRounding.AwayFromZero));
    }

    private static int ResolveSignedAxisPixels(decimal percent, int referenceLength) {
        return decimal.ToInt32(decimal.Round(
            percent * referenceLength / 100m,
            0,
            MidpointRounding.AwayFromZero));
    }
}
