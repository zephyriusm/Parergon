using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Serializes and deserializes the breaking version-5 template contract.
/// Earlier template versions intentionally require explicit migration because
/// their Geometry and visual-size semantics do not map losslessly to v5.
/// </summary>
public sealed class TemplateJsonSerializer {
    public const int CurrentFormatVersion = 5;

    public static JsonSerializerOptions Options { get; } = CreateOptions();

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

        if (formatVersion != CurrentFormatVersion) {
            throw new TemplateSchemaVersionMismatchException(
                $"Template schema/version mismatch: formatVersion '{formatVersion}' is unsupported. "
                + $"Only version {CurrentFormatVersion} is supported.");
        }

        return JsonSerializer.Deserialize<WatermarkTemplate>(document.RootElement.GetRawText(), Options)
            ?? throw new JsonException("The template JSON resolved to null.");
    }

    public string Serialize(WatermarkTemplate template) {
        ArgumentNullException.ThrowIfNull(template);

        if (template.FormatVersion != CurrentFormatVersion) {
            throw new ArgumentException(
                $"Only format version {CurrentFormatVersion} templates can be serialized.",
                nameof(template));
        }

        return JsonSerializer.Serialize(template, Options);
    }

    private static JsonSerializerOptions CreateOptions() {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
            PropertyNameCaseInsensitive = false,
            RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));

        return options;
    }
}
