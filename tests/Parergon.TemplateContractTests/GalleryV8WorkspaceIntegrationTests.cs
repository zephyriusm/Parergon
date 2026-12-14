using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryV8WorkspaceIntegrationTests
{
    [Fact]
    public Task Every_bundled_template_is_live_and_cached_photo_adjustments_survive_switching_before_export() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            // Keep the seven-design routing matrix within a bounded pixel budget.
            // Original-size JPEG/PNG and EXIF remain covered by the photo tests below.
            var sample = new SamplePhotoRegistry().DefaultSample;
            Assert.NotNull(sample);
            using var fixture = new Fixture(new SampleMetadataSource(sample.Registration.Metadata));
            await fixture.InitializeAsync(sample.FilePath);
            var photo = Assert.Single(fixture.Session.Images);
            photo.IsSelected = true;
            var templateIds = fixture.Gallery.LibraryEntries.Where(entry => !entry.IsUserTemplate)
                .Select(entry => entry.TemplateId).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(7, templateIds.Length);
            var contracts   = fixture.Services.GetRequiredService<NativeRenderContractSerializer>();
            var probes      = fixture.Services.GetRequiredService<ImageProbeService>();
            var instanceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var templateId in templateIds)
            {
                var published = fixture.Gallery.LibraryEntries.Single(entry => entry.TemplateId == templateId);
                fixture.Gallery.SelectedTemplate = published;
                Assert.False(fixture.Gallery.HasError, templateId + ": " + fixture.Gallery.Error);
                await fixture.WaitForPreviewAsync();
                var instance = fixture.Gallery.ActiveInstance!;
                Assert.True(instanceIds.Add(instance.InstanceId));
                Assert.Equal(photo.PhotoId, instance.PhotoId);
                Assert.Equal(published.Document.CurrentRevision.Snapshot.ContentHash, instance.Snapshot.ContentHash);
                Assert.Empty(instance.Overrides);
                var snapshot    = instance.Snapshot;
                var previewPlan = fixture.Gallery.PreviewPlan!;
                var composition = contracts.SerializeCompositionUtf8(previewPlan.Composition);
                var validated = await fixture.Renderer.ValidateAsync(
                    new(photo.PhotoId, photo.SourcePath, snapshot, OutputPpi: 300),
                    TestContext.Current.CancellationToken);
                Assert.Equal(composition, contracts.SerializeCompositionUtf8(validated.Plan.Composition));

                fixture.Gallery.SelectedTemplate =
                    fixture.Gallery.LibraryEntries.First(entry => entry.TemplateId != templateId);
                Assert.NotSame(instance, fixture.Gallery.ActiveInstance);
                await fixture.Gallery.RefreshLibraryCommand.ExecuteAsync(null);
                fixture.Gallery.SelectedTemplate =
                    fixture.Gallery.LibraryEntries.Single(entry => entry.TemplateId == templateId);
                await fixture.WaitForPreviewAsync();
                Assert.Same(instance, fixture.Gallery.ActiveInstance);
                Assert.Same(snapshot, instance.Snapshot);
                Assert.Equal(composition, contracts.SerializeCompositionUtf8(fixture.Gallery.PreviewPlan!.Composition));
                fixture.Gallery.RefreshPreviewCommand.Execute(null);
                await fixture.WaitForPreviewAsync();
                Assert.Equal(composition, contracts.SerializeCompositionUtf8(fixture.Gallery.PreviewPlan!.Composition));

                var output = Path.Combine(fixture.Output, templateId);
                Directory.CreateDirectory(output);
                fixture.Session.OutputEditor.DestinationFolder = output;
                Assert.True(fixture.Session.ExportSelectedCommand.CanExecute(null));
                await fixture.Session.ExportSelectedCommand.ExecuteAsync(null);
                var exported = Assert.Single(Directory.GetFiles(output));
                Assert.Equal(previewPlan.Layout.CanvasPixelSize, probes.Probe(exported).NormalizedPixelSize);
                Assert.Same(instance, photo.WatermarkInstance);
                Assert.Empty(instance.Overrides);
            }
        });

    [Fact]
    public Task
        Published_snapshots_photo_overrides_metadata_preview_export_and_studio_capture_share_the_real_gallery_route() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync("DSC_0411-3.jpg", "_DSC9219-2.png");
            var first = fixture.Session.Images.Single(photo =>
                photo.Format == Parergon.App.Models.Images.ImageFileFormat.Jpeg);
            var second = fixture.Session.Images.Single(photo =>
                photo.Format == Parergon.App.Models.Images.ImageFileFormat.Png);
            var published =
                fixture.Gallery.LibraryEntries.Single(entry => entry.TemplateId == "builtin.classic-camera");
            fixture.Gallery.SelectedTemplate = published;
            Assert.All(fixture.Session.Images, photo => Assert.NotNull(photo.WatermarkInstance));
            foreach (var photo in fixture.Session.Images)
            {
                photo.IsSelected = true;
            }

            await fixture.SelectAsync(second);
            Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
            await fixture.SelectAsync(first);
            var firstInstance  = first.WatermarkInstance!;
            var secondInstance = second.WatermarkInstance!;
            Assert.NotEqual(firstInstance.InstanceId, secondInstance.InstanceId);
            Assert.NotSame(firstInstance.Snapshot, secondInstance.Snapshot);
            Assert.Equal(published.Document.CurrentRevision.Snapshot.ContentHash, firstInstance.Snapshot.ContentHash);
            Assert.Equal(firstInstance.Snapshot.ContentHash, secondInstance.Snapshot.ContentHash);
            Assert.Equal(first.PhotoId, firstInstance.PhotoId);
            Assert.Equal(second.PhotoId, secondInstance.PhotoId);
            Assert.Empty(firstInstance.Overrides);
            Assert.Empty(secondInstance.Overrides);

            var size = fixture.Instances.GetFields(firstInstance).Single(field =>
                field.Rule.Property == "text.fontSize" && field.Target is NodeCapabilityTarget
                {
                    NodeId: "classic-camera-model"
                });
            var candidate = fixture.Instances.CaptureCandidate(firstInstance, [
                new GalleryFieldOverride(size.Target, "text.fontSize",
                    new GalleryValue<DesignFontSize>(new() { Value = 18 }))
            ]);
            await fixture.Renderer.ValidateAsync(
                new(first.PhotoId, first.SourcePath, candidate.Materialized.Snapshot, OutputPpi: 300),
                TestContext.Current.CancellationToken);
            fixture.Instances.Commit(firstInstance, candidate);
            fixture.RefreshPreview();
            await fixture.WaitForPreviewAsync();
            var displayModel = CameraModelFormatter.Format(first.Metadata.CameraMake, first.Metadata.CameraModel);
            var firstTexts   = Texts(fixture.Gallery.PreviewPlan!);
            var firstFont    = firstTexts.Single(item => item.Text == displayModel).FontSizePx;
            // The bar's text may be fitted as a whole, so compare with the untouched 16 du capture time beside it.
            Assert.Equal(18d / 16, firstFont / firstTexts.Min(item => item.FontSizePx), 6);
            Assert.Single(firstInstance.Overrides);
            Assert.Empty(secondInstance.Overrides);
            Assert.Equal(published.Document.CurrentRevision.Snapshot.ContentHash, firstInstance.Snapshot.ContentHash);

            fixture.Session.ImageData.BeginEditCommand.Execute(null);
            Assert.NotNull(fixture.Session.ImageData.Draft);
            fixture.Session.ImageData.Draft.CameraText = "NIKON GALLERY CUSTOM CAMERA";
            fixture.Session.ImageData.CompleteEditCommand.Execute(null);
            Assert.False(fixture.Session.ImageData.IsEditing);
            await fixture.WaitForPreviewAsync();
            Assert.Equal("NIKON GALLERY CUSTOM CAMERA", first.Metadata.CameraModel);
            Assert.Contains(Texts(fixture.Gallery.PreviewPlan!),
                item => item.Text.Contains("GALLERY CUSTOM CAMERA", StringComparison.Ordinal));
            Assert.Equal(1, firstInstance.EditRevision);
            fixture.Capture("gallery-v8-first-photo");

            await fixture.SelectAsync(second);
            Assert.Equal("ILCE-7M4", second.Metadata.CameraModel);
            Assert.Contains(Texts(fixture.Gallery.PreviewPlan!), item => item.Text == "ILCE-7M4");
            Assert.DoesNotContain(Texts(fixture.Gallery.PreviewPlan!),
                item => item.Text.Contains("GALLERY CUSTOM CAMERA", StringComparison.Ordinal));
            Assert.Empty(secondInstance.Overrides);
            Assert.Equal(0, secondInstance.EditRevision);
            var secondPlan = fixture.Gallery.PreviewPlan!;
            fixture.Capture("gallery-v8-second-photo");

            await fixture.SelectAsync(first);
            Assert.Same(firstInstance, fixture.Gallery.ActiveInstance);
            Assert.Contains(Texts(fixture.Gallery.PreviewPlan!),
                item => item.Text.Contains("GALLERY CUSTOM CAMERA", StringComparison.Ordinal));
            var firstPlan = fixture.Gallery.PreviewPlan!;
            var fitted    = fixture.Session.PreviewBitmap;
            fixture.Session.UpdatePreviewViewport(new PreviewViewportState { Mode = PreviewZoomMode.ActualSize },
                new Size(700, 500), 1);
            await fixture.WaitForPreviewAsync();
            Assert.NotSame(fitted, fixture.Session.PreviewBitmap);
            Assert.True(Math.Max(fixture.Session.PreviewBitmap!.PixelSize.Width,
                fixture.Session.PreviewBitmap.PixelSize.Height) > 1280);
            Assert.Equal(18d / 16,
                Texts(fixture.Gallery.PreviewPlan!)
                    .Single(item => item.Text.Contains("GALLERY CUSTOM CAMERA", StringComparison.Ordinal)).FontSizePx /
                Texts(fixture.Gallery.PreviewPlan!).Min(item => item.FontSizePx), 6);
            Assert.Equal(firstPlan.Layout.CanvasPixelSize, fixture.Gallery.PreviewPlan!.Layout.CanvasPixelSize);
            fixture.Session.UpdatePreviewViewport(new PreviewViewportState { Mode = PreviewZoomMode.Fit },
                new Size(700, 500), 1);
            await fixture.WaitForPreviewAsync();
            fixture.Session.OutputEditor.DestinationFolder = fixture.Output;
            Assert.True(fixture.Session.ExportSelectedCommand.CanExecute(null));
            await fixture.Session.ExportSelectedCommand.ExecuteAsync(null);
            Assert.False(fixture.Session.IsExporting);
            Assert.Equal(2, Directory.GetFiles(fixture.Output).Length);
            var jpegOutput = Path.Combine(fixture.Output, "DSC_0411-3_watermarked.jpg");
            var pngOutput  = Path.Combine(fixture.Output, "_DSC9219-2_watermarked.png");
            Assert.True(File.Exists(jpegOutput), fixture.Session.ExportSummaryToolTip);
            Assert.True(File.Exists(pngOutput), fixture.Session.ExportSummaryToolTip);
            var probes = fixture.Services.GetRequiredService<ImageProbeService>();
            Assert.Equal(firstPlan.Layout.CanvasPixelSize, probes.Probe(jpegOutput).NormalizedPixelSize);
            Assert.Equal(secondPlan.Layout.CanvasPixelSize, probes.Probe(pngOutput).NormalizedPixelSize);

            Assert.True(fixture.Gallery.CreateStudioDraftCommand.CanExecute(null));
            fixture.Gallery.CreateStudioDraftCommand.Execute(null);
            Assert.True(fixture.Workspace.IsStudioActive);
            var draft = fixture.Workspace.Studio.ActiveDraft!;
            Assert.NotNull(draft);
            Assert.Null(draft.Baseline);
            Assert.Null(draft.SaveTarget);
            Assert.True(draft.HasUnsavedChanges);
            Assert.Equal(firstInstance.InstanceId, draft.Source.InstanceId);
            var camera = Flatten(draft.WorkingDefinition.InfoBars[0].Root).OfType<TextNode>()
                .Single(node => node.NodeId == "classic-camera-model");
            Assert.IsType<MetadataBinding>(Assert.Single(camera.Content.Segments));
            Assert.Equal(18, camera.TextStyle!.FontSize!.Value!.Value);
            await fixture.Workspace.Studio.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30),
                TestContext.Current.CancellationToken);
            Assert.False(fixture.Workspace.Studio.HasPreviewError, fixture.Workspace.Studio.PreviewError);
            Assert.Equal(300, fixture.Workspace.Studio.PreviewPlan!.OutputContext.OutputPpi);
            Assert.Contains(Texts(fixture.Workspace.Studio.PreviewPlan!),
                item => item.Text.Contains("GALLERY CUSTOM CAMERA", StringComparison.Ordinal));
            Assert.Equal(18d / 16,
                Texts(fixture.Workspace.Studio.PreviewPlan!).Single(item =>
                    item.Text.Contains("GALLERY CUSTOM CAMERA", StringComparison.Ordinal)).FontSizePx /
                Texts(fixture.Workspace.Studio.PreviewPlan!).Min(item => item.FontSizePx), 6);
            Assert.Single(firstInstance.Overrides);
            Assert.Empty(secondInstance.Overrides);
            fixture.Capture("gallery-v8-photo-effect-in-studio");
        });

    [Fact]
    public Task Refresh_after_deleting_a_library_entry_preserves_the_captured_photo_instance_and_rendering() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync("DSC_0411-3.jpg");
            var builtIn = fixture.Gallery.LibraryEntries
                .Single(entry => entry.TemplateId == "builtin.classic-camera").Document;
            var created = await fixture.Repository.CreateAsync(
                TemplateEntryMetadata.FromDocument(builtIn) with { Name = "Temporary published design" },
                builtIn.CurrentRevision.Snapshot, TestContext.Current.CancellationToken);
            await fixture.Gallery.RefreshLibraryCommand.ExecuteAsync(null);
            fixture.Gallery.SelectedTemplate =
                fixture.Gallery.LibraryEntries.Single(entry => entry.TemplateId == created.TemplateId);
            Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
            await fixture.WaitForPreviewAsync();
            var instance     = fixture.Gallery.ActiveInstance!;
            var snapshot     = instance.Snapshot;
            var originalPlan = fixture.Gallery.PreviewPlan!;
            await fixture.Repository.DeleteAsync(created.TemplateId, created.EntryVersion,
                TestContext.Current.CancellationToken);
            await fixture.Gallery.RefreshLibraryCommand.ExecuteAsync(null);
            Assert.DoesNotContain(fixture.Gallery.LibraryEntries, entry => entry.TemplateId == created.TemplateId);
            Assert.Same(instance, fixture.Gallery.ActiveInstance);
            Assert.Same(snapshot, instance.Snapshot);
            await fixture.WaitForPreviewAsync();
            Assert.Equal(snapshot.ContentHash, instance.Snapshot.ContentHash);
            Assert.Equal("Temporary published design", fixture.Gallery.ActiveTemplateName);
            var captured = await fixture.Renderer.ValidateAsync(
                new(instance.PhotoId, fixture.Session.SelectedImage!.SourcePath, snapshot, OutputPpi: 300),
                TestContext.Current.CancellationToken);
            var contracts = fixture.Services.GetRequiredService<NativeRenderContractSerializer>();
            Assert.Equal(contracts.SerializeCompositionUtf8(originalPlan.Composition),
                contracts.SerializeCompositionUtf8(captured.Plan.Composition));
            Assert.True(fixture.Session.HasPreviewBitmap);
        });

    [Fact]
    public Task Opening_a_photo_effect_respects_the_existing_studio_draft_discard_guard() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync("DSC_0411-3.jpg");
            fixture.Gallery.SelectedTemplate =
                fixture.Gallery.LibraryEntries.Single(entry => entry.TemplateId == "builtin.classic-camera");
            Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
            await fixture.WaitForPreviewAsync();
            fixture.Workspace.ShowStudioCommand.Execute(null);
            fixture.Workspace.Studio.NewCommand.Execute(null);
            var oldDraft = fixture.Workspace.Studio.ActiveDraft!;
            Assert.True(oldDraft.HasUnsavedChanges);
            fixture.Workspace.ShowGalleryCommand.Execute(null);
            fixture.Gallery.CreateStudioDraftCommand.Execute(null);
            Assert.True(fixture.Workspace.IsStudioActive);
            Assert.True(fixture.Workspace.Studio.IsDraftChangeConfirmationOpen);
            Assert.Same(oldDraft, fixture.Workspace.Studio.ActiveDraft);
            Assert.False(oldDraft.IsClosed);
            fixture.Workspace.Studio.CancelDialogCommand.Execute(null);
            Assert.Same(oldDraft, fixture.Workspace.Studio.ActiveDraft);
            Assert.False(oldDraft.IsClosed);
            fixture.Workspace.ShowGalleryCommand.Execute(null);
            fixture.Gallery.CreateStudioDraftCommand.Execute(null);
            fixture.Workspace.Studio.ConfirmDiscardCommand.Execute(null);
            Assert.True(oldDraft.IsClosed);
            Assert.NotSame(oldDraft, fixture.Workspace.Studio.ActiveDraft);
            Assert.Equal(fixture.Gallery.ActiveInstance!.InstanceId,
                fixture.Workspace.Studio.ActiveDraft!.Source.InstanceId);
            Assert.Null(fixture.Workspace.Studio.ActiveDraft.Baseline);
            Assert.Null(fixture.Workspace.Studio.ActiveDraft.SaveTarget);
            await fixture.Workspace.Studio.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30),
                TestContext.Current.CancellationToken);
            Assert.False(fixture.Workspace.Studio.HasPreviewError, fixture.Workspace.Studio.PreviewError);
        });

    private static NativeTextInfoBarItem[] Texts(Parergon.App.Models.Rendering.Containers.ContainerNativePlan plan) =>
        plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>().ToArray();

    private static IEnumerable<DesignNode> Flatten(DesignNode node)
    {
        yield return node;
        if (node is ContainerNode container)
        {
            foreach (var child in container.Children)
            {
                foreach (var descendant in Flatten(child.Node))
                {
                    yield return descendant;
                }
            }
        }
    }

    private sealed class SampleMetadataSource(ImageMetadata metadata) : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => metadata;
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _parent =
            Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.GalleryV8Workspace"));

        private readonly string     _root;
        private readonly MainWindow _window;

        public Fixture(IImageMetadataSource? metadata = null)
        {
            _root  = Path.Combine(_parent, Guid.NewGuid().ToString("N"));
            Output = Path.Combine(_root, "output");
            Directory.CreateDirectory(Output);
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();
            var registrations = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(_root, "library") });
            if (metadata is not null)
            {
                registrations.AddSingleton(metadata);
            }

            Services  = registrations.BuildServiceProvider();
            Workspace = Services.GetRequiredService<WorkspaceViewModel>();
            _window   = new MainWindow(localization) { DataContext = Workspace };
            Arrange();
        }

        public ServiceProvider Services
        {
            get;
        }

        public WorkspaceViewModel Workspace
        {
            get;
        }

        public GalleryWorkspaceViewModel    Gallery    => Workspace.Gallery;
        public GalleryPhotoSessionViewModel Session    => Gallery.Session;
        public ITemplateLibraryRepository   Repository => Services.GetRequiredService<ITemplateLibraryRepository>();
        public GalleryInstanceService       Instances  => Services.GetRequiredService<GalleryInstanceService>();
        public GalleryTemplateRenderService Renderer   => Services.GetRequiredService<GalleryTemplateRenderService>();

        public string Output
        {
            get;
        }

        public async Task InitializeAsync(params string[] names)
        {
            await Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            await Session.AddImagesAsync(names.Select(name => Path.Combine(AppContext.BaseDirectory, "photos", name)));
            Assert.Equal(names.Length, Session.Images.Count);
            await WaitForSourceAsync(Session.SelectedImage!);
            Assert.All(Session.Images, photo => Assert.NotNull(photo.WatermarkInstance));
        }

        public async Task SelectAsync(ImageItemViewModel photo)
        {
            Session.SelectedImage = photo;
            await WaitForSourceAsync(photo);
            await WaitForPreviewAsync();
        }

        public void RefreshPreview()
        {
            Gallery.OnPhotoChanged();
            Session.UpdatePreviewViewport(new PreviewViewportState(), new Size(640, 640), 1);
        }

        private async Task WaitForSourceAsync(ImageItemViewModel photo)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (!Session.HasSourceImage || !ReferenceEquals(Session.SelectedImage, photo) ||
                   photo.Metadata.CameraModel is null)
            {
                Assert.True(DateTime.UtcNow < deadline,
                    "The selected real photo did not finish loading: " + Session.StatusMessage);
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
        }

        public async Task WaitForPreviewAsync()
        {
            await Gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.False(Gallery.HasPreviewError, Gallery.PreviewError);
            Assert.NotNull(Gallery.PreviewPlan);
            Assert.True(Session.HasPreviewBitmap);
        }

        private void Arrange()
        {
            _window.Measure(new Size(1280, 780));
            _window.Arrange(new Rect(0, 0, 1280, 780));
            _window.UpdateLayout();
            var content = (Control)_window.Content!;
            foreach (var child in content.GetVisualDescendants().OfType<Layoutable>())
            {
                child.InvalidateMeasure();
                child.InvalidateArrange();
            }

            content.InvalidateMeasure();
            content.InvalidateArrange();
            content.Measure(new Size(1280, 780));
            content.Arrange(new Rect(0, 0, 1280, 780));
            content.UpdateLayout();
        }

        public void Capture(string name)
        {
            var directory = Environment.GetEnvironmentVariable("PARERGON_GALLERY_V8_ARTIFACT_DIR");
            if (string.IsNullOrWhiteSpace(directory))
            {
                return;
            }

            Directory.CreateDirectory(directory);
            Arrange();
            using var image = new RenderTargetBitmap(new PixelSize(1280, 780));
            image.Render((Visual)_window.Content!);
            image.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
        }

        public void Dispose()
        {
            _window.DataContext = null;
            _window.Close();
            Services.Dispose();
            var resolved = Path.GetFullPath(_root);
            if (!resolved.StartsWith(_parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "The Gallery workspace test directory escaped its temporary boundary.");
            }

            if (Directory.Exists(resolved))
            {
                Directory.Delete(resolved, recursive: true);
            }
        }
    }
}
