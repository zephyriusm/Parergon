using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Normalizes only documented, semantically equivalent ExifTool sources into
/// MetadataField v2. Composite and inferred tags are deliberately ignored.
/// </summary>
public static class ExifToolMetadataMapper
{
    public static ImageMetadata Map(
        string json,
        string expectedSourcePath,
        IEnumerable<string>? warnings = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSourcePath);

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("ExifTool JSON response must be an array.");
        }

        var records = document.RootElement.EnumerateArray();
        if (!records.MoveNext())
        {
            throw new InvalidDataException("ExifTool JSON response must contain exactly one metadata object.");
        }

        var record = records.Current;
        if (record.ValueKind != JsonValueKind.Object || records.MoveNext())
        {
            throw new InvalidDataException("ExifTool JSON response must contain exactly one metadata object.");
        }

        var tags = record
            .EnumerateObject()
            .Where(static property => !string.IsNullOrWhiteSpace(property.Name))
            .Select(static property => new KeyValuePair<string, JsonElement>(property.Name, property.Value))
            .ToArray();
        ValidateReturnedPath(tags, expectedSourcePath);
        return MapCore(tags, warnings);
    }

    public static ImageMetadata Map(
        IEnumerable<KeyValuePair<string, JsonElement>> tags,
        IEnumerable<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(tags);

        var copiedTags = tags
            .Where(static tag => !string.IsNullOrWhiteSpace(tag.Key))
            .ToArray();
        return MapCore(copiedTags, warnings);
    }

    private static ImageMetadata MapCore(
        IReadOnlyList<KeyValuePair<string, JsonElement>> copiedTags,
        IEnumerable<string>? warnings)
    {
        var rawTags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in copiedTags)
        {
            var text = ToRawText(value);
            if (text is not null)
            {
                rawTags[key] = text;
            }
        }

        var copiedWarnings = (warnings ?? [])
            .Where(static warning => !string.IsNullOrWhiteSpace(warning))
            .ToArray();

        return new ImageMetadata
        {
            CameraMake = FindText(copiedTags, "IFD0:Make", "XMP-tiff:Make"),
            CameraModel = FindText(copiedTags, "IFD0:Model", "XMP-tiff:Model", "ExifIFD:UniqueCameraModel"),
            LensMake = FindText(copiedTags, "ExifIFD:LensMake", "XMP-exifEX:LensMake", "XMP-exif:LensMake"),
            LensModel = FindText(copiedTags, "ExifIFD:LensModel", "XMP-exifEX:LensModel"),
            FocalLengthMillimeters = FindDouble(copiedTags, "ExifIFD:FocalLength", "XMP-exif:FocalLength"),
            FocalLength35Millimeters = FindDouble(
                copiedTags,
                "ExifIFD:FocalLengthIn35mmFormat",
                "XMP-exif:FocalLengthIn35mmFormat"),
            Aperture            = FindDouble(copiedTags, "ExifIFD:FNumber", "XMP-exif:FNumber"),
            ShutterSpeedSeconds = FindPositiveDecimal(copiedTags, "ExifIFD:ExposureTime", "XMP-exif:ExposureTime"),
            Iso                 = ResolveIso(copiedTags),
            ExposureCompensation = FindDouble(
                copiedTags,
                "ExifIFD:ExposureCompensation",
                "XMP-exif:ExposureCompensation"),
            ExposureMode    = FindInteger(copiedTags, "ExifIFD:ExposureMode", "XMP-exif:ExposureMode"),
            ExposureProgram = FindInteger(copiedTags, "ExifIFD:ExposureProgram", "XMP-exif:ExposureProgram"),
            MeteringMode    = FindInteger(copiedTags, "ExifIFD:MeteringMode", "XMP-exif:MeteringMode"),
            Flash           = FindInteger(copiedTags, "ExifIFD:Flash", "XMP-exif:Flash"),
            WhiteBalance    = FindInteger(copiedTags, "ExifIFD:WhiteBalance", "XMP-exif:WhiteBalance"),
            ColorSpace      = FindInteger(copiedTags, "ExifIFD:ColorSpace", "XMP-exif:ColorSpace"),
            DateTimeOriginal = FindDateTimeOriginal(
                copiedTags,
                "ExifIFD:DateTimeOriginal",
                "XMP-exif:DateTimeOriginal"),
            OffsetTimeOriginal = FindText(
                copiedTags,
                "ExifIFD:OffsetTimeOriginal",
                "XMP-exif:OffsetTimeOriginal"),
            SubSecTimeOriginal = FindText(
                copiedTags,
                raw: true,
                "ExifIFD:SubSecTimeOriginal",
                "XMP-exif:SubSecTimeOriginal"),
            GpsLatitude       = FindInRange(copiedTags, -90d, 90d, "GPS:GPSLatitude", "XMP-exif:GPSLatitude"),
            GpsLongitude      = FindInRange(copiedTags, -180d, 180d, "GPS:GPSLongitude", "XMP-exif:GPSLongitude"),
            GpsAltitudeMeters = FindDouble(copiedTags, "GPS:GPSAltitude", "XMP-exif:GPSAltitude"),
            GpsDirectionDegrees =
                FindInRange(copiedTags, 0d, 359.999999999d, "GPS:GPSImgDirection", "XMP-exif:GPSImgDirection"),
            Orientation  = FindInteger(copiedTags, "IFD0:Orientation", "XMP-tiff:Orientation"),
            SoftwareName = FindText(copiedTags, "IFD0:Software", "XMP-tiff:Software"),
            Artist       = FindText(copiedTags, "IFD0:Artist", "XMP-exif:Artist"),
            Copyright    = FindText(copiedTags, "IFD0:Copyright", "XMP-dc:Rights"),
            RawTags      = new ReadOnlyDictionary<string, string>(rawTags),
            Warnings     = Array.AsReadOnly(copiedWarnings),
        };
    }

    private static void ValidateReturnedPath(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        string expectedSourcePath)
    {
        var sourceFile             = FindText(tags, "SourceFile");
        var fileName               = FindText(tags, "System:FileName");
        var normalizedExpectedPath = Path.GetFullPath(expectedSourcePath).Replace('\\', '/');
        if (!string.Equals(sourceFile, normalizedExpectedPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("ExifTool JSON SourceFile does not match the requested Unicode image path.");
        }

        if (!string.Equals(fileName, Path.GetFileName(expectedSourcePath), StringComparison.Ordinal))
        {
            throw new InvalidDataException("ExifTool JSON FileName does not match the requested Unicode image path.");
        }
    }

    private static int? ResolveIso(IReadOnlyList<KeyValuePair<string, JsonElement>> tags)
    {
        var directIso = FindPositiveInteger(tags, "ExifIFD:ISO", "XMP-exif:ISO");
        if (directIso is not null)
        {
            return directIso;
        }

        // EXIF SensitivityType: 1 = SOS, 2 = REI, 3 = ISO speed. Combined
        // values intentionally return null rather than choosing arbitrarily.
        return FindInteger(tags, "ExifIFD:SensitivityType", "XMP-exif:SensitivityType") switch
        {
            1 => FindPositiveInteger(tags, "ExifIFD:StandardOutputSensitivity", "XMP-exif:StandardOutputSensitivity"),
            2 => FindPositiveInteger(tags, "ExifIFD:RecommendedExposureIndex", "XMP-exif:RecommendedExposureIndex"),
            3 => FindPositiveInteger(tags, "ExifIFD:ISOSpeed", "XMP-exif:ISOSpeed"),
            _ => null,
        };
    }

    private static string? FindText(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        params string[] sources) => FindText(tags, raw: false, sources);

    private static string? FindText(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        bool raw,
        params string[] sources)
    {
        foreach (var source in sources)
        {
            foreach (var (key, value) in tags)
            {
                if (string.Equals(key, source, StringComparison.Ordinal))
                {
                    var text = raw ? ToRawText(value) : ToText(value);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        return text;
                    }
                }
            }
        }

        return null;
    }

    private static double? FindDouble(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        params string[] sources)
    {
        foreach (var source in sources)
        {
            foreach (var (key, value) in tags)
            {
                if (string.Equals(key, source, StringComparison.Ordinal)
                    && TryParseDouble(value, out var number))
                {
                    return number;
                }
            }
        }

        return null;
    }

    private static double? FindInRange(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        double minimum,
        double maximum,
        params string[] sources)
    {
        var value = FindDouble(tags, sources);
        return value is not null && value.Value >= minimum && value.Value <= maximum
            ? value
            : null;
    }

    private static decimal? FindPositiveDecimal(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        params string[] sources)
    {
        foreach (var source in sources)
        {
            foreach (var (key, value) in tags)
            {
                if (string.Equals(key, source, StringComparison.Ordinal)
                    && TryParseDecimal(value, out var number)
                    && number > 0)
                {
                    return number;
                }
            }
        }

        return null;
    }

    private static int? FindInteger(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        params string[] sources)
    {
        foreach (var source in sources)
        {
            foreach (var (key, value) in tags)
            {
                if (string.Equals(key, source, StringComparison.Ordinal)
                    && TryParseInteger(value, out var number))
                {
                    return number;
                }
            }
        }

        return null;
    }

    private static int? FindPositiveInteger(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        params string[] sources)
    {
        var value = FindInteger(tags, sources);
        return value is > 0 ? value : null;
    }

    private static DateTime? FindDateTimeOriginal(
        IReadOnlyList<KeyValuePair<string, JsonElement>> tags,
        params string[] sources)
    {
        var value = FindText(tags, sources);
        if (value is null)
        {
            return null;
        }

        var offsetFormats = new[]
        {
            "yyyy:MM:dd HH:mm:ss.FFFFFFFzzz", "yyyy:MM:dd HH:mm:sszzz", "yyyy-MM-ddTHH:mm:ss.FFFFFFFK",
            "yyyy-MM-ddTHH:mm:ssK",
        };
        if (DateTimeOffset.TryParseExact(
                value,
                offsetFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out var offsetDateTime))
        {
            return DateTime.SpecifyKind(offsetDateTime.DateTime, DateTimeKind.Unspecified);
        }

        var localFormats = new[]
        {
            "yyyy:MM:dd HH:mm:ss.FFFFFFF", "yyyy:MM:dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFFF",
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF", "yyyy-MM-ddTHH:mm:ss",
        };
        return DateTime.TryParseExact(
            value,
            localFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces,
            out var localDateTime)
            ? DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified)
            : null;
    }

    private static bool TryParseDouble(JsonElement value, out double number)
    {
        number = default;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number))
        {
            return double.IsFinite(number);
        }

        return value.ValueKind == JsonValueKind.String
               && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)
               && double.IsFinite(number);
    }

    private static bool TryParseDecimal(JsonElement value, out decimal number)
    {
        number = default;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out number))
        {
            return true;
        }

        return value.ValueKind == JsonValueKind.String
               && decimal.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
    }

    private static bool TryParseInteger(JsonElement value, out int number)
    {
        number = default;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number))
        {
            return true;
        }

        return value.ValueKind == JsonValueKind.String
               && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
    }

    private static string? ToText(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static string? ToRawText(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => bool.TrueString,
            JsonValueKind.False => bool.FalseString,
            _ => null,
        };
    }
}
