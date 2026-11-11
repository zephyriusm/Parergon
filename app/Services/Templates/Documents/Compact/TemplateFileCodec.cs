using System.Text.Json.Nodes;

namespace Parergon.App.Services.Templates.Documents.Compact;

/// <summary>
/// Converts between the text of a template file and the serializer's full form of a definition.
/// Reading is strict and reports the line of every problem; writing always produces the same shortest text.
/// </summary>
internal static class TemplateFileCodec {
    /// <summary>Editors use this property for completion; it carries no design and is not kept.</summary>
    public const string SchemaProperty = "$schema";
    private const string Version = "formatVersion";

    /// <summary>
    /// Reads a template file. The header (id, name and the other library properties) is optional as a whole:
    /// a file without any of them is a bare design.
    /// </summary>
    public static (string? Schema, JsonObject? Header, JsonObject Definition) Read(string text, string? file) {
        var document = PositionedJson.Parse(text, file);
        var root = document.Root;
        if (root.Kind != PKind.Object) throw document.Error(root.Offset, "$", "A template file is one JSON object.");
        var schema = root.Find(SchemaProperty);
        if (schema is { Kind: not PKind.String }) {
            throw document.Error(schema.Offset, "$." + SchemaProperty, "Expected the schema location as text.");
        }
        var headerNames = TemplateFileShapes.Header.Claim(root).ToHashSet(StringComparer.Ordinal);
        PNode Part(Func<string, bool> keep) => new() {
            Kind = PKind.Object, Offset = root.Offset, Properties = [.. root.Properties.Where(item => item.Name != SchemaProperty && keep(item.Name))],
        };
        var headerPart = Part(headerNames.Contains);
        var header = headerPart.Properties.Count == 0 ? null : TemplateFileShapes.Header.ReadBody(headerPart, "$", document);
        return (schema?.Text, header, TemplateFileShapes.Definition.ReadBody(Part(name => !headerNames.Contains(name)), "$", document));
    }

    public static string Write(string? schema, JsonNode? header, JsonNode definition) {
        var design = TemplateFileShapes.Definition.WriteAsObject(definition, "$");
        ChildrenLast(design);
        var root = new JsonObject();
        if (schema is not null) root[SchemaProperty] = schema;
        Move(design, root, Version);
        if (header is not null) {
            var head = TemplateFileShapes.Header.WriteAsObject(header, "$");
            foreach (var (name, _) in head.ToArray()) Move(head, root, name);
        }
        foreach (var (name, _) in design.ToArray()) Move(design, root, name);
        return PositionedJson.Format(root);
    }

    private static void Move(JsonObject from, JsonObject to, string name) {
        var value = from[name];
        from.Remove(name);
        to[name] = value;
    }

    /// <summary>What an object contains reads best after what it is, so nested content is written last.</summary>
    private static void ChildrenLast(JsonNode? node) {
        if (node is JsonArray list) {
            foreach (var item in list) ChildrenLast(item);
        } else if (node is JsonObject map) {
            foreach (var name in new[] { "children", "root" }) {
                if (map[name] is { } nested) {
                    map.Remove(name);
                    map[name] = nested;
                }
            }
            foreach (var (_, value) in map.ToArray()) ChildrenLast(value);
        }
    }
}
