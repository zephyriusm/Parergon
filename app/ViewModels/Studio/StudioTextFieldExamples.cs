using Parergon.App.Models.Images;
using Parergon.App.ViewModels.Gallery;

namespace Parergon.App.ViewModels.Studio;

/// <summary>Fixed explanations for Studio's field menu, independent of the preview photo.</summary>
internal static class StudioTextFieldExamples
{
    public static string? Format(string field) => field switch
    {
        MetadataFieldNames.CameraMake => "SONY",
        MetadataFieldNames.CameraModel => "ILCE-7M4",
        MetadataFieldNames.LensMake => "SIGMA",
        MetadataFieldNames.LensModel => "24-70mm F2.8 DG DN | Art 019",
        MetadataFieldNames.ExposureFocalLength => "70mm",
        MetadataFieldNames.ExposureFocalLength35mm => "105mm",
        MetadataFieldNames.ExposureAperture => "f/14",
        MetadataFieldNames.ExposureShutterSpeed => "1/250s",
        MetadataFieldNames.ExposureIso => "ISO 100",
        MetadataFieldNames.CaptureDateTimeOriginal => "2025-05-04 17:13:13",
        GalleryTextFieldCatalog.GpsCoordinates => "30.5728° N, 104.0668° E",
        MetadataFieldNames.AuthorArtist => "Chang He",
        _ => null,
    };
}
