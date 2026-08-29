using System.Globalization;
using System.Text;
using Watermark.App.Models.Images;
using Watermark.App.Services.Localization;

namespace Watermark.App.Services.Images;

/// <summary>
/// Builds the fixed six-row Image Data presentation independently from the
/// template-facing metadata formatting rules used by watermark content.
/// </summary>
public sealed class ImageDataFormatter {
    private const string MissingValue = "—";
    private const int ClipboardLabelWidth = 13;

    private static readonly IReadOnlyDictionary<string, string> CameraMakeNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            ["APPLE"] = "Apple",
            ["CANON"] = "Canon",
            ["CANON INC."] = "Canon",
            ["DJI"] = "DJI",
            ["FUJIFILM"] = "Fujifilm",
            ["GOOGLE"] = "Google",
            ["HASSELBLAD"] = "Hasselblad",
            ["LEICA"] = "Leica",
            ["LEICA CAMERA AG"] = "Leica",
            ["NIKON"] = "Nikon",
            ["NIKON CORPORATION"] = "Nikon",
            ["OLYMPUS"] = "Olympus",
            ["OLYMPUS IMAGING CORP."] = "Olympus",
            ["OM DIGITAL SOLUTIONS"] = "OM System",
            ["PANASONIC"] = "Panasonic",
            ["PENTAX"] = "Pentax",
            ["RICOH"] = "Ricoh",
            ["RICOH IMAGING COMPANY, LTD."] = "Ricoh",
            ["SAMSUNG"] = "Samsung",
            ["SONY"] = "Sony",
        };

    private readonly ImageColorProfileResolver _colorProfileResolver;
    private readonly ILocalizationService _localizationService;

    public ImageDataFormatter(
        ImageColorProfileResolver colorProfileResolver,
        ILocalizationService? localizationService = null) {
        _colorProfileResolver = colorProfileResolver
            ?? throw new ArgumentNullException(nameof(colorProfileResolver));
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public ImageDataPresentation Format(string fileName, LoadedImage image) {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(image);

        var metadata = image.Metadata;
        var shooting = FormatShooting(metadata);
        ImageDataField[] fields = [
            new(_localizationService.Get("ImageData_LabelImage", "Image"), FormatImage(image)),
            new(_localizationService.Get("ImageData_LabelLens", "Lens"), FormatLens(metadata)),
            new(_localizationService.Get("ImageData_LabelCamera", "Camera"), FormatCamera(metadata)),
            new(
                _localizationService.Get("ImageData_LabelShooting", "Shooting"),
                shooting.Value,
                shooting.PrimaryValue,
                shooting.SecondaryValue),
            new(_localizationService.Get("ImageData_LabelCaptured", "Captured"), FormatCaptured(metadata)),
            new(
                _localizationService.Get("ImageData_LabelIccProfile", "ICC Profile"),
                _colorProfileResolver.Resolve(image.IccProfile, metadata) ?? MissingValue),
        ];

        return new ImageDataPresentation(
            fileName,
            fields,
            FormatClipboardText(fileName, fields));
    }

    private static string FormatImage(LoadedImage image) {
        var format = image.Format switch {
            ImageFileFormat.Jpeg => "JPEG",
            ImageFileFormat.Png => "PNG",
            _ => image.Format.ToString().ToUpperInvariant(),
        };
        return $"{image.PixelSize.Width} × {image.PixelSize.Height} · {format}";
    }

    private static string FormatLens(ImageMetadata metadata) {
        return FirstNonBlank(metadata.LensModel, metadata.LensMake) ?? MissingValue;
    }

    private static string FormatCamera(ImageMetadata metadata) {
        var model = NormalizeText(metadata.CameraModel);
        var rawMake = NormalizeText(metadata.CameraMake);
        if (rawMake is null) {
            return model ?? MissingValue;
        }

        var make = CameraMakeNames.TryGetValue(rawMake, out var friendlyMake)
            ? friendlyMake
            : rawMake;
        if (model is null) {
            return make;
        }

        if (StartsWithWord(model, rawMake)) {
            return make + model[rawMake.Length..];
        }

        if (StartsWithWord(model, make)) {
            return make + model[make.Length..];
        }

        return $"{make} {model}";
    }

    private static ShootingPresentation FormatShooting(ImageMetadata metadata) {
        var focalLength = FormatPositiveDouble(metadata.FocalLengthMillimeters, "mm");
        var aperture = FormatAperture(metadata.Aperture);
        var shutterSpeed = FormatShutterSpeed(metadata.ShutterSpeedSeconds);
        var iso = metadata.Iso is > 0 ? $"ISO {metadata.Iso.Value}" : null;
        var value = JoinAvailable(focalLength, aperture, shutterSpeed, iso);
        if (value is null) {
            return new ShootingPresentation(MissingValue, MissingValue, null);
        }

        return new ShootingPresentation(
            value,
            JoinAvailable(focalLength, aperture) ?? MissingValue,
            JoinAvailable(shutterSpeed, iso) ?? MissingValue);
    }

    private static string FormatCaptured(ImageMetadata metadata) {
        return metadata.DateTimeOriginal?.ToString(
            "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture) ?? MissingValue;
    }

    private static string? FormatAperture(double? value) {
        return value is > 0 && double.IsFinite(value.Value)
            ? $"f/{value.Value.ToString("0.####", CultureInfo.InvariantCulture)}"
            : null;
    }

    private static string? FormatPositiveDouble(double? value, string suffix) {
        return value is > 0 && double.IsFinite(value.Value)
            ? value.Value.ToString("0.####", CultureInfo.InvariantCulture) + suffix
            : null;
    }

    private static string? FormatShutterSpeed(decimal? seconds) {
        if (seconds is not > 0) {
            return null;
        }

        var value = seconds.Value;
        if (value >= 1m) {
            return $"{value.ToString("0.####", CultureInfo.InvariantCulture)}s";
        }

        var reciprocal = 1m / value;
        var roundedReciprocal = decimal.Round(reciprocal, 0, MidpointRounding.AwayFromZero);
        if (roundedReciprocal > 0
            && decimal.Abs(reciprocal - roundedReciprocal) / reciprocal <= 0.005m) {
            return $"1/{roundedReciprocal.ToString(CultureInfo.InvariantCulture)}s";
        }

        return $"{value.ToString("0.####", CultureInfo.InvariantCulture)}s";
    }

    private string FormatClipboardText(
        string fileName,
        IReadOnlyList<ImageDataField> fields) {
        var builder = new StringBuilder();
        builder.Append(_localizationService.Get("ImageData_ClipboardHeader", "Image Data"));
        builder.Append("    ");
        builder.Append(fileName);
        builder.AppendLine();
        builder.AppendLine();
        foreach (var field in fields) {
            builder.Append(field.Label.PadRight(ClipboardLabelWidth));
            builder.Append(field.Value);
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd('\r', '\n');
    }

    private static bool StartsWithWord(string value, string prefix) {
        return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && (value.Length == prefix.Length || char.IsWhiteSpace(value[prefix.Length]));
    }

    private static string? FirstNonBlank(params string?[] values) {
        return values.Select(NormalizeText).FirstOrDefault(static value => value is not null);
    }

    private static string? JoinAvailable(params string?[] values) {
        var availableValues = values.Where(static value => value is not null);
        return string.Join(" · ", availableValues!) is { Length: > 0 } result
            ? result
            : null;
    }

    private static string? NormalizeText(string? value) {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private sealed record ShootingPresentation(
        string Value,
        string PrimaryValue,
        string? SecondaryValue);
}
