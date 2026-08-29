using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates.Capabilities;

/// <summary>
/// The JSON-shaped capability sidecar. Raw models are intentionally kept at
/// the loading boundary; the rest of the application uses parsed keys.
/// </summary>
public sealed class RawCapabilityDocument {
    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; init; }

    [JsonPropertyName("properties")]
    public List<RawCapabilityProperty?>? Properties { get; init; }
}

public sealed class RawCapabilityProperty {
    [JsonPropertyName("key")]
    public string? Key { get; init; }

    [JsonPropertyName("mode")]
    public string? Mode { get; init; }

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; init; }

    [JsonPropertyName("editable")]
    public bool? Editable { get; init; }

    [JsonPropertyName("allowedValues")]
    public List<string>? AllowedValues { get; init; }

    [JsonPropertyName("targetInfoBarId")]
    public string? TargetInfoBarId { get; init; }

    [JsonPropertyName("targetItemId")]
    public string? TargetItemId { get; init; }

    [JsonPropertyName("targetCombinationItemId")]
    public string? TargetCombinationItemId { get; init; }

    [JsonPropertyName("targetLeafId")]
    public string? TargetLeafId { get; init; }

    [JsonPropertyName("allowedSources")]
    public List<string>? AllowedSources { get; init; }

    [JsonPropertyName("allowedMetadataFields")]
    public List<string>? AllowedMetadataFields { get; init; }

    [JsonPropertyName("allowedFontIds")]
    public List<string>? AllowedFontIds { get; init; }

    [JsonPropertyName("allowDisable")]
    public bool? AllowDisable { get; init; }

    [JsonPropertyName("allowMetadataField")]
    public bool? AllowMetadataField { get; init; }

    [JsonPropertyName("allowLiteralText")]
    public bool? AllowLiteralText { get; init; }

    [JsonPropertyName("allowPreset")]
    public bool? AllowPreset { get; init; }

    [JsonPropertyName("allowCustomTemplate")]
    public bool? AllowCustomTemplate { get; init; }

    [JsonPropertyName("minimum")]
    public decimal? Minimum { get; init; }

    [JsonPropertyName("maximum")]
    public decimal? Maximum { get; init; }

    [JsonPropertyName("step")]
    public decimal? Step { get; init; }

    [JsonPropertyName("allowAuto")]
    public bool? AllowAuto { get; init; }

    [JsonPropertyName("allowNone")]
    public bool? AllowNone { get; init; }
}
