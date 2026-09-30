using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// A photo fits inside a reserved region of an independently sized canvas.
/// Source orientation changes only the contained photo, never the information area.
/// </summary>
internal static class FixedCanvasGeometry {
    public static RasterImageSize ResolveCanvasSize(FixedCanvasLayout layout, RasterImageSize sourceSize) {
        if (layout.SourceSize is { } sourceSizeLayout) {
            return SourceSizeCanvasGeometry.ResolveCanvasSize(sourceSizeLayout, sourceSize);
        }
        var longEdge = Math.Max(sourceSize.Width, sourceSize.Height);
        var scale = longEdge / (double)Math.Max(layout.DesignWidth, layout.DesignHeight);
        return new RasterImageSize(RoundPositive(layout.DesignWidth * scale),
            RoundPositive(layout.DesignHeight * scale));
    }

    public static ResolvedTemplateGeometry Resolve(EffectiveTemplate template, RasterImageSize sourceSize) {
        var layout = template.Canvas.FixedLayout!;
        if (layout.SourceSize is not null) {
            return SourceSizeCanvasGeometry.Resolve(template, sourceSize);
        }
        var canvas = ResolveCanvasSize(layout, sourceSize);
        var photoArea = ResolveBounds(layout.PhotoBounds, canvas);
        var infoArea = ResolveBounds(layout.InfoBounds, canvas);
        var scale = Math.Min(photoArea.Width / (double)sourceSize.Width,
            photoArea.Height / (double)sourceSize.Height);
        var photoWidth = Math.Min(photoArea.Width, RoundPositive(sourceSize.Width * scale));
        var photoHeight = Math.Min(photoArea.Height, RoundPositive(sourceSize.Height * scale));
        var photoBounds = new PixelRect(
            photoArea.X + ((photoArea.Width - photoWidth) / 2),
            photoArea.Y + ((photoArea.Height - photoHeight) / 2), photoWidth, photoHeight);
        var infoBar = template.InfoBars.Single(bar => bar.Id == layout.InfoBarId);
        var placement = new ResolvedInfoBarPlacement("fixed.info", infoBar.Id, infoBar,
            infoArea, infoArea.Width, infoArea.Width, 1d);
        var none = new ResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        // Native side placements are final independent rectangles. Reuse its
        // existing InfoBar raster path without making the photo a frame side.
        var infoSide = new ResolvedFrameSide(FrameSideType.InfoBar, infoArea, null, placement.PlacementId);
        return new ResolvedTemplateGeometry(canvas, photoBounds, none, none, none, infoSide,
            Array.Empty<ResolvedTemplateOverlay>(), Array.AsReadOnly(new[] { placement }));
    }

    private static PixelRect ResolveBounds(TemplatePercentRect bounds, RasterImageSize canvas) {
        // Resolve edges consistently. Very small source images still receive
        // positive rectangles entirely inside the canvas after pixel rounding.
        var left = Math.Clamp(Round(bounds.X * canvas.Width / 100m), 0, canvas.Width - 1);
        var top = Math.Clamp(Round(bounds.Y * canvas.Height / 100m), 0, canvas.Height - 1);
        var right = Math.Clamp(Round((bounds.X + bounds.Width) * canvas.Width / 100m), left + 1, canvas.Width);
        var bottom = Math.Clamp(Round((bounds.Y + bounds.Height) * canvas.Height / 100m), top + 1, canvas.Height);
        return new PixelRect(left, top, right - left, bottom - top);
    }

    private static int Round(decimal value) => decimal.ToInt32(decimal.Round(value, 0, MidpointRounding.AwayFromZero));
    private static int RoundPositive(double value) => Math.Max(1, checked((int)Math.Round(value, MidpointRounding.AwayFromZero)));
}
