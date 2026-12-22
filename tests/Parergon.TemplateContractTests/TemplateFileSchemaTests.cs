using System.Text.Json;
using System.Text.RegularExpressions;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Documents.Compact;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>The published JSON Schema is generated from the reader's own table and agrees with the reader.</summary>
public sealed class TemplateFileSchemaTests
{
    private readonly        TemplateDocumentSerializer _serializer = new();
    private static readonly string                     Generated   = TemplateDocumentSerializer.TemplateFileSchema();

    private static string Templates => Path.Combine(AppContext.BaseDirectory, "templates");

    [Fact]
    public void The_published_schema_is_exactly_what_the_table_generates()
    {
        var path = Path.Combine(Templates, "template.schema.json");
        if (!File.Exists(path))
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "templates", "template.schema.json")))
            {
                directory = directory.Parent;
            }

            Assert.NotNull(directory);
            path = Path.Combine(directory.FullName, "templates", "template.schema.json");
        }

        if (Environment.GetEnvironmentVariable("PARERGON_WRITE_SCHEMA") is { Length: > 0 } root)
        {
            File.WriteAllText(Path.Combine(root, "templates", "template.schema.json"), Generated);
        }

        Assert.Equal(Generated, File.ReadAllText(path).ReplaceLineEndings("\n"));
        using var schema = JsonDocument.Parse(Generated);
        Assert.Equal("http://json-schema.org/draft-07/schema#", schema.RootElement.GetProperty("$schema").GetString());
    }

    [Fact]
    public void Every_default_value_declared_in_the_schema_satisfies_its_own_schema()
    {
        using var schema = JsonDocument.Parse(Generated);
        var       count  = 0;

        void Walk(JsonElement node, string path)
        {
            if (node.ValueKind == JsonValueKind.Object)
            {
                if (node.TryGetProperty("default", out var fallback))
                {
                    count++;
                    Assert.Null(Check(node, fallback, schema.RootElement, path));
                }

                foreach (var property in node.EnumerateObject())
                {
                    if (property.Name != "default")
                    {
                        Walk(property.Value, path + "." + property.Name);
                    }
                }
            }
            else if (node.ValueKind == JsonValueKind.Array)
            {
                var index = 0;
                foreach (var item in node.EnumerateArray())
                {
                    Walk(item, path + "[" + index++ + "]");
                }
            }
        }

        Walk(schema.RootElement, "$");
        Assert.True(count >= 30, $"Expected schema defaults to be emitted, found {count}.");
    }

    [Fact]
    public void The_annotated_template_reference_is_valid_and_covers_all_declared_shapes()
    {
        var root          = RepositoryRoot();
        var referencePath = Path.Combine(root, "docs", "template-reference.jsonc");
        Assert.True(File.Exists(referencePath), $"Missing reference file: {referencePath}");

        var rawText = File.ReadAllText(referencePath);
        using var parsed = JsonDocument.Parse(rawText,
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = false });
        var plainJson = JsonSerializer.Serialize(parsed.RootElement);

        // 1. 严格通过 JSON Schema 校验（包含数值范围与必填约束）。
        Assert.Null(Validate(plainJson));

        // 2. 严格通过紧凑读取器与完整语义校验，并验证规范化往返哈希一致。
        var file = _serializer.DeserializeTemplateFile(plainJson, referencePath);
        Assert.Equal("../templates/template.schema.json", file.Schema);
        Assert.NotNull(file.Header);
        var canonical = _serializer.SerializeTemplateFile(file);
        Assert.Null(Validate(canonical));
        var roundTrip = _serializer.DeserializeTemplateFile(canonical, referencePath);
        Assert.Equal(_serializer.ComputeContentHash(file.Definition),
            _serializer.ComputeContentHash(roundTrip.Definition));

        // 3. 精确追踪覆盖率：参考文件须覆盖声明表中的全部非内联字段与全部联合变体。
        var expectedFields   = new HashSet<string>(StringComparer.Ordinal);
        var expectedVariants = new HashSet<string>(StringComparer.Ordinal);
        CollectDeclaredCoverage(TemplateFileShapes.Header, "Header", expectedFields, expectedVariants,
            new HashSet<Shape>(ReferenceEqualityComparer.Instance));
        CollectDeclaredCoverage(TemplateFileShapes.Definition, "Definition", expectedFields, expectedVariants,
            new HashSet<Shape>(ReferenceEqualityComparer.Instance));

        var seenFields   = new HashSet<string>(StringComparer.Ordinal);
        var seenVariants = new HashSet<string>(StringComparer.Ordinal);
        var seenInherit  = false;
        var seenInsets   = new HashSet<string>(StringComparer.Ordinal);
        TrackCoverage(TemplateFileShapes.Header, parsed.RootElement, "Header", seenFields, seenVariants,
            ref seenInherit, seenInsets);
        TrackCoverage(TemplateFileShapes.Definition, parsed.RootElement, "Definition", seenFields, seenVariants,
            ref seenInherit, seenInsets);

        var missingFields   = expectedFields.Except(seenFields).Order(StringComparer.Ordinal).ToArray();
        var missingVariants = expectedVariants.Except(seenVariants).Order(StringComparer.Ordinal).ToArray();
        Assert.True(missingFields.Length == 0,
            "docs/template-reference.jsonc 缺少声明字段覆盖: " + string.Join(", ", missingFields));
        Assert.True(missingVariants.Length == 0,
            "docs/template-reference.jsonc 缺少联合变体覆盖: " + string.Join(", ", missingVariants));
        Assert.True(seenInherit, "docs/template-reference.jsonc 应包含 { \"kind\": \"inherit\" } 用法示例。");
        Assert.Equal(["axes", "scalar", "sides"], seenInsets.Order(StringComparer.Ordinal).ToArray());
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Parergon.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }

    private static void CollectDeclaredCoverage(Shape shape, string owner, HashSet<string> fields,
        HashSet<string> variants, HashSet<Shape> visited)
    {
        if (shape is LazyShape lazy)
        {
            CollectDeclaredCoverage(lazy.Target, owner, fields, variants, visited);
            return;
        }

        if (!visited.Add(shape))
        {
            return;
        }

        switch (shape)
        {
            case ObjectShape map:
                var scope = owner == map.TypeName ? owner : $"{owner}/{map.TypeName}";
                foreach (var field in map.Fields)
                {
                    if (field.Inline)
                    {
                        CollectDeclaredCoverage(field.Shape, scope, fields, variants, visited);
                    }
                    else
                    {
                        fields.Add($"{map.TypeName}.{field.Name}");
                        CollectDeclaredCoverage(field.Shape, field.Name, fields, variants, visited);
                    }
                }

                break;
            case UnionShape union:
                foreach (var variant in union.Variants)
                {
                    variants.Add($"{union.TypeName}:{variant.Name}");
                    CollectDeclaredCoverage(variant.Body, $"{union.TypeName}:{variant.Name}", fields, variants,
                        visited);
                }

                break;
            case ArrayShape list:
                CollectDeclaredCoverage(list.Item, owner, fields, variants, visited);
                break;
            case ChoiceShape choice:
                foreach (var (_, inner) in choice.Choices)
                {
                    CollectDeclaredCoverage(inner, owner, fields, variants, visited);
                }

                break;
            case InheritOrShape inherit:
                CollectDeclaredCoverage(inherit.Value, owner, fields, variants, visited);
                break;
        }
    }

    private static void TrackCoverage(Shape shape, JsonElement element, string owner, HashSet<string> fields,
        HashSet<string> variants, ref bool seenInherit, HashSet<string> seenInsets)
    {
        switch (shape)
        {
            case LazyShape lazy:
                TrackCoverage(lazy.Target, element, owner, fields, variants, ref seenInherit, seenInsets);
                return;
            case InheritOrShape inherit:
                if (element.ValueKind == JsonValueKind.Object
                    && element.TryGetProperty("kind", out var kindProp)
                    && kindProp.ValueKind == JsonValueKind.String
                    && kindProp.GetString() == "inherit")
                {
                    seenInherit = true;
                }
                else
                {
                    TrackCoverage(inherit.Value, element, owner, fields, variants, ref seenInherit, seenInsets);
                }

                return;
            case InsetsShape:
                if (element.ValueKind == JsonValueKind.Number)
                {
                    seenInsets.Add("scalar");
                }
                else if (element.ValueKind == JsonValueKind.Object)
                {
                    seenInsets.Add(element.TryGetProperty("x", out _) || element.TryGetProperty("y", out _)
                        ? "axes"
                        : "sides");
                }

                return;
            case ArrayShape list when element.ValueKind == JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    TrackCoverage(list.Item, item, owner, fields, variants, ref seenInherit, seenInsets);
                }

                return;
            case ChoiceShape choice:
                var pkind = element.ValueKind switch
                {
                    JsonValueKind.Object => PKind.Object,
                    JsonValueKind.Array => PKind.Array,
                    JsonValueKind.String => PKind.String,
                    JsonValueKind.Number => PKind.Number,
                    JsonValueKind.True or JsonValueKind.False => PKind.Bool,
                    _ => PKind.Null,
                };
                foreach (var (candidateKind, inner) in choice.Choices)
                {
                    if (candidateKind == pkind)
                    {
                        TrackCoverage(inner, element, owner, fields, variants, ref seenInherit, seenInsets);
                        break;
                    }
                }

                return;
            case ObjectShape map:
                if (element.ValueKind == JsonValueKind.Object)
                {
                    foreach (var field in map.Fields)
                    {
                        if (field.Inline)
                        {
                            TrackCoverage(field.Shape, element, map.TypeName, fields, variants, ref seenInherit,
                                seenInsets);
                        }
                        else if (element.TryGetProperty(field.Name, out var child))
                        {
                            fields.Add($"{map.TypeName}.{field.Name}");
                            TrackCoverage(field.Shape, child, field.Name, fields, variants, ref seenInherit,
                                seenInsets);
                        }
                    }
                }
                else if (map.Primary is not null)
                {
                    fields.Add($"{map.TypeName}.{map.Primary}");
                    TrackCoverage(map.PrimaryField.Shape, element, map.Primary, fields, variants, ref seenInherit,
                        seenInsets);
                }

                return;
            case UnionShape union:
                if (element.ValueKind == JsonValueKind.Object
                    && element.TryGetProperty(union.Tag, out var tagProp)
                    && tagProp.ValueKind == JsonValueKind.String)
                {
                    var name    = tagProp.GetString();
                    var variant = union.Variants.FirstOrDefault(item => item.Name == name);
                    if (variant is not null)
                    {
                        variants.Add($"{union.TypeName}:{variant.Name}");
                        TrackCoverage(variant.Body, element, variant.Name, fields, variants, ref seenInherit,
                            seenInsets);
                    }
                }
                else if (element.ValueKind == JsonValueKind.String)
                {
                    var text = element.GetString();
                    var bare = union.Variants.FirstOrDefault(item => item.Name == text && !item.Body.HasRequired);
                    if (bare is not null)
                    {
                        variants.Add($"{union.TypeName}:{bare.Name}");
                    }
                    else if (union.Shorthand is { } shorthand)
                    {
                        variants.Add($"{union.TypeName}:{shorthand.Name}");
                        TrackCoverage(shorthand.Body, element, shorthand.Name, fields, variants, ref seenInherit,
                            seenInsets);
                    }
                }
                else if (union.Shorthand is { } shorthand)
                {
                    variants.Add($"{union.TypeName}:{shorthand.Name}");
                    TrackCoverage(shorthand.Body, element, shorthand.Name, fields, variants, ref seenInherit,
                        seenInsets);
                }

                return;
        }
    }

    [Theory]
    [MemberData(nameof(TemplateFileFormatTests.Bundled), MemberType = typeof(TemplateFileFormatTests))]
    public void A_bundled_template_names_the_schema_and_satisfies_it(string name)
    {
        var text = File.ReadAllText(Path.Combine(Templates, name, "template.json"));
        Assert.Equal("../template.schema.json", _serializer.DeserializeTemplateFile(text).Schema);
        Assert.Null(Validate(text));
    }

    [Fact]
    public void Everything_the_writer_produces_satisfies_the_schema()
    {
        var random = new Random(4711);
        for (var round = 0; round < 200; round++)
        {
            var text = _serializer.SerializeDefinition(TemplateFileFormatTests.Generate(random));
            Assert.True(Validate(text) is null, "round " + round + ": " + Validate(text) + "\n" + text);
        }
    }

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void What_the_reader_rejects_the_schema_rejects_too(string valid, string broken, string problem, string hint)
    {
        _ = hint;
        // Writing a key twice is not something JSON Schema can see.
        if (problem.Contains("written twice", StringComparison.Ordinal))
        {
            return;
        }

        var text = TemplateFileFormatTests.Base.Replace(valid, broken, StringComparison.Ordinal);
        Assert.Throws<TemplateFormatException>(() => _serializer.DeserializeDefinition(text));
        Assert.NotNull(Validate(text));
        Assert.Null(Validate(TemplateFileFormatTests.Base));
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void Every_short_and_long_form_the_reader_accepts_satisfies_the_schema(string shortForm, string longForm,
        bool same, string? replaces)
    {
        _ = same;
        foreach (var form in new[] { shortForm, longForm })
        {
            Assert.Null(
                Validate(TemplateFileFormatTests.Base.Replace(replaces ?? shortForm, form, StringComparison.Ordinal)));
        }
    }

    // The samples are the ones the format tests use, so a case added there is checked against the schema too.
    public static TheoryData<string, string, string, string> Mistakes()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var row in Rows(
                     nameof(TemplateFileFormatTests.A_mistake_is_reported_with_its_line_and_what_was_expected), 4))
        {
            data.Add((string)row[0]!, (string)row[1]!, (string)row[2]!, (string)row[3]!);
        }

        return data;
    }

    public static TheoryData<string, string, bool, string?> Forms()
    {
        var data = new TheoryData<string, string, bool, string?>();
        foreach (var row in Rows(nameof(TemplateFileFormatTests.A_short_form_and_its_long_form_are_the_same_template),
                     4))
        {
            data.Add((string)row[0]!, (string)row[1]!, row[2] as bool? ?? true, (string?)row[3]);
        }

        return data;
    }

    private static IEnumerable<object?[]> Rows(string method, int width) =>
        typeof(TemplateFileFormatTests).GetMethod(method)!.GetCustomAttributes(typeof(InlineDataAttribute), false)
            .Cast<InlineDataAttribute>()
            .Select(attribute => attribute.Data.Concat(new object?[width]).Take(width).ToArray());

    private static string? Validate(string text)
    {
        using var schema   = JsonDocument.Parse(Generated);
        using var document = JsonDocument.Parse(text);
        return Check(schema.RootElement, document.RootElement, schema.RootElement, "$");
    }

    /// <summary>
    /// A small draft-07 validator for the keywords the generated schema uses. It follows the JSON Schema
    /// rules, not the reader's table, so agreement between the two is a real check.
    /// </summary>
    private static string? Check(JsonElement schema, JsonElement value, JsonElement root, string path)
    {
        foreach (var keyword in schema.EnumerateObject())
        {
            switch (keyword.Name)
            {
                case "$ref":
                    var target = root;
                    foreach (var part in keyword.Value.GetString()!.TrimStart('#', '/').Split('/'))
                    {
                        target = target.GetProperty(part);
                    }

                    if (Check(target, value, root, path) is { } referenced)
                    {
                        return referenced;
                    }

                    break;
                case "type":
                    var matches = keyword.Value.GetString() switch
                    {
                        "object" => value.ValueKind == JsonValueKind.Object,
                        "array" => value.ValueKind == JsonValueKind.Array,
                        "string" => value.ValueKind == JsonValueKind.String,
                        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                        "number" => value.ValueKind == JsonValueKind.Number,
                        "integer" => value.ValueKind == JsonValueKind.Number &&
                                     value.GetDouble() == Math.Floor(value.GetDouble()),
                        var other => throw new InvalidOperationException("Unsupported type " + other),
                    };
                    if (!matches)
                    {
                        return path + ": expected " + keyword.Value.GetString();
                    }

                    break;
                case "const":
                    if (!Same(keyword.Value, value))
                    {
                        return path + ": expected " + keyword.Value.GetRawText();
                    }

                    break;
                case "enum":
                    if (!keyword.Value.EnumerateArray().Any(item => Same(item, value)))
                    {
                        return path + ": not an allowed value";
                    }

                    break;
                case "pattern":
                    if (value.ValueKind == JsonValueKind.String &&
                        !Regex.IsMatch(value.GetString()!, keyword.Value.GetString()!))
                    {
                        return path + ": pattern";
                    }

                    break;
                case "minimum":
                    if (value.ValueKind == JsonValueKind.Number && value.GetDouble() < keyword.Value.GetDouble())
                    {
                        return path + ": below minimum " + keyword.Value.GetRawText();
                    }

                    break;
                case "exclusiveMinimum":
                    if (value.ValueKind == JsonValueKind.Number && value.GetDouble() <= keyword.Value.GetDouble())
                    {
                        return path + ": not greater than " + keyword.Value.GetRawText();
                    }

                    break;
                case "maximum":
                    if (value.ValueKind == JsonValueKind.Number && value.GetDouble() > keyword.Value.GetDouble())
                    {
                        return path + ": above maximum " + keyword.Value.GetRawText();
                    }

                    break;
                case "minItems":
                    if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() < keyword.Value.GetInt32())
                    {
                        return path + ": fewer than " + keyword.Value.GetRawText() + " items";
                    }

                    break;
                case "items":
                    if (value.ValueKind != JsonValueKind.Array)
                    {
                        break;
                    }

                    var index = 0;
                    foreach (var item in value.EnumerateArray())
                    {
                        if (Check(keyword.Value, item, root, path + "[" + index++ + "]") is { } inner)
                        {
                            return inner;
                        }
                    }

                    break;
                case "properties":
                    if (value.ValueKind != JsonValueKind.Object)
                    {
                        break;
                    }

                    foreach (var property in value.EnumerateObject())
                    {
                        if (keyword.Value.TryGetProperty(property.Name, out var declared)
                            && Check(declared, property.Value, root, path + "." + property.Name) is { } inner)
                        {
                            return inner;
                        }
                    }

                    break;
                case "additionalProperties":
                    if (value.ValueKind != JsonValueKind.Object || keyword.Value.ValueKind != JsonValueKind.False)
                    {
                        break;
                    }

                    foreach (var property in value.EnumerateObject())
                    {
                        if (!schema.TryGetProperty("properties", out var known) ||
                            !known.TryGetProperty(property.Name, out _))
                        {
                            return path + ": unknown " + property.Name;
                        }
                    }

                    break;
                case "required":
                    if (value.ValueKind != JsonValueKind.Object)
                    {
                        break;
                    }

                    foreach (var name in keyword.Value.EnumerateArray())
                    {
                        if (!value.TryGetProperty(name.GetString()!, out _))
                        {
                            return path + ": missing " + name.GetString();
                        }
                    }

                    break;
                case "dependencies":
                    if (value.ValueKind != JsonValueKind.Object)
                    {
                        break;
                    }

                    foreach (var dependency in keyword.Value.EnumerateObject())
                    {
                        if (!value.TryGetProperty(dependency.Name, out _))
                        {
                            continue;
                        }

                        foreach (var name in dependency.Value.EnumerateArray())
                        {
                            if (!value.TryGetProperty(name.GetString()!, out _))
                            {
                                return path + ": " + dependency.Name + " needs " + name.GetString();
                            }
                        }
                    }

                    break;
                case "anyOf":
                    if (keyword.Value.EnumerateArray().All(option => Check(option, value, root, path) is not null))
                    {
                        return path + ": matches no allowed form";
                    }

                    break;
                case "$schema" or "title" or "description" or "default" or "definitions":
                    break;
                default:
                    throw new InvalidOperationException("The schema uses a keyword this test does not check: " +
                                                        keyword.Name);
            }
        }

        return null;
    }

    private static bool Same(JsonElement left, JsonElement right) => left.ValueKind == right.ValueKind &&
                                                                     left.ValueKind switch
                                                                     {
                                                                         JsonValueKind.String => left.GetString() ==
                                                                             right.GetString(),
                                                                         JsonValueKind.Number => left.GetDouble() ==
                                                                             right.GetDouble(),
                                                                         _ => left.GetRawText() == right.GetRawText(),
                                                                     };
}
