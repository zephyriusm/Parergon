using System.Text.Json;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryCompositeCardTests {
    private readonly TemplateDocumentSerializer _serializer = new();
    private static TemplateCapabilities Policy => new() { FormatVersion = 3, Rules = [] };

    [Fact]
    public void Card_marker_is_written_only_when_set_and_cannot_nest() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        Assert.DoesNotContain("\"asCard\"", _serializer.SerializeSnapshot(_serializer.CreateSnapshot(source, Policy)));

        var root = (ContainerNode)source.InfoBars[0].Root;
        var marked = WithRoot(source, root with { AsCard = true });
        var json = _serializer.SerializeSnapshot(_serializer.CreateSnapshot(marked, Policy));
        Assert.Contains("\"asCard\": true", json);
        Assert.True(((ContainerNode)_serializer.DeserializeSnapshot(json).Definition.InfoBars[0].Root).AsCard);

        var inner = new ContainerNode {
            NodeId = "inner-card", AsCard = true, Layout = new StackLayout { Direction = StackDirection.Vertical }, Children = root.Children,
        };
        var nested = WithRoot(source, root with { AsCard = true, Children = [new ChildSlot { Node = inner }] });
        var error = Assert.Throws<JsonException>(() => _serializer.CreateSnapshot(nested, Policy));
        Assert.Contains("asCard", error.Message);
        // The same inner card under an unmarked root is fine.
        _serializer.CreateSnapshot(WithRoot(source, root with { Children = [new ChildSlot { Node = inner }] }), Policy);
    }

    [Fact]
    public Task Classic_rows_share_one_card_with_shared_style_arrangement_and_a_split_view() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 900);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry => entry.TemplateId == "builtin.classic-camera-v8"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            // Logo, then the model rows and the settings rows as one card each.
            Assert.Equal(["Logo", "型号", "参数"], gallery.ObjectCards.Select(card => card.Name));
            var model = gallery.ObjectCards.Single(card => card.Name == "型号");
            Assert.True(model.IsComposite);
            Assert.Equal(["相机型号", "镜头型号"], model.Rows.Select(row => row.Name));
            Assert.All(model.Rows, row => Assert.Same(model, row.Parent));
            Assert.Equal(model.Rows, model.MergedRows);
            Assert.Empty(model.SplitRows);
            // Merged, each row shows its text labelled with the row's name.
            Assert.Equal(["相机型号", "镜头型号"], model.MergedRows.Select(row => row.RowEditor!.Label));
            Assert.Equal(["text.font.familyId", "text.font.slant", "text.font.weight", "text.foreground"],
                model.TypographyFields.Select(field => field.Field.Rule.Property).Order(StringComparer.Ordinal));
            var arrangement = Assert.Single(model.TrailingBlocks);
            Assert.Equal(GalleryEditorBlockKind.Arrangement, arrangement.Kind);
            Assert.Equal("排列", arrangement.Title);
            Assert.Equal(["stack.direction", "stack.crossAlign", "stack.gap"], arrangement.Fields.Select(field => field.Field.Rule.Property));
            var direction = arrangement.Fields[0];
            var cross = arrangement.Fields[1];
            Assert.Equal(["分行", "同一行"], direction.ChoiceOptions.Select(option => option.Label));
            Assert.Equal("Vertical", direction.ChoiceOptions.Single(option => option.IsSelected).Value);
            Assert.Equal(["靠左", "居中", "靠右"], cross.ChoiceOptions.Select(option => option.Label));
            Assert.Contains("/", model.Summary);

            model.IsExpanded = true;
            fixture.Arrange();
            var view = fixture.Window.GetVisualDescendants().OfType<GalleryObjectCardView>().Single(item => ReferenceEquals(item.DataContext, model));
            Assert.Equal(2, view.GetVisualDescendants().OfType<GalleryFieldEditorView>().Count(editor => editor.DataContext is GalleryFieldEditorViewModel { IsTextContent: true }));
            fixture.Capture("cards-composite-merged");

            // The shared color reaches both rows, which declare none of their own.
            model.ForegroundColor = "#FF2255AA";
            Assert.All(model.Rows, row => Assert.Equal("#FF2255AA", row.ForegroundColor));
            // One line: the cross axis now runs top to bottom.
            direction.SelectChoice(direction.ChoiceOptions.Single(option => option.Value == "Horizontal"));
            Assert.Equal(["靠上", "居中", "靠下"], cross.ChoiceOptions.Select(option => option.Label));
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            model = gallery.ObjectCards.Single(card => card.Name == "型号");
            Assert.True(model.IsModified);
            Assert.DoesNotContain(model.Rows, row => row.IsModified);
            Assert.Equal("Horizontal", model.TrailingBlocks.Single().Fields[0].ChoiceValue);

            // Split: each row is its own card, one open at a time; the mode survives a rebuild.
            model.IsSplit = true;
            Assert.Empty(model.MergedRows);
            Assert.Equal(model.Rows, model.SplitRows);
            Assert.Equal(["文字", "文字"], model.Rows.Select(row => row.ContentField!.Label));
            model.Rows[0].IsExpanded = true;
            model.Rows[1].IsExpanded = true;
            Assert.False(model.Rows[0].IsExpanded);
            model.IsExpanded = true;
            fixture.Arrange();
            view = fixture.Window.GetVisualDescendants().OfType<GalleryObjectCardView>().Single(item => ReferenceEquals(item.DataContext, model));
            Assert.Equal(2, view.GetVisualDescendants().OfType<GalleryObjectCardView>().Count(item => item.DataContext is GalleryObjectCardViewModel { IsRow: true }));
            fixture.Capture("cards-composite-split");

            model.Rows[1].ContentField!.ToggleChipField(Parergon.App.Models.Images.MetadataFieldNames.LensMake);
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            model = gallery.ObjectCards.Single(card => card.Name == "型号");
            Assert.True(model.IsSplit);
            Assert.True(model.Rows[1].IsExpanded);
            Assert.True(model.Rows[1].IsModified);

            // Resetting the card resets its own fields and every row.
            await model.ResetObjectCommand.ExecuteAsync(null);
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            model = gallery.ObjectCards.Single(card => card.Name == "型号");
            Assert.False(model.IsModified);
        });

    [Fact]
    public Task Overlay_exposure_lines_form_one_settings_card() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 900);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry => entry.TemplateId == "builtin.overlay-frame-v8"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(["相机型号", "参数", "放置区域"], gallery.ObjectCards.Select(card => card.Name));
            var settings = gallery.ObjectCards[1];
            Assert.Equal(["焦距", "光圈", "快门速度", "ISO"], settings.Rows.Select(row => row.Name));
            // Right-aligned rows, as before the lines moved into the card container.
            var cross = settings.TrailingBlocks.Single().Fields.Single(field => field.Field.Rule.Property == "stack.crossAlign");
            Assert.Equal("End", cross.ChoiceOptions.Single(option => option.IsSelected).Value);
            settings.IsExpanded = true;
            fixture.Arrange();
            fixture.Capture("cards-composite-overlay");
        });

    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with {
        InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with { Root = root }),
    };
}
