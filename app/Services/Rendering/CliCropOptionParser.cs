using System.Globalization;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// 解析与校验 CLI --crop-aspect / --crop-orientation / --crop-rect / --pad-canvas-to-crop 参数。
/// </summary>
internal static class CliCropOptionParser
{
    public const string UsageSuffix =
        "[--crop-aspect <original|16:9|4:3|3:2|5:4|1:1|2.39:1>] [--crop-orientation <auto|landscape|portrait>] [--crop-rect <x,y,w,h>] [--pad-canvas-to-crop]";

    internal sealed class Builder
    {
        private string? _aspectText;
        private string? _orientationText;
        private string? _rectText;
        private bool    _padCanvas;

        public bool TryConsumeFlag(string option)
        {
            if (option != "--pad-canvas-to-crop")
            {
                return false;
            }

            if (_padCanvas)
            {
                throw new ArgumentException("Option '--pad-canvas-to-crop' may only be specified once.");
            }

            _padCanvas = true;
            return true;
        }

        public bool TryConsumeValueOption(string option, string value)
        {
            switch (option)
            {
                case "--crop-aspect":
                    SetOnce(ref _aspectText, option, value);
                    return true;
                case "--crop-orientation":
                    SetOnce(ref _orientationText, option, value);
                    return true;
                case "--crop-rect":
                    SetOnce(ref _rectText, option, value);
                    return true;
                default:
                    return false;
            }
        }

        public CliCropOptions? Build()
        {
            if (_aspectText is null && _orientationText is null && _rectText is null && !_padCanvas)
            {
                return null;
            }

            if (_rectText is not null && (_aspectText is not null || _orientationText is not null))
            {
                throw new ArgumentException(
                    "Option '--crop-rect' cannot be combined with '--crop-aspect' or '--crop-orientation'.");
            }

            CropAspectPreset?   preset      = _aspectText is null ? null : ParseAspectPreset(_aspectText);
            CropOrientationMode orientation = _orientationText is null
                ? CropOrientationMode.Auto
                : ParseOrientation(_orientationText);
            NormalizedCropRect? explicitRect = _rectText is null ? null : ParseRect(_rectText);

            return new CliCropOptions(preset, orientation, explicitRect, _padCanvas);
        }

        private static void SetOnce(ref string? destination, string option, string value)
        {
            if (destination is not null)
            {
                throw new ArgumentException($"Option '{option}' may only be specified once.");
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException($"Option '{option}' cannot be empty.");
            }

            destination = value;
        }
    }

    public static CropAspectPreset ParseAspectPreset(string text)
    {
        return text.Trim().ToLowerInvariant() switch
        {
            "original" => CropAspectPreset.Original,
            "16:9" => CropAspectPreset.Ratio16x9,
            "4:3" => CropAspectPreset.Ratio4x3,
            "3:2" => CropAspectPreset.Ratio3x2,
            "5:4" => CropAspectPreset.Ratio5x4,
            "1:1" => CropAspectPreset.Ratio1x1,
            "2.39:1" => CropAspectPreset.Ratio239x100,
            _ => throw new ArgumentException(
                $"Unsupported --crop-aspect value '{text}'. Expected one of: original, 16:9, 4:3, 3:2, 5:4, 1:1, 2.39:1."),
        };
    }

    public static CropOrientationMode ParseOrientation(string text)
    {
        return text.Trim().ToLowerInvariant() switch
        {
            "auto" => CropOrientationMode.Auto,
            "landscape" => CropOrientationMode.Landscape,
            "portrait" => CropOrientationMode.Portrait,
            _ => throw new ArgumentException(
                $"Unsupported --crop-orientation value '{text}'. Expected one of: auto, landscape, portrait."),
        };
    }

    public static NormalizedCropRect ParseRect(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4)
        {
            throw new ArgumentException(
                $"Invalid --crop-rect value '{text}'. Expected four comma-separated normalized numbers: x,y,w,h.");
        }

        var values = new double[4];
        for (var i = 0; i < 4; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                || !double.IsFinite(values[i]))
            {
                throw new ArgumentException(
                    $"Invalid number '{parts[i]}' in --crop-rect '{text}'.");
            }
        }

        return new NormalizedCropRect(values[0], values[1], values[2], values[3]);
    }
}
