namespace Watermark.App.Models.Rendering;

/// <summary>
/// Final-pixel text metrics supplied by the Native FreeType + HarfBuzz
/// measurement API. Managed code uses these values for Grid geometry only;
/// it never estimates text width from character count or point size.
/// </summary>
public sealed record TextMeasurement(
    double AdvanceWidthPx,
    double AscenderPx,
    double DescenderPx,
    double LineHeightPx,
    uint GlyphCount,
    TextInkBounds InkBounds);

/// <summary>
/// The actual raster ink extents of a shaped text run, expressed relative to
/// its baseline. These values are measured by the same Native FreeType and
/// HarfBuzz path that rasterizes the run; they are not a Managed estimate.
/// </summary>
public readonly record struct TextInkBounds(
    bool HasInk,
    double LeftPx,
    double TopPx,
    double RightPx,
    double BottomPx)
{
    public double HeightPx => HasInk ? BottomPx - TopPx : 0d;

    public double WidthPx => HasInk ? RightPx - LeftPx : 0d;
}
