using Watermark.App.Models.Rendering;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Parses the small command surface exposed by the desktop application's first render pipeline.
/// </summary>
internal static class RenderCommandOptions {
    public const string Usage = "Usage: Watermark.App render --input <input.jpg|input.png> --template <template.json> --output <output.jpg>";

    public static bool IsRenderCommand(IReadOnlyList<string> arguments) {
        ArgumentNullException.ThrowIfNull(arguments);

        return arguments.Count > 0
            && string.Equals(arguments[0], "render", StringComparison.OrdinalIgnoreCase);
    }

    public static MinimalRenderRequest Parse(IReadOnlyList<string> arguments) {
        ArgumentNullException.ThrowIfNull(arguments);

        if (!IsRenderCommand(arguments)) {
            throw new ArgumentException("The render command must begin with 'render'.", nameof(arguments));
        }

        string? inputPath = null;
        string? templatePath = null;
        string? outputPath = null;

        for (var index = 1; index < arguments.Count; index++) {
            var option = arguments[index];
            if (index == arguments.Count - 1 || arguments[index + 1].StartsWith("--", StringComparison.Ordinal)) {
                throw new ArgumentException($"Option '{option}' requires a value.", nameof(arguments));
            }

            var value = arguments[++index];
            switch (option) {
                case "--input":
                    SetValue(ref inputPath, option, value);
                    break;
                case "--template":
                    SetValue(ref templatePath, option, value);
                    break;
                case "--output":
                    SetValue(ref outputPath, option, value);
                    break;
                default:
                    throw new ArgumentException($"Unknown render option '{option}'.", nameof(arguments));
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath)
            || string.IsNullOrWhiteSpace(templatePath)
            || string.IsNullOrWhiteSpace(outputPath)) {
            throw new ArgumentException(
                "The render command requires --input, --template, and --output.",
                nameof(arguments));
        }

        return new MinimalRenderRequest(inputPath, templatePath, outputPath);
    }

    private static void SetValue(ref string? destination, string option, string value) {
        if (destination is not null) {
            throw new ArgumentException($"Option '{option}' may only be specified once.");
        }

        if (string.IsNullOrWhiteSpace(value)) {
            throw new ArgumentException($"Option '{option}' cannot be empty.");
        }

        destination = value;
    }
}
