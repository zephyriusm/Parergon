using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Configuration;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Reads v5/v6 layouts and v7 information-bar Logo scaling.
/// Serialization preserves each definition's declared version.
/// </summary>
public sealed class TemplateJsonSerializer {
    private readonly ApplicationConfigurationService _configuration;

    public const int CurrentFormatVersion = 7;

    public static bool IsSupportedFormatVersion(int version) => version is 5 or 6 or 7;

    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public TemplateJsonSerializer()
        : this(new ApplicationConfigurationService(
            Path.Combine(AppContext.BaseDirectory, "config", "defaults.json"), null)) {
    }

    public TemplateJsonSerializer(ApplicationConfigurationService configuration) {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    public WatermarkTemplate Deserialize(string json) {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) {
            throw new JsonException("The template JSON root must be an object.");
        }

        if (!document.RootElement.TryGetProperty("formatVersion", out var formatVersionValue)
            || formatVersionValue.ValueKind != JsonValueKind.Number
            || !formatVersionValue.TryGetInt32(out var formatVersion)) {
            throw new TemplateSchemaVersionMismatchException(
                "Template schema/version mismatch: property $.formatVersion must be an integer.");
        }

        if (!IsSupportedFormatVersion(formatVersion)) {
            throw new TemplateSchemaVersionMismatchException(
                $"Template schema/version mismatch: formatVersion '{formatVersion}' is unsupported. "
                + "Only version 5, 6 or 7 is supported.");
        }

        var root = JsonNode.Parse(document.RootElement.GetRawText())!.AsObject();
        TemplateDefaultsResolver.Apply(root, _configuration.Configuration.TemplateDefaults);
        return root.Deserialize<WatermarkTemplate>(Options)
            ?? throw new JsonException("The template JSON resolved to null.");
    }

    public string Serialize(WatermarkTemplate template) {
        ArgumentNullException.ThrowIfNull(template);

        if (!IsSupportedFormatVersion(template.FormatVersion)) {
            throw new ArgumentException(
                "Only format version 5, 6 or 7 templates can be serialized.",
                nameof(template));
        }

        return JsonSerializer.Serialize(template, Options);
    }

    private static JsonSerializerOptions CreateOptions() {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
            PropertyNameCaseInsensitive = false,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));

        return options;
    }
}
