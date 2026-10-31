using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels;
using Xunit;
using PixelRect = Parergon.App.Models.Rendering.PixelRect;

namespace Parergon.TemplateContractTests;

public sealed class GalleryCandidatePreviewTests {
    [Fact]
    public Task Trial_preview_does_not_create_an_instance_until_apply_and_undo_restores_the_unapplied_photo() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        var photo = fixture.AddPhoto("trial");
        fixture.Gallery.Session.SelectedImage = photo;
        var source = fixture.Source(photo);
        fixture.Gallery.RequestPreview(source);

        fixture.Gallery.SelectTemplateForPreview(fixture.Gallery.SelectedTemplate!);
        var request = Assert.Single(fixture.Renderer.Requests);
        var work = fixture.Gallery.PreviewWork;
        var rendered = fixture.Renderer.Complete(request);
        await work;

        Assert.True(fixture.Gallery.IsCandidatePreview);
        Assert.Same(source, request.Input.PreviewSource);
        Assert.Same(rendered.Bitmap, fixture.Gallery.Session.PreviewBitmap);
        Assert.Null(photo.V8WatermarkInstance);
        Assert.Empty(fixture.Gallery.Fields);
        Assert.False(fixture.Gallery.CanExport);
        Assert.False(fixture.Gallery.UndoApplyCommand.CanExecute(null));

        await fixture.Gallery.ApplyTemplateCommand.ExecuteAsync(null);
        Assert.NotNull(photo.V8WatermarkInstance);
        Assert.False(fixture.Gallery.IsCandidatePreview);
        fixture.Gallery.UndoApplyCommand.Execute(null);
        Assert.Null(photo.V8WatermarkInstance);
        Assert.False(fixture.Gallery.IsCandidatePreview);
    });

    [Fact]
    public Task Rapid_card_selection_and_photo_switch_reject_late_trial_results() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        var first = fixture.AddPhoto("first");
        var second = fixture.AddPhoto("second");
        fixture.Gallery.Session.SelectedImage = first;
        fixture.Gallery.RequestPreview(fixture.Source(first));
        var original = fixture.Gallery.SelectedTemplate!;
        var id = Guid.NewGuid().ToString("N");
        var alternative = new StudioLibraryEntryViewModel(original.Document with {
            TemplateId = id,
            Name = "Alternative",
            CurrentRevision = original.Document.CurrentRevision with { TemplateId = id },
        });
        fixture.Gallery.LibraryEntries.Add(alternative);

        fixture.Gallery.SelectTemplateForPreview(original);
        var oldWork = fixture.Gallery.PreviewWork;
        var oldRequest = fixture.Renderer.Requests[0];
        fixture.Gallery.SelectTemplateForPreview(alternative);
        var newWork = fixture.Gallery.PreviewWork;
        var newRequest = fixture.Renderer.Requests[1];
        Assert.True(oldRequest.Cancellation.IsCancellationRequested);
        var newest = fixture.Renderer.Complete(newRequest);
        await newWork;
        fixture.Renderer.Complete(oldRequest);
        await oldWork;
        Assert.Same(newest.Bitmap, fixture.Gallery.Session.PreviewBitmap);
        Assert.Equal("Alternative", fixture.Gallery.PreviewTemplateName);

        fixture.Gallery.SelectTemplateForPreview(original);
        var pendingWork = fixture.Gallery.PreviewWork;
        var pendingRequest = fixture.Renderer.Requests[2];
        fixture.Gallery.Session.SelectedImage = second;
        Assert.True(pendingRequest.Cancellation.IsCancellationRequested);
        Assert.False(fixture.Gallery.IsCandidatePreview);
        fixture.Renderer.Complete(pendingRequest);
        await pendingWork;
        Assert.Null(fixture.Gallery.Session.PreviewBitmap);
        Assert.Null(first.V8WatermarkInstance);
        Assert.Null(second.V8WatermarkInstance);
    });

    [Fact]
    public Task Ppi_changes_and_refresh_keep_an_unapplied_trial_and_use_the_new_output_context() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        var photo = fixture.AddPhoto("ppi-trial");
        fixture.Gallery.Session.SelectedImage = photo;
        fixture.Gallery.RequestPreview(fixture.Source(photo));
        fixture.Gallery.SelectTemplateForPreview(fixture.Gallery.SelectedTemplate!);
        var firstWork = fixture.Gallery.PreviewWork;
        fixture.Renderer.Complete(fixture.Renderer.Requests[0]);
        await firstWork;
        Assert.True(fixture.Gallery.RefreshPreviewCommand.CanExecute(null));

        fixture.Gallery.OutputPpiText = "300";
        var ppiWork = fixture.Gallery.PreviewWork;
        var ppiRequest = fixture.Renderer.Requests[1];
        Assert.True(fixture.Gallery.IsCandidatePreview);
        Assert.Equal(300d, ppiRequest.Input.OutputPpi);
        fixture.Renderer.Complete(ppiRequest);
        await ppiWork;

        fixture.Gallery.RefreshPreviewCommand.Execute(null);
        var refreshWork = fixture.Gallery.PreviewWork;
        var refreshRequest = fixture.Renderer.Requests[2];
        Assert.True(fixture.Gallery.IsCandidatePreview);
        Assert.Equal(300d, refreshRequest.Input.OutputPpi);
        var refreshed = fixture.Renderer.Complete(refreshRequest);
        await refreshWork;
        Assert.Same(refreshed.Bitmap, fixture.Gallery.Session.PreviewBitmap);
        Assert.Null(photo.V8WatermarkInstance);
    });

    [Fact]
    public Task Search_selecting_a_different_template_clears_the_old_unapplied_trial() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        var photo = fixture.AddPhoto("search-trial");
        fixture.Gallery.Session.SelectedImage = photo;
        fixture.Gallery.RequestPreview(fixture.Source(photo));
        var original = fixture.Gallery.SelectedTemplate!;
        var id = Guid.NewGuid().ToString("N");
        var alternative = new StudioLibraryEntryViewModel(original.Document with {
            TemplateId = id,
            Name = "Alternative",
            CurrentRevision = original.Document.CurrentRevision with { TemplateId = id },
        });
        fixture.Gallery.LibraryEntries.Add(alternative);
        fixture.Gallery.SelectTemplateForPreview(original);
        var work = fixture.Gallery.PreviewWork;
        fixture.Renderer.Complete(fixture.Renderer.Requests[0]);
        await work;

        fixture.Gallery.LibraryBrowser.SearchText = "Alternative";

        Assert.Same(alternative, fixture.Gallery.SelectedTemplate);
        Assert.False(fixture.Gallery.IsCandidatePreview);
        Assert.Null(fixture.Gallery.Session.PreviewBitmap);
        Assert.Single(fixture.Renderer.Requests);
        Assert.False(fixture.Gallery.RefreshPreviewCommand.CanExecute(null));
        Assert.Null(photo.V8WatermarkInstance);
    });

    [Fact]
    public Task Reloading_a_new_revision_of_the_same_template_clears_the_old_trial() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        var photo = fixture.AddPhoto("revision-trial");
        fixture.Gallery.Session.SelectedImage = photo;
        fixture.Gallery.RequestPreview(fixture.Source(photo));
        var original = fixture.Gallery.SelectedTemplate!;
        fixture.Gallery.SelectTemplateForPreview(original);
        var work = fixture.Gallery.PreviewWork;
        fixture.Renderer.Complete(fixture.Renderer.Requests[0]);
        await work;
        var snapshot = original.Document.CurrentRevision.Snapshot;
        var updatedSnapshot = new TemplateDocumentSerializer().CreateSnapshot(snapshot.Definition with {
            Canvas = snapshot.Definition.Canvas with { PhotoCornerRadius = snapshot.Definition.Canvas.PhotoCornerRadius + 1 },
        }, snapshot.Capabilities);
        var updated = new StudioLibraryEntryViewModel(original.Document with {
            EntryVersion = original.Document.EntryVersion + 1,
            CurrentRevision = original.Document.CurrentRevision with {
                ContentRevision = original.Document.CurrentRevision.ContentRevision + 1,
                Snapshot = updatedSnapshot,
            },
        });

        fixture.Gallery.LibraryEntries[fixture.Gallery.LibraryEntries.IndexOf(original)] = updated;

        Assert.Equal(original.TemplateId, updated.TemplateId);
        Assert.NotEqual(snapshot.ContentHash, updatedSnapshot.ContentHash);
        Assert.Same(updated, fixture.Gallery.SelectedTemplate);
        Assert.False(fixture.Gallery.IsCandidatePreview);
        Assert.Null(fixture.Gallery.Session.PreviewBitmap);
        Assert.Single(fixture.Renderer.Requests);
    });

    [Fact]
    public Task Switching_to_a_new_photo_version_waits_for_its_source_before_rendering_a_trial() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        var original = fixture.AddPhoto("version-trial");
        fixture.Gallery.Session.SelectedImage = original;
        var originalSource = fixture.Source(original);
        fixture.Gallery.RequestPreview(originalSource);
        fixture.Gallery.SelectTemplateForPreview(fixture.Gallery.SelectedTemplate!);
        var work = fixture.Gallery.PreviewWork;
        fixture.Renderer.Complete(fixture.Renderer.Requests[0]);
        await work;
        var size = original.EncodedPixelSize;
        var replacement = new ImageItemViewModel(new ImageProbe(original.SourcePath, new ImageFileVersion(2, 2), original.DisplayName,
            original.Format, size, size, 1), 192) { IsSelected = true };
        fixture.Gallery.Session.Images.Add(replacement);

        fixture.Gallery.Session.SelectedImage = replacement;
        fixture.Gallery.SelectTemplateForPreview(fixture.Gallery.SelectedTemplate!);
        Assert.True(fixture.Gallery.IsCandidatePreview);
        Assert.Single(fixture.Renderer.Requests);

        var replacementSource = fixture.Source(replacement);
        fixture.Gallery.RequestPreview(replacementSource);
        var replacementRequest = fixture.Renderer.Requests[1];
        Assert.Same(replacementSource, replacementRequest.Input.PreviewSource);
        Assert.NotSame(originalSource, replacementRequest.Input.PreviewSource);
        Assert.Equal(replacement.Version, replacementRequest.Input.PreviewSourceVersion);
        var replacementWork = fixture.Gallery.PreviewWork;
        fixture.Renderer.Complete(replacementRequest);
        await replacementWork;
    });

    [Fact]
    public Task Editing_a_library_card_in_studio_preserves_the_existing_draft_when_replacement_is_canceled() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        var workspace = fixture.Services.GetRequiredService<WorkspaceViewModel>();
        var oldDraft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.Studio.OpenDraft(oldDraft);
        oldDraft.SetInputBuffer("caption", "Unapplied Studio input");

        workspace.OpenSelectedTemplateInStudioCommand.Execute(null);
        Assert.True(workspace.IsStudioActive);
        Assert.True(workspace.Studio.IsDraftChangeConfirmationOpen);
        Assert.Same(oldDraft, workspace.Studio.ActiveDraft);
        workspace.Studio.CancelDialogCommand.Execute(null);
        Assert.Same(oldDraft, workspace.Studio.ActiveDraft);
        Assert.False(oldDraft.IsClosed);
        Assert.Equal("Unapplied Studio input", oldDraft.InputBuffers["caption"]);

        workspace.OpenSelectedTemplateInStudioCommand.Execute(fixture.Gallery.SelectedTemplate);
        workspace.Studio.ConfirmDiscardCommand.Execute(null);
        Assert.True(oldDraft.IsClosed);
        Assert.NotSame(oldDraft, workspace.Studio.ActiveDraft);
        Assert.Equal(fixture.Gallery.SelectedTemplate!.TemplateId, workspace.Studio.ActiveDraft!.Source.TemplateId);
        Assert.Empty(fixture.Gallery.Session.Images);
    });

    private sealed class Fixture : IDisposable {
        public Fixture() {
            Services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(StudioTestFixtures.Document()))
                .AddSingleton<IGalleryTemplateRenderService>(Renderer)
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateExitPreferences(preferencePath: null))
                .BuildServiceProvider();
            Gallery = Services.GetRequiredService<GalleryWorkspaceViewModel>();
        }

        public ServiceProvider Services { get; }
        public GalleryWorkspaceViewModel Gallery { get; }
        public TrialRenderer Renderer { get; } = new();

        public ImageItemViewModel AddPhoto(string name) {
            var size = new RasterImageSize(1000, 600);
            var path = Path.GetFullPath(Path.Combine("build", "unavailable-test-photos", Guid.NewGuid().ToString("N"), name + ".jpg"));
            var photo = new ImageItemViewModel(new ImageProbe(path, new ImageFileVersion(1, 1), path,
                ImageFileFormat.Jpeg, size, size, 1), 192) { IsSelected = true };
            Gallery.Session.Images.Add(photo);
            return photo;
        }

        public LoadedImage Source(ImageItemViewModel photo) => new(photo.SourcePath, photo.Format, photo.EncodedPixelSize,
            null, new ImageMetadata { Orientation = 1, CameraModel = "Controlled camera" });

        public void Dispose() {
            Gallery.Dispose();
            foreach (var request in Renderer.Requests) request.Completion.TrySetCanceled();
            Services.Dispose();
        }
    }

    private sealed class TrialRenderer : IGalleryTemplateRenderService {
        public List<TrialRequest> Requests { get; } = [];
        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
            CancellationToken cancellationToken = default) => Task.FromResult<GalleryPhotoValidationResult>(null!);

        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default) {
            if (previewLongEdge == 192) return Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));
            var request = new TrialRequest(input, cancellationToken);
            Requests.Add(request);
            return request.Completion.Task;
        }

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public TemplatePreviewResult Complete(TrialRequest request) {
            var size = new RasterImageSize(1000, 600);
            var output = new ContainerOutputContext(size, size, request.Input.OutputPpi);
            var rect = new DuRect(0, 0, output.PhotoSizeDu.Width, output.PhotoSizeDu.Height);
            var layout = new ContainerCompositionLayout(rect, rect, [], size);
            var none = new NativeResolvedFrameSide(Parergon.App.Models.Templates.FrameSideType.None, PixelRect.Empty, null, null);
            var nativeLayout = new NativeResolvedLayout(size, new PixelRect(0, 0, size.Width, size.Height), new(none, none, none, none), []);
            var plan = new ContainerNativePlan(output, layout, new NativeCompositionPlan(nativeLayout, []));
            var bitmap = new WriteableBitmap(new PixelSize(100, 60), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            var source = new LoadedImage(request.Input.SourcePath, ImageFileFormat.Jpeg, size, null, new ImageMetadata { Orientation = 1 });
            var result = new TemplatePreviewResult(bitmap, plan, source);
            request.Completion.SetResult(result);
            return result;
        }
    }

    private sealed record TrialRequest(GalleryPhotoRenderInput Input, CancellationToken Cancellation) {
        public TaskCompletionSource<TemplatePreviewResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
