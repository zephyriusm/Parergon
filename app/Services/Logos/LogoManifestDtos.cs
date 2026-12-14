using System.Text.Json;
using System.Text.Json.Serialization;

namespace Parergon.App.Services.Logos;

internal sealed class LogoManifestDto
{
    public int? Version { get; init; }

    // 保留数组元素原始节点，确保单个坏品牌条目仅隔离报错而不拖垮整份清单。
    public List<JsonElement>? Brands { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

internal sealed class LogoBrandDto
{
    [JsonConverter(typeof(StrictNonNullStringConverter))]
    public string? Id { get; init; }

    [JsonConverter(typeof(StrictNonNullStringConverter))]
    public string? Name { get; init; }

    [JsonConverter(typeof(StrictNonNullStringConverter))]
    public string? Dir { get; init; }

    // 默认 null 表示未声明 match（沿用内置/默认匹配词）；显式 [] 表示清空匹配词；显式 null 将被拒绝。
    [JsonConverter(typeof(StrictStringArrayConverter))]
    public string[]? Match { get; init; }

    [JsonConverter(typeof(LogoSlotDtoConverter))]
    public LogoSlotDto? Symbol { get; init; }

    [JsonConverter(typeof(LogoSlotDtoConverter))]
    public LogoSlotDto? Wordmark { get; init; }

    // 保留数组元素原始节点，确保单个坏 extra 条目仅隔离报错而不影响同品牌其他条目。
    [JsonConverter(typeof(StrictElementArrayConverter))]
    public List<JsonElement>? Extras { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

internal sealed class LogoExtraDto
{
    [JsonConverter(typeof(StrictNonNullStringConverter))]
    public string? Id { get; init; }

    [JsonConverter(typeof(StrictNonNullStringConverter))]
    public string? Name { get; init; }

    [JsonConverter(typeof(LogoSlotDtoConverter))]
    public LogoSlotDto? Symbol { get; init; }

    [JsonConverter(typeof(LogoSlotDtoConverter))]
    public LogoSlotDto? Wordmark { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; init; }
}

internal sealed record LogoSlotDto(
    string? Shorthand,
    string? Color,
    string? OnDark,
    string? Mono)
{
    public bool IsShorthand => Shorthand is not null;
}

internal static class LogoManifestJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling         = JsonCommentHandling.Skip,
        AllowTrailingCommas         = true,
    };
}

internal sealed class StrictNonNullStringConverter : JsonConverter<string?>
{
    public override bool HandleNull => true;

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected a non-null JSON string.");
        }

        return reader.GetString();
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) =>
        throw new NotSupportedException();
}

internal sealed class StrictStringArrayConverter : JsonConverter<string[]?>
{
    public override bool HandleNull => true;

    public override string[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Expected a JSON array of strings.");
        }

        var items = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return items.ToArray();
            }

            if (reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException("Each item in the array must be a JSON string.");
            }

            items.Add(reader.GetString()!);
        }

        throw new JsonException("Unexpected end of JSON while reading string array.");
    }

    public override void Write(Utf8JsonWriter writer, string[]? value, JsonSerializerOptions options) =>
        throw new NotSupportedException();
}

internal sealed class StrictElementArrayConverter : JsonConverter<List<JsonElement>?>
{
    public override bool HandleNull => true;

    public override List<JsonElement>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Expected a JSON array.");
        }

        var items = new List<JsonElement>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return items;
            }

            items.Add(JsonElement.ParseValue(ref reader));
        }

        throw new JsonException("Unexpected end of JSON while reading array.");
    }

    public override void Write(Utf8JsonWriter writer, List<JsonElement>? value, JsonSerializerOptions options) =>
        throw new NotSupportedException();
}

internal sealed class LogoSlotDtoConverter : JsonConverter<LogoSlotDto?>
{
    public override bool HandleNull => true;

    public override LogoSlotDto? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new LogoSlotDto(reader.GetString()!, null, null, null);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("Logo slot must be a resource path string or variant object.");
        }

        string? color  = null;
        string? onDark = null;
        string? mono   = null;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return new LogoSlotDto(null, color, onDark, mono);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in logo variant object.");
            }

            var name = reader.GetString()!;
            if (!reader.Read() || reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException($"Variant '{name}' must be a file path string.");
            }

            var value = reader.GetString();
            if (string.Equals(name, "color", StringComparison.OrdinalIgnoreCase))
            {
                color = value;
            }
            else if (string.Equals(name, "onDark", StringComparison.OrdinalIgnoreCase))
            {
                onDark = value;
            }
            else if (string.Equals(name, "mono", StringComparison.OrdinalIgnoreCase))
            {
                mono = value;
            }
            else
            {
                throw new JsonException($"Unknown variant '{name}'. Allowed keys: color, onDark, mono.");
            }
        }

        throw new JsonException("Unexpected end of JSON while reading logo variant object.");
    }

    public override void Write(Utf8JsonWriter writer, LogoSlotDto? value, JsonSerializerOptions options) =>
        throw new NotSupportedException();
}
