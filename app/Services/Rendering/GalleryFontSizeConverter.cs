using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Converts between the stored du size and the points Gallery shows for one photo. The conversion uses
/// the photo's output context only, independently of preview geometry; points are never stored.
/// </summary>
public static class GalleryFontSizeConverter
{
    public static double ToPoints(DesignFontSize size, ContainerOutputContext context)
    {
        ArgumentNullException.ThrowIfNull(size);
        ArgumentNullException.ThrowIfNull(context);
        Validate(size.Value);
        var ppi = RequirePpi(context);

        // Normalize before applying du * pixels/du * 72 / PPI so a finite
        // result survives intermediate overflow and subnormal scale factors.
        // The constant 72 is normalized as 1.125 * 2^6 as well.
        var sizeExponent = Math.ILogB(size.Value);
        var scaleExponent = Math.ILogB(context.PixelsPerDu);
        var ppiExponent = Math.ILogB(ppi);
        var factor = Math.ScaleB(context.PixelsPerDu, -scaleExponent) * (1.125d / Math.ScaleB(ppi, -ppiExponent));
        var fraction = Math.ScaleB(size.Value, -sizeExponent) * factor;
        var points = Math.ScaleB(fraction, sizeExponent + scaleExponent + 6 - ppiExponent);
        if (!double.IsFinite(points) || points <= 0)
        {
            throw new ContainerLayoutException("fontSize",
                "Resolved font size must be positive, finite and representable in pt.");
        }

        return points;
    }

    /// <summary>The du size that reads as the given points on this photo.</summary>
    public static double FromPoints(double points, ContainerOutputContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Validate(points);
        RequirePpi(context);
        return context.ResolveFontSizeDu(new ContainerFontSize(points, ContainerFontSizeUnit.Pt));
    }

    private static void Validate(double value)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ContainerLayoutException("fontSize", "Font size requires a positive finite value.");
        }
    }

    private static double RequirePpi(ContainerOutputContext context) => context.OutputPpi
                                                                        ?? throw new ContainerLayoutException(
                                                                            "fontSize",
                                                                            "Showing a font size in pt requires an explicit output PPI.");
}
