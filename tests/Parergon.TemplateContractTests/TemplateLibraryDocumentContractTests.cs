using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateLibraryDocumentContractTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    [Fact]
    public void Complete_library_document_round_trips_with_independent_content_and_entry_versions()
    {
        var document = Document();
        var json     = _serializer.Serialize(document);
        var loaded   = _serializer.Deserialize(json);

        Assert.Equal(json, _serializer.Serialize(loaded));
        Assert.Equal(2, loaded.SchemaVersion);
        Assert.Equal(document.TemplateId, loaded.CurrentRevision.TemplateId);
        Assert.Equal(3, loaded.CurrentRevision.ContentRevision);
        Assert.Equal(7, loaded.EntryVersion);
        Assert.Equal(document.CurrentRevision.Snapshot.ContentHash, loaded.CurrentRevision.Snapshot.ContentHash);
    }

    [Fact]
    public void Entry_metadata_and_a_new_published_identity_do_not_change_content_hash()
    {
        var original = Document();
        var renamed = original with
        {
            Name = "Renamed",
            Description = "Description",
            ThumbnailId = "other-preview",
            Tags = ["other-tag"],
            EntryVersion = 8,
            UpdatedAt = original.UpdatedAt.AddSeconds(1),
        };
        var newId = "e8f5110eac924d6da834de3af1cae311";
        var copy = renamed with
        {
            TemplateId = newId,
            CurrentRevision = renamed.CurrentRevision with { TemplateId = newId, ContentRevision = 1 },
            EntryVersion = 1,
        };

        foreach (var document in new[] { renamed, copy })
        {
            var loaded = _serializer.Deserialize(_serializer.Serialize(document));
            Assert.Equal(original.CurrentRevision.Snapshot.ContentHash, loaded.CurrentRevision.Snapshot.ContentHash);
        }
    }

    [Fact]
    public void Hand_edited_compact_library_document_loads_and_recomputes_content_hash()
    {
        var original    = Document();
        var compactJson = _serializer.Serialize(original);
        Assert.DoesNotContain("\"schemaVersion\"", compactJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"currentRevision\"", compactJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"contentHash\"", compactJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"node\":", compactJson, StringComparison.Ordinal);

        var json = JsonNode.Parse(compactJson)!.AsObject();
        Assert.Equal(9, json["formatVersion"]!.GetValue<int>());
        Assert.Equal(original.TemplateId, json["id"]!.GetValue<string>());
        json["textStyle"]!["fontSize"] = 32;

        var reloaded = _serializer.Deserialize(json.ToJsonString());
        Assert.Equal(32, reloaded.CurrentRevision.Snapshot.Definition.RootTextStyle.FontSize!.Value!.Value);
        Assert.NotEqual(original.CurrentRevision.Snapshot.ContentHash, reloaded.CurrentRevision.Snapshot.ContentHash);
        Assert.Equal(_serializer.ComputeContentHash(reloaded.CurrentRevision.Snapshot.Definition),
            reloaded.CurrentRevision.Snapshot.ContentHash);
    }

    [Theory]
    [InlineData("schemaVersion", "1")]
    [InlineData("formatVersion", "8")]
    [InlineData("entryVersion", "0")]
    [InlineData("contentRevision", "0")]
    [InlineData("source", "\"USER\"")]
    [InlineData("id", "\"00000000000000000000000000000000\"")]
    [InlineData("id", "\"58748A06A4844E30A73E70A990D816D1\"")]
    [InlineData("thumbnailId", "\"https://example.com/preview.png\"")]
    [InlineData("createdAt", "\"not-a-date\"")]
    [InlineData("name", "null")]
    public void Invalid_library_metadata_is_rejected(string key, string value)
    {
        var json = JsonNode.Parse(_serializer.Serialize(Document()))!;
        json[key] = JsonNode.Parse(value);
        Assert.ThrowsAny<JsonException>(() => _serializer.Deserialize(json.ToJsonString()));
    }

    [Fact]
    public void Compact_user_library_omits_default_header_fields_and_auto_logo_size()
    {
        var baseDoc    = Document();
        var definition = baseDoc.CurrentRevision.Snapshot.Definition;
        var bar        = definition.InfoBars[0];
        var root       = (ContainerNode)bar.Root;
        var updatedDefinition = definition with
        {
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Children = root.Children
                            .Add(new ChildSlot
                            {
                                Node = new LogoNode
                                {
                                    NodeId = "auto-logo", Source = new AutoLogoSource(), Size = null
                                }
                            })
                            .Add(new ChildSlot
                            {
                                Node = new LogoNode
                                {
                                    NodeId = "manual-logo",
                                    Source = new AutoLogoSource(),
                                    Size   = LogoSizePolicy.CreateNodeSize("72")
                                }
                            }),
                    },
                }
            ],
        };
        var userDoc = baseDoc with
        {
            EntryVersion = 1,
            Origin =
            new TemplateOrigin
            {
                TemplateId = "classic_camera", TemplateName = "Classic Camera", ContentRevision = 1
            },
            CurrentRevision = baseDoc.CurrentRevision with
            {
                ContentRevision = 1, Snapshot = _serializer.CreateSnapshot(updatedDefinition),
            },
        };

        var jsonText = _serializer.Serialize(userDoc);
        var rootObj  = JsonNode.Parse(jsonText)!.AsObject();
        Assert.False(rootObj.ContainsKey("source"));
        Assert.False(rootObj.ContainsKey("entryVersion"));
        Assert.False(rootObj.ContainsKey("contentRevision"));
        Assert.False(rootObj.ContainsKey("description"));
        Assert.False(rootObj.ContainsKey("tags"));
        Assert.Equal(1, rootObj["origin"]!["contentRevision"]!.GetValue<long>());

        var children       = rootObj["frame"]!["bottom"]!["root"]!["children"]!.AsArray();
        var autoLogoJson   = children.Single(node => node!["id"]!.GetValue<string>() == "auto-logo")!.AsObject();
        var manualLogoJson = children.Single(node => node!["id"]!.GetValue<string>() == "manual-logo")!.AsObject();
        Assert.False(autoLogoJson.ContainsKey("size"));
        Assert.Equal(72, manualLogoJson["size"]!["height"]!.GetValue<double>());
        Assert.False(manualLogoJson["size"]!.AsObject().ContainsKey("width"));

        var loaded = _serializer.Deserialize(jsonText);
        var loadedChildren = ((ContainerNode)loaded.CurrentRevision.Snapshot.Definition.InfoBars[0].Root).Children;
        var loadedAuto = Assert.IsType<LogoNode>(loadedChildren.Single(slot => slot.Node.NodeId == "auto-logo").Node);
        var loadedManual =
            Assert.IsType<LogoNode>(loadedChildren.Single(slot => slot.Node.NodeId == "manual-logo").Node);
        Assert.True(LogoSizePolicy.IsAutomatic(loadedAuto.Size));
        Assert.True(LogoSizePolicy.IsSingleHeightSize(loadedManual.Size, out var height));
        Assert.Equal(72, height);
        Assert.Equal(userDoc.Origin, loaded.Origin);
        Assert.Equal(userDoc.CreatedAt, loaded.CreatedAt);
        Assert.Equal(userDoc.UpdatedAt, loaded.UpdatedAt);
        Assert.Equal(userDoc.CurrentRevision.Snapshot.ContentHash, loaded.CurrentRevision.Snapshot.ContentHash);
        Assert.Equal(jsonText, _serializer.Serialize(loaded));
    }

    [Fact]
    public void The_validator_checks_content_integrity_without_serializing_a_library_file()
    {
        var document = Document();
        var invalid = document with
        {
            CurrentRevision = document.CurrentRevision with
            {
                Snapshot = document.CurrentRevision.Snapshot with { ContentHash = new string('0', 64) },
            },
        };
        Assert.Contains(new TemplateDocumentValidator().Validate(invalid),
            error => error.Path == "$.currentRevision.snapshot.contentHash");
        Assert.Empty(new TemplateDocumentValidator().Validate(document));
    }

    [Fact]
    public void Revisions_must_have_the_same_identity_and_positive_counters()
    {
        var document = Document();
        Assert.Throws<JsonException>(() => _serializer.Serialize(document with
        {
            CurrentRevision = document.CurrentRevision with { TemplateId = "another", ContentRevision = 0 },
        }));
        Assert.Throws<JsonException>(() =>
            _serializer.Serialize(document with { UpdatedAt = document.CreatedAt.AddDays(-1) }));
    }

    [Fact]
    public void Built_in_identity_can_be_stable_without_a_user_guid()
    {
        var document = Document();
        document = document with
        {
            TemplateId = "classic_camera",
            Source = TemplateSourceKind.BuiltIn,
            CurrentRevision = document.CurrentRevision with { TemplateId = "classic_camera" },
        };
        Assert.Equal("classic_camera", _serializer.Deserialize(_serializer.Serialize(document)).TemplateId);
    }

    private TemplateLibraryDocument Document()
    {
        using var example = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "template_v8_minimal.json")));
        var definition =
            _serializer.DeserializeStoredDefinition(example.RootElement.GetProperty("definition").GetRawText());
        const string id = "58748a06a4844e30a73e70a990d816d1";
        return new TemplateLibraryDocument
        {
            SchemaVersion = 2,
            TemplateId    = id,
            Name          = "Camera",
            Source        = TemplateSourceKind.User,
            ThumbnailId   = "preview.classic",
            CurrentRevision =
                new TemplateRevision
                {
                    TemplateId = id, ContentRevision = 3, Snapshot = _serializer.CreateSnapshot(definition),
                },
            EntryVersion = 7,
            CreatedAt    = new DateTimeOffset(2026, 10, 27, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt    = new DateTimeOffset(2026, 10, 27, 1, 0, 0, TimeSpan.Zero),
        };
    }
}
