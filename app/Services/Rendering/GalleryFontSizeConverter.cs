using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Rendering;

/// <summary>Converts the stored font unit using the photo's output context, independently of preview geometry.</summary>
public static class GalleryFontSizeConverter {
    public static double ToPoints(DesignFontSize size, ContainerOutputContext context) {
        ArgumentNullException.ThrowIfNull(size);
        ArgumentNullException.ThrowIfNull(context);
        Validate(size.Value, size.Unit);
        var ppi = RequirePpi(context);
        if (size.Unit == FontSizeUnit.Pt) return size.Value;

        // Normalize before applying du * pixels/du * 72 / PPI so a finite
        // result survives intermediate overflow and subnormal scale factors.
        // The constant 72 is normalized as 1.125 * 2^6 as well.
        var sizeExponent = Math.ILogB(size.Value);
        var scaleExponent = Math.ILogB(context.PixelsPerDu);
        var ppiExponent = Math.ILogB(ppi);
        var factor = Math.ScaleB(context.PixelsPerDu, -scaleExponent) * (1.125d / Math.ScaleB(ppi, -ppiExponent));
        var fraction = Math.ScaleB(size.Value, -sizeExponent) * factor;
        var points = Math.ScaleB(fraction, sizeExponent + scaleExponent + 6 - ppiExponent);
        if (!double.IsFinite(points) || points <= 0) {
            throw new ContainerLayoutException("fontSize", "Resolved font size must be positive, finite and representable in pt.");
        }
        return points;
    }

    public static double FromPoints(double points, FontSizeUnit storageUnit, ContainerOutputContext context) {
        ArgumentNullException.ThrowIfNull(context);
        Validate(points, storageUnit);
        RequirePpi(context);
        return storageUnit == FontSizeUnit.Pt ? points
            : context.ResolveFontSizeDu(new ContainerFontSize(points, ContainerFontSizeUnit.Pt));
    }

    private static void Validate(double value, FontSizeUnit unit) {
        if (!Enum.IsDefined(unit) || !double.IsFinite(value) || value <= 0) {
            throw new ContainerLayoutException("fontSize", "Font size requires a positive finite value and a supported du/pt unit.");
        }
    }

    private static double RequirePpi(ContainerOutputContext context) => context.OutputPpi
        ?? throw new ContainerLayoutException("fontSize", "A font size in pt requires an explicit output PPI.");
}
