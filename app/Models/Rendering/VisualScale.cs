namespace Watermark.App.Models.Rendering;

/// <summary>
/// The normalized visual-design scale for one source image. One thousand
/// logical visual units always span the source image's long edge.
/// </summary>
public readonly record struct VisualScale {
    public const int LogicalUnitsPerLongEdge = 1000;

    public VisualScale(int longEdgePx) {
        if (longEdgePx <= 0) {
            throw new ArgumentOutOfRangeException(nameof(longEdgePx), "The visual long edge must be positive.");
        }

        LongEdgePx = longEdgePx;
        Factor = longEdgePx / (double)LogicalUnitsPerLongEdge;
    }

    public int LongEdgePx { get; }

    public double Factor { get; }

    public double ResolveLogical(decimal logicalSize) {
        if (logicalSize < 0) {
            throw new ArgumentOutOfRangeException(nameof(logicalSize), "A logical visual size cannot be negative.");
        }

        return decimal.ToDouble(logicalSize) * Factor;
    }
}
