using System.Collections.ObjectModel;

namespace Parergon.App.Models.Images;

/// <summary>
/// Renderer-independent, typed MetadataField v2 values from a source image.
/// Missing source metadata is represented by null and is never inferred.
/// </summary>
public sealed class ImageMetadata
{
    private static readonly IReadOnlyDictionary<string, string> EmptyRawTags =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal));

    public string? CameraMake
    {
        get;
        init;
    }

    public string? CameraModel
    {
        get;
        init;
    }

    public string? LensMake
    {
        get;
        init;
    }

    public string? LensModel
    {
        get;
        init;
    }

    public double? FocalLengthMillimeters
    {
        get;
        init;
    }

    public double? FocalLength35Millimeters
    {
        get;
        init;
    }

    public double? Aperture
    {
        get;
        init;
    }

    /// <summary>
    /// Physical exposure duration in seconds. It stays numeric until the
    /// MetadataFormatter renders a shutter-speed string.
    /// </summary>
    public decimal? ShutterSpeedSeconds
    {
        get;
        init;
    }

    public int? Iso
    {
        get;
        init;
    }

    public double? ExposureCompensation
    {
        get;
        init;
    }

    public int? ExposureMode
    {
        get;
        init;
    }

    public int? ExposureProgram
    {
        get;
        init;
    }

    public int? MeteringMode
    {
        get;
        init;
    }

    public int? Flash
    {
        get;
        init;
    }

    public int? WhiteBalance
    {
        get;
        init;
    }

    public int? ColorSpace
    {
        get;
        init;
    }

    public DateTime? DateTimeOriginal
    {
        get;
        init;
    }

    public string? OffsetTimeOriginal
    {
        get;
        init;
    }

    public string? SubSecTimeOriginal
    {
        get;
        init;
    }

    public double? GpsLatitude
    {
        get;
        init;
    }

    public double? GpsLongitude
    {
        get;
        init;
    }

    public double? GpsAltitudeMeters
    {
        get;
        init;
    }

    public double? GpsDirectionDegrees
    {
        get;
        init;
    }

    public int? Orientation
    {
        get;
        init;
    }

    public string? SoftwareName
    {
        get;
        init;
    }

    public string? Artist
    {
        get;
        init;
    }

    public string? Copyright
    {
        get;
        init;
    }

    /// <summary>
    /// Backend diagnostics only. MetadataField v2 never exposes these source
    /// keys directly to templates.
    /// </summary>
    public IReadOnlyDictionary<string, string> RawTags
    {
        get;
        init;
    } = EmptyRawTags;

    /// <summary>Fatal backend failure; null fields cannot be treated as confirmed missing metadata.</summary>
    public string? ReadError
    {
        get;
        init;
    }

    public IReadOnlyList<string> Warnings
    {
        get;
        init;
    } = [];
}
