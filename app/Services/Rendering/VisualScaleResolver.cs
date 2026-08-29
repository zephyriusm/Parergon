using Watermark.App.Models.Rendering;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Resolves the project-wide visual scale. Geometry intentionally does not use
/// this value except for visual dimensions such as borders.
/// </summary>
public sealed class VisualScaleResolver {
    public VisualScale Resolve(RasterImageSize sourceImageSize) {
        var longEdgePx = Math.Max(sourceImageSize.Width, sourceImageSize.Height);
        return new VisualScale(longEdgePx);
    }
}
