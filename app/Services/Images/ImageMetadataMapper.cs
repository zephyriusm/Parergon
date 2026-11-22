using System.Collections.ObjectModel;
using System.Globalization;
using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Legacy MetadataExtractor normalization retained for callers that opt into
/// that backend. ExifToolMetadataMapper is the Windows production mapper.
/// </summary>
internal static class ImageMetadataMapper
{
    public static ImageMetadata Map(
        IEnumerable<KeyValuePair<string, string>> rawTags,
        IEnumerable<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(rawTags);

        var copiedTags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in rawTags)
        {
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
            {
                copiedTags[key] = value;
            }
        }

        var copiedWarnings = (warnings ?? [])
            .Where(static warning => !string.IsNullOrWhiteSpace(warning))
            .ToArray();

        return new ImageMetadata
        {
            CameraMake               = FindValue(copiedTags, "Exif IFD0.Make"),
            CameraModel              = FindValue(copiedTags, "Exif IFD0.Model", "Exif SubIFD.Unique Camera Model"),
            LensMake                 = FindValue(copiedTags, "Exif SubIFD.Lens Make"),
            LensModel                = FindValue(copiedTags, "Exif SubIFD.Lens Model"),
            FocalLengthMillimeters   = ParseNumber(FindValue(copiedTags, "Exif SubIFD.Focal Length")),
            FocalLength35Millimeters = ParseNumber(FindValue(copiedTags, "Exif SubIFD.Focal Length 35")),
            ShutterSpeedSeconds      = ParseDecimal(FindValue(copiedTags, "Exif SubIFD.Exposure Time")),
            Aperture                 = ParseNumber(FindValue(copiedTags, "Exif SubIFD.F-Number")),
            Iso = ParseIso(FindValue(
                copiedTags,
                "Exif SubIFD.ISO Speed Ratings",
                "Exif SubIFD.Photographic Sensitivity",
                "Exif SubIFD.ISO Speed")),
            DateTimeOriginal = ParseDateTimeOriginal(FindValue(
                copiedTags,
                "Exif SubIFD.Date/Time Original")),
            RawTags  = new ReadOnlyDictionary<string, string>(copiedTags),
            Warnings = Array.AsReadOnly(copiedWarnings),
        };
    }

    private static string? FindValue(
        IReadOnlyDictionary<string, string> values,
        params string[] keys)
    {
        foreach (var key in keys)
        {
            if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    private static DateTime? ParseDateTimeOriginal(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var formats = new[]
        {
            "yyyy:MM:dd HH:mm:ss", "yyyy:MM:dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss",
        };

        return DateTime.TryParseExact(
            value,
            formats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces,
            out var capturedAt)
            ? DateTime.SpecifyKind(capturedAt, DateTimeKind.Unspecified)
            : null;
    }

    private static int? ParseIso(string? value)
    {
        var number = ParseNumber(value);
        if (number is null || number <= 0 || number > int.MaxValue)
        {
            return null;
        }

        return (int)Math.Round(number.Value, MidpointRounding.AwayFromZero);
    }

    private static decimal? ParseDecimal(string? value)
    {
        var number = ParseNumber(value);
        if (number is null || number <= 0 || !double.IsFinite(number.Value))
        {
            return null;
        }

        try
        {
            return (decimal)number.Value;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private static double? ParseNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var token = value.Trim();
        if (token.StartsWith("f/", StringComparison.OrdinalIgnoreCase))
        {
            token = token[2..];
        }

        if (token.StartsWith("ISO ", StringComparison.OrdinalIgnoreCase))
        {
            token = token[4..];
        }

        token = token.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        var separatorIndex = token.IndexOf('/');
        if (separatorIndex > 0 && separatorIndex < token.Length - 1)
        {
            var numerator   = token[..separatorIndex];
            var denominator = token[(separatorIndex + 1)..];
            if (double.TryParse(numerator, NumberStyles.Float, CultureInfo.InvariantCulture, out var dividend)
                && double.TryParse(denominator, NumberStyles.Float, CultureInfo.InvariantCulture, out var divisor)
                && divisor != 0)
            {
                return dividend / divisor;
            }

            return null;
        }

        return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
               && double.IsFinite(result)
            ? result
            : null;
    }
}
