using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

/// <summary>
/// A platform-neutral color represented in template JSON as #AARRGGBB.
/// </summary>
[JsonConverter(typeof(ArgbColorJsonConverter))]
public readonly record struct ArgbColor(byte Alpha, byte Red, byte Green, byte Blue)
{
    public static ArgbColor Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        if (value.Length != 9 || value[0] != '#')
        {
            throw new FormatException("An ARGB color must use the #AARRGGBB format.");
        }

        if (!uint.TryParse(
                value.AsSpan(1),
                NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,
                out var argb))
        {
            throw new FormatException("An ARGB color must contain eight hexadecimal digits.");
        }

        return new ArgbColor(
            (byte)(argb >> 24),
            (byte)(argb >> 16),
            (byte)(argb >> 8),
            (byte)argb);
    }

    public override string ToString()
    {
        return $"#{Alpha:X2}{Red:X2}{Green:X2}{Blue:X2}";
    }
}

public sealed class ArgbColorJsonConverter : JsonConverter<ArgbColor>
{
    public override ArgbColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("An ARGB color must be a JSON string.");
        }

        try
        {
            return ArgbColor.Parse(reader.GetString() ?? string.Empty);
        }
        catch (FormatException exception)
        {
            throw new JsonException(exception.Message, exception);
        }
    }

    public override void Write(Utf8JsonWriter writer, ArgbColor value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}
