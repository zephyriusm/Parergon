using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Parergon.App.Models.Templates;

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

    /// <summary>尝试解析 #AARRGGBB 十六进制颜色；当 <paramref name="allowRgb"/> 为 true 时也接受 #RRGGBB（默认不透明）。</summary>
    public static bool TryParse(string? value, out ArgbColor color, bool allowRgb = false, bool trim = false)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var span = trim ? value.AsSpan().Trim() : value.AsSpan();
        if (span.Length == 0 || span[0] != '#')
        {
            return false;
        }

        var validLength = span.Length == 9 || (allowRgb && span.Length == 7);
        if (!validLength || !uint.TryParse(
                span[1..],
                NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,
                out var hex))
        {
            return false;
        }

        color = span.Length == 7
            ? new ArgbColor(255, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex)
            : new ArgbColor((byte)(hex >> 24), (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
        return true;
    }

    /// <summary>返回不透明 #RRGGBB 十六进制字符串。</summary>
    public string ToRgbHexString() => $"#{Red:X2}{Green:X2}{Blue:X2}";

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
