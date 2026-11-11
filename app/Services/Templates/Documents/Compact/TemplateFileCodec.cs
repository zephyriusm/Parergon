using System.Text.Json.Nodes;

namespace Parergon.App.Services.Templates.Documents.Compact;

/// <summary>
/// Converts between the text of a template file and the serializer's full form of a definition.
/// Reading is strict and reports the line of every problem; writing always produces the same shortest text.
/// </summary>
internal static class TemplateFileCodec {
    /// <summary>Editors use this property for completion; it carries no design and is not kept.</summary>
    public const string SchemaProperty = "$schema";

    public static JsonObject ReadDefinition(string text, string? file) {
        var document = PositionedJson.Parse(text, file);
        var root = document.Root;
        if (root.Kind != PKind.Object) throw document.Error(root.Offset, "$", "A template file is one JSON object.");
        if (root.Find(SchemaProperty) is { } schema) {
            if (schema.Kind != PKind.String) throw document.Error(schema.Offset, "$." + SchemaProperty, "Expected the schema location as text.");
            root = new PNode { Kind = PKind.Object, Offset = root.Offset, Properties = [.. root.Properties.Where(item => item.Name != SchemaProperty)] };
        }
        return TemplateFileShapes.Definition.ReadBody(root, "$", document);
    }

    public static string WriteDefinition(JsonNode full) {
        var root = TemplateFileShapes.Definition.WriteAsObject(full, "$");
        ChildrenLast(root);
        return PositionedJson.Format(root);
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
