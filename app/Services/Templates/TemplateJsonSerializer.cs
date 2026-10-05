using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Reads the established v5 frame contract and the v6 content-sized layout
/// extension. Serialization preserves each definition's declared version.
/// </summary>
public sealed class TemplateJsonSerializer {
    public const int CurrentFormatVersion = 6;

    public static bool IsSupportedFormatVersion(int version) => version is 5 or 6;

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

        if (!IsSupportedFormatVersion(formatVersion)) {
            throw new TemplateSchemaVersionMismatchException(
                $"Template schema/version mismatch: formatVersion '{formatVersion}' is unsupported. "
                + "Only version 5 or 6 is supported.");
        }

        return JsonSerializer.Deserialize<WatermarkTemplate>(document.RootElement.GetRawText(), Options)
            ?? throw new JsonException("The template JSON resolved to null.");
    }

    public string Serialize(WatermarkTemplate template) {
        ArgumentNullException.ThrowIfNull(template);

        if (!IsSupportedFormatVersion(template.FormatVersion)) {
            throw new ArgumentException(
                "Only format version 5 or 6 templates can be serialized.",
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
