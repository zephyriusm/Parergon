using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Adds an information area around an unscaled, already-oriented photograph.
/// The design width is frozen before content measurement; expanding the canvas
/// must not enlarge the content again.
/// </summary>
internal static class SourceSizeCanvasGeometry {
    public static int ResolveDesignWidth(SourceSizeLayout options, RasterImageSize sourceSize,
        RasterImageSize? referenceSize = null) {
        var reference = referenceSize ?? sourceSize;
        var ratio = Math.Min(reference.Width, reference.Height)
            / (double)Math.Max(reference.Width, reference.Height);
        var denominator = ratio - 2d * (double)options.BorderPercent / 100d;
        var maximum = sourceSize.Height * (double)options.MaxDesignWidthToPhotoHeight;
        // q near/below 2p has no useful finite solution. Ratio is a design hint,
        // so bound that hint rather than resampling the photo or allocating an
        // arbitrarily large canvas.
        var designWidth = denominator > 0d
            ? Math.Min(sourceSize.Height / denominator, maximum)
            : maximum;
        return Math.Max(1, checked((int)Math.Round(designWidth, MidpointRounding.AwayFromZero)));
    }

    public static RasterImageSize ResolveCanvasSize(SourceSizeLayout options, RasterImageSize sourceSize) =>
        ResolveDimensions(options, sourceSize, 0d, 0d, null).CanvasSize;

    public static ResolvedTemplateGeometry Resolve(
        EffectiveTemplate template,
        RasterImageSize sourceSize,
        double minimumInfoWidth = 0d,
        double minimumCanvasHeight = 0d,
        RasterImageSize? referenceSize = null) {
        var layout = template.Canvas.FixedLayout!;
        var dimensions = ResolveDimensions(layout.SourceSize!, sourceSize,
            minimumInfoWidth, minimumCanvasHeight, referenceSize);
        var infoBounds = new PixelRect(0, 0, dimensions.Left, dimensions.CanvasSize.Height);
        var photoBounds = new PixelRect(dimensions.Left, dimensions.Top,
            sourceSize.Width, sourceSize.Height);
        var infoBar = template.InfoBars.Single(bar => bar.Id == layout.InfoBarId);
        var placement = new ResolvedInfoBarPlacement("fixed.info", infoBar.Id, infoBar,
            infoBounds, infoBounds.Width, infoBounds.Width, 1d);
        var none = new ResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var infoSide = new ResolvedFrameSide(FrameSideType.InfoBar, infoBounds, null, placement.PlacementId);
        return new ResolvedTemplateGeometry(dimensions.CanvasSize, photoBounds,
            none, none, none, infoSide, Array.Empty<ResolvedTemplateOverlay>(),
            Array.AsReadOnly(new[] { placement }));
    }

    private static Dimensions ResolveDimensions(
        SourceSizeLayout options,
        RasterImageSize sourceSize,
        double minimumInfoWidth,
        double minimumCanvasHeight,
        RasterImageSize? referenceSize) {
        if (!double.IsFinite(minimumInfoWidth) || minimumInfoWidth < 0d
            || !double.IsFinite(minimumCanvasHeight) || minimumCanvasHeight < 0d) {
            throw new ArgumentOutOfRangeException(nameof(minimumInfoWidth),
                "Measured information dimensions must be finite and non-negative.");
        }
        var designWidth = ResolveDesignWidth(options, sourceSize, referenceSize);
        var top = Round(designWidth * (double)options.BorderPercent / 100d);
        var reference = referenceSize ?? sourceSize;
        var rightPercent = reference.Width >= reference.Height
            ? options.LandscapeRightBorderPercent : options.PortraitRightBorderPercent;
        var right = Round(designWidth * (double)rightPercent / 100d);
        // Symmetric extra vertical space keeps both the photograph and the
        // independently centered parameter values on the canvas center line.
        top = Math.Max(top, Ceiling(Math.Max(0d, minimumCanvasHeight - sourceSize.Height) / 2d));
        var canvasHeight = checked(sourceSize.Height + 2 * top);
        var left = Math.Max(1, Math.Max(Ceiling(minimumInfoWidth),
            Ceiling(sourceSize.Height * (double)options.MinimumInfoWidthPercent / 100d)));
        left = Math.Max(left, checked(designWidth - sourceSize.Width - right));
        var minimumLandscapeWidth = Ceiling(canvasHeight * (double)options.MinimumLandscapeRatio);
        left = Math.Max(left, checked(minimumLandscapeWidth - sourceSize.Width - right));
        var canvasWidth = checked(sourceSize.Width + left + right);
        return new Dimensions(new RasterImageSize(canvasWidth, canvasHeight), left, top);
    }

    private static int Round(double value) => checked((int)Math.Round(value, MidpointRounding.AwayFromZero));
    private static int Ceiling(double value) => checked((int)Math.Ceiling(value));
    private sealed record Dimensions(RasterImageSize CanvasSize, int Left, int Top);
}
