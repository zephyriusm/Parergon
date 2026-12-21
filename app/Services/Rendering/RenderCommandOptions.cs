using System.Globalization;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Parses the no-window v8 template rendering command.
/// </summary>
internal static class RenderCommandOptions
{
    public const string Usage =
        "Usage: Parergon render --input <input.jpg|input.png> --template <v8-template.json> --output <output.jpg> [--ppi <positive-number>] "
        + CliCropOptionParser.UsageSuffix;

    public static bool IsRenderCommand(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return arguments.Count > 0
               && string.Equals(arguments[0], "render", StringComparison.OrdinalIgnoreCase);
    }

    public static MinimalRenderRequest Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (!IsRenderCommand(arguments))
        {
            throw new ArgumentException("The render command must begin with 'render'.", nameof(arguments));
        }

        string? inputPath    = null;
        string? templatePath = null;
        string? outputPath   = null;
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
                case "--ppi":
                    SetValue(ref ppiText, option, value);
                    break;
                default:
                    throw new ArgumentException($"Unknown render option '{option}'.", nameof(arguments));
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath)
            || string.IsNullOrWhiteSpace(templatePath)
            || string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException(
                "The render command requires --input, --template, and --output.",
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

        return new MinimalRenderRequest(inputPath, templatePath, outputPath)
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
