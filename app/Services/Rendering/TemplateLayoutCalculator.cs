using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Resolves v5 template frame thickness into raster pixels. It remains a small
/// helper for the legacy minimal renderer; the full render path uses
/// TemplateGeometryResolver and produces final placement bounds.
/// </summary>
public sealed class TemplateLayoutCalculator {
    public TemplateLayout Calculate(WatermarkTemplate template, RasterImageSize sourceImageSize) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(template.Canvas);
        ArgumentNullException.ThrowIfNull(template.Frame);
        ArgumentNullException.ThrowIfNull(template.Frame.Top);
        ArgumentNullException.ThrowIfNull(template.Frame.Right);
        ArgumentNullException.ThrowIfNull(template.Frame.Bottom);
        ArgumentNullException.ThrowIfNull(template.Frame.Left);

        if (template.Canvas.CoordinateSystem != CoordinateSystem.Percent) {
            throw new NotSupportedException(
                $"Coordinate system '{template.Canvas.CoordinateSystem}' is not supported.");
        }

        var frameThickness = new FrameThickness(
            ResolveFramePixels(template, sourceImageSize, template.Frame.Top, CanvasSide.Top),
            ResolveFramePixels(template, sourceImageSize, template.Frame.Right, CanvasSide.Right),
            ResolveFramePixels(template, sourceImageSize, template.Frame.Bottom, CanvasSide.Bottom),
            ResolveFramePixels(template, sourceImageSize, template.Frame.Left, CanvasSide.Left));

        return new TemplateLayout(sourceImageSize, frameThickness);
    }

    /// <summary>
    /// Resolves a visual percentage against the source image's long edge.
    /// </summary>
    public int ResolvePixels(
        WatermarkTemplate template,
        RasterImageSize sourceImageSize,
        decimal percent) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(template.Canvas);

        if (template.Canvas.CoordinateSystem != CoordinateSystem.Percent) {
            throw new NotSupportedException(
                $"Coordinate system '{template.Canvas.CoordinateSystem}' is not supported.");
        }

        if (template.Canvas.VisualReference != VisualReference.LongEdge) {
            throw new NotSupportedException(
                $"Visual reference '{template.Canvas.VisualReference}' is not supported.");
        }

        var referenceLength = Math.Max(sourceImageSize.Width, sourceImageSize.Height);

        if (percent < 0) {
            throw new ArgumentOutOfRangeException(nameof(percent), "Percent cannot be negative.");
        }

        return decimal.ToInt32(decimal.Round(
            percent * referenceLength / 100m,
            0,
            MidpointRounding.AwayFromZero));
    }

    private int ResolveFramePixels(
        WatermarkTemplate template,
        RasterImageSize sourceImageSize,
        FrameSideSpec side,
        CanvasSide canvasSide) {
        ArgumentNullException.ThrowIfNull(side);

        return side.Type switch {
            FrameSideType.None => 0,
            FrameSideType.Border => ResolvePixels(template, sourceImageSize, side.Percent ?? 0m),
            FrameSideType.InfoBar => ResolveAxisPixels(
                side.Percent ?? throw new InvalidOperationException("An information bar requires a percent."),
                template.Canvas.InfoBarSizeReference == InfoBarSizeReference.LongEdge
                    ? Math.Max(sourceImageSize.Width, sourceImageSize.Height)
                    : canvasSide is CanvasSide.Top or CanvasSide.Bottom
                        ? sourceImageSize.Height
                        : sourceImageSize.Width),
            _ => throw new NotSupportedException($"Frame side type '{side.Type}' is not supported."),
        };
    }

    private static int ResolveAxisPixels(decimal percent, int referenceLength) {
        if (percent < 0) {
            throw new ArgumentOutOfRangeException(nameof(percent), "Percent cannot be negative.");
        }

        return decimal.ToInt32(decimal.Round(
            percent * referenceLength / 100m,
            0,
            MidpointRounding.AwayFromZero));
    }
}
