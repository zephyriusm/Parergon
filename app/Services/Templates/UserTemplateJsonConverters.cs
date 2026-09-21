using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.App.Models.Logos;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

internal sealed class UserTemplateLogoSourceConverter : JsonConverter<LogoSource> {
    public override LogoSource Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("type", out var type)
            || type.ValueKind != JsonValueKind.String) {
            throw new JsonException("Logo source requires an object with a string type.");
        }

        var properties = root.EnumerateObject().Select(static property => property.Name).ToArray();
        if (properties.Distinct(StringComparer.Ordinal).Count() != properties.Length) {
            throw new JsonException("Logo source contains duplicate properties.");
        }

        switch (type.GetString()) {
            case "auto" when properties.Length == 1:
                return LogoSource.Auto;
            case "none" when properties.Length == 1:
                return LogoSource.None;
            case "registered" when properties.Length == 2
                && root.TryGetProperty("assetId", out var assetId)
                && assetId.ValueKind == JsonValueKind.String:
                UserTemplateSerializer.ValidateResourceId(assetId.GetString(), "Logo assetId");
                return LogoSource.Registered(assetId.GetString()!);
            default:
                throw new JsonException("Logo source must be auto, none, or registered with exactly one assetId.");
        }
    }

    public override void Write(Utf8JsonWriter writer, LogoSource value, JsonSerializerOptions options) {
        writer.WriteStartObject();
        switch (value) {
            case AutoLogoSource:
                writer.WriteString("type", "auto");
                break;
            case NoneLogoSource:
                writer.WriteString("type", "none");
                break;
            case RegisteredLogoSource registered:
                UserTemplateSerializer.ValidateResourceId(registered.AssetId, "Logo assetId");
                writer.WriteString("type", "registered");
                writer.WriteString("assetId", registered.AssetId);
                break;
            default:
                throw new JsonException("Unsupported Logo source type.");
        }
        writer.WriteEndObject();
    }
}

internal sealed class UserTemplateIntensityConverter : JsonConverter<NormalizedIntensity> {
    public override NormalizedIntensity Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.Number
            || !reader.TryGetDecimal(out var value)
            || value is < 0m or > 1m) {
            throw new JsonException("Normalized intensity must be a number between 0 and 1.");
        }
        return new NormalizedIntensity(value);
    }

    public override void Write(Utf8JsonWriter writer, NormalizedIntensity value, JsonSerializerOptions options) {
        writer.WriteNumberValue(value.Value);
    }
}

internal sealed class UserTemplateLogoSlotConverter : JsonConverter<LogoSlot> {
    public override LogoSlot Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var value) || value is not (1 or 2)) {
            throw new JsonException("Logo slot must be integer 1 or 2.");
        }
        return new LogoSlot(value);
    }

    public override void Write(Utf8JsonWriter writer, LogoSlot value, JsonSerializerOptions options) {
        if (!value.IsSupported) {
            throw new JsonException("Logo slot must be integer 1 or 2.");
        }
        writer.WriteNumberValue(value.Value);
    }
}
