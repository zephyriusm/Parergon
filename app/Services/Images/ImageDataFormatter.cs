using System.Globalization;
using System.Text;
using Parergon.App.Models.Images;
using Parergon.App.Services.Localization;

namespace Parergon.App.Services.Images;

/// <summary>
/// Builds the fixed seven-row Image Data presentation, sharing numeric shooting
/// parameter rules with watermark content while keeping its own labels.
/// </summary>
public sealed class ImageDataFormatter
{
    private const string MissingValue        = "—";
    private const int    ClipboardLabelWidth = 13;

    private readonly ImageColorProfileResolver _colorProfileResolver;
    private readonly ILocalizationService      _localizationService;

    public ImageDataFormatter(
        ImageColorProfileResolver colorProfileResolver,
        ILocalizationService? localizationService = null)
    {
        _colorProfileResolver = colorProfileResolver
                                ?? throw new ArgumentNullException(nameof(colorProfileResolver));
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public ImageDataPresentation Format(string fileName, LoadedImage image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(image);

        var metadata = image.Metadata;
        var shooting = FormatShooting(metadata);
        ImageDataField[] fields =
        [
            new(_localizationService.Get("ImageData_LabelFile", "File"), fileName) { IsReadOnly = true },
            new(_localizationService.Get("ImageData_LabelImage", "Image"), FormatImage(image)) { IsReadOnly = true },
            new(_localizationService.Get("ImageData_LabelLens", "Lens"), FormatLens(metadata)),
            new(_localizationService.Get("ImageData_LabelCamera", "Camera"), FormatCameraDisplay(metadata)),
            new(
                _localizationService.Get("ImageData_LabelShooting", "Shooting"),
                shooting.Value,
                shooting.PrimaryValue,
                shooting.SecondaryValue),
            new(_localizationService.Get("ImageData_LabelCaptured", "Captured"), FormatCaptured(metadata))
            {
                WrapValue = true,
            },
            new(_localizationService.Get("ImageData_LabelArtist", "Author"), FormatArtist(metadata)),
            new(_localizationService.Get("ImageData_LabelGps", "GPS"), FormatGps(metadata))
            {
                WrapValue = true,
            },
            new(
                _localizationService.Get("ImageData_LabelIccProfile", "ICC Profile"),
                _colorProfileResolver.Resolve(image.IccProfile, metadata) ?? MissingValue)
            {
                IsReadOnly = true,
            },
        ];

        return new ImageDataPresentation(
            fileName,
            fields,
            FormatClipboardText(fields));
    }

    private static string FormatImage(LoadedImage image)
    {
        var format = image.Format switch
        {
            ImageFileFormat.Jpeg => "JPEG",
            ImageFileFormat.Png => "PNG",
            _ => image.Format.ToString().ToUpperInvariant(),
        };
        return $"{image.PixelSize.Width} × {image.PixelSize.Height} · {format}";
    }

    private static string FormatLens(ImageMetadata metadata)
    {
        var model   = NormalizeText(metadata.LensModel);
        var rawMake = NormalizeText(metadata.LensMake);
        if (rawMake is null)
        {
            return model ?? MissingValue;
        }

        if (model is null)
        {
            return rawMake;
        }

        if (StartsWithWord(model, rawMake))
        {
            return model;
        }

        var formattedMake = CameraMakeFormatter.Format(rawMake);
        if (formattedMake is not null && StartsWithWord(model, formattedMake))
        {
            return model;
        }

        return $"{rawMake} {model}";
    }

    public static string FormatCameraDisplay(ImageMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var model   = NormalizeText(metadata.CameraModel);
        var rawMake = NormalizeText(metadata.CameraMake);
        if (rawMake is null)
        {
            return model ?? MissingValue;
        }

        var make = CameraMakeFormatter.Format(rawMake) ?? rawMake;
        if (model is null)
        {
            return make;
        }

        if (StartsWithWord(model, rawMake))
        {
            return make + model[rawMake.Length..];
        }

        if (StartsWithWord(model, make))
        {
            return make + model[make.Length..];
        }

        return $"{make} {model}";
    }

    private ShootingPresentation FormatShooting(ImageMetadata metadata)
    {
        var focalLength = ShootingParameterValueFormatter.FormatFocalLength(metadata.FocalLengthMillimeters)
            is { } focalNumber
            ? $"{focalNumber}mm"
            : null;
        var focal35mm = ShootingParameterValueFormatter.FormatFocalLength(metadata.FocalLength35Millimeters)
            is { } focal35Number
            ? focal35Number
            : null;
        var focalDisplay = (focalLength, focal35mm) switch
        {
            ({ } raw, { } eq35) => $"{raw} (" + string.Format(
                _localizationService.Culture,
                _localizationService.Get("ImageData_Focal35mmInlineFormat", "35mm eq. {0}mm"),
                eq35) + ")",
            ({ } raw, null) => raw,
            (null, { } eq35) => string.Format(
                _localizationService.Culture,
                _localizationService.Get("ImageData_Focal35mmOnlyFormat", "35mm eq. {0}mm"),
                eq35),
            _ => null,
        };
        var aperture = ShootingParameterValueFormatter.FormatAperture(metadata.Aperture)
            is { } apertureNumber
            ? $"f/{apertureNumber}"
            : null;
        var shutterSpeed = ShootingParameterValueFormatter.FormatShutterSpeed(metadata.ShutterSpeedSeconds)
            is { } shutterNumber
            ? $"{shutterNumber}s"
            : null;
        var iso = ShootingParameterValueFormatter.FormatIso(metadata.Iso)
            is { } isoNumber
            ? $"ISO {isoNumber}"
            : null;
        var value = JoinAvailable(focalDisplay, aperture, shutterSpeed, iso);
        if (value is null)
        {
            return new ShootingPresentation(MissingValue, MissingValue, null);
        }

        return new ShootingPresentation(
            value,
            JoinAvailable(focalDisplay, aperture) ?? MissingValue,
            JoinAvailable(shutterSpeed, iso) ?? MissingValue);
    }

    private static string FormatArtist(ImageMetadata metadata) =>
        NormalizeText(metadata.Artist) ?? MissingValue;

    private static string FormatGps(ImageMetadata metadata) =>
        metadata.GpsLatitude is { } latitude && double.IsFinite(latitude)
        && metadata.GpsLongitude is { } longitude && double.IsFinite(longitude)
            ? GpsCoordinatesFormatting.Format(latitude, longitude)
            : MissingValue;

    private static string FormatCaptured(ImageMetadata metadata)
    {
        return metadata.DateTimeOriginal?.ToString(
            "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture) ?? MissingValue;
    }

    private static string FormatClipboardText(IReadOnlyList<ImageDataField> fields)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            if (index == 0)
            {
                builder.Append(field.Label);
                builder.Append("    ");
            }
            else
            {
                builder.Append(field.Label.PadRight(ClipboardLabelWidth));
            }

            builder.Append(field.Value);
            if (index < fields.Count - 1)
            {
                builder.AppendLine();
            }
        }

        return builder.ToString();
    }

    private static bool StartsWithWord(string value, string prefix)
    {
        return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
               && (value.Length == prefix.Length || char.IsWhiteSpace(value[prefix.Length]));
    }

    private static string? JoinAvailable(params string?[] values)
    {
        var availableValues = values.Where(static value => value is not null);
        return string.Join(" · ", availableValues!) is { Length: > 0 } result
            ? result
            : null;
    }

    private static string? NormalizeText(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private sealed record ShootingPresentation(
        string Value,
        string PrimaryValue,
        string? SecondaryValue);
}
