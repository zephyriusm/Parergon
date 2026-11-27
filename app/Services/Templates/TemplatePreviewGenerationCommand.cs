namespace Parergon.App.Services.Templates;

public sealed record TemplatePreviewGenerationCommand(
    string SamplesPath,
    string TemplatesDirectory,
    bool Force = false);

internal static class TemplatePreviewGenerationCommandOptions
{
    public const string Usage =
        "Usage: Parergon generate-template-previews --samples <samples.json> --templates <templates-directory> [--force]";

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

            if (option is not ("--samples" or "--templates"))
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

        if (!values.ContainsKey("--samples") || !values.ContainsKey("--templates"))
        {
            throw new ArgumentException("The command requires --samples and --templates.", nameof(arguments));
        }

        return new TemplatePreviewGenerationCommand(values["--samples"], values["--templates"], force);
    }
}
