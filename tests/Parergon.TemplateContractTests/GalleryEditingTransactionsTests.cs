using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryEditingTransactionsTests {
    [Theory]
    [InlineData("text.fontSize")]
    [InlineData("text.font.weight")]
    public Task Selected_same_photo_font_fields_commit_once_and_keep_snapshot_identity(string property) => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        var instance = fixture.Photo.WatermarkInstance!;
        var snapshot = instance.Snapshot;
        var instances = new GalleryInstanceService(new TemplateDocumentSerializer());
        var before = instances.Materialize(instance).Snapshot.Definition;
        var source = fixture.Field("camera-model", property);
        if (property == "text.fontSize") source.FontSizeText = "32";
        else source.TypedEditor.TextValue = "700";
        fixture.Gallery.BatchSourceField = source;
        fixture.Gallery.SelectMatchingFieldsCommand.Execute(null);
        Assert.Equal(2, fixture.Gallery.SelectedFieldCount);
        await fixture.Gallery.ApplySelectedFieldsCommand.ExecuteAsync(null);

        Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
        Assert.Same(instance, fixture.Photo.WatermarkInstance);
        Assert.Same(snapshot, instance.Snapshot);
        Assert.Equal(1, instance.EditRevision);
        Assert.Equal(2, instance.Overrides.Length);
        Assert.Equal(["camera-model", "caption-two"], instance.Overrides.Select(item =>
            Assert.IsType<NodeCapabilityTarget>(item.Target).NodeId).OrderBy(id => id).ToArray());
        Assert.All(instance.Overrides, item => {
            Assert.Equal(property, item.Property);
            Assert.Equal(Assert.IsType<NodeCapabilityTarget>(source.Field.Target).PlacementId,
                Assert.IsType<NodeCapabilityTarget>(item.Target).PlacementId);
            if (property == "text.fontSize") {
                var size = Assert.IsType<GalleryValue<DesignFontSize>>(item.Value).Value;
                Assert.Equal(32, size.Value);
                Assert.Equal(FontSizeUnit.Du, size.Unit);
            } else Assert.Equal(700, Assert.IsType<GalleryValue<int>>(item.Value).Value);
        });

        var beforeBar = Assert.Single(before.InfoBars);
        var beforeRoot = Assert.IsType<ContainerNode>(beforeBar.Root);
        var expectedRoot = beforeRoot with { Children = beforeRoot.Children.Select(slot => {
            var text = Assert.IsType<TextNode>(slot.Node);
            var style = text.TextStyle!;
            var expectedStyle = property == "text.fontSize"
                ? style with { FontSize = StyleValue<DesignFontSize>.Explicit(new() { Value = 32, Unit = FontSizeUnit.Du }) }
                : style with { Font = style.Font! with { Weight = StyleValue<int>.Explicit(700) } };
            return slot with { Node = text with { TextStyle = expectedStyle } };
        }).ToImmutableArray() };
        var expected = before with { InfoBars = [beforeBar with { Root = expectedRoot }] };
        var after = instances.Materialize(instance).Snapshot.Definition;
        // The complete materialized definition must differ only by the two requested fields.
        Assert.Equal(JsonSerializer.Serialize(expected, TemplateDocumentSerializer.Options),
            JsonSerializer.Serialize(after, TemplateDocumentSerializer.Options));
        Assert.Equal(1, fixture.Renderer.ValidationCalls);
        Assert.Equal(0, fixture.Repository.Calls);
    });

    [Fact]
    public Task Incompatible_target_range_rejects_the_whole_batch_and_keeps_buffers() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture(secondMaximum: 30);
        var source = fixture.Field("camera-model", "text.fontSize");
        source.FontSizeText = "32";
        fixture.Gallery.BatchSourceField = source;
        fixture.Gallery.SelectMatchingFieldsCommand.Execute(null);
        await fixture.Gallery.ApplySelectedFieldsCommand.ExecuteAsync(null);

        Assert.True(fixture.Gallery.HasError);
        Assert.Equal("32", source.FontSizeText);
        Assert.True(source.IsDirty);
        Assert.Empty(fixture.Photo.WatermarkInstance!.Overrides);
        Assert.Equal(0, fixture.Photo.WatermarkInstance.EditRevision);
        Assert.Equal(0, fixture.Renderer.ValidationCalls);
    });

    [Fact]
    public Task Group_reset_preserves_other_dirty_buffers_and_all_reset_preserves_identity() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        var instance = fixture.Photo.WatermarkInstance!;
        var id = instance.InstanceId;
        var snapshot = instance.Snapshot;
        var origin = instance.Source;
        var size = fixture.Field("camera-model", "text.fontSize");
        var padding = fixture.Field("camera-root", "container.padding");
        size.FontSizeText = "30";
        padding.TypedEditor.Find("Left")!.TextValue = "12";
        await size.ApplyCommand.ExecuteAsync(null); // One transaction captures both dirty values.
        Assert.Equal(2, instance.Overrides.Length);
        fixture.Field("camera-model", "text.content").LiteralText = "Keep pending caption";

        await fixture.Gallery.ResetFieldGroupCommand.ExecuteAsync("font");
        Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
        Assert.Single(instance.Overrides);
        Assert.Equal("container.padding", instance.Overrides[0].Property);
        Assert.Equal("Keep pending caption", fixture.Field("camera-model", "text.content").LiteralText);
        Assert.True(fixture.Gallery.HasPendingInputs);

        await fixture.Gallery.ResetAllFieldsCommand.ExecuteAsync(null);
        Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
        Assert.Empty(instance.Overrides);
        Assert.False(fixture.Gallery.HasPendingInputs);
        Assert.Equal(id, instance.InstanceId);
        Assert.Same(snapshot, instance.Snapshot);
        Assert.Same(origin, instance.Source);
        Assert.Same(instance, fixture.Photo.WatermarkInstance);
        Assert.Equal(0, fixture.Repository.Calls);
    });

    [Fact]
    public Task Validation_failure_and_late_input_cannot_commit_or_erase_the_buffer() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        var color = fixture.Field("camera-model", "text.foreground");
        color.TypedEditor.Find("Color")!.TextValue = "#FF336699";
        fixture.Renderer.Refuse = true;
        await color.ApplyCommand.ExecuteAsync(null);
        Assert.True(fixture.Gallery.HasError);
        Assert.Equal("#FF336699", color.TypedEditor.Find("Color")!.TextValue);
        Assert.Empty(fixture.Photo.WatermarkInstance!.Overrides);

        fixture.Renderer.Refuse = false;
        fixture.Renderer.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var applying = color.ApplyCommand.ExecuteAsync(null);
        Assert.True(fixture.Gallery.IsBusy);
        color.TypedEditor.Find("Color")!.TextValue = "#FF112233";
        fixture.Renderer.Gate.SetResult(null!);
        await applying;
        Assert.True(fixture.Gallery.HasError);
        Assert.Equal("#FF112233", color.TypedEditor.Find("Color")!.TextValue);
        Assert.Empty(fixture.Photo.WatermarkInstance.Overrides);
        Assert.Equal(0, fixture.Photo.WatermarkInstance.EditRevision);
    });

    [Fact]
    public Task Readonly_and_hidden_targets_never_join_selection() => AvaloniaTestRuntime.RunAsync(() => {
        using var fixture = new Fixture();
        Assert.DoesNotContain(fixture.Gallery.Fields, editor => editor.Field.Rule.Mode == CapabilityMode.Hidden);
        var readOnly = fixture.Field("caption-two", "node.enabled");
        readOnly.IsSelected = true;
        readOnly.BooleanValue = false;
        Assert.False(readOnly.IsSelected);
        Assert.False(readOnly.IsDirty);
        Assert.False(readOnly.ApplyCommand.CanExecute(null));
        Assert.Throws<InvalidOperationException>(() => readOnly.Capture());
    });

    [Fact]
    public Task Object_appearance_reset_is_one_undoable_transaction_and_preserves_content_and_other_objects() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        var gallery = fixture.Gallery;
        var instance = fixture.Photo.WatermarkInstance!;
        fixture.Field("camera-model", "text.fontSize").FontSizeText = "30";
        fixture.Field("camera-model", "text.font.weight").TypedEditor.TextValue = "700";
        fixture.Field("camera-model", "text.foreground").SetForegroundColor("#FF336699");
        fixture.Field("camera-model", "text.content").LiteralText = "Keep committed content";
        fixture.Field("caption-two", "text.fontSize").FontSizeText = "28";
        fixture.Field("camera-root", "container.padding").TypedEditor.Find("Left")!.TextValue = "12";
        await fixture.Field("camera-model", "text.fontSize").ApplyCommand.ExecuteAsync(null);
        Assert.False(gallery.HasError, gallery.Error);
        Assert.Equal(6, instance.Overrides.Length);
        var originalSnapshot = instance.Snapshot;
        var revision = instance.EditRevision;
        fixture.Field("camera-model", "text.content").LiteralText = "Keep pending content";
        var card = gallery.ObjectCards.Single(card => card.Target is NodeCapabilityTarget node && node.NodeId == "camera-model");
        var validations = fixture.Renderer.ValidationCalls;
        Assert.True(card.ResetAppearanceCommand.CanExecute(null));
        await card.ResetAppearanceCommand.ExecuteAsync(null);

        Assert.False(gallery.HasError, gallery.Error);
        Assert.Equal(validations + 1, fixture.Renderer.ValidationCalls);
        Assert.Equal(revision + 1, instance.EditRevision);
        Assert.Same(instance, fixture.Photo.WatermarkInstance);
        Assert.Same(originalSnapshot, instance.Snapshot);
        Assert.Equal(3, instance.Overrides.Length);
        Assert.DoesNotContain(instance.Overrides, edit => edit.Target is NodeCapabilityTarget { NodeId: "camera-model" } && edit.Property != "text.content");
        Assert.Equal("Keep pending content", fixture.Field("camera-model", "text.content").LiteralText);
        Assert.False(card.ResetAppearanceCommand.CanExecute(null));

        gallery.UndoCommand.Execute(null);
        Assert.Equal(6, instance.Overrides.Length);
        Assert.Equal("Keep pending content", fixture.Field("camera-model", "text.content").LiteralText);
        gallery.RedoCommand.Execute(null);
        Assert.Equal(3, instance.Overrides.Length);
        Assert.Equal("Keep pending content", fixture.Field("camera-model", "text.content").LiteralText);
        Assert.Equal(0, fixture.Repository.Calls);
    });

    [Fact]
    public Task Object_appearance_reset_failure_preserves_all_values_and_does_not_add_history() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        var gallery = fixture.Gallery;
        var instance = fixture.Photo.WatermarkInstance!;
        fixture.Field("camera-model", "text.fontSize").FontSizeText = "30";
        fixture.Field("camera-model", "text.font.weight").TypedEditor.TextValue = "700";
        fixture.Field("camera-model", "text.foreground").SetForegroundColor("#FF336699");
        await fixture.Field("camera-model", "text.fontSize").ApplyCommand.ExecuteAsync(null);
        Assert.Equal(3, instance.Overrides.Length);
        var before = instance.Overrides;
        var revision = instance.EditRevision;
        var card = gallery.ObjectCards.Single(card => card.Target is NodeCapabilityTarget { NodeId: "camera-model" });
        fixture.Renderer.Refuse = true;
        await card.ResetAppearanceCommand.ExecuteAsync(null);
        Assert.True(gallery.HasError);
        Assert.Equal(before, instance.Overrides);
        Assert.Equal(revision, instance.EditRevision);
        gallery.UndoCommand.Execute(null);
        Assert.Empty(instance.Overrides);
    });

    [Theory]
    [InlineData("30", false)]
    [InlineData("unfinished-size", true)]
    public Task Object_appearance_reset_undo_restores_pending_input_and_its_error_and_redo_clears_them(string pendingText, bool invalid) => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        var gallery = fixture.Gallery;
        var instance = fixture.Photo.WatermarkInstance!;
        fixture.Field("camera-model", "text.fontSize").FontSizeText = "28";
        await fixture.Field("camera-model", "text.fontSize").ApplyCommand.ExecuteAsync(null);
        var committed = instance.Overrides;
        Assert.Single(committed);

        var pending = fixture.Field("camera-model", "text.fontSize");
        pending.FontSizeText = pendingText;
        if (invalid) Assert.False(await gallery.FlushPendingEditsAsync());
        Assert.True(pending.IsDirty);
        Assert.Equal(invalid, pending.HasValidationError);
        var error = pending.ValidationError;
        Assert.Equal(committed, instance.Overrides);

        var card = gallery.ObjectCards.Single(card => card.Target is NodeCapabilityTarget { NodeId: "camera-model" });
        await card.ResetAppearanceCommand.ExecuteAsync(null);
        Assert.Empty(instance.Overrides);
        Assert.False(gallery.HasPendingInputs);
        Assert.False(gallery.HasError, gallery.Error);
        var resetText = fixture.Field("camera-model", "text.fontSize").FontSizeText;

        gallery.UndoCommand.Execute(null);
        var restored = fixture.Field("camera-model", "text.fontSize");
        Assert.Equal(committed, instance.Overrides);
        Assert.Equal(pendingText, restored.FontSizeText);
        Assert.True(restored.IsDirty);
        Assert.Equal(error, restored.ValidationError);
        Assert.Equal(invalid, restored.HasValidationError);
        Assert.Equal(invalid, gallery.HasError);

        gallery.RedoCommand.Execute(null);
        var redone = fixture.Field("camera-model", "text.fontSize");
        Assert.Empty(instance.Overrides);
        Assert.Equal(resetText, redone.FontSizeText);
        Assert.False(redone.IsDirty);
        Assert.False(redone.HasValidationError);
        Assert.False(gallery.HasPendingInputs);
        Assert.False(gallery.HasError, gallery.Error);
    });

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services;
        public Fixture(double secondMaximum = 72) {
            var document = StudioTestFixtures.Document();
            var definition = document.CurrentRevision.Snapshot.Definition;
            var bar = definition.InfoBars[0];
            var root = (ContainerNode)bar.Root;
            var first = (TextNode)root.Children[0].Node;
            first = first with {
                TextStyle = new TextStyle {
                    FontSize = StyleValue<DesignFontSize>.Explicit(new() { Value = 24, Unit = FontSizeUnit.Du }),
                    Font = new FontRequest { Weight = StyleValue<int>.Explicit(400) },
                    Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF111111" }),
                },
                Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Camera" }] },
            };
            var second = first with { NodeId = "caption-two" };
            root = root with { Children = [new ChildSlot { Node = first }, new ChildSlot { Node = second }] };
            definition = definition with { InfoBars = [bar with { Root = root }] };
            var capabilities = new TemplateCapabilities { FormatVersion = 2, Rules = [
                Rule(first.NodeId, "text.content"), Rule(second.NodeId, "text.content"),
                Rule(first.NodeId, "text.fontSize") with { Ranges = new FontSizeRanges { Du = new NumericRange { Min = 8, Max = 72 } } },
                Rule(second.NodeId, "text.fontSize") with { Ranges = new FontSizeRanges { Du = new NumericRange { Min = 8, Max = secondMaximum } } },
                Rule(first.NodeId, "text.font.weight"), Rule(second.NodeId, "text.font.weight"),
                Rule(first.NodeId, "text.foreground"), Rule(root.NodeId, "container.padding"),
                Rule(first.NodeId, "node.enabled") with { Mode = CapabilityMode.Hidden },
                Rule(second.NodeId, "node.enabled") with { Mode = CapabilityMode.Readonly },
            ] };
            var snapshot = new TemplateDocumentSerializer().CreateSnapshot(definition, capabilities);
            document = document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
            Repository = new ControlledStudioRepository(document);
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(Repository)
                .AddSingleton<IGalleryTemplateRenderService>(Renderer)
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null)).BuildServiceProvider();
            Gallery = _services.GetRequiredService<GalleryWorkspaceViewModel>();
            var size = new RasterImageSize(100, 100);
            var path = Path.GetFullPath(Path.Combine("build", "unavailable-editing-photos", Guid.NewGuid().ToString("N") + ".jpg"));
            Photo = new ImageItemViewModel(new ImageProbe(path, new(1, 1), path, ImageFileFormat.Jpeg, size, size, 1), 100) { IsSelected = true };
            Photo.WatermarkInstance = _services.GetRequiredService<GalleryInstanceService>().Apply(document, Photo.PhotoId);
            Gallery.Session.Images.Add(Photo);
            Gallery.Session.SelectedImage = Photo;
        }
        public GalleryWorkspaceViewModel Gallery { get; }
        public ImageItemViewModel Photo { get; }
        public ControlledRenderer Renderer { get; } = new();
        public ControlledStudioRepository Repository { get; }
        public GalleryFieldEditorViewModel Field(string nodeId, string property) => Gallery.Fields.Single(editor =>
            editor.Field.Target is NodeCapabilityTarget node && node.NodeId == nodeId && editor.Field.Rule.Property == property);
        private static CapabilityRule Rule(string node, string property) => new() {
            Target = new NodeCapabilityTarget { NodeId = node }, Property = property, Mode = CapabilityMode.Editable,
        };
        public void Dispose() => _services.Dispose();
    }

    private sealed class ControlledRenderer : IGalleryTemplateRenderService {
        public int ValidationCalls { get; private set; }
        public bool Refuse { get; set; }
        public TaskCompletionSource<GalleryPhotoValidationResult>? Gate { get; set; }
        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input, CancellationToken cancellationToken = default) {
            ValidationCalls++;
            return Refuse ? Task.FromException<GalleryPhotoValidationResult>(new InvalidOperationException("Render context refused"))
                : Gate?.Task ?? Task.FromResult<GalleryPhotoValidationResult>(null!);
        }
        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280, CancellationToken cancellationToken = default) =>
            Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));
        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder, OutputFormatMode formatMode,
            int jpegQuality, IProgress<ExportProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExportResult(inputs.Count, inputs.Count, 0, false, []));
    }
}
