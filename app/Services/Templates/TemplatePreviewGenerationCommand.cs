namespace Parergon.App.Services.Templates;

public sealed record TemplatePreviewGenerationCommand(
    string? SourcePath,
    string TemplatesDirectory,
    string OutputDirectory,
    string? SourceManifestPath = null,
    string? SourceMapPath = null,
    string? ExifToolPath = null,
    bool Force = false);

internal static class TemplatePreviewGenerationCommandOptions
{
    public const string Usage =
        "Usage: Parergon generate-template-previews --source-map <library-previews.json> --templates <templates-directory> --output <preview-directory> [--source <photo.png|photo.jpg>] [--source-manifest <source.json>] [--exiftool <exiftool.exe>] [--force]";

    public static bool IsCommand(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments.Count > 0
               && string.Equals(arguments[0], "generate-template-previews", StringComparison.OrdinalIgnoreCase);
    }

    public static TemplatePreviewGenerationCommand Parse(IReadOnlyList<string> arguments)
    {
        if (!IsCommand(arguments))
        {
            throw new ArgumentException("The command must begin with 'generate-template-previews'.", nameof(arguments));
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var force  = false;
        for (var index = 1; index < arguments.Count; index++)
        {
            var option = arguments[index];
            if (option == "--force")
            {
                if (force)
                {
                    throw new ArgumentException("Option '--force' may only be specified once.", nameof(arguments));
                }

                force = true;
                continue;
            }

            if (option is not ("--source" or "--templates" or "--output" or "--source-manifest" or "--source-map"
                or "--exiftool"))
            {
                throw new ArgumentException($"Unknown template preview option '{option}'.", nameof(arguments));
            }

            if (++index >= arguments.Count || string.IsNullOrWhiteSpace(arguments[index])
                                           || arguments[index].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Option '{option}' requires a value.", nameof(arguments));
            }

            if (!values.TryAdd(option, arguments[index]))
            {
                throw new ArgumentException($"Option '{option}' may only be specified once.", nameof(arguments));
            }
        }

        if ((!values.ContainsKey("--source") && !values.ContainsKey("--source-map"))
            || !values.ContainsKey("--templates") || !values.ContainsKey("--output"))
        {
            throw new ArgumentException(
                "The command requires --templates, --output, and either --source-map or --source.", nameof(arguments));
        }

        if (values.ContainsKey("--source-manifest") && !values.ContainsKey("--source"))
        {
            throw new ArgumentException(
                "--source-manifest requires --source; mapped images declare their own optional manifest.",
                nameof(arguments));
        }

        return new TemplatePreviewGenerationCommand(values.GetValueOrDefault("--source"), values["--templates"],
            values["--output"],
            values.GetValueOrDefault("--source-manifest"), values.GetValueOrDefault("--source-map"),
            values.GetValueOrDefault("--exiftool"), force);
    }
}
