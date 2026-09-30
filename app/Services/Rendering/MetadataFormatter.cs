using System.Globalization;
using Watermark.App.Models.Images;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Converts typed MetadataField v2 values into stable, invariant display text.
/// Source mappers keep values typed and never add these presentation strings.
/// </summary>
public sealed class MetadataFormatter {
    private static readonly IReadOnlyDictionary<int, string> ExposureModes = new Dictionary<int, string> {
        [0] = "Auto exposure",
        [1] = "Manual exposure",
        [2] = "Auto bracket",
    };

    private static readonly IReadOnlyDictionary<int, string> ExposurePrograms = new Dictionary<int, string> {
        [0] = "Not defined",
        [1] = "Manual",
        [2] = "Normal program",
        [3] = "Aperture-priority AE",
        [4] = "Shutter-priority AE",
        [5] = "Creative program",
        [6] = "Action program",
        [7] = "Portrait mode",
        [8] = "Landscape mode",
    };

    private static readonly IReadOnlyDictionary<int, string> MeteringModes = new Dictionary<int, string> {
        [0] = "Unknown",
        [1] = "Average",
        [2] = "Center-weighted average",
        [3] = "Spot",
        [4] = "Multi-spot",
        [5] = "Multi-segment",
        [6] = "Partial",
        [255] = "Other",
    };

    private static readonly IReadOnlyDictionary<int, string> WhiteBalanceModes = new Dictionary<int, string> {
        [0] = "Auto",
        [1] = "Manual",
    };

    private static readonly IReadOnlyDictionary<int, string> ColorSpaces = new Dictionary<int, string> {
        [1] = "sRGB",
        [65535] = "Uncalibrated",
    };

    private static readonly IReadOnlyDictionary<int, string> Orientations = new Dictionary<int, string> {
        [0] = "Undefined",
        [1] = "Horizontal (normal)",
        [2] = "Mirror horizontal",
        [3] = "Rotate 180",
        [4] = "Mirror vertical",
        [5] = "Mirror horizontal and rotate 270 CW",
        [6] = "Rotate 90 CW",
        [7] = "Mirror horizontal and rotate 90 CW",
        [8] = "Rotate 270 CW",
    };

    public string? Format(string source, ImageMetadata metadata, string? dateFormat = null, string? valueFormat = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentNullException.ThrowIfNull(metadata);
        if (valueFormat is not null
            && (valueFormat != "valueOnly"
                || source is not (MetadataFieldNames.ExposureAperture
                    or MetadataFieldNames.ExposureShutterSpeed or MetadataFieldNames.ExposureIso))) {
            throw new ArgumentException("Only valueOnly for aperture, shutter speed, or ISO is supported.", nameof(valueFormat));
        }
        var valueOnly = valueFormat == "valueOnly";

        return source switch {
            MetadataFieldNames.CameraMake => FormatText(metadata.CameraMake),
            MetadataFieldNames.CameraModel => FormatText(metadata.CameraModel),
            MetadataFieldNames.LensMake => FormatText(metadata.LensMake),
            MetadataFieldNames.LensModel => FormatText(metadata.LensModel),
            MetadataFieldNames.ExposureFocalLength => FormatLength(metadata.FocalLengthMillimeters),
            MetadataFieldNames.ExposureFocalLength35mm => FormatLength(metadata.FocalLength35Millimeters),
            MetadataFieldNames.ExposureAperture => FormatAperture(metadata.Aperture, valueOnly),
            MetadataFieldNames.ExposureShutterSpeed => FormatShutterSpeed(metadata.ShutterSpeedSeconds, valueOnly),
            MetadataFieldNames.ExposureIso => metadata.Iso is > 0
                ? valueOnly ? metadata.Iso.Value.ToString(CultureInfo.InvariantCulture) : $"ISO{metadata.Iso.Value}"
                : null,
            MetadataFieldNames.ExposureCompensation => FormatCompensation(metadata.ExposureCompensation),
            MetadataFieldNames.ExposureMode => FormatEnum(metadata.ExposureMode, ExposureModes),
            MetadataFieldNames.ExposureProgram => FormatEnum(metadata.ExposureProgram, ExposurePrograms),
            MetadataFieldNames.ExposureMeteringMode => FormatEnum(metadata.MeteringMode, MeteringModes),
            MetadataFieldNames.ExposureFlash => FormatFlash(metadata.Flash),
            MetadataFieldNames.ColorWhiteBalance => FormatEnum(metadata.WhiteBalance, WhiteBalanceModes),
            MetadataFieldNames.ColorColorSpace => FormatEnum(metadata.ColorSpace, ColorSpaces),
            MetadataFieldNames.CaptureDateTimeOriginal => FormatDateTime(metadata.DateTimeOriginal, dateFormat),
            MetadataFieldNames.CaptureOffsetTimeOriginal => FormatText(metadata.OffsetTimeOriginal),
            MetadataFieldNames.CaptureSubSecTimeOriginal => FormatText(metadata.SubSecTimeOriginal),
            MetadataFieldNames.GpsLatitude => FormatCoordinate(metadata.GpsLatitude, -90d, 90d),
            MetadataFieldNames.GpsLongitude => FormatCoordinate(metadata.GpsLongitude, -180d, 180d),
            MetadataFieldNames.GpsAltitude => FormatAltitude(metadata.GpsAltitudeMeters),
            MetadataFieldNames.GpsDirection => FormatDirection(metadata.GpsDirectionDegrees),
            MetadataFieldNames.ImageOrientation => FormatEnum(metadata.Orientation, Orientations),
            MetadataFieldNames.SoftwareName => FormatText(metadata.SoftwareName),
            MetadataFieldNames.AuthorArtist => FormatText(metadata.Artist),
            MetadataFieldNames.AuthorCopyright => FormatText(metadata.Copyright),
            _ => null,
        };
    }

    private static string? FormatText(string? value) {
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string? FormatLength(double? value) {
        return value is > 0 && double.IsFinite(value.Value)
            ? $"{value.Value.ToString("0.####", CultureInfo.InvariantCulture)}mm"
            : null;
    }

    private static string? FormatAperture(double? value, bool valueOnly) {
        return value is > 0 && double.IsFinite(value.Value)
            ? valueOnly
                ? value.Value.ToString("0.####", CultureInfo.InvariantCulture)
                : $"f/{value.Value.ToString("0.0", CultureInfo.InvariantCulture)}"
            : null;
    }

    private static string? FormatShutterSpeed(decimal? seconds, bool valueOnly) {
        if (seconds is not > 0) {
            return null;
        }

        var value = seconds.Value;
        var suffix = valueOnly ? string.Empty : "s";
        if (value >= 1m) {
            return $"{value.ToString("0.####", CultureInfo.InvariantCulture)}{suffix}";
        }

        var reciprocal = 1m / value;
        var roundedReciprocal = decimal.Round(reciprocal, 0, MidpointRounding.AwayFromZero);
        if (roundedReciprocal > 0
            && decimal.Abs(reciprocal - roundedReciprocal) / reciprocal <= 0.005m) {
            return $"1/{roundedReciprocal.ToString(CultureInfo.InvariantCulture)}{suffix}";
        }

        return $"{value.ToString("0.####", CultureInfo.InvariantCulture)}{suffix}";
    }

    private static string? FormatCompensation(double? value) {
        if (value is null || !double.IsFinite(value.Value)) {
            return null;
        }

        var sign = value.Value >= 0 ? "+" : string.Empty;
        return $"{sign}{value.Value.ToString("0.0", CultureInfo.InvariantCulture)} EV";
    }

    private static string? FormatEnum(int? value, IReadOnlyDictionary<int, string> values) {
        return value is not null && values.TryGetValue(value.Value, out var formatted)
            ? formatted
            : null;
    }

    private static string? FormatFlash(int? value) {
        if (value is null || value < 0 || value > 255) {
            return null;
        }

        if ((value.Value & 64) != 0) {
            return "No flash function";
        }

        var parts = new List<string> {
            (value.Value & 1) != 0 ? "Flash fired" : "Flash did not fire",
        };
        if ((value.Value & 8) != 0) {
            parts.Add("compulsory");
        }

        if ((value.Value & 16) != 0) {
            parts.Add("suppressed");
        }

        if ((value.Value & 32) != 0) {
            parts.Add("auto");
        }

        if ((value.Value & 128) != 0) {
            parts.Add("red-eye reduction");
        }

        return string.Join(", ", parts);
    }

    private static string? FormatDateTime(DateTime? value, string? format) {
        if (value is null) {
            return null;
        }

        return value.Value.ToString(
            string.IsNullOrWhiteSpace(format) ? "yyyy-MM-dd HH:mm" : format,
            CultureInfo.InvariantCulture);
    }

    private static string? FormatCoordinate(double? value, double minimum, double maximum) {
        return value is not null
            && double.IsFinite(value.Value)
            && value.Value >= minimum
            && value.Value <= maximum
            ? $"{value.Value.ToString("0.######", CultureInfo.InvariantCulture)}°"
            : null;
    }

    private static string? FormatAltitude(double? value) {
        return value is not null && double.IsFinite(value.Value)
            ? $"{value.Value.ToString("0.##", CultureInfo.InvariantCulture)} m"
            : null;
    }

    private static string? FormatDirection(double? value) {
        return value is not null
            && double.IsFinite(value.Value)
            && value.Value >= 0
            && value.Value < 360
            ? $"{value.Value.ToString("0.##", CultureInfo.InvariantCulture)}°"
            : null;
    }
}
