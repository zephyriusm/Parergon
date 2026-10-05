using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

public sealed record PhotoCornersSettings(bool Enabled, decimal RadiusLogical) {
    public const decimal DefaultRadiusLogical = 12m;
    public const decimal MinimumRadiusLogical = 0m;
    public const decimal MaximumRadiusLogical = 100m;
    public const decimal RadiusStep = 1m;

    public static PhotoCornersSettings FromTemplate(CanvasDefinition canvas) {
        ArgumentNullException.ThrowIfNull(canvas);
        return canvas.PhotoCornerRadiusLogical > 0m
            ? new PhotoCornersSettings(true, canvas.PhotoCornerRadiusLogical)
            : new PhotoCornersSettings(false, DefaultRadiusLogical);
    }

    public static bool IsValidRadius(decimal radiusLogical) {
        return radiusLogical is >= MinimumRadiusLogical and <= MaximumRadiusLogical
            && radiusLogical % RadiusStep == 0m;
    }
}

public sealed record PhotoCornersRuntimeOverride(
    [property: JsonRequired] bool Enabled,
    [property: JsonRequired] decimal RadiusLogical);
