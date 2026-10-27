using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateLibraryDocumentContractTests {
    private readonly TemplateDocumentSerializer _serializer = new();

    [Fact]
    public void Complete_library_document_round_trips_with_independent_content_and_entry_versions() {
        var document = Document();
        var json = _serializer.Serialize(document);
        var loaded = _serializer.Deserialize(json);

        Assert.Equal(json, _serializer.Serialize(loaded));
        Assert.Equal(2, loaded.SchemaVersion);
        Assert.Equal(document.TemplateId, loaded.CurrentRevision.TemplateId);
        Assert.Equal(3, loaded.CurrentRevision.ContentRevision);
        Assert.Equal(7, loaded.EntryVersion);
        Assert.Equal(document.CurrentRevision.Snapshot.ContentHash, loaded.CurrentRevision.Snapshot.ContentHash);
    }

    [Fact]
    public void Entry_metadata_and_a_new_published_identity_do_not_change_content_hash() {
        var original = Document();
        var renamed = original with {
            Name = "Renamed",
            Description = "Description",
            ThumbnailId = "other-preview",
            Tags = ["other-tag"],
            EntryVersion = 8,
            UpdatedAt = original.UpdatedAt.AddSeconds(1),
        };
        var newId = "e8f5110eac924d6da834de3af1cae311";
        var copy = renamed with {
            TemplateId = newId,
            CurrentRevision = renamed.CurrentRevision with { TemplateId = newId, ContentRevision = 1 },
            EntryVersion = 1,
        };

        foreach (var document in new[] { renamed, copy }) {
            var loaded = _serializer.Deserialize(_serializer.Serialize(document));
            Assert.Equal(original.CurrentRevision.Snapshot.ContentHash, loaded.CurrentRevision.Snapshot.ContentHash);
        }
    }

    [Fact]
    public void Content_tampering_reports_the_hash_path_in_the_library_envelope() {
        var json = JsonNode.Parse(_serializer.Serialize(Document()))!;
        json["currentRevision"]!["snapshot"]!["definition"]!["formatting"]!["cameraModelSymbols"] = true;

        var error = Assert.Throws<JsonException>(() => _serializer.Deserialize(json.ToJsonString()));
        Assert.Equal("$.currentRevision.snapshot.contentHash", error.Path);
    }

    [Theory]
    [InlineData("schemaVersion", "1")]
    [InlineData("entryVersion", "0")]
    [InlineData("source", "\"USER\"")]
    [InlineData("templateId", "\"00000000000000000000000000000000\"")]
    [InlineData("templateId", "\"58748A06A4844E30A73E70A990D816D1\"")]
    [InlineData("thumbnailId", "\"https://example.com/preview.png\"")]
    [InlineData("name", "null")]
    public void Invalid_library_metadata_is_rejected(string key, string value) {
        var json = JsonNode.Parse(_serializer.Serialize(Document()))!;
        json[key] = JsonNode.Parse(value);
        Assert.Throws<JsonException>(() => _serializer.Deserialize(json.ToJsonString()));
    }

    [Fact]
    public void The_validator_checks_content_integrity_without_serializing_a_library_file() {
        var document = Document();
        var invalid = document with {
            CurrentRevision = document.CurrentRevision with {
                Snapshot = document.CurrentRevision.Snapshot with { ContentHash = new string('0', 64) },
            },
        };
        Assert.Contains(new TemplateDocumentValidator().Validate(invalid),
            error => error.Path == "$.currentRevision.snapshot.contentHash");
        Assert.Empty(new TemplateDocumentValidator().Validate(document));
    }

    [Fact]
    public void Revisions_must_have_the_same_identity_and_positive_counters() {
        var document = Document();
        Assert.Throws<JsonException>(() => _serializer.Serialize(document with {
            CurrentRevision = document.CurrentRevision with { TemplateId = "another", ContentRevision = 0 },
        }));
        Assert.Throws<JsonException>(() => _serializer.Serialize(document with { UpdatedAt = document.CreatedAt.AddDays(-1) }));
    }

    [Fact]
    public void Built_in_identity_can_be_stable_without_a_user_guid() {
        var document = Document();
        document = document with {
            TemplateId = "classic_camera",
            Source = TemplateSourceKind.BuiltIn,
            CurrentRevision = document.CurrentRevision with { TemplateId = "classic_camera" },
        };
        Assert.Equal("classic_camera", _serializer.Deserialize(_serializer.Serialize(document)).TemplateId);
    }

    private TemplateLibraryDocument Document() {
        using var example = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "template_v8_minimal.json")));
        var definition = _serializer.DeserializeDefinition(example.RootElement.GetProperty("definition").GetRawText());
        var capabilities = _serializer.DeserializeCapabilities(example.RootElement.GetProperty("capabilities").GetRawText());
        const string id = "58748a06a4844e30a73e70a990d816d1";
        return new TemplateLibraryDocument {
            SchemaVersion = 2,
            TemplateId = id,
            Name = "Camera",
            Source = TemplateSourceKind.User,
            ThumbnailId = "preview.classic",
            CurrentRevision = new TemplateRevision {
                TemplateId = id,
                ContentRevision = 3,
                Snapshot = _serializer.CreateSnapshot(definition, capabilities),
            },
            EntryVersion = 7,
            CreatedAt = new DateTimeOffset(2026, 10, 27, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 10, 27, 1, 0, 0, TimeSpan.Zero),
        };
    }
}
