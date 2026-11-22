using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Parergon.App.Services.Templates.Documents.Compact;

/// <summary>A template file could not be read. Carries where in the file and what was expected.</summary>
public sealed class TemplateFormatException : JsonException
{
    public TemplateFormatException(string? file, int line, int column, string path, string problem)
        : base($"{file ?? "template"}({line},{column}): {path}: {problem}", path, line, column)
    {
        File    = file;
        Line    = line;
        Column  = column;
        Problem = problem;
    }

    public string? File
    {
        get;
    }

    /// <summary>One-based line of the offending value.</summary>
    public int Line
    {
        get;
    }

    /// <summary>One-based column of the offending value.</summary>
    public int Column
    {
        get;
    }

    public string Problem
    {
        get;
    }
}

internal enum PKind
{
    Object,
    Array,
    String,
    Number,
    Bool,
    Null
}

/// <summary>A JSON value that remembers where it was written, so every error can point at its line.</summary>
internal sealed class PNode
{
    public required PKind Kind
    {
        get;
        init;
    }

    public required int Offset
    {
        get;
        init;
    }

    public string? Text
    {
        get;
        init;
    }

    public double Number
    {
        get;
        init;
    }

    public bool Bool
    {
        get;
        init;
    }

    public List<(string Name, PNode Value, int Offset)> Properties
    {
        get;
        init;
    } = [];

    public List<PNode> Items
    {
        get;
        init;
    } = [];

    public PNode? Find(string name)
    {
        foreach (var property in Properties)
        {
            if (property.Name == name)
            {
                return property.Value;
            }
        }

        return null;
    }

    public JsonNode? ToJsonNode() => Kind switch
    {
        PKind.Object => new JsonObject(Properties.Select(item =>
            KeyValuePair.Create(item.Name, item.Value.ToJsonNode()))),
        PKind.Array => new JsonArray([.. Items.Select(item => item.ToJsonNode())]),
        PKind.String => JsonValue.Create(Text),
        PKind.Number => PositionedJson.Number(Number),
        PKind.Bool => JsonValue.Create(Bool),
        _ => null,
    };
}

internal sealed class PositionedDocument
{
    private readonly byte[]  _utf8;
    private readonly string? _file;

    public PositionedDocument(byte[] utf8, string? file, PNode root)
    {
        _utf8 = utf8;
        _file = file;
        Root  = root;
    }

    public PNode Root
    {
        get;
    }

    public TemplateFormatException Error(int offset, string path, string problem)
    {
        var (line, column) = Locate(_utf8, offset);
        return new TemplateFormatException(_file, line, column, path, problem);
    }

    internal static (int Line, int Column) Locate(byte[] utf8, int offset)
    {
        offset = Math.Clamp(offset, 0, utf8.Length);
        var line      = 1;
        var lineStart = 0;
        for (var index = 0; index < offset; index++)
        {
            if (utf8[index] == (byte)'\n')
            {
                line++;
                lineStart = index + 1;
            }
        }

        // Columns count characters, not bytes, so they match what an editor shows.
        return (line, Encoding.UTF8.GetCharCount(utf8, lineStart, offset - lineStart) + 1);
    }
}

internal static class PositionedJson
{
    private static readonly UTF8Encoding Strict = new(false, true);

    public static PositionedDocument Parse(string json, string? file)
    {
        ArgumentNullException.ThrowIfNull(json);
        byte[] utf8;
        try
        {
            utf8 = Strict.GetBytes(json);
        }
        catch (EncoderFallbackException)
        {
            throw new TemplateFormatException(file, 1, 1, "$", "The file contains an unpaired Unicode surrogate.");
        }

        try
        {
            var reader = new Utf8JsonReader(utf8,
                new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 128 });
            reader.Read();
            var root = Value(ref reader, utf8, file, "$");
            if (reader.Read())
            {
                throw Fail(utf8, file, (int)reader.TokenStartIndex, "$",
                    "Only one JSON value is allowed in a template file.");
            }

            return new PositionedDocument(utf8, file, root);
        }
        catch (JsonException exception) when (exception is not TemplateFormatException)
        {
            var line   = (int)(exception.LineNumber ?? 0) + 1;
            var column = (int)(exception.BytePositionInLine ?? 0) + 1;
            throw new TemplateFormatException(file, line, column, "$",
                "This is not valid JSON: " + FirstSentence(exception.Message));
        }
    }

    private static string FirstSentence(string message)
    {
        var end = message.IndexOf(" LineNumber:", StringComparison.Ordinal);
        return end > 0 ? message[..end] : message;
    }

    private static TemplateFormatException Fail(byte[] utf8, string? file, int offset, string path, string problem)
    {
        var (line, column) = PositionedDocument.Locate(utf8, offset);
        return new TemplateFormatException(file, line, column, path, problem);
    }

    private static PNode Value(ref Utf8JsonReader reader, byte[] utf8, string? file, string path)
    {
        var offset = (int)reader.TokenStartIndex;
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
            {
                var node = new PNode { Kind = PKind.Object, Offset = offset };
                var seen = new HashSet<string>(StringComparer.Ordinal);
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    var nameOffset = (int)reader.TokenStartIndex;
                    var name       = reader.GetString()!;
                    if (!seen.Add(name))
                    {
                        throw Fail(utf8, file, nameOffset, path, $"\"{name}\" is written twice in this object.");
                    }

                    reader.Read();
                    node.Properties.Add((name, Value(ref reader, utf8, file, path + "." + name), nameOffset));
                }

                return node;
            }
            case JsonTokenType.StartArray:
            {
                var node = new PNode { Kind = PKind.Array, Offset = offset };
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    node.Items.Add(Value(ref reader, utf8, file, path + "[" + node.Items.Count + "]"));
                }

                return node;
            }
            case JsonTokenType.String:
                return new PNode { Kind = PKind.String, Offset = offset, Text = reader.GetString() };
            case JsonTokenType.Number:
                if (!reader.TryGetDouble(out var number) || !double.IsFinite(number))
                {
                    throw Fail(utf8, file, offset, path, "This number is too large.");
                }

                return new PNode { Kind = PKind.Number, Offset = offset, Number = number };
            case JsonTokenType.True:
            case JsonTokenType.False:
                return new PNode { Kind = PKind.Bool, Offset = offset, Bool = reader.TokenType == JsonTokenType.True };
            default:
                return new PNode { Kind = PKind.Null, Offset = offset };
        }
    }

    /// <summary>Whole numbers are written without a fraction, so 24 never becomes 24.0.</summary>
    public static JsonValue Number(double value) =>
        value == Math.Floor(value) && Math.Abs(value) < 1e15 ? JsonValue.Create((long)value) : JsonValue.Create(value);

    public static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        return node is JsonValue && node.GetValueKind() == JsonValueKind.Number
                                 && double.TryParse(node.ToJsonString(), NumberStyles.Float,
                                     CultureInfo.InvariantCulture, out value);
    }

    public static bool Same(JsonNode? left, JsonNode? right)
    {
        var kind = left?.GetValueKind() ?? JsonValueKind.Null;
        if (kind != (right?.GetValueKind() ?? JsonValueKind.Null))
        {
            return false;
        }

        switch (kind)
        {
            case JsonValueKind.Object:
                var a = left!.AsObject();
                var b = right!.AsObject();
                return a.Count == b.Count && a.All(item =>
                    b.TryGetPropertyValue(item.Key, out var other) && Same(item.Value, other));
            case JsonValueKind.Array:
                var x = left!.AsArray();
                var y = right!.AsArray();
                return x.Count == y.Count && x.Zip(y).All(pair => Same(pair.First, pair.Second));
            case JsonValueKind.Number:
                return TryNumber(left, out var m) && TryNumber(right, out var n) && m.Equals(n);
            case JsonValueKind.String:
                return left!.GetValue<string>() == right!.GetValue<string>();
            default:
                return true;
        }
    }

    /// <summary>
    /// Writes the one canonical text of a tree: four-space indentation, and any object or array that fits
    /// on the rest of its line stays on one line.
    /// </summary>
    public static string Format(JsonNode root, int width = 110)
    {
        var builder = new StringBuilder();
        Write(builder, root, 0, 0, width, expandRoot: true);
        return builder.Append('\n').ToString();
    }

    private static void Write(StringBuilder builder, JsonNode? node, int indent, int column, int width,
        bool expandRoot = false)
    {
        var inline = Inline(node);
        if (!expandRoot && (node is not (JsonObject or JsonArray) || column + inline.Length <= width))
        {
            builder.Append(inline);
            return;
        }

        var pad = new string(' ', indent + 4);
        if (node is JsonObject map)
        {
            if (map.Count == 0)
            {
                builder.Append("{}");
                return;
            }

            builder.Append("{\n");
            var index = 0;
            foreach (var (name, value) in map)
            {
                var key = JsonSerializer.Serialize(name, Relaxed) + ": ";
                builder.Append(pad).Append(key);
                Write(builder, value, indent + 4, indent + 4 + key.Length + 1, width);
                builder.Append(++index < map.Count ? ",\n" : "\n");
            }

            builder.Append(' ', indent).Append('}');
        }
        else
        {
            var list = (JsonArray)node!;
            if (list.Count == 0)
            {
                builder.Append("[]");
                return;
            }

            builder.Append("[\n");
            for (var index = 0; index < list.Count; index++)
            {
                builder.Append(pad);
                Write(builder, list[index], indent + 4, indent + 5, width);
                builder.Append(index + 1 < list.Count ? ",\n" : "\n");
            }

            builder.Append(' ', indent).Append(']');
        }
    }

    private static readonly JsonSerializerOptions Relaxed = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static string Inline(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return "null";
            case JsonObject map:
                return map.Count == 0
                    ? "{}"
                    : "{ " + string.Join(", ",
                          map.Select(item => JsonSerializer.Serialize(item.Key, Relaxed) + ": " + Inline(item.Value))) +
                      " }";
            case JsonArray list:
                return list.Count == 0 ? "[]" : "[" + string.Join(", ", list.Select(Inline)) + "]";
            default:
                return node.GetValueKind() switch
                {
                    JsonValueKind.String => JsonSerializer.Serialize(node.GetValue<string>(), Relaxed),
                    JsonValueKind.Number => TryNumber(node, out var number)
                        ? Number(number).ToJsonString()
                        : node.ToJsonString(),
                    _ => node.ToJsonString(),
                };
        }
    }
}
