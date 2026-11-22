namespace Parergon.App.Models.Images;

/// <summary>
/// Stable MetadataField v2 source names exposed to templates. These names are
/// deliberately independent of ExifTool groups and namespaces.
/// </summary>
public static class MetadataFieldNames
{
    public const string CameraMake                = "camera.make";
    public const string CameraModel               = "camera.model";
    public const string LensMake                  = "lens.make";
    public const string LensModel                 = "lens.model";
    public const string ExposureFocalLength       = "exposure.focalLength";
    public const string ExposureFocalLength35mm   = "exposure.focalLength35mm";
    public const string ExposureAperture          = "exposure.aperture";
    public const string ExposureShutterSpeed      = "exposure.shutterSpeed";
    public const string ExposureIso               = "exposure.iso";
    public const string ExposureCompensation      = "exposure.compensation";
    public const string ExposureMode              = "exposure.mode";
    public const string ExposureProgram           = "exposure.program";
    public const string ExposureMeteringMode      = "exposure.meteringMode";
    public const string ExposureFlash             = "exposure.flash";
    public const string ColorWhiteBalance         = "color.whiteBalance";
    public const string ColorColorSpace           = "color.colorSpace";
    public const string CaptureDateTimeOriginal   = "capture.dateTimeOriginal";
    public const string CaptureOffsetTimeOriginal = "capture.offsetTimeOriginal";
    public const string CaptureSubSecTimeOriginal = "capture.subSecTimeOriginal";
    public const string GpsLatitude               = "gps.latitude";
    public const string GpsLongitude              = "gps.longitude";
    public const string GpsAltitude               = "gps.altitude";
    public const string GpsDirection              = "gps.direction";
    public const string ImageOrientation          = "image.orientation";
    public const string SoftwareName              = "software.name";
    public const string AuthorArtist              = "author.artist";
    public const string AuthorCopyright           = "author.copyright";

    private static readonly HashSet<string> SupportedSources = new(StringComparer.Ordinal)
    {
        CameraMake,
        CameraModel,
        LensMake,
        LensModel,
        ExposureFocalLength,
        ExposureFocalLength35mm,
        ExposureAperture,
        ExposureShutterSpeed,
        ExposureIso,
        ExposureCompensation,
        ExposureMode,
        ExposureProgram,
        ExposureMeteringMode,
        ExposureFlash,
        ColorWhiteBalance,
        ColorColorSpace,
        CaptureDateTimeOriginal,
        CaptureOffsetTimeOriginal,
        CaptureSubSecTimeOriginal,
        GpsLatitude,
        GpsLongitude,
        GpsAltitude,
        GpsDirection,
        ImageOrientation,
        SoftwareName,
        AuthorArtist,
        AuthorCopyright,
    };

    public static IReadOnlyList<string> All => SupportedSources
        .OrderBy(static source => source, StringComparer.Ordinal)
        .ToArray();

    public static bool IsSupported(string? source)
    {
        return source is not null && SupportedSources.Contains(source);
    }
}
