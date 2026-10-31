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
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryInspectorGroupingTests {
    [Fact]
    public Task Collapsing_groups_and_revisiting_a_photo_preserves_the_original_pending_editors() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        var first = fixture.AddPhoto("first");
        var second = fixture.AddPhoto("second");
        fixture.Gallery.Session.SelectedImage = first;
        var text = fixture.Gallery.Fields.Single(field => field.IsTextContent);
        var font = fixture.Gallery.Fields.Single(field => field.IsFontSize);
        var originalInstance = first.V8WatermarkInstance!;
        var originalHash = originalInstance.Snapshot.ContentHash;

        AssertExactProjection(fixture.Gallery);
        text.SelectedMode = text.ModeOptions.Single(option => option.Value == "literal");
        text.LiteralText = "Uncommitted caption";
        font.SelectedMode = font.ModeOptions.Single(option => option.Value == "explicit");
        font.FontSizeText = "unfinished";
        Assert.True(fixture.Gallery.HasPendingInputs);
        Assert.Throws<InvalidOperationException>(() => font.Capture());

        fixture.Gallery.IsTextSectionExpanded = false;
        fixture.Gallery.IsFontSectionExpanded = false;
        fixture.Gallery.IsAdvancedSectionExpanded = true;
        fixture.Gallery.OnPhotoChanged();
        AssertExactProjection(fixture.Gallery);
        Assert.Same(text, fixture.Gallery.TextFields.Single(field => field.IsTextContent));
        Assert.Same(font, fixture.Gallery.FontFields.Single(field => field.IsFontSize));

        fixture.Gallery.Session.SelectedImage = second;
        Assert.NotSame(text, fixture.Gallery.Fields.Single(field => field.IsTextContent));
        fixture.Gallery.Session.SelectedImage = first;

        AssertExactProjection(fixture.Gallery);
        Assert.Same(text, fixture.Gallery.TextFields.Single(field => field.IsTextContent));
        Assert.Same(font, fixture.Gallery.FontFields.Single(field => field.IsFontSize));
        Assert.Equal("Uncommitted caption", text.LiteralText);
        Assert.Equal("unfinished", font.FontSizeText);
        Assert.True(fixture.Gallery.HasPendingInputs);
        Assert.False(fixture.Gallery.IsTextSectionExpanded);
        Assert.False(fixture.Gallery.IsFontSectionExpanded);
        Assert.True(fixture.Gallery.IsAdvancedSectionExpanded);
        Assert.Same(originalInstance, first.V8WatermarkInstance);
        Assert.Equal(originalHash, originalInstance.Snapshot.ContentHash);
        Assert.Equal(0, originalInstance.EditRevision);
        Assert.Empty(originalInstance.Overrides);
    });

    [Fact]
    public Task Grouping_never_exposes_hidden_fields_or_enables_readonly_and_unsupported_editors() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        fixture.Gallery.Session.SelectedImage = fixture.AddPhoto("permissions");

        AssertExactProjection(fixture.Gallery);
        var fields = GroupedFields(fixture.Gallery);
        Assert.DoesNotContain(fields, field => field.Field.Rule.Mode == CapabilityMode.Hidden);
        var readOnly = Assert.Single(fields, field => field.Field.Rule.Mode == CapabilityMode.Readonly);
        var original = readOnly.BooleanValue;
        readOnly.BooleanValue = !original;
        Assert.Equal(original, readOnly.BooleanValue);
        Assert.False(readOnly.IsEditable);
        Assert.False(readOnly.IsDirty);
        Assert.False(readOnly.ApplyCommand.CanExecute(null));
        Assert.False(readOnly.ResetCommand.CanExecute(null));

        var unsupported = Assert.Single(fields, field => !field.IsSupported);
        Assert.Equal(CapabilityMode.Editable, unsupported.Field.Rule.Mode);
        Assert.False(unsupported.IsEditable);
        Assert.False(unsupported.ApplyCommand.CanExecute(null));
        Assert.False(unsupported.ResetCommand.CanExecute(null));
        Assert.False(fixture.Gallery.HasPendingInputs);
        Assert.Empty(fixture.Gallery.ActiveInstance!.Overrides);
    });

    private static GalleryFieldEditorViewModel[] GroupedFields(GalleryWorkspaceViewModel gallery) =>
        gallery.WatermarkFields.Concat(gallery.TextFields).Concat(gallery.FontFields).Concat(gallery.AdvancedFields).ToArray();

    private static void AssertExactProjection(GalleryWorkspaceViewModel gallery) {
        var grouped = GroupedFields(gallery);
        Assert.Equal(gallery.Fields.Count, grouped.Length);
        foreach (var field in gallery.Fields) Assert.Single(grouped, item => ReferenceEquals(item, field));
    }

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services;
        private readonly TemplateLibraryDocument _document;
        private readonly GalleryInstanceService _instances;

        public Fixture() {
            var serializer = new TemplateDocumentSerializer();
            var source = StudioTestFixtures.Document();
            var snapshot = source.CurrentRevision.Snapshot;
            var capabilities = snapshot.Capabilities with {
                Rules = [.. snapshot.Capabilities.Rules,
                    new CapabilityRule { Target = new NodeCapabilityTarget { NodeId = "camera-model" },
                        Property = "node.enabled", Mode = CapabilityMode.Readonly },
                    new CapabilityRule { Target = new NodeCapabilityTarget { NodeId = "camera-root" },
                        Property = "container.radius", Mode = CapabilityMode.Editable },
                    new CapabilityRule { Target = new NodeCapabilityTarget { NodeId = "camera-root" },
                        Property = "container.padding", Mode = CapabilityMode.Editable },
                    new CapabilityRule { Target = new TemplateCapabilityTarget(),
                        Property = "formatting.locale", Mode = CapabilityMode.Hidden },
                ],
            };
            _document = source with { CurrentRevision = source.CurrentRevision with {
                Snapshot = serializer.CreateSnapshot(snapshot.Definition, capabilities),
            } };
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(_document))
                .AddSingleton<IGalleryTemplateRenderService>(new NoRenderService())
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateExitPreferences(preferencePath: null))
                .BuildServiceProvider();
            Gallery = _services.GetRequiredService<GalleryWorkspaceViewModel>();
            _instances = _services.GetRequiredService<GalleryInstanceService>();
        }

        public GalleryWorkspaceViewModel Gallery { get; }

        public ImageItemViewModel AddPhoto(string name) {
            var size = new RasterImageSize(1000, 600);
            var path = Path.GetFullPath(Path.Combine("build", "unavailable-test-photos", Guid.NewGuid().ToString("N"), name + ".jpg"));
            var photo = new ImageItemViewModel(new ImageProbe(path, new ImageFileVersion(1, 1), path,
                ImageFileFormat.Jpeg, size, size, 1), 192) { IsSelected = true };
            photo.V8WatermarkInstance = _instances.Apply(_document, photo.PhotoId);
            Gallery.Session.Images.Add(photo);
            return photo;
        }

        public void Dispose() => _services.Dispose();
    }

    private sealed class NoRenderService : IGalleryTemplateRenderService {
        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input, CancellationToken cancellationToken = default) =>
            Task.FromException<GalleryPhotoValidationResult>(new InvalidOperationException("Inspector presentation must not validate or publish a candidate."));

        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default) => Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Inspector presentation must not export photos.");
    }
}
