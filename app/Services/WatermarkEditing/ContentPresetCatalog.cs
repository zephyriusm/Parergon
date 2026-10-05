using Watermark.App.Models.Images;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.WatermarkEditing;

public sealed record ContentFieldDefinition(
    string Source,
    string DisplayName,
    string SummaryName);

public sealed record ContentPresetDefinition(
    string Id,
    string DisplayName,
    IReadOnlyList<string> Fields);

public static class ContentFieldCatalog {
    public static IReadOnlyList<ContentFieldDefinition> All { get; } = [
        Field(MetadataFieldNames.CameraMake, "Camera Manufacturer", "Camera Manufacturer"),
        Field(MetadataFieldNames.CameraModel, "Camera Model", "Camera Model"),
        Field(MetadataFieldNames.LensModel, "Lens Model", "Lens Model"),
        Field(MetadataFieldNames.ExposureFocalLength, "Focal Length", "Focal"),
        Field(MetadataFieldNames.ExposureFocalLength35mm, "35mm Equivalent", "35mm Equivalent"),
        Field(MetadataFieldNames.ExposureAperture, "Aperture", "Aperture"),
        Field(MetadataFieldNames.ExposureShutterSpeed, "Shutter Speed", "Shutter"),
        Field(MetadataFieldNames.ExposureIso, "ISO", "ISO"),
        Field(MetadataFieldNames.ExposureCompensation, "Exposure Compensation", "Exposure Compensation"),
        Field(MetadataFieldNames.CaptureDateTimeOriginal, "Capture Date", "Capture Date"),
        Field(MetadataFieldNames.ExposureMode, "Exposure Mode", "Exposure Mode"),
        Field(MetadataFieldNames.ExposureMeteringMode, "Metering Mode", "Metering Mode"),
        Field(MetadataFieldNames.ColorWhiteBalance, "White Balance", "White Balance"),
    ];

    private static readonly IReadOnlyDictionary<string, ContentFieldDefinition> BySource =
        All.ToDictionary(static field => field.Source, StringComparer.Ordinal);

    public static bool TryGet(string source, out ContentFieldDefinition? field) {
        if (BySource.TryGetValue(source, out var result)) {
            field = result;
            return true;
        }

        field = null;
        return false;
    }

    private static ContentFieldDefinition Field(
        string source,
        string displayName,
        string summaryName) {
        return new ContentFieldDefinition(source, displayName, summaryName);
    }
}

public static class ContentPresetCatalog {
    public static IReadOnlyList<ContentPresetDefinition> All { get; } = [
        Preset(
            "camera-model",
            "Camera Model",
            MetadataFieldNames.CameraModel),
        Preset(
            "lens-model",
            "Lens Model",
            MetadataFieldNames.LensModel),
        Preset(
            "camera-lens",
            "Camera + Lens",
            MetadataFieldNames.CameraModel,
            MetadataFieldNames.LensModel),
        Preset(
            "focal-aperture-shutter-iso",
            "Focal · Aperture · Shutter · ISO",
            MetadataFieldNames.ExposureFocalLength,
            MetadataFieldNames.ExposureAperture,
            MetadataFieldNames.ExposureShutterSpeed,
            MetadataFieldNames.ExposureIso),
        Preset(
            "focal-aperture-iso",
            "Focal · Aperture · ISO",
            MetadataFieldNames.ExposureFocalLength,
            MetadataFieldNames.ExposureAperture,
            MetadataFieldNames.ExposureIso),
        Preset(
            "aperture-shutter-iso",
            "Aperture · Shutter · ISO",
            MetadataFieldNames.ExposureAperture,
            MetadataFieldNames.ExposureShutterSpeed,
            MetadataFieldNames.ExposureIso),
        Preset(
            "focal-35mm",
            "Focal Length · 35mm Equivalent",
            MetadataFieldNames.ExposureFocalLength,
            MetadataFieldNames.ExposureFocalLength35mm),
        Preset(
            "capture-date",
            "Capture Date",
            MetadataFieldNames.CaptureDateTimeOriginal),
    ];

    public static TextContent CreateContent(ContentPresetDefinition preset) {
        ArgumentNullException.ThrowIfNull(preset);
        return new TextContent {
            Segments = preset.Fields
                .Select((source, index) => new MetadataField {
                    Priority = 1000 - index,
                    Source = source,
                    DateFormat = null,
                })
                .Cast<TextSegment>()
                .ToList(),
        };
    }

    private static ContentPresetDefinition Preset(
        string id,
        string displayName,
        params string[] fields) {
        return new ContentPresetDefinition(id, displayName, fields);
    }
}
