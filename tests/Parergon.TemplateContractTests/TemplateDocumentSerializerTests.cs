using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateDocumentSerializerTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    private const string EmptyDefinitionJson = """
                                               {
                                                 "formatVersion":10,
                                                 "canvas":{"photoCornerRadius":0},
                                                 "background":{"mode":"solid","color":"#FFFFFFFF"},
                                                 "rootTextStyle":{
                                                   "font":{"familyId":"demo","weight":400,"slant":"normal","fallbackFamilyIds":[]},
                                                   "fontSize":24,
                                                   "lineHeight":"natural",
                                                   "foreground":{"mode":"solid","color":"#FF111111"}
                                                 },
                                                 "textStyles":[],
                                                 "formatting":{"locale":"invariant","cameraModelSymbols":false,"onMissing":{"mode":"hideSegment"}},
                                                 "frame":{"top":{"type":"none"},"right":{"type":"none"},"bottom":{"type":"none"},"left":{"type":"none"}},
                                                 "overlays":[]
                                               }
                                               """;

    [Fact]
    public void Content_hash_matches_an_independently_written_canonical_vector()
    {
        var definition = _serializer.DeserializeStoredDefinition(EmptyDefinitionJson);

        // SHA-256 of an independently written canonical document. The expected
        // digest is fixed here rather than computed by the serializer under test.
        Assert.Equal("e2912981ed6f9efd8111a46428377fc8e0329948b97b9b991a48bb38123b06dc",
            _serializer.ComputeContentHash(definition));
    }

    [Fact]
    public void Canonical_json_uses_ordinal_keys_decimal_numbers_and_fixed_unicode_escaping()
    {
        using var document = JsonDocument.Parse("""{"z":1.2300e2,"a":"\"\\\n\u0000中😀","n":-0} """);

        var canonical = Encoding.UTF8.GetString(TemplateCanonicalJson.Encode(document.RootElement));

        Assert.Equal("""{"a":"\"\\\u000a\u0000中😀","n":0,"z":123}""", canonical);
    }

    [Fact]
    public void Canonical_json_refuses_unbounded_numeric_expansion()
    {
        using var document = JsonDocument.Parse("1e999999999999999999999999999999");

        Assert.Throws<JsonException>(() => TemplateCanonicalJson.Encode(document.RootElement));
    }

    [Fact]
    public void Object_order_numeric_spelling_and_fixed_defaults_do_not_change_content_hash()
    {
        var first  = Content();
        var second = Content();
        second["definition"]!["canvas"]!["widthExpansionSide"] = "left";
        second["definition"]!["canvas"]!["photoCornerRadius"]  = JsonNode.Parse("-0e4");
        second["definition"]!["rootTextStyle"]!["fontSize"]    = JsonNode.Parse("2.400e1");
        second["definition"]!["frame"]!["bottom"]!["bar"]!["root"]!["children"]![0]!["node"]!["size"] = JsonNode.Parse(
            """
            {"height":{"min":0,"mode":"content"},"width":{"mode":"content","min":0}}
            """);
        var reordered  = JsonNode.Parse(second.ToJsonString(), documentOptions: new JsonDocumentOptions())!;
        var definition = reordered["definition"]!.AsObject();
        var version    = definition["formatVersion"]!.DeepClone();
        definition.Remove("formatVersion");
        definition["formatVersion"] = version;

        Assert.Equal(Snapshot(first).ContentHash, Snapshot(reordered).ContentHash);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("true")]
    public void Malformed_or_wrong_root_documents_are_json_errors(string json)
    {
        Assert.ThrowsAny<JsonException>(() => _serializer.Deserialize(json));
    }

    [Fact]
    public void Escaped_invalid_unicode_reports_the_actual_value_path()
    {
        var json  = EmptyDefinitionJson.Replace("\"demo\"", "\"\\ud800\"", StringComparison.Ordinal);
        var error = Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(json));
        Assert.Equal("$.rootTextStyle.font.familyId", error.Path);
    }

    [Fact]
    public void Snapshot_round_trip_preserves_complete_content_and_detects_tampering()
    {
        var original = Snapshot(Content());
        var json     = _serializer.SerializeSnapshot(original);
        var loaded   = _serializer.DeserializeSnapshot(json);
        Assert.Equal(json, _serializer.SerializeSnapshot(loaded));

        var tampered = JsonNode.Parse(json)!;
        tampered["definition"]!["rootTextStyle"]!["fontSize"] = 30;
        var error = Assert.Throws<JsonException>(() => _serializer.DeserializeSnapshot(tampered.ToJsonString()));
        Assert.Equal("$.contentHash", error.Path);
    }

    [Fact]
    public void Resource_ids_and_array_order_are_part_of_content_hash()
    {
        var first  = Content();
        var second = Content();
        second["definition"]!["rootTextStyle"]!["font"]!["familyId"] = "another-family";
        Assert.NotEqual(Snapshot(first).ContentHash, Snapshot(second).ContentHash);

        first["definition"]!["rootTextStyle"]!["font"]!["fallbackFamilyIds"]  = new JsonArray("one", "two");
        second                                                                = first.DeepClone();
        second["definition"]!["rootTextStyle"]!["font"]!["fallbackFamilyIds"] = new JsonArray("two", "one");
        Assert.NotEqual(Snapshot(first).ContentHash, Snapshot(second).ContentHash);
    }

    [Theory]
    [InlineData("defaultsSnapshot")]
    [InlineData("unexpected")]
    public void Unknown_root_members_are_rejected(string property)
    {
        var definition = Content()["definition"]!;
        definition[property] = new JsonObject();
        Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(definition.ToJsonString()));
    }

    [Fact]
    public void Deep_unknown_and_duplicate_members_report_their_document_path()
    {
        var definition = Content()["definition"]!;
        definition["frame"]!["bottom"]!["bar"]!["root"]!["children"]![0]!["node"]!["content"]!["unexpected"] = true;
        var unknown =
            Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(definition.ToJsonString()));
        Assert.Contains("content", unknown.Path!);

        var duplicate = EmptyDefinitionJson.Replace("\"familyId\":\"demo\"",
            "\"familyId\":\"demo\",\"familyId\":\"other\"", StringComparison.Ordinal);
        var error = Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(duplicate));
        Assert.Equal("$.rootTextStyle.font.familyId", error.Path);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("123")]
    [InlineData("false")]
    [InlineData("\"\\ud800\"")]
    [InlineData("\"\\udc00\"")]
    public void Invalid_strings_and_explicit_null_are_rejected(string replacement)
    {
        var invalid = EmptyDefinitionJson.Replace("\"demo\"", replacement, StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(invalid));
    }

    [Theory]
    [InlineData("\"NORMAL\"")]
    [InlineData("\"Normal\"")]
    [InlineData("0")]
    [InlineData("\"normal, italic\"")]
    public void Enum_declarations_require_exact_strings(string replacement)
    {
        var invalid = EmptyDefinitionJson.Replace("\"normal\"", replacement, StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(invalid));
    }

    [Fact]
    public void In_memory_invalid_unicode_and_enum_values_are_rejected_before_capture()
    {
        var definition = _serializer.DeserializeStoredDefinition(EmptyDefinitionJson);
        var invalidUnicode = definition with
        {
            RootTextStyle = definition.RootTextStyle with
            {
                Font = definition.RootTextStyle.Font! with { FamilyId = StyleValue<string>.Explicit("\ud800") },
            },
        };
        Assert.Throws<JsonException>(() => _serializer.CreateSnapshot(invalidUnicode));
        Assert.Throws<JsonException>(() => _serializer.CreateSnapshot(
            definition with { Canvas = definition.Canvas with { WidthExpansionSide = (WidthExpansionSide)100 } }));
    }

    [Fact]
    public void Relative_length_and_inherit_converter_failures_keep_outer_paths()
    {
        var first = Content()["definition"]!;
        first["frame"]!["bottom"]!["bar"]!["thickness"]!["min"] =
            JsonNode.Parse("""{"ratio":0.1,"reference":"unknown"}""");
        var reference =
            Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(first.ToJsonString()));
        Assert.Contains("frame.bottom.bar.thickness.min", reference.Path!);

        var second = Content()["definition"]!;
        second["frame"]!["bottom"]!["bar"]!["root"]!["textStyle"] =
            JsonNode.Parse("""{"fontSize":{"mode":"inherit","value":4}}""");
        var inherit =
            Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(second.ToJsonString()));
        Assert.Contains("frame.bottom.bar.root.textStyle.fontSize", inherit.Path!);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Old_definition_formats_are_not_implicitly_upgraded(int version)
    {
        var definition = Content()["definition"]!;
        definition["formatVersion"] = version;
        Assert.Throws<JsonException>(() => _serializer.DeserializeStoredDefinition(definition.ToJsonString()));
    }

    private static JsonNode Content() => JsonNode.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "fixtures", "template_v8_minimal.json")))!;

    private TemplateSnapshot Snapshot(JsonNode content) => _serializer.CreateSnapshot(
        _serializer.DeserializeStoredDefinition(content["definition"]!.ToJsonString()));
}
