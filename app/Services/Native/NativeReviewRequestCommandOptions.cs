using System.Globalization;
using Parergon.App.Models.Native;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Services.Native;

/// <summary>
/// Parses the no-window command used to prepare a physical Native review request.
/// </summary>
internal static class NativeReviewRequestCommandOptions
{
    public const string Usage =
        "Usage: Parergon native-review-request --input <input.jpg|input.png> --template <template.json> --output <new-output.jpg|new-output.png> --request <new-request.json> [--ppi <positive-number>] "
        + CliCropOptionParser.UsageSuffix;

    public static bool IsCommand(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return arguments.Count > 0
               && string.Equals(arguments[0], "native-review-request", StringComparison.OrdinalIgnoreCase);
    }

    public static NativeReviewRequestCommand Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!IsCommand(arguments))
        {
            throw new ArgumentException(
                "The native review request command must begin with 'native-review-request'.",
                nameof(arguments));
        }

        string? inputPath    = null;
        string? templatePath = null;
        string? outputPath   = null;
        string? requestPath  = null;
        string? ppiText      = null;
        var     cropBuilder  = new CliCropOptionParser.Builder();
        for (var index = 1; index < arguments.Count; index++)
        {
            var option = arguments[index];
            if (cropBuilder.TryConsumeFlag(option))
            {
                continue;
            }

            if (index == arguments.Count - 1 || arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Option '{option}' requires a value.", nameof(arguments));
            }

            var value = arguments[++index];
            if (cropBuilder.TryConsumeValueOption(option, value))
            {
                continue;
            }

            switch (option)
            {
                case "--input":
                    SetValue(ref inputPath, option, value);
                    break;
                case "--template":
                    SetValue(ref templatePath, option, value);
                    break;
                case "--output":
                    SetValue(ref outputPath, option, value);
                    break;
                case "--request":
                    SetValue(ref requestPath, option, value);
                    break;
                case "--ppi":
                    SetValue(ref ppiText, option, value);
                    break;
                default:
                    throw new ArgumentException($"Unknown native review request option '{option}'.", nameof(arguments));
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath)
            || string.IsNullOrWhiteSpace(templatePath)
            || string.IsNullOrWhiteSpace(outputPath)
            || string.IsNullOrWhiteSpace(requestPath))
        {
            throw new ArgumentException(
                "The native review request command requires --input, --template, --output, and --request.",
                nameof(arguments));
        }

        double? ppi = null;
        if (ppiText is not null)
        {
            if (!double.TryParse(ppiText, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || !double.IsFinite(value) || value <= 0)
            {
                throw new ArgumentException("Output PPI must be positive and finite.", nameof(arguments));
            }

            ppi = value;
        }

        return new NativeReviewRequestCommand(inputPath, templatePath, outputPath, requestPath)
        {
            OutputPpi = ppi,
            Crop = cropBuilder.Build(),
        };
    }

    private static void SetValue(ref string? destination, string option, string value)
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
