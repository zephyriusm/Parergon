using System.Globalization;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Images;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// Short, human-readable photo values for inspector hints ("ILCE-7M4", "f/2.8", "1/250s").
/// This is a preview for choosing content, not the template's own formatting, which the
/// renderer applies at draw time.
/// </summary>
internal static class GalleryMetadataPreview
{
    /// <param name="decorated">
    /// True adds the usual unit or symbol ("f/2.8", "70mm"); false returns the bare value, for
    /// template bindings that supply their own prefix, suffix or unit.
    /// </param>
    public static string? Format(ImageMetadata? metadata, string field, CultureInfo? culture = null,
        bool decorated = true)
    {
        if (metadata is null)
        {
            return null;
        }

        culture ??= CultureInfo.CurrentCulture;
        string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        string? Number(double? value, string format) => value?.ToString(format, culture);
        if (!decorated)
        {
            switch (field)
            {
                case MetadataFieldNames.ExposureFocalLength:
                    return Number(metadata.FocalLengthMillimeters, "0.#");
                case MetadataFieldNames.ExposureFocalLength35mm:
                    return Number(metadata.FocalLength35Millimeters, "0.#");
                case MetadataFieldNames.ExposureAperture:
                    return Number(metadata.Aperture, "0.#");
                case MetadataFieldNames.ExposureShutterSpeed:
                    return Shutter(metadata.ShutterSpeedSeconds, culture)?.TrimEnd('s');
                case MetadataFieldNames.ExposureIso:
                    return metadata.Iso?.ToString(culture);
                case MetadataFieldNames.ExposureCompensation:
                    return Number(metadata.ExposureCompensation, "+0.#;-0.#;0");
                case MetadataFieldNames.GpsAltitude:
                    return Number(metadata.GpsAltitudeMeters, "0");
            }
        }

        return field switch
        {
            MetadataFieldNames.CameraMake => CameraMakeFormatter.FormatUppercase(metadata.CameraMake),
            MetadataFieldNames.CameraModel => Text(metadata.CameraModel),
            MetadataFieldNames.LensMake => Text(metadata.LensMake),
            MetadataFieldNames.LensModel => Text(metadata.LensModel),
            MetadataFieldNames.ExposureFocalLength => Number(metadata.FocalLengthMillimeters, "0.#") is { } focal
                ? focal + "mm"
                : null,
            MetadataFieldNames.ExposureFocalLength35mm => Number(metadata.FocalLength35Millimeters, "0.#") is
                { } focal35
                ? focal35 + "mm"
                : null,
            MetadataFieldNames.ExposureAperture => Number(metadata.Aperture, "0.#") is { } aperture
                ? "f/" + aperture
                : null,
            MetadataFieldNames.ExposureShutterSpeed => Shutter(metadata.ShutterSpeedSeconds, culture),
            MetadataFieldNames.ExposureIso => metadata.Iso is { } iso ? "ISO " + iso.ToString(culture) : null,
            MetadataFieldNames.ExposureCompensation => Number(metadata.ExposureCompensation, "+0.#;-0.#;0") is { } ev
                ? ev + " EV"
                : null,
            MetadataFieldNames.CaptureDateTimeOriginal => metadata.DateTimeOriginal?.ToString(
                GalleryTextFieldCatalog.CaptureDateTimeFormat, CultureInfo.InvariantCulture),
            GalleryTextFieldCatalog.GpsCoordinates => metadata.GpsLatitude is { } latitude && double.IsFinite(latitude)
                && metadata.GpsLongitude is { } longitude && double.IsFinite(longitude)
                    ? GpsCoordinatesFormatting.Format(latitude, longitude)
                    : null,
            MetadataFieldNames.GpsLatitude => Number(metadata.GpsLatitude, "0.####"),
            MetadataFieldNames.GpsLongitude => Number(metadata.GpsLongitude, "0.####"),
            MetadataFieldNames.GpsAltitude => Number(metadata.GpsAltitudeMeters, "0") is { } altitude
                ? altitude + "m"
                : null,
            MetadataFieldNames.SoftwareName => Text(metadata.SoftwareName),
            MetadataFieldNames.AuthorArtist => Text(metadata.Artist),
            MetadataFieldNames.AuthorCopyright => Text(metadata.Copyright),
            _ => null,
        };
    }

    /// <summary>The text a node would show for this photo, with unresolved fields left out.</summary>
    public static string Format(ImageMetadata? metadata, DesignTextContent content, CultureInfo? culture = null) =>
        string.Join(content.Separator, content.Segments.Select(segment => segment switch
        {
            LiteralSegment literal => literal.Value,
            MetadataBinding binding => Format(metadata, GalleryTextFieldCatalog.SelectionField(binding), culture,
                decorated: false) is { } value
                ? binding.Prefix + value + Unit(binding.Formatter) + binding.Suffix
                : "",
            _ => "",
        }).Where(value => value.Length != 0)).Trim();

    private static string Unit(MetadataFormatter? formatter) => formatter is NumberFormatter number
        ? number.Unit switch
        {
            "mm" => "mm",
            "s" => "s",
            "ev" => " EV",
            "m" => " m",
            "degree" => "°",
            _ => "",
        }
        : "";

    private static string? Shutter(decimal? seconds, CultureInfo culture) => seconds switch
    {
        null or <= 0 => null,
        >= 1 => decimal.Round(seconds.Value, 1).ToString("0.#", culture) + "s",
        _ => "1/" + decimal.Round(1m / seconds.Value, 0).ToString("0", culture) + "s",
    };
}
