using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>The choices shown by the shared photo text editor; other authored bindings remain supported.</summary>
internal static class GalleryTextFieldCatalog
{
    public const string GpsCoordinates        = "gps.coordinates";
    public const string CaptureDateTimeFormat = "yyyy-MM-dd HH:mm:ss";

    public static IReadOnlyList<string> SelectableFields
    {
        get;
    } =
    [
        MetadataFieldNames.CameraMake, MetadataFieldNames.CameraModel,
        MetadataFieldNames.LensMake, MetadataFieldNames.LensModel,
        MetadataFieldNames.ExposureFocalLength, MetadataFieldNames.ExposureFocalLength35mm,
        MetadataFieldNames.ExposureAperture, MetadataFieldNames.ExposureShutterSpeed, MetadataFieldNames.ExposureIso,
        MetadataFieldNames.CaptureDateTimeOriginal, GpsCoordinates, MetadataFieldNames.AuthorArtist,
    ];

    public static string SelectionField(MetadataBinding binding) =>
        binding is { Field: MetadataFieldNames.GpsLatitude, Formatter: GpsCoordinatesFormatter }
            ? GpsCoordinates
            : binding.Field;
}
