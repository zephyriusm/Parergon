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
                case "$schema" or "title" or "description" or "definitions":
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
