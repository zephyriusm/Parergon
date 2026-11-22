using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Resolves a concise color-profile label without exposing backend tag names
/// or generic ICC header values such as "RGB" to the Inspector.
/// </summary>
public sealed class ImageColorProfileResolver
{
    private static readonly string[] ProfileDescriptionKeys =
    [
        "ICC_Profile:ProfileDescription",
        "ICC_Profile:ProfileDescriptionML",
        "ICC Profile.Profile Description",
    ];

    private static readonly string[] ProfileColorSpaceKeys =
    [
        "ICC-header:ColorSpaceData",
        "ICC_Profile:ColorSpaceData",
        "ICC Profile.Profile Color Space",
        "ICC Profile.Color Space",
    ];

    private static readonly string[] ExifColorSpaceKeys =
    [
        "ExifIFD:ColorSpace",
        "XMP-exif:ColorSpace",
        "Exif SubIFD.Color Space",
    ];

    private static readonly string[] InteroperabilityIndexKeys =
    [
        "InteropIFD:InteropIndex",
        "ExifIFD:InteropIndex",
        "Exif Interop.Interoperability Index",
    ];

    private static readonly string[] SrgbRenderingKeys =
    [
        "PNG:sRGBRendering",
        "PNG-sRGB.Rendering Intent",
    ];

    public string? Resolve(EmbeddedIccProfile? profile, ImageMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        if (profile is not null)
        {
            var description = FirstNonBlank(
                profile.Description,
                FindRawValue(metadata.RawTags, ProfileDescriptionKeys));
            var colorSpace = FirstNonBlank(
                profile.ColorSpace,
                FindRawValue(metadata.RawTags, ProfileColorSpaceKeys));
            var canonicalName = ResolveCanonicalName(description)
                                ?? ResolveCanonicalName(colorSpace);
            if (canonicalName is not null)
            {
                return canonicalName;
            }

            if (description is not null)
            {
                return description;
            }
        }

        if (metadata.ColorSpace == 1)
        {
            return "sRGB";
        }

        if (metadata.ColorSpace == 2)
        {
            return "Adobe RGB";
        }

        var exifColorSpace    = FindRawValue(metadata.RawTags, ExifColorSpaceKeys);
        var exifCanonicalName = ResolveCanonicalName(exifColorSpace);
        if (exifCanonicalName is not null)
        {
            return exifCanonicalName;
        }

        if (string.Equals(exifColorSpace, "1", StringComparison.Ordinal))
        {
            return "sRGB";
        }

        if (string.Equals(exifColorSpace, "2", StringComparison.Ordinal))
        {
            return "Adobe RGB";
        }

        var interoperabilityIndex = FindRawValue(metadata.RawTags, InteroperabilityIndexKeys);
        if (string.Equals(interoperabilityIndex, "R98", StringComparison.OrdinalIgnoreCase))
        {
            return "sRGB";
        }

        if (string.Equals(interoperabilityIndex, "R03", StringComparison.OrdinalIgnoreCase))
        {
            return "Adobe RGB";
        }

        if (FindRawValue(metadata.RawTags, SrgbRenderingKeys) is not null)
        {
            return "sRGB";
        }

        return null;
    }

    private static string? ResolveCanonicalName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = new string(value
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());
        if (normalized.Contains("displayp3", StringComparison.Ordinal)
            || normalized.Contains("p3d65", StringComparison.Ordinal))
        {
            return "Display P3";
        }

        if (normalized.Contains("adobergb", StringComparison.Ordinal))
        {
            return "Adobe RGB";
        }

        if (normalized.Contains("prophotorgb", StringComparison.Ordinal)
            || normalized.Contains("rommrgb", StringComparison.Ordinal))
        {
            return "ProPhoto RGB";
        }

        if (normalized.Contains("rec2020", StringComparison.Ordinal)
            || normalized.Contains("bt2020", StringComparison.Ordinal))
        {
            return "Rec.2020";
        }

        if (normalized.Contains("srgb", StringComparison.Ordinal)
            || normalized.Contains("iec6196621", StringComparison.Ordinal))
        {
            return "sRGB";
        }

        return null;
    }

    private static string? FindRawValue(
        IReadOnlyDictionary<string, string> rawTags,
        IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            if (rawTags.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static string? FirstNonBlank(params string?[] values)
    {
        return values.FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value))?.Trim();
    }
}
