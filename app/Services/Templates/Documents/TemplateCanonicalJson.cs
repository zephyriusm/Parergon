using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Parergon.App.Services.Templates.Documents;

/// <summary>The format-defined byte representation used for content hashes.</summary>
internal static class TemplateCanonicalJson
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static byte[] Encode(JsonElement value)
    {
        var builder = new StringBuilder();
        Write(value, builder);
        return Utf8.GetBytes(builder.ToString());
    }

    private static void Write(JsonElement value, StringBuilder builder)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                builder.Append('{');
                var firstProperty = true;
                foreach (var property in value.EnumerateObject()
                             .OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    if (!firstProperty)
                    {
                        builder.Append(',');
                    }

                    firstProperty = false;
                    WriteString(property.Name, builder);
                    builder.Append(':');
                    Write(property.Value, builder);
                }

                builder.Append('}');
                break;
            case JsonValueKind.Array:
                builder.Append('[');
                var firstItem = true;
                foreach (var item in value.EnumerateArray())
                {
                    if (!firstItem)
                    {
                        builder.Append(',');
                    }

                    firstItem = false;
                    Write(item, builder);
                }

                builder.Append(']');
                break;
            case JsonValueKind.String:
                WriteString(value.GetString()!, builder);
                break;
            case JsonValueKind.Number:
                builder.Append(NormalizeNumber(value.GetRawText()));
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            case JsonValueKind.Null:
                builder.Append("null");
                break;
            default:
                throw TemplateJsonGuard.Error("$", "Undefined JSON values cannot be hashed.");
        }
    }

    private static string NormalizeNumber(string text)
    {
        var negative      = text[0] == '-';
        var unsigned      = negative ? text[1..] : text;
        var exponentIndex = unsigned.IndexOfAny(['e', 'E']);
        var exponent      = 0;
        if (exponentIndex >= 0 &&
            (!int.TryParse(unsigned[(exponentIndex + 1)..], CultureInfo.InvariantCulture, out exponent)
             || exponent is < -1024 or > 1024))
        {
            throw TemplateJsonGuard.Error("$", "Number is outside the supported finite numeric representation.");
        }

        var mantissa = exponentIndex < 0 ? unsigned : unsigned[..exponentIndex];
        var dot      = mantissa.IndexOf('.');
        var scale    = (dot < 0 ? 0 : mantissa.Length - dot - 1) - exponent;
        var digits   = mantissa.Replace(".", "", StringComparison.Ordinal).TrimStart('0');
        if (digits.Length == 0)
        {
            return "0";
        }

        while (scale > 0 && digits.EndsWith('0'))
        {
            digits = digits[..^1];
            scale--;
        }

        var normalized = scale <= 0
            ? digits + new string('0', -scale)
            : scale < digits.Length
                ? digits.Insert(digits.Length - scale, ".")
                : "0." + new string('0', scale - digits.Length) + digits;
        return negative ? "-" + normalized : normalized;
    }

    private static void WriteString(string value, StringBuilder builder)
    {
        builder.Append('"');
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character == '"' || character == '\\')
            {
                builder.Append('\\').Append(character);
            }
            else if (character < ' ')
            {
                builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
            }
            else if (char.IsHighSurrogate(character))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1]))
                {
                    throw TemplateJsonGuard.Error("$", "Unpaired Unicode surrogate.");
                }

                builder.Append(character).Append(value[++index]);
            }
            else if (char.IsLowSurrogate(character))
            {
                throw TemplateJsonGuard.Error("$", "Unpaired Unicode surrogate.");
            }
            else
            {
                builder.Append(character);
            }
        }

        builder.Append('"');
    }
}
