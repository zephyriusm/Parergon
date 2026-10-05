namespace Watermark.App.Services.Templates;

public sealed record TemplatePreviewGenerationCommand(
    string SourcePath,
    string TemplatesDirectory,
    string OutputDirectory);

internal static class TemplatePreviewGenerationCommandOptions {
    public const string Usage = "Usage: Watermark.App generate-template-previews --source <photo.png|photo.jpg> --templates <templates-directory> --output <preview-directory>";

    public static bool IsCommand(IReadOnlyList<string> arguments) {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments.Count > 0
            && string.Equals(arguments[0], "generate-template-previews", StringComparison.OrdinalIgnoreCase);
    }

    public static TemplatePreviewGenerationCommand Parse(IReadOnlyList<string> arguments) {
        if (!IsCommand(arguments)) {
            throw new ArgumentException("The command must begin with 'generate-template-previews'.", nameof(arguments));
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 1; index < arguments.Count; index++) {
            var option = arguments[index];
            if (option is not ("--source" or "--templates" or "--output")) {
                throw new ArgumentException($"Unknown template preview option '{option}'.", nameof(arguments));
            }
            if (++index >= arguments.Count || string.IsNullOrWhiteSpace(arguments[index])
                || arguments[index].StartsWith("--", StringComparison.Ordinal)) {
                throw new ArgumentException($"Option '{option}' requires a value.", nameof(arguments));
            }
            if (!values.TryAdd(option, arguments[index])) {
                throw new ArgumentException($"Option '{option}' may only be specified once.", nameof(arguments));
            }
        }

        if (values.Count != 3) {
            throw new ArgumentException("The command requires --source, --templates, and --output.", nameof(arguments));
        }
        return new TemplatePreviewGenerationCommand(values["--source"], values["--templates"], values["--output"]);
    }
}
