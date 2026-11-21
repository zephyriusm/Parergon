using Parergon.App.Models.Images;

namespace Parergon.App.ViewModels;

/// <summary>Fixed explanations for Studio's field menu, independent of the preview photo.</summary>
internal static class StudioTextFieldExamples
{
    public static string? Format(string field) => field switch
    {
        MetadataFieldNames.CameraMake => "SONY",
        MetadataFieldNames.CameraModel => "ILCE-6700",
        MetadataFieldNames.LensMake => "SIGMA",
        MetadataFieldNames.LensModel => "18-50mm F2.8 DC DN",
        MetadataFieldNames.ExposureFocalLength => "50mm",
        MetadataFieldNames.ExposureFocalLength35mm => "75mm",
        MetadataFieldNames.ExposureAperture => "f/2.8",
        MetadataFieldNames.ExposureShutterSpeed => "1/250s",
        MetadataFieldNames.ExposureIso => "ISO 400",
        MetadataFieldNames.CaptureDateTimeOriginal => "2026-11-17 14:30:45",
        GalleryTextFieldCatalog.GpsCoordinates => "30.5728° N, 104.0668° E",
        MetadataFieldNames.AuthorArtist => "Chang He",
        _ => null,
    };
}
