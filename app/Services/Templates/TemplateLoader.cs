using System.Text.Json;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Services.Templates.Capabilities;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Loads a template file into a validated domain model.
/// </summary>
public sealed class TemplateLoader {
    private readonly TemplateJsonSerializer _serializer;
    private readonly WatermarkTemplateValidator _validator;
    private readonly CapabilityLoader _capabilityLoader;
    private readonly CapabilityResolver _capabilityResolver;

    public TemplateLoader(
        TemplateJsonSerializer serializer,
        WatermarkTemplateValidator validator)
        : this(
            serializer,
            validator,
            new CapabilityLoader(),
            new CapabilityResolver()) {
    }

    public TemplateLoader(
        TemplateJsonSerializer serializer,
        WatermarkTemplateValidator validator,
        CapabilityLoader capabilityLoader,
        CapabilityResolver capabilityResolver) {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _capabilityLoader = capabilityLoader ?? throw new ArgumentNullException(nameof(capabilityLoader));
        _capabilityResolver = capabilityResolver ?? throw new ArgumentNullException(nameof(capabilityResolver));
    }

    public WatermarkTemplate Load(string templatePath) {
        return LoadWithCapabilities(templatePath).Template;
    }

    public TemplateLoadResult LoadWithCapabilities(string templatePath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(templatePath);

        var fullTemplatePath = Path.GetFullPath(templatePath);
        var json = ReadTemplateFile(fullTemplatePath);
        var template = Deserialize(fullTemplatePath, json);
        Validate(fullTemplatePath, template);

        var templateDirectory = Path.GetDirectoryName(fullTemplatePath)
            ?? throw new InvalidOperationException(
                $"Template file '{fullTemplatePath}' has no containing directory.");
        var capabilityResult = _capabilityLoader.Load(templateDirectory);
        if (capabilityResult.Status == CapabilityLoadStatus.FileMissing) {
            return new TemplateLoadResult(
                fullTemplatePath,
                template,
                ResolvedCapabilitySet.Empty);
        }

        if (!capabilityResult.IsSuccess) {
            throw new TemplateLoadException(
                fullTemplatePath,
                FormatCapabilityLoadFailure(template, capabilityResult));
        }

        try {
            var capabilities = _capabilityResolver.Resolve(template, capabilityResult.Definitions);
            return new TemplateLoadResult(fullTemplatePath, template, capabilities);
        }
        catch (CapabilityResolutionException exception) {
            throw new TemplateLoadException(
                fullTemplatePath,
                FormatCapabilityResolutionFailure(
                    template,
                    capabilityResult.CapabilityPath,
                    exception));
        }
    }

    private static string ReadTemplateFile(string templatePath) {
        try {
            return File.ReadAllText(templatePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            throw new TemplateLoadException(
                templatePath,
                $"Unable to read template file '{templatePath}'.",
                exception);
        }
    }

    private WatermarkTemplate Deserialize(string templatePath, string json) {
        try {
            return _serializer.Deserialize(json);
        }
        catch (TemplateSchemaVersionMismatchException exception) {
            throw new TemplateLoadException(
                templatePath,
                $"Template file '{templatePath}' has a schema/version mismatch: {exception.Message}",
                exception);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException) {
            throw new TemplateLoadException(
                templatePath,
                $"Template file '{templatePath}' contains invalid JSON.",
                exception);
        }
    }

    private void Validate(string templatePath, WatermarkTemplate template) {
        var errors = _validator.Validate(template);
        if (errors.Count == 0) {
            return;
        }

        var errorSummary = string.Join(
            Environment.NewLine,
            errors.Select(error => $"  {error.Path}: {error.Message}"));

        throw new TemplateLoadException(
            templatePath,
            $"Template file '{templatePath}' failed validation:{Environment.NewLine}{errorSummary}");
    }

    private static string FormatCapabilityLoadFailure(
        WatermarkTemplate template,
        CapabilityLoadResult result) {
        var errorSummary = FormatCapabilityErrors(result.Errors);
        return $"Template '{template.Id}' capability file '{result.CapabilityPath}' "
            + $"failed with status {result.Status}:{Environment.NewLine}{errorSummary}";
    }

    private static string FormatCapabilityResolutionFailure(
        WatermarkTemplate template,
        string capabilityPath,
        CapabilityResolutionException exception) {
        var errorSummary = FormatCapabilityErrors(exception.Errors);
        return $"Template '{template.Id}' capability file '{capabilityPath}' "
            + $"failed validation:{Environment.NewLine}{errorSummary}";
    }

    private static string FormatCapabilityErrors(
        IReadOnlyList<CapabilityValidationError> errors) {
        return errors.Count == 0
            ? "  No additional capability error details were provided."
            : string.Join(
                Environment.NewLine,
                errors.Select(error => {
                    var property = string.IsNullOrWhiteSpace(error.PropertyKey)
                        ? string.Empty
                        : $" [property: {error.PropertyKey}]";
                    return $"  {error.Path}{property}: {error.Message}";
                }));
    }
}
