using System.Text;
using System.Text.Json;

namespace Parergon.App.Services.Templates.Documents;

internal static class TemplateJsonGuard
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static JsonDocument Parse(string json)
    {
        TemplateValidationObserver.RecordJsonGuardParse();
        byte[] bytes;
        try
        {
            bytes = Utf8.GetBytes(json);
        }
        catch (EncoderFallbackException exception)
        {
            throw new JsonException("$: Unpaired Unicode surrogate.", exception);
        }

        var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 128 });
        try
        {
            ValidateTree(document.RootElement, "$");
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    public static void Object(JsonElement value, params string[] allowedProperties)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected an object.");
        }

        foreach (var property in value.EnumerateObject())
        {
            if (!allowedProperties.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new JsonException($"Unknown property '{property.Name}'.");
            }
        }
    }

    public static JsonElement Required(JsonElement value, string name) => value.TryGetProperty(name, out var property)
        ? property
        : throw new JsonException($"Required property '{name}' is missing.");

    public static T? ReadValue<T>(JsonElement value, JsonSerializerOptions options)
    {
        try
        {
            return value.Deserialize<T>(options);
        }
        catch (JsonException exception)
        {
            // A converter's temporary JsonDocument starts at $, but the enclosing
            // serializer must report the property's path in the actual document.
            throw new JsonException(exception.Message, exception);
        }
    }

    public static JsonException Error(string path, string message) => new($"{path}: {message}", path, null, null);

    private static void ValidateTree(JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            throw Error(path, "Explicit null is not a declaration; omit optional properties instead.");
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                string name;
                try
                {
                    name = property.Name;
                }
                catch (InvalidOperationException)
                {
                    throw Error(path, "Invalid Unicode property name.");
                }

                var propertyPath = path + "." + name;
                if (!names.Add(name))
                {
                    throw Error(propertyPath, "Duplicate property.");
                }

                ValidateTree(property.Value, propertyPath);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                ValidateTree(item, $"{path}[{index++}]");
            }
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            try
            {
                ValidateEscapedUnicode(Utf8.GetBytes(value.GetRawText()));
            }
            catch (JsonException)
            {
                throw Error(path, "Unpaired Unicode surrogate escape.");
            }
        }
    }

    private static void ValidateEscapedUnicode(ReadOnlySpan<byte> token)
    {
        for (var index = 0; index < token.Length; index++)
        {
            if (token[index] != '\\')
            {
                continue;
            }

            index++;
            if (token[index] != 'u')
            {
                continue;
            }

            var code = Hex(token.Slice(index + 1, 4));
            index += 4;
            if (code is >= 0xdc00 and <= 0xdfff)
            {
                throw Error("$", "Unpaired Unicode surrogate escape.");
            }

            if (code is >= 0xd800 and <= 0xdbff)
            {
                if (index + 6 >= token.Length || token[index + 1] != '\\' || token[index + 2] != 'u'
                    || Hex(token.Slice(index + 3, 4)) is not (>= 0xdc00 and <= 0xdfff))
                {
                    throw Error("$", "Unpaired Unicode surrogate escape.");
                }

                index += 6;
            }
        }
    }

    private static int Hex(ReadOnlySpan<byte> text)
    {
        var value = 0;
        foreach (var digit in text)
        {
            value = value * 16 + (digit <= '9' ? digit - '0' : (digit | 32) - 'a' + 10);
        }

        return value;
    }
}
