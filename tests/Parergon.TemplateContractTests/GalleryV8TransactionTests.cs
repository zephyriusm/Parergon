using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Xunit;
using PixelRect = Parergon.App.Models.Rendering.PixelRect;
namespace Parergon.TemplateContractTests;

public sealed class GalleryV8TransactionTests
{
    [Theory]
    [InlineData(typeof(ITemplateLibraryRepository))]
    [InlineData(typeof(GalleryInstanceService))]
    [InlineData(typeof(IGalleryTemplateRenderService))]
    public Task Missing_v8_services_fail_workspace_creation_instead_of_opening_a_legacy_gallery(Type serviceType) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var registrations = new ServiceCollection().AddWatermarkApplication();
            registrations.RemoveAll(serviceType);
            using var services = registrations.BuildServiceProvider();
            var error = Assert.Throws<InvalidOperationException>(() =>
                services.GetRequiredService<GalleryWorkspaceViewModel>());
            Assert.Contains(serviceType.FullName!, error.Message);
        });

    [Fact]
    public Task Refreshing_the_library_keeps_the_photo_instance_and_unapplied_input() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var photo = fixture.AddPhoto("one");
            fixture.Session.SelectedImage = photo;
            var instance = photo.WatermarkInstance!;
            var field    = fixture.Gallery.Fields.Single(item => item.IsTextContent);
            field.LiteralText             = "An unfinished v8 caption";
            fixture.Renderer.HoldPreviews = true;
            fixture.Gallery.RequestPreview(fixture.Source(photo));
            var preview = fixture.Renderer.Complete(Assert.Single(fixture.Renderer.Previews));
            await fixture.Gallery.PreviewWork;
            var canvas = fixture.Session.PreviewCanvasPixelSize;
            var status = fixture.Session.StatusMessage;
            await fixture.Gallery.RefreshLibraryCommand.ExecuteAsync(null);

            Assert.Same(instance, photo.WatermarkInstance);
            Assert.Same(instance, fixture.Gallery.ActiveInstance);
            Assert.Empty(instance.Overrides);
            Assert.Equal(0, instance.EditRevision);
            Assert.Same(field, fixture.Gallery.Fields.Single(item => item.IsTextContent));
            Assert.True(fixture.Gallery.HasPendingInputs);
            Assert.Equal("An unfinished v8 caption", field.LiteralText);
            Assert.Same(preview.Plan, fixture.Gallery.PreviewPlan);
            Assert.Same(preview.Bitmap, fixture.Session.PreviewBitmap);
            Assert.Equal(canvas, fixture.Session.PreviewCanvasPixelSize);
            Assert.Equal(status, fixture.Session.StatusMessage);
            Assert.False(canvas == default);
        });

    [Fact]
    public Task A_second_photo_validation_failure_keeps_both_previous_instances_and_their_snapshots() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first     = fixture.AddPhoto("one");
            var second    = fixture.AddPhoto("two");
            var firstOld  = first.WatermarkInstance!;
            var secondOld = second.WatermarkInstance!;
            fixture.Renderer.Validation = (input, _) => input.PhotoId == second.PhotoId
                ? Task.FromException<GalleryPhotoValidationResult>(
                    new InvalidOperationException("The second photo is invalid."))
                : Task.FromResult<GalleryPhotoValidationResult>(null!);

            await ApplyDraftToCheckedPhotosAsync(fixture);

            Assert.True(fixture.Gallery.HasError);
            Assert.Contains("second photo", fixture.Gallery.Error);
            Assert.Same(firstOld, first.WatermarkInstance);
            Assert.Same(secondOld, second.WatermarkInstance);
            Assert.Equal(0, firstOld.EditRevision);
            Assert.Equal(0, secondOld.EditRevision);
            Assert.Empty(firstOld.Overrides);
            Assert.Empty(secondOld.Overrides);
            Assert.Equal(new[] { first.PhotoId, second.PhotoId },
                fixture.Renderer.Validations.Select(input => input.PhotoId));
        });

    [Fact]
    public Task A_revision_change_while_an_apply_waits_rejects_the_whole_batch_without_losing_the_newer_edit() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first     = fixture.AddPhoto("one");
            var second    = fixture.AddPhoto("two");
            var firstOld  = first.WatermarkInstance!;
            var secondOld = second.WatermarkInstance!;
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            fixture.Renderer.Validation = (input, _) => input.PhotoId == second.PhotoId
                ? release.Task
                : Task.FromResult<GalleryPhotoValidationResult>(null!);

            var applying = ApplyDraftToCheckedPhotosAsync(fixture);
            Assert.True(fixture.Gallery.IsBusy);
            Assert.Equal(2, fixture.Renderer.Validations.Count);
            var field = fixture.Instances.GetFields(firstOld).Single(item => item.Rule.Property == "text.content");
            var newer = fixture.Instances.CaptureCandidate(firstOld, [
                new(field.Target, "text.content",
                    new GalleryValue<DesignTextContent>(new()
                    {
                        Segments = [new LiteralSegment { Value = "A newer photo edit" }]
                    }))
            ]);
            fixture.Instances.Commit(firstOld, newer);
            release.SetResult(null!);
            await applying;

            Assert.True(fixture.Gallery.HasError);
            Assert.Contains("changed", fixture.Gallery.Error, StringComparison.OrdinalIgnoreCase);
            Assert.Same(firstOld, first.WatermarkInstance);
            Assert.Same(secondOld, second.WatermarkInstance);
            Assert.Equal(1, firstOld.EditRevision);
            Assert.Equal(0, secondOld.EditRevision);
            Assert.Single(firstOld.Overrides);
            Assert.Empty(secondOld.Overrides);
            var text = Assert.IsType<TextNode>(Assert
                .IsType<ContainerNode>(fixture.Instances.Materialize(firstOld).Snapshot.Definition.InfoBars[0].Root)
                .Children[0].Node);
            Assert.Equal("A newer photo edit",
                Assert.IsType<LiteralSegment>(Assert.Single(text.Content.Segments)).Value);
        });

    [Fact]
    public Task Selection_changes_during_apply_do_not_redirect_the_captured_photo_targets() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first     = fixture.AddPhoto("one");
            var second    = fixture.AddPhoto("two");
            var third     = fixture.AddPhoto("three", selected: false);
            var firstOld  = first.WatermarkInstance;
            var secondOld = second.WatermarkInstance;
            var thirdOld  = third.WatermarkInstance;
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            fixture.Renderer.Validation = (input, _) => input.PhotoId == first.PhotoId
                ? release.Task
                : Task.FromResult<GalleryPhotoValidationResult>(null!);

            var applying = ApplyDraftToCheckedPhotosAsync(fixture);
            Assert.True(fixture.Gallery.IsBusy);
            first.IsSelected              = false;
            second.IsSelected             = false;
            third.IsSelected              = true;
            fixture.Session.SelectedImage = third;
            release.SetResult(null!);
            await applying;

            Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
            Assert.NotSame(firstOld, first.WatermarkInstance);
            Assert.NotSame(secondOld, second.WatermarkInstance);
            Assert.Same(thirdOld, third.WatermarkInstance);
            Assert.Same(third, fixture.Session.SelectedImage);
            Assert.Equal(new[] { first.PhotoId, second.PhotoId },
                fixture.Renderer.Validations.Select(input => input.PhotoId));
        });

    [Fact]
    public Task Preview_context_refresh_during_apply_preserves_every_previous_instance() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first     = fixture.AddPhoto("one");
            var second    = fixture.AddPhoto("two");
            var firstOld  = first.WatermarkInstance;
            var secondOld = second.WatermarkInstance;
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            fixture.Renderer.Validation = (input, _) => input.PhotoId == first.PhotoId
                ? release.Task
                : Task.FromResult<GalleryPhotoValidationResult>(null!);

            var applying = ApplyDraftToCheckedPhotosAsync(fixture);
            fixture.Gallery.RefreshPreviewCommand.Execute(null);
            release.SetResult(null!);
            await applying;

            Assert.True(fixture.Gallery.HasError);
            Assert.Same(firstOld, first.WatermarkInstance);
            Assert.Same(secondOld, second.WatermarkInstance);
            Assert.All(fixture.Renderer.Validations, input => Assert.Equal(300d, input.OutputPpi));
        });

    [Fact]
    public Task Invalid_field_input_is_retained_and_valid_pt_text_uses_the_internal_ppi_default() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var photo = fixture.AddPhoto("one");
            fixture.Session.SelectedImage = photo;
            var instance = photo.WatermarkInstance!;
            var snapshot = instance.Snapshot;
            var editor   = fixture.Gallery.Fields.Single(item => item.IsFontSize);
            editor.SelectedMode = editor.ModeOptions.Single(option => option.Value == "explicit");
            editor.FontSizeText = "unfinished";

            await editor.ApplyCommand.ExecuteAsync(null);
            Assert.True(fixture.Gallery.HasError);
            Assert.Equal("unfinished", editor.FontSizeText);
            Assert.True(editor.IsDirty);
            Assert.Same(snapshot, instance.Snapshot);
            Assert.Empty(instance.Overrides);
            Assert.Empty(fixture.Renderer.Validations);

            editor.FontSizeText = "18";
            fixture.Renderer.Validation = (input, _) => input.OutputPpi is null
                ? Task.FromException<GalleryPhotoValidationResult>(
                    new ContainerLayoutException("outputContext.outputPpi", "A PPI is required for pt text."))
                : Task.FromResult<GalleryPhotoValidationResult>(null!);
            await editor.ApplyCommand.ExecuteAsync(null);
            Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
            Assert.Same(instance, photo.WatermarkInstance);
            Assert.Same(snapshot, instance.Snapshot);
            Assert.Single(instance.Overrides);
            Assert.Equal(1, instance.EditRevision);
            Assert.False(fixture.Gallery.HasPendingInputs);
            Assert.Equal(300d, Assert.Single(fixture.Renderer.Validations).OutputPpi);
            var applied = Assert.IsType<GalleryValue<DesignFontSize>>(Assert.Single(instance.Overrides).Value).Value;
            Assert.Equal(18, applied.Value);
        });

    [Fact]
    public Task Switching_photos_keeps_each_instances_uncommitted_field_buffer_separate() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("one");
            var second = fixture.AddPhoto("two");
            fixture.Session.SelectedImage = first;
            var firstEditor = fixture.Gallery.Fields.Single(item => item.IsTextContent);
            firstEditor.LiteralText = "Uncommitted first-photo caption";
            Assert.True(fixture.Gallery.HasPendingInputs);

            fixture.Session.SelectedImage = second;
            var secondEditor = fixture.Gallery.Fields.Single(item => item.IsTextContent);
            Assert.NotSame(firstEditor, secondEditor);
            Assert.False(fixture.Gallery.HasPendingInputs);
            secondEditor.LiteralText = "Uncommitted second-photo caption";

            fixture.Session.SelectedImage = first;
            Assert.Same(firstEditor, fixture.Gallery.Fields.Single(item => item.IsTextContent));
            Assert.Equal("Uncommitted first-photo caption", firstEditor.LiteralText);
            Assert.True(fixture.Gallery.HasPendingInputs);
            fixture.Session.SelectedImage = second;
            Assert.Same(secondEditor, fixture.Gallery.Fields.Single(item => item.IsTextContent));
            Assert.Equal("Uncommitted second-photo caption", secondEditor.LiteralText);
            Assert.Empty(first.WatermarkInstance!.Overrides);
            Assert.Empty(second.WatermarkInstance!.Overrides);
            Assert.Equal(0, first.WatermarkInstance.EditRevision);
            Assert.Equal(0, second.WatermarkInstance.EditRevision);
        });

    [Fact]
    public Task Late_preview_results_cannot_replace_a_different_photo_or_commit_after_disposal() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("one");
            var second = fixture.AddPhoto("two");
            fixture.Renderer.HoldPreviews = true;
            fixture.Session.SelectedImage = first;
            fixture.Gallery.RequestPreview(fixture.Source(first));
            var oldWork    = fixture.Gallery.PreviewWork;
            var oldRequest = Assert.Single(fixture.Renderer.Previews);
            fixture.Session.SelectedImage = second;
            Assert.True(oldRequest.Cancellation.IsCancellationRequested);
            fixture.Gallery.RequestPreview(fixture.Source(second));
            var currentWork    = fixture.Gallery.PreviewWork;
            var currentRequest = fixture.Renderer.Previews[1];
            var current        = fixture.Renderer.Complete(currentRequest);
            await currentWork;
            Assert.Same(current.Bitmap, fixture.Session.PreviewBitmap);
            fixture.Renderer.Complete(oldRequest);
            await oldWork;
            Assert.Same(current.Bitmap, fixture.Session.PreviewBitmap);
            Assert.Same(second, fixture.Session.SelectedImage);

            fixture.Session.SelectedImage = first;
            fixture.Gallery.RequestPreview(fixture.Source(first));
            var closingWork    = fixture.Gallery.PreviewWork;
            var closingRequest = fixture.Renderer.Previews[2];
            fixture.Gallery.Dispose();
            Assert.True(closingRequest.Cancellation.IsCancellationRequested);
            fixture.Renderer.Complete(closingRequest);
            await closingWork;
            Assert.Null(fixture.Session.PreviewBitmap);
            Assert.Null(fixture.Gallery.PreviewPlan);
        });

    /// <summary>Applies a captured draft of the first configured photo to every checked photo, the batch path Studio uses.</summary>
    private static Task<bool> ApplyDraftToCheckedPhotosAsync(Fixture fixture) =>
        fixture.Gallery.ApplyDraftAsync(fixture.Instances.CreateDraft(fixture.Session.Images
            .First(photo => photo.WatermarkInstance is not null).WatermarkInstance!));

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider         _services;
        private readonly TemplateLibraryDocument _document = StudioTestFixtures.Document();

        public Fixture()
        {
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(_document))
                .AddSingleton<IGalleryTemplateRenderService>(Renderer)
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            Gallery   = _services.GetRequiredService<GalleryWorkspaceViewModel>();
            Instances = _services.GetRequiredService<GalleryInstanceService>();
        }

        public ControlledRenderer Renderer
        {
            get;
        } = new();

        public GalleryWorkspaceViewModel Gallery
        {
            get;
        }

        public GalleryPhotoSessionViewModel Session => Gallery.Session;

        public GalleryInstanceService Instances
        {
            get;
        }

        public Task InitializeAsync() => Gallery.InitializeAsync(TestContext.Current.CancellationToken);

        public ImageItemViewModel AddPhoto(string name, bool selected = true)
        {
            var size = new RasterImageSize(1000, 600);
            var path = Path.GetFullPath(Path.Combine("build", "unavailable-test-photos", Guid.NewGuid().ToString("N"),
                name + ".jpg"));
            var photo = new ImageItemViewModel(new ImageProbe(path, new ImageFileVersion(1, 1), path,
                ImageFileFormat.Jpeg, size, size, 1), 192) { IsSelected = selected };
            photo.WatermarkInstance = Instances.Apply(_document with { Name = "Previous " + name }, photo.PhotoId);
            Session.Images.Add(photo);
            return photo;
        }

        public LoadedImage Source(ImageItemViewModel photo) => new(photo.SourcePath, photo.Format,
            photo.EncodedPixelSize,
            null, new ImageMetadata { Orientation = 1, CameraModel = "Controlled camera" });

        public void Dispose()
        {
            Gallery.Dispose();
            Renderer.CancelPending();
            _services.Dispose();
        }
    }

    private sealed class ControlledRenderer : IGalleryTemplateRenderService
    {
        public List<GalleryPhotoRenderInput> Validations
        {
            get;
        } = [];

        public List<PreviewRequest> Previews
        {
            get;
        } = [];

        public bool HoldPreviews
        {
            get;
            set;
        }

        public Func<GalleryPhotoRenderInput, CancellationToken, Task<GalleryPhotoValidationResult>> Validation
        {
            get;
            set;
        } =
            (_, _) => Task.FromResult<GalleryPhotoValidationResult>(null!);

        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
            CancellationToken cancellationToken = default)
        {
            Validations.Add(input);
            return Validation(input, cancellationToken);
        }

        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default)
        {
            if (previewLongEdge == 192 || !HoldPreviews)
            {
                return Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));
            }

            var request = new PreviewRequest(input, cancellationToken);
            Previews.Add(request);
            return request.Completion.Task; // Ignore cancellation deliberately to exercise stale-result protection.
        }

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExportResult(inputs.Count, inputs.Count, 0, false, []));

        public TemplatePreviewResult Complete(PreviewRequest request)
        {
            var size   = new RasterImageSize(1000, 600);
            var output = new ContainerOutputContext(size, size, request.Input.OutputPpi);
            var rect   = new DuRect(0, 0, output.PhotoSizeDu.Width, output.PhotoSizeDu.Height);
            var layout = new ContainerCompositionLayout(rect, rect, [], size);
            var none = new NativeResolvedFrameSide(Parergon.App.Models.Templates.FrameSideType.None, PixelRect.Empty,
                null, null);
            var nativeLayout = new NativeResolvedLayout(size, new PixelRect(0, 0, size.Width, size.Height),
                new(none, none, none, none), []);
            var plan = new ContainerNativePlan(output, layout, new NativeCompositionPlan(nativeLayout, []));
            var bitmap = new WriteableBitmap(new PixelSize(100, 60), new Vector(96, 96), PixelFormat.Bgra8888,
                AlphaFormat.Premul);
            var source = new LoadedImage(request.Input.SourcePath, ImageFileFormat.Jpeg, size, null,
                new ImageMetadata { Orientation = 1 });
            var result = new TemplatePreviewResult(bitmap, plan, source);
            request.Completion.SetResult(result);
            return result;
        }

        public void CancelPending()
        {
            foreach (var request in Previews)
            {
                request.Completion.TrySetCanceled(new CancellationToken(canceled: true));
            }
        }
    }

    private sealed record PreviewRequest(GalleryPhotoRenderInput Input, CancellationToken Cancellation)
    {
        public TaskCompletionSource<TemplatePreviewResult> Completion
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
