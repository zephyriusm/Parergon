using Parergon.App.Models.Images;

namespace Parergon.App.Models.Templates;

public static class MetadataValueFormats {
    public const string ValueOnly = "valueOnly";
    public const string FriendlyName = "friendlyName";
    public const string LabelWithSpace = "labelWithSpace";
    // Accepted for templates saved before symbol formatting became a global setting.
    public const string Stylized = "stylized";

    public static bool IsSupported(string source, string? valueFormat) {
        return valueFormat switch {
            null => true,
            ValueOnly => source is MetadataFieldNames.ExposureAperture
                or MetadataFieldNames.ExposureShutterSpeed or MetadataFieldNames.ExposureIso,
            FriendlyName => source == MetadataFieldNames.CameraMake,
            LabelWithSpace => source is MetadataFieldNames.ExposureIso or MetadataFieldNames.ExposureAperture,
            Stylized => source == MetadataFieldNames.CameraModel,
            _ => false,
        };
    }
}
