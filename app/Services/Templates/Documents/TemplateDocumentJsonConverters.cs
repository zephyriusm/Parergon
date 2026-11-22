using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

internal sealed class DesignLengthJsonConverter : JsonConverter<DesignLength>
{
    public override DesignLength Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var       root     = document.RootElement;
        if (root.ValueKind == JsonValueKind.Number)
        {
            return new AbsoluteLength(Finite(root));
        }

        TemplateJsonGuard.Object(root, "ratio", "reference");
        return new RelativeLength(
            Finite(TemplateJsonGuard.Required(root, "ratio")),
            TemplateJsonGuard.ReadValue<LengthReference>(TemplateJsonGuard.Required(root, "reference"), options));
    }

    public override void Write(Utf8JsonWriter writer, DesignLength value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case AbsoluteLength absolute when double.IsFinite(absolute.Value):
                writer.WriteNumberValue(absolute.Value);
                break;
            case RelativeLength relative when double.IsFinite(relative.Ratio):
                writer.WriteStartObject();
                writer.WriteNumber("ratio", relative.Ratio);
                writer.WritePropertyName("reference");
                JsonSerializer.Serialize(writer, relative.Reference, options);
                writer.WriteEndObject();
                break;
            default:
                throw new JsonException("Length must be a finite number or a relative length.");
        }
    }

    internal static double Finite(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || !double.IsFinite(number))
        {
            throw new JsonException("Expected a finite number.");
        }

        return number;
    }
}

/// <summary>A font size is a bare du number in the document.</summary>
internal sealed class DesignFontSizeJsonConverter : JsonConverter<DesignFontSize>
{
    public override DesignFontSize Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var value) && double.IsFinite(value)
            ? new DesignFontSize { Value = value }
            : throw new JsonException("A font size must be a finite number of du.");

    public override void Write(Utf8JsonWriter writer, DesignFontSize value, JsonSerializerOptions options)
    {
        if (!double.IsFinite(value.Value))
        {
            throw new JsonException("A font size must be finite.");
        }

        writer.WriteNumberValue(value.Value);
    }
}

internal sealed class LengthReferenceJsonConverter : JsonConverter<LengthReference>
{
    public override LengthReference
        Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? reader.GetString() switch
            {
                "parent.width" => LengthReference.ParentWidth,
                "parent.height" => LengthReference.ParentHeight,
                "photo.width" => LengthReference.PhotoWidth,
                "photo.height" => LengthReference.PhotoHeight,
                _ => throw new JsonException("Unknown length reference."),
            }
            : throw new JsonException("A length reference must be a string.");

    public override void Write(Utf8JsonWriter writer, LengthReference value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            LengthReference.ParentWidth => "parent.width",
            LengthReference.ParentHeight => "parent.height",
            LengthReference.PhotoWidth => "photo.width",
            LengthReference.PhotoHeight => "photo.height",
            _ => throw new JsonException("Unknown length reference."),
        });
}

internal sealed class LineHeightJsonConverter : JsonConverter<LineHeight>
{
    public override LineHeight Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && reader.GetString() == "natural")
        {
            return new LineHeight();
        }

        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var multiplier) &&
            double.IsFinite(multiplier))
        {
            return new LineHeight { Multiplier = multiplier };
        }

        throw new JsonException("Line height must be natural or a finite multiplier.");
    }

    public override void Write(Utf8JsonWriter writer, LineHeight value, JsonSerializerOptions options)
    {
        if (value.Multiplier is null)
        {
            writer.WriteStringValue("natural");
        }
        else if (double.IsFinite(value.Multiplier.Value))
        {
            writer.WriteNumberValue(value.Multiplier.Value);
        }
        else
        {
            throw new JsonException("Line height must be finite.");
        }
    }
}

internal sealed class VisibilityJsonConverter : JsonConverter<VisibilityCondition>
{
    public override VisibilityCondition Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var       root     = document.RootElement;
        if (root.ValueKind == JsonValueKind.String && root.GetString() == "always")
        {
            return new AlwaysVisible();
        }

        TemplateJsonGuard.Object(root, "when", "field");
        var when  = TemplateJsonGuard.Required(root, "when");
        var field = TemplateJsonGuard.Required(root, "field");
        if (when.ValueKind != JsonValueKind.String || when.GetString() != "metadataPresent" ||
            field.ValueKind != JsonValueKind.String)
        {
            throw new JsonException("Expected a metadataPresent condition with a field.");
        }

        return new MetadataPresentVisibility(field.GetString()!);
    }

    public override void Write(Utf8JsonWriter writer, VisibilityCondition value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case AlwaysVisible:
                writer.WriteStringValue("always");
                break;
            case MetadataPresentVisibility present:
                writer.WriteStartObject();
                writer.WriteString("when", "metadataPresent");
                writer.WritePropertyName("field");
                JsonSerializer.Serialize(writer, present.Field, options);
                writer.WriteEndObject();
                break;
            default:
                throw new JsonException("Unknown visibility declaration.");
        }
    }
}

internal sealed class StyleValueJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsGenericType &&
                                                           typeToConvert.GetGenericTypeDefinition() ==
                                                           typeof(StyleValue<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(
            typeof(StyleValueJsonConverter<>).MakeGenericType(typeToConvert.GetGenericArguments()),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, null, null)!;

    private sealed class StyleValueJsonConverter<T> : JsonConverter<StyleValue<T>>
    {
        public override StyleValue<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var       root     = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("mode", out var mode)
                                                       && mode.ValueKind == JsonValueKind.String &&
                                                       mode.GetString() == "inherit")
            {
                TemplateJsonGuard.Object(root, "mode");
                return StyleValue<T>.Inherited();
            }

            var value = TemplateJsonGuard.ReadValue<T>(root, options);
            return value is null
                ? throw new JsonException("Explicit style values cannot be null.")
                : StyleValue<T>.Explicit(value);
        }

        public override void Write(Utf8JsonWriter writer, StyleValue<T> value, JsonSerializerOptions options)
        {
            if (value.Inherit)
            {
                if (!EqualityComparer<T>.Default.Equals(value.Value!, default!))
                {
                    throw new JsonException("An inherit declaration cannot also contain a value.");
                }

                writer.WriteStartObject();
                writer.WriteString("mode", "inherit");
                writer.WriteEndObject();
            }
            else if (value.Value is not null)
            {
                JsonSerializer.Serialize(writer, value.Value, options);
            }
            else
            {
                throw new JsonException("Explicit style values cannot be null.");
            }
        }
    }
}

internal sealed class UnicodeStringJsonConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? reader.GetString()!
            : throw new JsonException("Expected a string.");

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        Validate(value);
        writer.WriteStringValue(value);
    }

    internal static void Validate(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (char.IsHighSurrogate(value[index]))
            {
                if (++index >= value.Length || !char.IsLowSurrogate(value[index]))
                {
                    throw new JsonException("Unpaired Unicode surrogate.");
                }
            }
            else if (char.IsLowSurrogate(value[index]))
            {
                throw new JsonException("Unpaired Unicode surrogate.");
            }
        }
    }
}

internal sealed class StrictJsonElementConverter : JsonConverter<JsonElement>
{
    public override JsonElement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document  = JsonDocument.ParseValue(ref reader);
        using var validated = TemplateJsonGuard.Parse(document.RootElement.GetRawText());
        return validated.RootElement.Clone();
    }

    public override void Write(Utf8JsonWriter writer, JsonElement value, JsonSerializerOptions options)
    {
        if (value.ValueKind == JsonValueKind.Undefined)
        {
            throw new JsonException("Undefined JSON is not an allowed value.");
        }

        using var document = TemplateJsonGuard.Parse(value.GetRawText());
        document.RootElement.WriteTo(writer);
    }
}

internal sealed class StrictEnumJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(
            typeof(StrictEnumJsonConverter<>).MakeGenericType(typeToConvert),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, null, null)!;

    private sealed class StrictEnumJsonConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        private static readonly Dictionary<string, T> Values = Enum.GetValues<T>().ToDictionary(
            value => JsonNamingPolicy.CamelCase.ConvertName(Enum.GetName(value)!), value => value,
            StringComparer.Ordinal);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String
            && Values.TryGetValue(reader.GetString()!, out var value)
                ? value
                : throw new JsonException($"Expected a declared {typeof(T).Name} string with exact casing.");

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (!Enum.IsDefined(value))
            {
                throw new JsonException($"Undefined {typeof(T).Name} value.");
            }

            writer.WriteStringValue(JsonNamingPolicy.CamelCase.ConvertName(Enum.GetName(value)!));
        }
    }
}
