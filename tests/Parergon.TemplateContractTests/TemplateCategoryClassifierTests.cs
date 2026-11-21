using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateCategoryClassifierTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    [Theory]
    [InlineData(FrameSide.Top, TemplateCategory.Horizontal)]
    [InlineData(FrameSide.Bottom, TemplateCategory.Horizontal)]
    [InlineData(FrameSide.Left, TemplateCategory.Vertical)]
    [InlineData(FrameSide.Right, TemplateCategory.Vertical)]
    public void Frame_direction_comes_from_the_placed_side(FrameSide side, TemplateCategory expected)
    {
        var definition = OnSide(side);
        Assert.Equal(expected, TemplateCategoryClassifier.Classify(definition));
        // Rotating the content's own Stack does not change the frame's category.
        var bar = definition.InfoBars[0];
        definition = definition with
        {
            InfoBars = [bar with { Root = ((ContainerNode)bar.Root) with {
                Layout = new StackLayout { Direction = StackDirection.Vertical },
            } }],
        };
        Assert.Equal(expected, TemplateCategoryClassifier.Classify(definition));
    }

    [Fact]
    public void Borders_without_infoBars_remain_a_plain_frame()
    {
        var definition = OnSide(null) with
        {
            Frame = EmptyFrame() with
            {
                Top = new BorderFrameEdge { Thickness = new AbsoluteLength(20), Color = "#FFFFFFFF" },
            },
        };
        Assert.Empty(definition.InfoBars);
        Assert.Equal(TemplateCategory.Frame, TemplateCategoryClassifier.Classify(definition));
        Assert.True(TemplateCategoryClassifier.IsFrame(TemplateCategory.Frame));
        Assert.True(TemplateCategoryClassifier.IsFrame(TemplateCategory.Horizontal));
        Assert.True(TemplateCategoryClassifier.IsFrame(TemplateCategory.Vertical));
        Assert.False(TemplateCategoryClassifier.IsFrame(TemplateCategory.Composite));
    }

    [Fact]
    public void Overlay_and_mixed_structures_are_distinct()
    {
        var overlay = StudioTestFixtures.Overlay();
        Assert.Equal(TemplateCategory.Overlay, TemplateCategoryClassifier.Classify(OnSide(null) with
        {
            Overlays = [overlay]
        }));
        var definition = OnSide(FrameSide.Bottom);
        Assert.Equal(TemplateCategory.Composite, TemplateCategoryClassifier.Classify(definition with
        {
            Overlays = [overlay]
        }));
        var bottom = Assert.IsType<InfoBarFrameEdge>(definition.Frame.Bottom).Bar;
        var side = new InfoBarFrameEdge
        {
            Bar = bottom with
            {
                Id = "side",
                Root = new ContainerNode { NodeId = "side-root", Layout = new StackLayout { Direction = StackDirection.Vertical } },
            }
        };
        Assert.Equal(TemplateCategory.Composite, TemplateCategoryClassifier.Classify(definition with
        {
            Frame = definition.Frame with
            {
                Left = side
            },
        }));
        Assert.Equal(TemplateCategory.Horizontal, TemplateCategoryClassifier.Classify(definition with
        {
            Frame = definition.Frame with
            {
                Top = side
            },
        }));
    }

    [Fact]
    public void Reading_stale_metadata_normalizes_category_without_changing_content_or_versions()
    {
        var document = StudioTestFixtures.Document();
        var json = JsonNode.Parse(_serializer.Serialize(document))!;
        json["category"] = "vertical";
        var loaded = _serializer.Deserialize(json.ToJsonString());
        Assert.Equal(TemplateCategory.Horizontal, loaded.Category);
        Assert.Equal(document.CurrentRevision.Snapshot.ContentHash, loaded.CurrentRevision.Snapshot.ContentHash);
        Assert.Equal(document.CurrentRevision.ContentRevision, loaded.CurrentRevision.ContentRevision);
        Assert.Equal(document.EntryVersion, loaded.EntryVersion);
        Assert.Equal("horizontal", JsonNode.Parse(_serializer.Serialize(loaded))!["category"]!.GetValue<string>());
    }

    [Fact]
    public void Structure_edit_undo_and_redo_keep_category_with_the_definition()
    {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        Assert.Equal(TemplateCategory.Horizontal, draft.Metadata.Category);
        var capture = draft.CaptureEdit();
        var definition = OnSide(FrameSide.Left);
        draft.CommitEdit(capture, definition, capture.Metadata);
        Assert.Equal(TemplateCategory.Vertical, draft.Metadata.Category);
        draft.Undo();
        Assert.Equal(TemplateCategory.Horizontal, draft.Metadata.Category);
        Assert.False(draft.HasUnsavedChanges);
        draft.Redo();
        Assert.Equal(TemplateCategory.Vertical, draft.Metadata.Category);
        draft.UpdateMetadata(draft.Metadata with
        {
            Category = TemplateCategory.Overlay
        });
        Assert.Equal(TemplateCategory.Vertical, draft.Metadata.Category);
    }

    [Fact]
    public async Task Repository_create_save_and_reload_publish_the_structure_category()
    {
        var directory = Directory.CreateTempSubdirectory("Parergon.Category-").FullName;
        var repository = new TemplateLibraryRepository(_serializer, new TemplateLibraryStoreOptions { DirectoryPath = directory });
        var document = StudioTestFixtures.Document();
        var created = await repository.CreateAsync(TemplateEntryMetadata.FromDocument(document) with
        {
            Category = TemplateCategory.Overlay
        },
            document.CurrentRevision.Snapshot, TestContext.Current.CancellationToken);
        Assert.Equal(TemplateCategory.Horizontal, created.Category);
        var vertical = _serializer.CreateSnapshot(OnSide(FrameSide.Left));
        var saved = await repository.SaveAsync(created.TemplateId, created.EntryVersion,
            TemplateEntryMetadata.FromDocument(created), vertical, TestContext.Current.CancellationToken);
        var loaded = await repository.LoadAsync(saved.TemplateId, TestContext.Current.CancellationToken);
        Assert.Equal(TemplateCategory.Vertical, loaded.Category);
        Assert.Equal(vertical.ContentHash, loaded.CurrentRevision.Snapshot.ContentHash);
        Assert.Equal(2, loaded.EntryVersion);
        Assert.Equal(2, loaded.CurrentRevision.ContentRevision);
    }

    private static DesignFrame EmptyFrame() => new()
    {
        Top = new NoFrameEdge(),
        Right = new NoFrameEdge(),
        Bottom = new NoFrameEdge(),
        Left = new NoFrameEdge(),
    };

    private static TemplateDefinition OnSide(FrameSide? side) =>
        StudioTestFixtures.OnSide(StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition, side);
}
