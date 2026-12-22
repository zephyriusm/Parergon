using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Parergon.App.Services.Fonts;

namespace Parergon.App.Services.Templates.Documents.Compact;

/// <summary>
/// One declaration of how a value is written in a template file. The same declaration reads the file,
/// writes it and (later) describes it as JSON Schema, so the three cannot drift apart.
/// Read turns the file's form into the serializer's full form; Write does the reverse.
/// </summary>
internal abstract class Shape
{
    public abstract JsonNode? Read(PNode node, string path, PositionedDocument document);
    public abstract JsonNode? Write(JsonNode? full, string path);

    /// <summary>The object form with nothing collapsed to a scalar; only object-like shapes have one.</summary>
    public virtual JsonObject WriteAsObject(JsonNode? full, string path) =>
        throw new InvalidOperationException(path + ": this value has no object form.");

    /// <summary>将序列化器完整形态的默认值转换为紧凑文件写法，用于写入 JSON Schema 的 default。</summary>
    public virtual JsonNode? WriteDefault(JsonNode full, string path) => Write(full, path);

    /// <summary>The property names this shape reads from an object it shares with its owner.</summary>
    public virtual IEnumerable<string> Claim(PNode host) => [];

    public virtual bool HasRequired => false;

    /// <summary>A short phrase for error messages, such as "a number".</summary>
    public abstract string Expected
    {
        get;
    }

    protected static InvalidOperationException Undeclared(string path, string problem) => new(path + ": " + problem);
}

internal sealed class LazyShape(Func<Shape> source) : Shape
{
    private Shape? _shape;
    private Shape  Inner  => _shape ??= source();
    public  Shape  Target => Inner;

    public override JsonNode? Read(PNode node, string path, PositionedDocument document) =>
        Inner.Read(node, path, document);

    public override JsonNode? Write(JsonNode? full, string path) => Inner.Write(full, path);
    public override JsonObject WriteAsObject(JsonNode? full, string path) => Inner.WriteAsObject(full, path);
    public override JsonNode? WriteDefault(JsonNode full, string path) => Inner.WriteDefault(full, path);
    public override IEnumerable<string> Claim(PNode host) => Inner.Claim(host);
    public override bool   HasRequired => Inner.HasRequired;
    public override string Expected    => Inner.Expected;
}

internal sealed class NumberShape(
    bool integer = false,
    double? minimum = null,
    double? maximum = null,
    double? exclusiveMinimum = null) : Shape
{
    public          bool    Integer          => integer;
    public          double? Minimum          => minimum;
    public          double? Maximum          => maximum;
    public          double? ExclusiveMinimum => exclusiveMinimum;
    public override string  Expected         => integer ? "a whole number" : "a number";

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        if (node.Kind != PKind.Number || integer && node.Number != Math.Floor(node.Number))
        {
            throw document.Error(node.Offset, path, $"Expected {Expected}.");
        }

        return PositionedJson.Number(node.Number);
    }

    public override JsonNode? Write(JsonNode? full, string path) =>
        PositionedJson.TryNumber(full, out var value)
            ? PositionedJson.Number(value)
            : throw Undeclared(path, "expected a number.");
}

internal sealed class ConstantShape(int value) : Shape
{
    public          int    Value    => value;
    public override string Expected => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public override JsonNode? Read(PNode node, string path, PositionedDocument document) =>
        node.Kind == PKind.Number && node.Number == value
            ? JsonValue.Create(value)
            : throw document.Error(node.Offset, path, $"This reader only understands {value}.");

    public override JsonNode? Write(JsonNode? full, string path) =>
        PositionedJson.TryNumber(full, out var number) && number == value
            ? JsonValue.Create(value)
            : throw Undeclared(path, $"expected {value}.");
}

internal sealed class BoolShape : Shape
{
    public override string Expected => "true or false";

    public override JsonNode? Read(PNode node, string path, PositionedDocument document) =>
        node.Kind == PKind.Bool
            ? JsonValue.Create(node.Bool)
            : throw document.Error(node.Offset, path, "Expected true or false.");

    public override JsonNode? Write(JsonNode? full, string path) => full?.GetValueKind() switch
    {
        JsonValueKind.True => JsonValue.Create(true),
        JsonValueKind.False => JsonValue.Create(false),
        _ => throw Undeclared(path, "expected a boolean."),
    };
}

internal sealed class StringShape(string expected = "text", string? pattern = null) : Shape
{
    private readonly Regex?  _pattern = pattern is null ? null : new Regex(pattern, RegexOptions.CultureInvariant);
    public           string? Pattern  => pattern;
    public override  string  Expected => expected;

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        if (node.Kind != PKind.String)
        {
            throw document.Error(node.Offset, path, $"Expected {expected}.");
        }

        if (_pattern is not null && !_pattern.IsMatch(node.Text!))
        {
            throw document.Error(node.Offset, path, $"\"{node.Text}\" is not {expected}.");
        }

        return JsonValue.Create(node.Text);
    }

    public override JsonNode? Write(JsonNode? full, string path) =>
        full?.GetValueKind() == JsonValueKind.String
            ? JsonValue.Create(full.GetValue<string>())
            : throw Undeclared(path, "expected a string.");
}

internal sealed class EnumShape(params string[] values) : Shape
{
    public          IReadOnlyList<string> Values => values;
    public override string Expected => "one of " + string.Join(", ", values.Select(value => "\"" + value + "\""));

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        if (node.Kind == PKind.String && Array.IndexOf(values, node.Text) >= 0)
        {
            return JsonValue.Create(node.Text);
        }

        var written = node.Kind == PKind.String ? "\"" + node.Text + "\" is not allowed here. " : "";
        throw document.Error(node.Offset, path, $"{written}Expected {Expected}.{ShapeText.Suggest(node.Text, values)}");
    }

    public override JsonNode? Write(JsonNode? full, string path) =>
        full?.GetValueKind() == JsonValueKind.String && Array.IndexOf(values, full.GetValue<string>()) >= 0
            ? JsonValue.Create(full.GetValue<string>())
            : throw Undeclared(path, "expected " + Expected + ".");
}

/// <summary>
/// A font weight: one of the four tier names. A number from 1 to 1000 is still read and becomes its
/// nearest tier, so files written before the tiers keep loading; writing always uses the name.
/// </summary>
internal sealed class WeightShape : Shape
{
    public static IReadOnlyList<string> Names
    {
        get;
    } = [.. FontWeightTiers.All.Select(FontWeightTiers.Name)];

    public override string Expected => "one of " + string.Join(", ", Names.Select(name => "\"" + name + "\""));

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        if (node.Kind == PKind.String && FontWeightTiers.TryParse(node.Text, out var tier))
        {
            return JsonValue.Create(FontWeightTiers.Weight(tier));
        }

        if (node.Kind == PKind.Number && node.Number == Math.Floor(node.Number) && node.Number is >= 1 and <= 1000)
        {
            return JsonValue.Create(FontWeightTiers.Snap((int)node.Number));
        }

        var written = node.Kind == PKind.String ? "\"" + node.Text + "\" is not a font weight. " : "";
        throw document.Error(node.Offset, path, $"{written}Expected {Expected}.{ShapeText.Suggest(node.Text, Names)}");
    }

    public override JsonNode? Write(JsonNode? full, string path) =>
        PositionedJson.TryNumber(full, out var value) && value is >= 1 and <= 1000
            ? JsonValue.Create(FontWeightTiers.Name(FontWeightTiers.Of((int)value)))
            : throw Undeclared(path, "expected a font weight.");
}

internal sealed class ArrayShape(Shape item, int? minItems = null) : Shape
{
    public          Shape  Item     => item;
    public          int?   MinItems => minItems;
    public override string Expected => "a list";

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        if (node.Kind != PKind.Array)
        {
            throw document.Error(node.Offset, path, "Expected a list written in [ ].");
        }

        var result = new JsonArray();
        for (var index = 0; index < node.Items.Count; index++)
        {
            result.Add(item.Read(node.Items[index], path + "[" + index + "]", document));
        }

        return result;
    }

    public override JsonNode? Write(JsonNode? full, string path)
    {
        if (full is not JsonArray list)
        {
            throw Undeclared(path, "expected an array.");
        }

        var result = new JsonArray();
        for (var index = 0; index < list.Count; index++)
        {
            result.Add(item.Write(list[index], path + "[" + index + "]"));
        }

        return result;
    }
}

/// <summary>A value whose JSON type decides how it is read, such as a number of du or a relative length object.</summary>
internal sealed class ChoiceShape(params (PKind Kind, Shape Shape)[] choices) : Shape
{
    public          IReadOnlyList<(PKind Kind, Shape Shape)> Choices => choices;
    public override string Expected => string.Join(" or ", choices.Select(choice => choice.Shape.Expected));

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        foreach (var choice in choices)
        {
            if (choice.Kind == node.Kind)
            {
                return choice.Shape.Read(node, path, document);
            }
        }

        throw document.Error(node.Offset, path, $"Expected {Expected}.");
    }

    public override JsonNode? Write(JsonNode? full, string path)
    {
        var kind = full?.GetValueKind() switch
        {
            JsonValueKind.Object => PKind.Object,
            JsonValueKind.Array => PKind.Array,
            JsonValueKind.String => PKind.String,
            JsonValueKind.Number => PKind.Number,
            JsonValueKind.True or JsonValueKind.False => PKind.Bool,
            _ => PKind.Null,
        };
        foreach (var choice in choices)
        {
            if (choice.Kind == kind)
            {
                return choice.Shape.Write(full, path);
            }
        }

        throw Undeclared(path, "expected " + Expected + ".");
    }
}

/// <summary>A style value: either its own value or the object { "kind": "inherit" }.</summary>
internal sealed class InheritOrShape(Shape value) : Shape
{
    public          Shape  Value    => value;
    public override string Expected => value.Expected + " or { \"kind\": \"inherit\" }";

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        if (node.Kind == PKind.Object && node.Find("kind") is { Kind: PKind.String, Text: "inherit" })
        {
            if (node.Properties.Count != 1)
            {
                throw document.Error(node.Offset, path, "An inherit declaration has no other properties.");
            }

            return new JsonObject { ["mode"] = "inherit" };
        }

        return value.Read(node, path, document);
    }

    public override JsonNode? Write(JsonNode? full, string path) =>
        full is JsonObject map && map.Count == 1 && map["mode"]?.GetValueKind() == JsonValueKind.String &&
        map["mode"]!.GetValue<string>() == "inherit"
            ? new JsonObject { ["kind"] = "inherit" }
            : value.Write(full, path);
}

/// <summary>
/// Insets are a number when all four sides are equal, { x, y } when opposite sides are equal, and otherwise
/// the sides that are not zero. The two object spellings cannot be mixed.
/// </summary>
internal sealed class InsetsShape : Shape
{
    private static readonly string[]    Sides = ["top", "right", "bottom", "left"];
    private static readonly NumberShape Du    = new();
    public override         string      Expected => "a number, { x, y } or { top, right, bottom, left }";

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        double top = 0, right = 0, bottom = 0, left = 0;
        if (node.Kind == PKind.Number)
        {
            top = right = bottom = left = node.Number;
        }
        else if (node.Kind == PKind.Object)
        {
            var axes = node.Properties.Any(item => item.Name is "x" or "y");
            foreach (var (name, value, offset) in node.Properties)
            {
                var allowed = axes ? name is "x" or "y" : Array.IndexOf(Sides, name) >= 0;
                if (!allowed)
                {
                    throw document.Error(offset, path, axes && Array.IndexOf(Sides, name) >= 0
                        ? $"\"{name}\" cannot be combined with x / y. Write either {{ x, y }} or the four sides."
                        : $"\"{name}\" is not a side. Use x and y, or top, right, bottom and left.");
                }

                Du.Read(value, path + "." + name, document);
                switch (name)
                {
                    case "x":
                        left = right = value.Number;
                        break;
                    case "y":
                        top = bottom = value.Number;
                        break;
                    case "top":
                        top = value.Number;
                        break;
                    case "right":
                        right = value.Number;
                        break;
                    case "bottom":
                        bottom = value.Number;
                        break;
                    default:
                        left = value.Number;
                        break;
                }
            }
        }
        else
        {
            throw document.Error(node.Offset, path, $"Expected {Expected}.");
        }

        return Full(top, right, bottom, left);
    }

    public static JsonObject Full(double top, double right, double bottom, double left) => new()
    {
        ["top"]    = PositionedJson.Number(top),
        ["right"]  = PositionedJson.Number(right),
        ["bottom"] = PositionedJson.Number(bottom),
        ["left"]   = PositionedJson.Number(left),
    };

    public override JsonNode? Write(JsonNode? full, string path)
    {
        if (full is not JsonObject map || map.Count != 4)
        {
            throw Undeclared(path, "expected four sides.");
        }

        var values = new double[4];
        for (var index = 0; index < 4; index++)
        {
            if (!PositionedJson.TryNumber(map[Sides[index]], out values[index]))
            {
                throw Undeclared(path, "expected four numeric sides.");
            }
        }

        var (top, right, bottom, left) = (values[0], values[1], values[2], values[3]);
        if (top == right && top == bottom && top == left)
        {
            return PositionedJson.Number(top);
        }

        if (top == bottom && left == right)
        {
            return new JsonObject { ["x"] = PositionedJson.Number(left), ["y"] = PositionedJson.Number(top) };
        }

        var result = new JsonObject();
        for (var index = 0; index < 4; index++)
        {
            if (values[index] != 0)
            {
                result[Sides[index]] = PositionedJson.Number(values[index]);
            }
        }

        return result;
    }
}

internal sealed class Field
{
    public required string Name
    {
        get;
        init;
    }

    public required string FullName
    {
        get;
        init;
    }

    public required Shape Shape
    {
        get;
        init;
    }

    public bool Required
    {
        get;
        init;
    }

    /// <summary>The value an absent property has. Writing omits a property that equals it.</summary>
    public JsonNode? Default
    {
        get;
        init;
    }

    /// <summary>False when the default is only omitted on writing and an absent property stays absent on reading.</summary>
    public bool FillDefault
    {
        get;
        init;
    } = true;

    /// <summary>The value's own properties are written directly in the owner instead of in a nested object.</summary>
    public bool Inline
    {
        get;
        init;
    }

    /// <summary>写入 JSON Schema 的字段说明，供编辑器悬停提示与文档查阅。</summary>
    public string? Description
    {
        get;
        init;
    }
}

internal sealed class ObjectShape(string typeName) : Shape
{
    private readonly List<Field>          _fields = [];
    public           string               TypeName => typeName;
    public           IReadOnlyList<Field> Fields   => _fields;

    /// <summary>写入 JSON Schema 的对象类型说明。</summary>
    public string? Description
    {
        get;
        private set;
    }

    /// <summary>The one property that may be written alone as a bare value when every other property is default.</summary>
    public string? Primary
    {
        get;
        private set;
    }

    public ObjectShape Add(string name, Shape shape, bool required = false, JsonNode? fallback = null,
        string? full = null,
        bool inline = false, bool fill = true, string? description = null)
    {
        _fields.Add(new Field
        {
            Name        = name,
            FullName    = full ?? name,
            Shape       = shape,
            Required    = required,
            Default     = fallback,
            Inline      = inline,
            FillDefault = fill,
            Description = description,
        });
        return this;
    }

    public ObjectShape WithDescription(string description)
    {
        Description = description;
        return this;
    }

    public ObjectShape WithPrimary(string name)
    {
        Primary = name;
        return this;
    }

    public override string Expected => Primary is null ? "an object" : PrimaryField.Shape.Expected + " or an object";
    public override bool   HasRequired => _fields.Any(item => item.Required);
    public          Field  PrimaryField => _fields.Single(item => item.Name == Primary);

    public override IEnumerable<string> Claim(PNode host) =>
        _fields.SelectMany(item => item.Inline ? item.Shape.Claim(host) : [item.Name]);

    public override JsonNode? Read(PNode node, string path, PositionedDocument document) =>
        ReadBody(node, path, document);

    public JsonObject ReadBody(PNode node, string path, PositionedDocument document)
    {
        if (node.Kind == PKind.Object)
        {
            return ReadObject(node, path, document);
        }

        if (Primary is not null && node.Kind is PKind.String or PKind.Number or PKind.Bool)
        {
            return ReadObject(
                new PNode { Kind = PKind.Object, Offset = node.Offset, Properties = [(Primary!, node, node.Offset)] },
                path, document, bare: true);
        }

        throw document.Error(node.Offset, path, $"Expected {Expected}.");
    }

    private JsonObject ReadObject(PNode node, string path, PositionedDocument document, bool bare = false)
    {
        var result = new JsonObject();
        var known  = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in _fields)
        {
            if (field.Inline)
            {
                var claimed = field.Shape.Claim(node).ToHashSet(StringComparer.Ordinal);
                known.UnionWith(claimed);
                var part = new PNode
                {
                    Kind       = PKind.Object,
                    Offset     = node.Offset,
                    Properties = [.. node.Properties.Where(item => claimed.Contains(item.Name))],
                };
                if (part.Properties.Count == 0 && !field.Required)
                {
                    if (field.Default is not null && field.FillDefault)
                    {
                        result[field.FullName] = field.Default.DeepClone();
                    }

                    continue;
                }

                result[field.FullName] = field.Shape.Read(part, path, document);
                continue;
            }

            known.Add(field.Name);
            var value = node.Find(field.Name);
            if (value is null)
            {
                if (field.Required)
                {
                    throw document.Error(node.Offset, path, $"\"{field.Name}\" is required for {typeName}.");
                }

                if (field.Default is not null && field.FillDefault)
                {
                    result[field.FullName] = field.Default.DeepClone();
                }

                continue;
            }

            var valuePath = bare ? path : path + "." + field.Name;
            if (value.Kind == PKind.Null)
            {
                throw document.Error(value.Offset, valuePath, "null is not allowed. Leave the property out instead.");
            }

            result[field.FullName] = field.Shape.Read(value, valuePath, document);
        }

        foreach (var (name, _, offset) in node.Properties)
        {
            if (!known.Contains(name))
            {
                throw document.Error(offset, path,
                    $"\"{name}\" is not a property of {typeName}.{ShapeText.Suggest(name, known)}");
            }
        }

        return result;
    }

    public override JsonNode? Write(JsonNode? full, string path)
    {
        var result = WriteAsObject(full, path);
        if (Primary is not null && result.Count == 1 && result[Primary] is JsonValue only)
        {
            result.Remove(Primary);
            return only;
        }

        return result;
    }

    public override JsonObject WriteAsObject(JsonNode? full, string path)
    {
        if (full is not JsonObject map)
        {
            throw Undeclared(path, $"expected the object form of {typeName}.");
        }

        var result = new JsonObject();
        var used   = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in _fields)
        {
            used.Add(field.FullName);
            var value = map[field.FullName];
            if (value is null)
            {
                if (field.Required && !field.Inline)
                {
                    throw Undeclared(path, $"{typeName} has no \"{field.FullName}\".");
                }

                continue;
            }

            if (!field.Required && field.Default is not null && PositionedJson.Same(value, field.Default))
            {
                continue;
            }

            if (field.Inline)
            {
                foreach (var (name, part) in field.Shape.WriteAsObject(value, path).ToArray())
                {
                    if (result.ContainsKey(name))
                    {
                        throw Undeclared(path, $"{typeName} writes \"{name}\" twice.");
                    }

                    result[name] = part?.DeepClone();
                }
            }
            else
            {
                result[field.Name] = field.Shape.Write(value, path + "." + field.Name);
            }
        }

        foreach (var (name, _) in map)
        {
            if (!used.Contains(name))
            {
                throw Undeclared(path, $"\"{name}\" of {typeName} is not declared in the template file table.");
            }
        }

        return result;
    }

    public override JsonNode? WriteDefault(JsonNode full, string path)
    {
        if (full is not JsonObject map)
        {
            return Write(full, path);
        }

        // 复合对象作为其他字段的默认值时，保留其已声明的默认子项（每个子项仍采用紧凑写法），
        // 避免在 JSON Schema 中被折叠成信息量不足的空对象 {}。
        var result = new JsonObject();
        foreach (var field in _fields)
        {
            var value = map[field.FullName];
            if (value is null)
            {
                continue;
            }

            if (field.Inline)
            {
                foreach (var (name, part) in field.Shape.WriteAsObject(value, path).ToArray())
                {
                    result[name] = part?.DeepClone();
                }
            }
            else
            {
                result[field.Name] = field.Shape.Write(value, path + "." + field.Name);
            }
        }

        return result;
    }
}

internal sealed class Variant
{
    public required string Name
    {
        get;
        init;
    }

    /// <summary>The discriminator value in the serializer's form.</summary>
    public required string FullName
    {
        get;
        init;
    }

    public required ObjectShape Body
    {
        get;
        init;
    }

    /// <summary>Fixed properties the serializer's form carries for this variant, such as a stack's direction.</summary>
    public JsonObject? Constants
    {
        get;
        init;
    }

    /// <summary>The serializer writes this variant as a bare string instead of an object.</summary>
    public bool FullIsString
    {
        get;
        init;
    }
}

/// <summary>
/// A value that is one of several kinds. In a file it is an object with a kind; a kind whose properties are
/// all default may be written as just its name, and one kind may be written as its primary value.
/// </summary>
internal sealed class UnionShape(string typeName, string fullTag, string tag = "kind") : Shape
{
    private readonly List<Variant>          _variants = [];
    public           string                 TypeName => typeName;
    public           string                 Tag      => tag;
    public           IReadOnlyList<Variant> Variants => _variants;

    /// <summary>写入 JSON Schema 的联合类型说明。</summary>
    public string? Description
    {
        get;
        private set;
    }

    /// <summary>The kind that may be written as its primary value alone.</summary>
    public Variant? Shorthand
    {
        get;
        private set;
    }

    public UnionShape WithDescription(string description)
    {
        Description = description;
        return this;
    }

    public UnionShape Add(string name, ObjectShape? body = null, string? full = null, JsonObject? constants = null,
        bool shorthand = false, bool fullIsString = false)
    {
        var variant = new Variant
        {
            Name         = name,
            FullName     = full ?? name,
            Body         = body ?? new ObjectShape(typeName + " " + name),
            Constants    = constants,
            FullIsString = fullIsString,
        };
        _variants.Add(variant);
        if (shorthand)
        {
            Shorthand = variant;
        }

        return this;
    }

    private IEnumerable<string> BareNames =>
        _variants.Where(variant => !variant.Body.HasRequired).Select(variant => variant.Name);

    private string Kinds => string.Join(", ", _variants.Select(variant => "\"" + variant.Name + "\""));

    public override string Expected
    {
        get
        {
            var parts = new List<string>();
            if (Shorthand is not null)
            {
                parts.Add(Shorthand.Body.PrimaryField.Shape.Expected);
            }

            var bare = BareNames.ToArray();
            if (bare.Length != 0)
            {
                parts.Add(string.Join(" or ", bare.Select(name => "\"" + name + "\"")));
            }

            parts.Add($"an object with \"{tag}\"");
            return string.Join(", ", parts);
        }
    }

    public override bool HasRequired => true;

    public override IEnumerable<string> Claim(PNode host)
    {
        var names = new List<string> { tag };
        if (host.Find(tag) is { Kind: PKind.String } kind &&
            _variants.FirstOrDefault(variant => variant.Name == kind.Text) is { } chosen)
        {
            names.AddRange(chosen.Body.Claim(host));
        }

        return names;
    }

    public override JsonNode? Read(PNode node, string path, PositionedDocument document)
    {
        if (node.Kind == PKind.Object)
        {
            var kind = node.Find(tag);
            if (kind is null)
            {
                throw document.Error(node.Offset, path, $"\"{tag}\" is required for {typeName}. Use one of {Kinds}.");
            }

            var chosen = kind.Kind == PKind.String
                ? _variants.FirstOrDefault(variant => variant.Name == kind.Text)
                : null;
            if (chosen is null)
            {
                var written = kind.Kind == PKind.String ? $"\"{kind.Text}\" is not a kind of {typeName}. " : "";
                throw document.Error(kind.Offset, path + "." + tag,
                    $"{written}Use one of {Kinds}.{ShapeText.Suggest(kind.Text, _variants.Select(variant => variant.Name))}");
            }

            var rest = new PNode
            {
                Kind       = PKind.Object,
                Offset     = node.Offset,
                Properties = [.. node.Properties.Where(item => item.Name != tag)]
            };
            return Full(chosen, chosen.Body.ReadBody(rest, path, document), node, path, document);
        }

        if (node.Kind == PKind.String &&
            _variants.FirstOrDefault(variant => variant.Name == node.Text && !variant.Body.HasRequired) is { } bare)
        {
            var empty = new PNode { Kind = PKind.Object, Offset = node.Offset };
            return Full(bare, bare.Body.ReadBody(empty, path, document), node, path, document);
        }

        if (Shorthand is not null && node.Kind is PKind.String or PKind.Number or PKind.Bool)
        {
            try
            {
                return Full(Shorthand, Shorthand.Body.ReadBody(node, path, document), node, path, document);
            }
            catch (TemplateFormatException)
            {
                throw document.Error(node.Offset, path, $"Expected {Expected}.");
            }
        }

        throw document.Error(node.Offset, path, $"Expected {Expected}.");
    }

    private JsonNode Full(Variant variant, JsonObject body, PNode node, string path, PositionedDocument document)
    {
        if (variant.FullIsString)
        {
            return body.Count == 0
                ? JsonValue.Create(variant.FullName)
                : throw document.Error(node.Offset, path, $"\"{variant.Name}\" has no properties.");
        }

        var result = new JsonObject { [fullTag] = variant.FullName };
        if (variant.Constants is not null)
        {
            foreach (var (name, constant) in variant.Constants)
            {
                result[name] = constant?.DeepClone();
            }
        }

        foreach (var (name, part) in body.ToArray())
        {
            body.Remove(name);
            result[name] = part;
        }

        return result;
    }

    public override JsonNode? Write(JsonNode? full, string path)
    {
        var (variant, body) = Split(full, path);
        if (body.Count == 0)
        {
            return JsonValue.Create(variant.Name);
        }

        if (ReferenceEquals(variant, Shorthand) && body.Count == 1 && body[variant.Body.Primary!] is JsonValue only
            && !(only.GetValueKind() == JsonValueKind.String && BareNames.Contains(only.GetValue<string>())))
        {
            body.Remove(variant.Body.Primary!);
            return only;
        }

        return WithTag(variant, body);
    }

    public override JsonObject WriteAsObject(JsonNode? full, string path)
    {
        var (variant, body) = Split(full, path);
        return WithTag(variant, body);
    }

    private JsonObject WithTag(Variant variant, JsonObject body)
    {
        var result = new JsonObject { [tag] = variant.Name };
        foreach (var (name, part) in body.ToArray())
        {
            body.Remove(name);
            result[name] = part;
        }

        return result;
    }

    private (Variant Variant, JsonObject Body) Split(JsonNode? full, string path)
    {
        if (full?.GetValueKind() == JsonValueKind.String)
        {
            var text = full.GetValue<string>();
            var named = _variants.FirstOrDefault(variant => variant.FullIsString && variant.FullName == text)
                        ?? throw Undeclared(path, $"\"{text}\" is not a declared {typeName}.");
            return (named, new JsonObject());
        }

        if (full is not JsonObject map || map[fullTag]?.GetValueKind() != JsonValueKind.String)
        {
            throw Undeclared(path, $"{typeName} has no \"{fullTag}\".");
        }

        var kind = map[fullTag]!.GetValue<string>();
        var variant = _variants.FirstOrDefault(candidate => !candidate.FullIsString && candidate.FullName == kind
                          && (candidate.Constants is null ||
                              candidate.Constants.All(item => PositionedJson.Same(map[item.Key], item.Value))))
                      ?? throw Undeclared(path, $"\"{kind}\" is not a declared {typeName}.");
        var rest = new JsonObject();
        foreach (var (name, value) in map)
        {
            if (name == fullTag || variant.Constants?.ContainsKey(name) == true)
            {
                continue;
            }

            rest[name] = value?.DeepClone();
        }

        return (variant, variant.Body.WriteAsObject(rest, path));
    }
}

internal static class ShapeText
{
    /// <summary>Offers the closest allowed spelling when one is within two edits.</summary>
    public static string Suggest(string? written, IEnumerable<string> allowed)
    {
        if (string.IsNullOrEmpty(written))
        {
            return "";
        }

        var best = allowed.Select(candidate => (candidate, Distance: Distance(written, candidate)))
            .OrderBy(item => item.Distance).FirstOrDefault();
        return best.candidate is not null && best.Distance <= Math.Max(1, Math.Min(2, written.Length / 3))
            ? $" Did you mean \"{best.candidate}\"?"
            : "";
    }

    private static int Distance(string left, string right)
    {
        var previous = new int[right.Length + 1];
        var current  = new int[right.Length + 1];
        for (var column = 0; column <= right.Length; column++)
        {
            previous[column] = column;
        }

        for (var row = 1; row <= left.Length; row++)
        {
            current[0] = row;
            for (var column = 1; column <= right.Length; column++)
            {
                var cost = char.ToLowerInvariant(left[row - 1]) == char.ToLowerInvariant(right[column - 1]) ? 0 : 1;
                current[column] = Math.Min(Math.Min(current[column - 1] + 1, previous[column] + 1),
                    previous[column - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[right.Length];
    }
}
