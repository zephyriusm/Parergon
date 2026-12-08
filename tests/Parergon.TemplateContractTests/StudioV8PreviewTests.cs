using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;
using Xunit;
using DesignContainer = Parergon.App.Models.Templates.Documents.ContainerNode;
using DesignStack = Parergon.App.Models.Templates.Documents.StackLayout;
using PixelRect = Parergon.App.Models.Rendering.PixelRect;
namespace Parergon.TemplateContractTests;

public sealed class StudioV8PreviewTests
{
    [Fact]
    public Task Photo_and_ppi_are_preview_context_and_applied_structure_refreshes_without_moving_the_save_baseline() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var       source    = StudioTestFixtures.Document();
            var       previews  = new ControlledPreviews();
            using var workspace = Create(previews, source);
            var       draft     = StudioDraft.FromLibrary(source);
            workspace.OpenDraft(draft);
            var baseline = draft.Baseline;
            var first    = workspace.SetPreviewPhotoAsync("sample-one.jpg", TestContext.Current.CancellationToken);
            Assert.True(workspace.IsPreviewBusy);
            previews.Complete(0);
            await first;
            Assert.True(workspace.HasPreviewBitmap);
            Assert.False(draft.HasUnsavedChanges);
            Assert.Equal(0, draft.EditRevision);

            // Studio has no PPI input: layout no longer depends on it, so a refresh renders without one.
            _ = workspace.RefreshPreviewCommand.ExecuteAsync(null);
            Assert.Null(previews.Requests[1].Ppi);
            previews.Complete(1);
            await workspace.PreviewWork;
            Assert.False(draft.HasUnsavedChanges);
            Assert.Equal(0, draft.EditRevision);
            Assert.DoesNotContain("PPI", workspace.PreviewContextSummary);
            Assert.Contains("1200 × 800", workspace.PreviewContextSummary);

            workspace.NodeEditor!.StackGap = "31";
            Assert.Equal(2, previews.Requests.Count); // Unapplied text does not enter the render candidate.
            Assert.True(workspace.TryApplyInputs());
            var capturedRoot =
                Assert.IsType<DesignContainer>(previews.Requests[2].Snapshot.Definition.InfoBars[0].Root);
            Assert.Equal(31, Assert.IsType<DesignStack>(capturedRoot.Layout).Gap);
            previews.Complete(2);
            await workspace.PreviewWork;
            Assert.Same(baseline, draft.Baseline);
            Assert.True(draft.HasUnsavedChanges);
            Assert.False(workspace.HasPreviewError);
        });

    [Fact]
    public Task A_late_photo_result_cannot_replace_the_latest_preview_or_reopen_a_closed_draft() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var       previews  = new ControlledPreviews();
            using var workspace = Create(previews, StudioTestFixtures.Document());
            workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var old    = workspace.SetPreviewPhotoAsync("old.jpg", TestContext.Current.CancellationToken);
            var latest = workspace.SetPreviewPhotoAsync("latest.jpg", TestContext.Current.CancellationToken);
            Assert.True(previews.Requests[0].Cancellation.IsCancellationRequested);
            var current = previews.Complete(1);
            await latest;
            previews.Complete(0);
            await old;
            Assert.Same(current.Bitmap, workspace.PreviewBitmap);
            Assert.Equal("latest.jpg", workspace.PreviewPhotoName);

            var closing = workspace.SetPreviewPhotoAsync("closing.jpg", TestContext.Current.CancellationToken);
            var draft   = workspace.ActiveDraft!;
            workspace.CloseDraftCommand.Execute(null);
            Assert.False(workspace.HasDraft);
            Assert.True(draft.IsClosed);
            Assert.True(previews.Requests[2].Cancellation.IsCancellationRequested);
            previews.Complete(2);
            await closing;
            Assert.Null(workspace.PreviewBitmap);
            Assert.False(workspace.IsPreviewBusy);
            Assert.False(workspace.HasPreviewError);
        });

    [Fact]
    public Task Preview_failure_does_not_block_saving_or_advance_the_published_baseline() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var       source    = StudioTestFixtures.Document();
            var       previews  = new ControlledPreviews();
            using var workspace = Create(previews, source);
            var       draft     = StudioDraft.FromLibrary(source);
            workspace.OpenDraft(draft);
            var baseline = draft.Baseline;
            _ = workspace.SetPreviewPhotoAsync("sample.jpg", TestContext.Current.CancellationToken);
            Assert.False(workspace.HasError);
            Assert.Same(baseline, draft.Baseline);
            Assert.False(draft.HasUnsavedChanges);

            previews.Requests[0].Completion.SetException(new IOException("sample unavailable"));
            await workspace.PreviewWork;
            Assert.Contains("sample unavailable", workspace.PreviewError);
            Assert.Null(workspace.PreviewBitmap);
            Assert.Same(baseline, draft.Baseline);
            workspace.MetadataDescription = "Saved independently of the preview";
            await workspace.SaveCommand.ExecuteAsync(null);
            Assert.False(workspace.HasError, workspace.ErrorMessage);
            Assert.True(workspace.HasNotification);
            Assert.True(workspace.HasPreviewError);
            Assert.False(draft.HasUnsavedChanges);
            Assert.NotSame(baseline, draft.Baseline);
        });

    [Fact]
    public Task Disposal_cancels_in_flight_preview_and_rejects_its_late_result() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var previews  = new ControlledPreviews();
            var workspace = Create(previews, StudioTestFixtures.Document());
            workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var pending = workspace.SetPreviewPhotoAsync("sample.jpg", TestContext.Current.CancellationToken);
            workspace.Dispose();
            Assert.True(previews.Requests[0].Cancellation.IsCancellationRequested);
            previews.Complete(0);
            await pending;
            Assert.Null(workspace.PreviewBitmap);
            Assert.False(workspace.IsPreviewBusy);
        });

    private static StudioWorkspaceViewModel Create(ITemplatePreviewService previews, TemplateLibraryDocument document)
    {
        var repository = new ControlledStudioRepository(document);
        var serializer = new TemplateDocumentSerializer();
        return new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
            new StudioStructureEditor(serializer), serializer, new LocalizationService("en-US", preferencePath: null),
            previews);
    }

    private sealed class ControlledPreviews : ITemplatePreviewService
    {
        public List<Request> Requests
        {
            get;
        } = [];

        public Task<TemplatePreviewResult> RenderAsync(TemplateSnapshot snapshot, string photoPath,
            double? outputPpi = null,
            int previewLongEdge = 1280, CancellationToken cancellationToken = default)
        {
            var request = new Request(snapshot, photoPath, outputPpi, cancellationToken);
            Requests.Add(request);
            // Deliberately ignore cancellation to verify that the consumer rejects stale producer results.
            return request.Completion.Task;
        }

        public TemplatePreviewResult Complete(int index)
        {
            var request = Requests[index];
            var size    = new RasterImageSize(1200, 800);
            var output  = new ContainerOutputContext(size, size, request.Ppi);
            var rect    = new DuRect(0, 0, output.PhotoSizeDu.Width, output.PhotoSizeDu.Height);
            var layout  = new ContainerCompositionLayout(rect, rect, [], size);
            var none    = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
            var nativeLayout = new NativeResolvedLayout(size, new PixelRect(0, 0, size.Width, size.Height),
                new(none, none, none, none), []);
            var plan = new ContainerNativePlan(output, layout, new NativeCompositionPlan(nativeLayout, []));
            var bitmap = new WriteableBitmap(new PixelSize(12, 8), new Vector(96, 96), PixelFormat.Bgra8888,
                AlphaFormat.Premul);
            var source = new LoadedImage(request.PhotoPath, ImageFileFormat.Jpeg, size, null,
                new ImageMetadata { Orientation = 1 });
            var result = new TemplatePreviewResult(bitmap, plan, source);
            request.Completion.SetResult(result);
            return result;
        }
    }

    private sealed record Request(
        TemplateSnapshot Snapshot,
        string PhotoPath,
        double? Ppi,
        CancellationToken Cancellation)
    {
        public TaskCompletionSource<TemplatePreviewResult> Completion
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
