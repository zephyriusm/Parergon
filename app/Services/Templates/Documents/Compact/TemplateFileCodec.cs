using System.Text.Json.Nodes;

namespace Parergon.App.Services.Templates.Documents.Compact;

/// <summary>
/// Converts between the text of a template file and the serializer's full form of a definition.
/// Reading is strict and reports the line of every problem; writing always produces the same shortest text.
/// </summary>
internal static class TemplateFileCodec
{
    /// <summary>Editors use this property for completion; it carries no design and is not kept.</summary>
    public const string SchemaProperty = "$schema";

    private const string Version = "formatVersion";

    /// <summary>
    /// Reads a template file. The header (id, name and the other library properties) is optional as a whole:
    /// a file without any of them is a bare design.
    /// </summary>
    public static (string? Schema, JsonObject? Header, JsonObject Definition) Read(string text, string? file)
    {
        var (document, schema, root) = ParseRoot(text, file);
        var (headerPart, designPart) = Split(root, TemplateFileShapes.Header);
        var header = headerPart.Properties.Count == 0
            ? null
            : TemplateFileShapes.Header.ReadBody(headerPart, "$", document);
        return (schema, header, TemplateFileShapes.Definition.ReadBody(designPart, "$", document));
    }

    /// <summary>
    /// 读取紧凑格式的用户模板库文件，强制要求包含库头部必填元信息并校验设计体。
    /// </summary>
    public static (string? Schema, JsonObject Header, JsonObject Definition) ReadLibrary(string text, string? file)
    {
        var (document, schema, root) = ParseRoot(text, file);
        var (headerPart, designPart) = Split(root, TemplateFileShapes.LibraryHeader);
        var header = TemplateFileShapes.LibraryHeader.ReadBody(headerPart, "$", document);
        return (schema, header, TemplateFileShapes.Definition.ReadBody(designPart, "$", document));
    }

    public static string Write(string? schema, JsonNode? header, JsonNode definition) =>
        FormatDocument(schema, header, TemplateFileShapes.Header, definition);

    /// <summary>
    /// 将用户模板库文档以紧凑顶层格式写出，省略等于默认值的头部与设计属性。
    /// </summary>
    public static string WriteLibrary(JsonNode header, JsonNode definition) =>
        FormatDocument(null, header, TemplateFileShapes.LibraryHeader, definition);

    private static (PositionedDocument Document, string? Schema, PNode Root) ParseRoot(string text, string? file)
    {
        var document = PositionedJson.Parse(text, file);
        var root     = document.Root;
        if (root.Kind != PKind.Object)
        {
            throw document.Error(root.Offset, "$", "A template file is one JSON object.");
        }

        var schema = root.Find(SchemaProperty);
        if (schema is { Kind: not PKind.String })
        {
            throw document.Error(schema.Offset, "$." + SchemaProperty, "Expected the schema location as text.");
        }

        return (document, schema?.Text, root);
    }

    private static (PNode HeaderPart, PNode DesignPart) Split(PNode root, ObjectShape headerShape)
    {
        var headerNames = headerShape.Claim(root).ToHashSet(StringComparer.Ordinal);

        PNode Part(Func<string, bool> keep) => new()
        {
            Kind       = PKind.Object,
            Offset     = root.Offset,
            Properties = [.. root.Properties.Where(item => item.Name != SchemaProperty && keep(item.Name))],
        };

        return (Part(headerNames.Contains), Part(name => !headerNames.Contains(name)));
    }

    private static string FormatDocument(string? schema, JsonNode? header, ObjectShape headerShape, JsonNode definition)
    {
        var design = TemplateFileShapes.Definition.WriteAsObject(definition, "$");
        ChildrenLast(design);
        var root = new JsonObject();
        if (schema is not null)
        {
            root[SchemaProperty] = schema;
        }

        Move(design, root, Version);
        if (header is not null)
        {
            var head = headerShape.WriteAsObject(header, "$");
            foreach (var (name, _) in head.ToArray())
            {
                Move(head, root, name);
            }
        }

        foreach (var (name, _) in design.ToArray())
        {
            Move(design, root, name);
        }

        return PositionedJson.Format(root);
    }

    private static void Move(JsonObject from, JsonObject to, string name)
    {
        var value = from[name];
        from.Remove(name);
        to[name] = value;
    }

    /// <summary>What an object contains reads best after what it is, so nested content is written last.</summary>
    private static void ChildrenLast(JsonNode? node)
    {
        if (node is JsonArray list)
        {
            foreach (var item in list)
            {
                ChildrenLast(item);
            }
        }
        else if (node is JsonObject map)
        {
            foreach (var name in new[] { "children", "root" })
            {
                if (map[name] is { } nested)
                {
                    map.Remove(name);
                    map[name] = nested;
                }
            }

            foreach (var (_, value) in map.ToArray())
            {
                ChildrenLast(value);
            }
        }
    }
}
