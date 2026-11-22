using System.Text.Json.Nodes;

namespace Parergon.App.Services.Templates.Documents.Compact;

/// <summary>
/// Describes the template file as JSON Schema (draft-07), generated from the same table that reads and
/// writes it. Editors use it for completion and immediate checking; the reader stays the authority.
/// </summary>
internal static class TemplateFileSchema
{
    public const string Dialect = "http://json-schema.org/draft-07/schema#";

    public static string Generate()
    {
        var context = new Context();
        var root = Flatten(TemplateFileShapes.Definition, context).Single();
        var header = Flatten(TemplateFileShapes.Header, context).Single();
        var properties = new JsonObject { [TemplateFileCodec.SchemaProperty] = new JsonObject { ["type"] = "string" } };
        var dependencies = new JsonObject();
        Take(root.Properties, properties, "formatVersion");
        foreach (var (name, schema) in header.Properties.ToArray())
        {
            Take(header.Properties, properties, name);
            // The header is all or nothing: any of its properties requires the ones a header must have.
            dependencies[name] = new JsonArray([
                .. header.Required.Where(required => required != name).Select(required => (JsonNode)required)
            ]);
        }

        foreach (var (name, _) in root.Properties.ToArray())
        {
            Take(root.Properties, properties, name);
        }

        var document = new JsonObject
        {
            ["$schema"]              = Dialect,
            ["title"]                = "Parergon template",
            ["description"]          = "Generated from the template file table. Do not edit by hand.",
            ["type"]                 = "object",
            ["properties"]           = properties,
            ["required"]             = new JsonArray([.. root.Required.Select(name => (JsonNode)name)]),
            ["dependencies"]         = dependencies,
            ["additionalProperties"] = false,
            ["definitions"]          = context.Definitions(),
        };
        return PositionedJson.Format(document, 120);
    }

    private static void Take(JsonObject from, JsonObject to, string name)
    {
        var value = from[name];
        from.Remove(name);
        to[name] = value;
    }

    private sealed class Context
    {
        private readonly SortedDictionary<string, JsonNode?> _definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<Shape, string>           _names       = new(ReferenceEqualityComparer.Instance);

        public JsonNode Define(Shape shape, string typeName, Func<JsonNode> build)
        {
            if (!_names.TryGetValue(shape, out var name))
            {
                name = Slug(typeName);
                if (_definitions.ContainsKey(name))
                {
                    throw new InvalidOperationException($"Two shapes are both called '{typeName}'.");
                }

                _names.Add(shape, name);
                _definitions[name] = null;
                _definitions[name] = build();
            }

            return new JsonObject { ["$ref"] = "#/definitions/" + name };
        }

        public JsonObject Definitions() => new(_definitions.Select(item => KeyValuePair.Create(item.Key, item.Value)));

        private static string Slug(string typeName)
        {
            var words = typeName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(word => word is not ("a" or "an" or "the")).ToArray();
            return string.Concat(words.Select((word, index) =>
                index == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..]));
        }
    }

    private sealed record Flat(JsonObject Properties, List<string> Required);

    private static JsonNode Schema(Shape shape, Context context)
    {
        switch (shape)
        {
            case LazyShape lazy:
                return Schema(lazy.Target, context);
            case NumberShape number:
                return new JsonObject { ["type"] = number.Integer ? "integer" : "number" };
            case ConstantShape constant:
                return new JsonObject { ["const"] = constant.Value };
            case BoolShape:
                return new JsonObject { ["type"] = "boolean" };
            case StringShape text:
                var result = new JsonObject { ["type"] = "string" };
                if (text.Pattern is not null)
                {
                    result["pattern"] = text.Pattern;
                }

                return result;
            case EnumShape values:
                return new JsonObject { ["enum"] = new JsonArray([.. values.Values.Select(value => (JsonNode)value)]) };
            case WeightShape:
                // The names are what a file should use; a number is what files written before the tiers hold.
                return AnyOf([
                    new JsonObject
                    {
                        ["enum"] = new JsonArray([.. WeightShape.Names.Select(value => (JsonNode)value)])
                    },
                    new JsonObject { ["type"] = "integer" },
                ]);
            case ArrayShape list:
                return new JsonObject { ["type"] = "array", ["items"] = Schema(list.Item, context) };
            case ChoiceShape choice:
                return AnyOf(choice.Choices.Select(item => Schema(item.Shape, context)));
            case InheritOrShape inherit:
                return AnyOf([
                    Schema(inherit.Value, context),
                    Closed(new Flat(new JsonObject { ["kind"] = new JsonObject { ["const"] = "inherit" } }, ["kind"]))
                ]);
            case InsetsShape:

                JsonObject Sides(params string[] names) => Closed(new Flat(
                    new JsonObject(names.Select(name =>
                        KeyValuePair.Create(name, (JsonNode?)new JsonObject { ["type"] = "number" }))), []));

                return AnyOf([
                    new JsonObject { ["type"] = "number" }, Sides("x", "y"), Sides("top", "right", "bottom", "left")
                ]);
            case ObjectShape map:
                return context.Define(map, map.TypeName, () =>
                {
                    var forms = Flatten(map, context).Select(flat => (JsonNode)Closed(flat)).ToList();
                    if (map.Primary is not null && Scalar(map.PrimaryField.Shape, context) is { } bare)
                    {
                        forms.Insert(0, bare);
                    }

                    return AnyOf(forms);
                });
            case UnionShape union:
                return context.Define(union, union.TypeName, () =>
                {
                    var forms = new List<JsonNode>();
                    var bareNames = union.Variants.Where(variant => !variant.Body.HasRequired)
                        .Select(variant => (JsonNode)variant.Name).ToArray();
                    if (bareNames.Length != 0)
                    {
                        forms.Add(new JsonObject { ["enum"] = new JsonArray(bareNames) });
                    }

                    if (union.Shorthand is { } shorthand && Scalar(shorthand.Body.PrimaryField.Shape, context) is
                            { } bare)
                    {
                        forms.Add(bare);
                    }

                    forms.AddRange(Flatten(union, context).Select(flat => (JsonNode)Closed(flat)));
                    return AnyOf(forms);
                });
            default:
                throw new InvalidOperationException("No schema is declared for " + shape.GetType().Name + ".");
        }
    }

    /// <summary>The schema of the forms a shape has that are not objects, which is what a bare primary value may be.</summary>
    private static JsonNode? Scalar(Shape shape, Context context) => shape switch
    {
        LazyShape lazy => Scalar(lazy.Target, context),
        NumberShape or BoolShape or StringShape or EnumShape or ConstantShape or WeightShape => Schema(shape, context),
        ChoiceShape choice => choice.Choices.Where(item => item.Kind is PKind.String or PKind.Number or PKind.Bool)
                .Select(item => Schema(item.Shape, context)).ToArray()
            is { Length: > 0 } scalars
            ? AnyOf(scalars)
            : null,
        _ => null,
    };

    /// <summary>Every complete set of properties an object form may have; inline kinds multiply the sets.</summary>
    private static List<Flat> Flatten(Shape shape, Context context)
    {
        switch (shape)
        {
            case LazyShape lazy:
                return Flatten(lazy.Target, context);
            case UnionShape union:
                var all = new List<Flat>();
                foreach (var variant in union.Variants)
                {
                    foreach (var flat in Flatten(variant.Body, context))
                    {
                        var properties = new JsonObject { [union.Tag] = new JsonObject { ["const"] = variant.Name } };
                        foreach (var (name, schema) in flat.Properties.ToArray())
                        {
                            Take(flat.Properties, properties, name);
                        }

                        all.Add(new Flat(properties, [union.Tag, .. flat.Required]));
                    }
                }

                return all;
            case ObjectShape map:
                var sets = new List<Flat> { new(new JsonObject(), []) };
                foreach (var field in map.Fields)
                {
                    if (!field.Inline)
                    {
                        foreach (var set in sets)
                        {
                            set.Properties[field.Name] = Schema(field.Shape, context);
                            if (field.Required)
                            {
                                set.Required.Add(field.Name);
                            }
                        }

                        continue;
                    }

                    var next = new List<Flat>();
                    foreach (var set in sets)
                    {
                        foreach (var part in Flatten(field.Shape, context))
                        {
                            var properties = (JsonObject)set.Properties.DeepClone();
                            foreach (var (name, schema) in part.Properties)
                            {
                                properties[name] = schema?.DeepClone();
                            }

                            // An optional inline part may be left out entirely, so nothing in it is required.
                            next.Add(new Flat(properties,
                                field.Required ? [.. set.Required, .. part.Required] : [.. set.Required]));
                        }
                    }

                    sets = next;
                }

                return sets;
            default:
                throw new InvalidOperationException(shape.GetType().Name + " has no object form.");
        }
    }

    private static JsonObject Closed(Flat flat)
    {
        var result = new JsonObject { ["type"] = "object", ["properties"] = flat.Properties.DeepClone() };
        if (flat.Required.Count != 0)
        {
            result["required"] = new JsonArray([.. flat.Required.Select(name => (JsonNode)name)]);
        }

        result["additionalProperties"] = false;
        return result;
    }

    private static JsonNode AnyOf(IEnumerable<JsonNode> forms)
    {
        var list = forms.ToArray();
        return list.Length == 1 ? list[0] : new JsonObject { ["anyOf"] = new JsonArray(list) };
    }
}
