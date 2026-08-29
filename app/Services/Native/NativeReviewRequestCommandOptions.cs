using Watermark.App.Models.Native;

namespace Watermark.App.Services.Native;

/// <summary>
/// Parses the small no-GUI command surface used to prepare a real ExifTool
/// metadata request for the Native Phase 8.6.6 visual-review executable.
/// </summary>
internal static class NativeReviewRequestCommandOptions
{
    public const string Usage = "Usage: Watermark.App native-review-request --input <input.jpg|input.png> --template <template.json> --output <new-output.jpg|new-output.png> --request <new-request.json>";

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

        string? inputPath = null;
        string? templatePath = null;
        string? outputPath = null;
        string? requestPath = null;
        for (var index = 1; index < arguments.Count; index++)
        {
            var option = arguments[index];
            if (index == arguments.Count - 1 || arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Option '{option}' requires a value.", nameof(arguments));
            }

            var value = arguments[++index];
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

        return new NativeReviewRequestCommand(inputPath, templatePath, outputPath, requestPath);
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
