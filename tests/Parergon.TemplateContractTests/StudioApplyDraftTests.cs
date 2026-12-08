using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioApplyDraftTests
{
    [Fact]
    public void Domain_capture_rejects_pending_input_and_creates_detached_draft_sources_without_published_identity()
    {
        var serializer = new TemplateDocumentSerializer();
        var service    = new GalleryInstanceService(serializer);
        var draft      = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        draft.SetInputBuffer("studio.name", "Pending name");
        Assert.Throws<InvalidOperationException>(() => service.CaptureDraft(draft));
        draft.RemoveInputBuffer("studio.name");
        var capture = service.CaptureDraft(draft);
        var first   = service.ApplyDraft(capture, "one");
        var second  = service.ApplyDraft(capture, "two");

        Assert.Equal(draft.DraftId, first.Source.DraftId);
        Assert.Null(first.Source.TemplateId);
        Assert.Null(first.Source.ContentRevision);
        Assert.Equal(draft.DraftId, first.Metadata.Origin!.DraftId);
        Assert.Empty(first.Overrides);
        Assert.NotEqual(first.InstanceId, second.InstanceId);
        Assert.NotSame(first.Snapshot, second.Snapshot);
        Assert.NotSame(draft.WorkingDefinition, first.Snapshot.Definition);
        var originalHash = first.Snapshot.ContentHash;
        draft.UpdateContent(draft.WorkingDefinition with
        {
            Canvas = draft.WorkingDefinition.Canvas with { PhotoCornerRadius = 7 },
        });
        draft.Close();
        Assert.Equal(originalHash, service.ApplyDraft(capture, "three").Snapshot.ContentHash);
        Assert.Equal(originalHash, first.Snapshot.ContentHash);
        Assert.Throws<ObjectDisposedException>(() => service.CaptureDraft(draft));
    }

    [Fact]
    public void Domain_capture_rejects_invalid_metadata_without_changing_the_draft_or_its_baseline()
    {
        var service  = new GalleryInstanceService(new TemplateDocumentSerializer());
        var draft    = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var baseline = draft.Baseline;
        var target   = draft.SaveTarget;
        draft.UpdateMetadata(draft.Metadata with { Name = "" });
        Assert.Throws<JsonException>(() => service.CaptureDraft(draft));
        Assert.Equal("", draft.Metadata.Name);
        Assert.Same(baseline, draft.Baseline);
        Assert.Equal(target, draft.SaveTarget);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Fact]
    public Task Applying_from_Studio_applies_valid_input_to_checked_photos_and_can_restore_their_previous_instances() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture   = new Fixture();
            var       first     = fixture.AddPhoto("one");
            var       second    = fixture.AddPhoto("two");
            var       third     = fixture.AddPhoto("three", selected: false);
            var       oldFirst  = first.WatermarkInstance;
            var       oldSecond = second.WatermarkInstance;
            var       oldThird  = third.WatermarkInstance;
            fixture.Gallery.SelectedTemplate   = null;
            fixture.Studio.MetadataDescription = "Applied draft description";
            var baseline = fixture.Draft.Baseline;
            var target   = fixture.Draft.SaveTarget;

            Assert.True(fixture.Workspace.ApplyStudioDraftToGalleryCommand.CanExecute(null));
            Assert.Same(fixture.Workspace.ApplyStudioDraftToGalleryCommand, fixture.Studio.ApplyToGalleryCommand);
            Assert.True(await fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken));

            Assert.True(fixture.Workspace.IsGalleryActive);
            Assert.False(fixture.Studio.HasPendingInputs);
            Assert.Equal("Applied draft description", fixture.Draft.Metadata.Description);
            Assert.Same(baseline, fixture.Draft.Baseline);
            Assert.Equal(target, fixture.Draft.SaveTarget);
            Assert.True(fixture.Draft.HasUnsavedChanges);
            Assert.Equal(0, fixture.Repository.Calls);
            Assert.All(new[] { first, second }, photo =>
            {
                Assert.Equal(fixture.Draft.DraftId, photo.WatermarkInstance!.Source.DraftId);
                Assert.Null(photo.WatermarkInstance.Source.TemplateId);
                Assert.Equal("Applied draft description", photo.WatermarkInstance.Metadata.Description);
            });
            Assert.Same(oldThird, third.WatermarkInstance);
            Assert.Equal(2, fixture.Renderer.Validations.Count);
            Assert.All(fixture.Renderer.Validations, input => Assert.Equal(300d, input.OutputPpi));
            fixture.Session.SelectedImage = first;
            Assert.Equal(2, fixture.Gallery.UndoAffectedPhotoCount);
            fixture.Gallery.UndoCommand.Execute(null);
            Assert.Same(oldFirst, first.WatermarkInstance);
            Assert.Same(oldSecond, second.WatermarkInstance);
            Assert.Same(oldThird, third.WatermarkInstance);
        });

    [Fact]
    public Task Applied_Studio_effect_survives_photo_switching_with_a_library_template_selected() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            var libraryTemplate = fixture.Gallery.SelectedTemplate;
            Assert.NotNull(libraryTemplate);
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            fixture.Session.SelectedImage      = first;
            fixture.Studio.MetadataDescription = "Detached live Studio effect";

            Assert.True(await fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken));
            var firstApplied  = first.WatermarkInstance;
            var secondApplied = second.WatermarkInstance;
            Assert.Equal(fixture.Draft.DraftId, firstApplied!.Source.DraftId);
            Assert.Equal(fixture.Draft.DraftId, secondApplied!.Source.DraftId);

            fixture.Session.SelectedImage = second;
            Assert.Same(secondApplied, second.WatermarkInstance);
            fixture.Session.SelectedImage = first;
            Assert.Same(firstApplied, first.WatermarkInstance);
            Assert.Same(libraryTemplate, fixture.Gallery.SelectedTemplate);
            Assert.Equal("Detached live Studio effect", fixture.Gallery.ActiveInstance!.Metadata.Description);
        });

    [Fact]
    public Task A_validation_failure_preserves_the_whole_batch_and_reports_the_problem_in_Studio() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture   = new Fixture();
            var       first     = fixture.AddPhoto("one");
            var       second    = fixture.AddPhoto("two");
            var       oldFirst  = first.WatermarkInstance;
            var       oldSecond = second.WatermarkInstance;
            fixture.Renderer.Validation = (input, _) => input.PhotoId == second.PhotoId
                ? Task.FromException<GalleryPhotoValidationResult>(
                    new InvalidOperationException("The second photo needs a resource."))
                : Task.FromResult<GalleryPhotoValidationResult>(null!);

            Assert.False(await fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken));

            Assert.True(fixture.Workspace.IsStudioActive);
            Assert.Contains("second photo", fixture.Studio.ErrorMessage);
            Assert.Same(oldFirst, first.WatermarkInstance);
            Assert.Same(oldSecond, second.WatermarkInstance);
        });

    [Fact]
    public Task Selection_and_later_draft_edits_do_not_redirect_or_change_an_in_flight_capture() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture      = new Fixture();
            var       first        = fixture.AddPhoto("one");
            var       second       = fixture.AddPhoto("two");
            var       third        = fixture.AddPhoto("three", selected: false);
            var       oldThird     = third.WatermarkInstance;
            var       originalHash = fixture.Draft.Baseline!.Snapshot.ContentHash;
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            fixture.Renderer.Validation = (input, _) => input.PhotoId == first.PhotoId
                ? release.Task
                : Task.FromResult<GalleryPhotoValidationResult>(null!);
            var applying = fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken);
            Assert.True(fixture.Gallery.IsBusy);
            first.IsSelected              = false;
            second.IsSelected             = false;
            third.IsSelected              = true;
            fixture.Session.SelectedImage = third;
            fixture.Draft.UpdateContent(fixture.Draft.WorkingDefinition with
            {
                Canvas = fixture.Draft.WorkingDefinition.Canvas with { PhotoCornerRadius = 7 },
            });
            fixture.Draft.UpdateMetadata(fixture.Draft.Metadata with { Name = "Edited while applying" });
            release.SetResult(null!);

            Assert.True(await applying);
            Assert.Equal(originalHash, first.WatermarkInstance!.Snapshot.ContentHash);
            Assert.Equal(originalHash, second.WatermarkInstance!.Snapshot.ContentHash);
            Assert.Equal("Camera", first.WatermarkInstance.Metadata.Name);
            Assert.Equal("Edited while applying", fixture.Draft.Metadata.Name);
            Assert.Same(oldThird, third.WatermarkInstance);
            Assert.Equal(new[] { first.PhotoId, second.PhotoId },
                fixture.Renderer.Validations.Select(input => input.PhotoId));
            Assert.True(fixture.Workspace.IsStudioActive);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_later_Studio_input_error_is_preserved_when_an_apply_succeeds_or_fails(bool failApply) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture  = new Fixture();
            var       photo    = fixture.AddPhoto("one");
            var       previous = photo.WatermarkInstance;
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            fixture.Renderer.Validation = (_, _) => release.Task;
            fixture.Studio.ReportGalleryApplyFailure("An earlier operation failed.");
            var applying = fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken);
            Assert.False(fixture.Studio.HasError);
            fixture.Studio.NodeEditor!.StackGap = "unfinished spacing";
            Assert.False(fixture.Studio.TryApplyInputs());
            var newerError = fixture.Studio.ErrorMessage;
            if (failApply)
            {
                release.SetException(new InvalidOperationException("The captured photo cannot render."));
            }
            else
            {
                release.SetResult(null!);
            }

            Assert.Equal(!failApply, await applying);
            Assert.Equal(newerError, fixture.Studio.ErrorMessage);
            Assert.True(fixture.Studio.HasPendingInputs);
            Assert.True(fixture.Workspace.IsStudioActive);
            if (failApply)
            {
                Assert.Same(previous, photo.WatermarkInstance);
            }
            else
            {
                Assert.NotSame(previous, photo.WatermarkInstance);
            }
        });

    [Fact]
    public Task Saving_as_a_new_binding_during_an_apply_keeps_Studio_visible_without_changing_the_captured_source() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var       photo   = fixture.AddPhoto("one");
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            fixture.Renderer.Validation = (_, _) => release.Task;
            var applying = fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken);
            fixture.Studio.SaveAsCommand.Execute(null);
            fixture.Studio.SaveName = "Saved while applying";
            await fixture.Studio.ConfirmNameCommand.ExecuteAsync(null);
            Assert.False(fixture.Studio.HasError, fixture.Studio.ErrorMessage);
            release.SetResult(null!);

            Assert.True(await applying);
            Assert.True(fixture.Workspace.IsStudioActive);
            Assert.Equal("Camera", photo.WatermarkInstance!.Metadata.Name);
            Assert.Equal(fixture.Draft.DraftId, photo.WatermarkInstance.Source.DraftId);
            Assert.Null(photo.WatermarkInstance.Source.TemplateId);
            Assert.Equal("Saved while applying", fixture.Draft.Metadata.Name);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Changed_photo_membership_or_output_context_rejects_the_captured_batch(bool changeContext) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture   = new Fixture();
            var       first     = fixture.AddPhoto("one");
            var       second    = fixture.AddPhoto("two");
            var       oldFirst  = first.WatermarkInstance;
            var       oldSecond = second.WatermarkInstance;
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            fixture.Renderer.Validation = (input, _) => input.PhotoId == first.PhotoId
                ? release.Task
                : Task.FromResult<GalleryPhotoValidationResult>(null!);
            var applying = fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken);
            if (changeContext)
            {
                fixture.Gallery.RefreshPreviewCommand.Execute(null);
            }
            else
            {
                fixture.Session.Images.Remove(second);
            }

            release.SetResult(null!);

            Assert.False(await applying);
            Assert.Same(oldFirst, first.WatermarkInstance);
            Assert.Same(oldSecond, second.WatermarkInstance);
            Assert.True(fixture.Workspace.IsStudioActive);
            Assert.Contains("changed", fixture.Studio.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        });

    [Fact]
    public Task Cancellation_and_invalid_Studio_input_never_replace_photo_instances() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture  = new Fixture();
            var       photo    = fixture.AddPhoto("one");
            var       previous = photo.WatermarkInstance;
            fixture.Studio.MetadataName = "";
            Assert.False(await fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken));
            Assert.True(fixture.Studio.HasPendingInputs);
            Assert.Empty(fixture.Renderer.Validations);
            Assert.Same(previous, photo.WatermarkInstance);
            fixture.Studio.DiscardInputsCommand.Execute(null);
            using var cancellation = new CancellationTokenSource();
            fixture.Renderer.Validation = async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return null!;
            };
            var applying = fixture.Workspace.ApplyStudioDraftToGalleryAsync(cancellation.Token);
            cancellation.Cancel();
            Assert.False(await applying);
            Assert.Same(previous, photo.WatermarkInstance);
            Assert.False(fixture.Gallery.IsBusy);
            Assert.True(fixture.Workspace.IsStudioActive);
        });

    [Fact]
    public Task Finishing_an_older_capture_does_not_navigate_away_from_a_replacement_Studio_session() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var       photo   = fixture.AddPhoto("one");
            var       draftId = fixture.Draft.DraftId;
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            fixture.Renderer.Validation = (_, _) => release.Task;
            var applying = fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken);
            fixture.Studio.CloseDraftCommand.Execute(null);
            fixture.Studio.NewCommand.Execute(null);
            var replacement = fixture.Studio.ActiveDraft;
            release.SetResult(null!);

            Assert.True(await applying);
            Assert.Equal(draftId, photo.WatermarkInstance!.Source.DraftId);
            Assert.Same(replacement, fixture.Studio.ActiveDraft);
            Assert.True(fixture.Workspace.IsStudioActive);
        });

    [Fact]
    public Task Disposing_the_coordinator_cancels_its_in_flight_apply_and_disables_future_application() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture  = new Fixture();
            var       photo    = fixture.AddPhoto("one");
            var       previous = photo.WatermarkInstance;
            var release =
                new TaskCompletionSource<GalleryPhotoValidationResult>(TaskCreationOptions
                    .RunContinuationsAsynchronously);
            CancellationToken capturedToken = default;
            fixture.Renderer.Validation = (_, token) =>
            {
                capturedToken = token;
                return release.Task;
            };
            var applying = fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken);
            fixture.Workspace.Dispose();
            Assert.True(capturedToken.IsCancellationRequested);
            Assert.Null(fixture.Studio.ApplyToGalleryCommand);
            Assert.False(fixture.Workspace.ApplyStudioDraftToGalleryCommand.CanExecute(null));
            Assert.False(await fixture.Workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken));
            release.SetResult(null!);
            Assert.False(await applying);
            Assert.Same(previous, photo.WatermarkInstance);
            Assert.True(fixture.Workspace.IsStudioActive);
        });

    [Fact]
    public Task Save_and_apply_saves_modified_template_first_then_applies_published_template_to_checked_photos() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var       first   = fixture.AddPhoto("one");
            var       second  = fixture.AddPhoto("two", selected: false);
            var       oldSecond = second.WatermarkInstance;
            fixture.Studio.MetadataDescription = "Saved and applied";
            Assert.True(fixture.Studio.TryApplyInputs());
            Assert.True(fixture.Studio.HasUnsavedChanges);

            Assert.True(await fixture.Workspace.SaveAndApplyStudioToGalleryAsync(TestContext.Current.CancellationToken));

            Assert.Equal(1, fixture.Repository.Calls);
            Assert.False(fixture.Studio.HasUnsavedChanges);
            Assert.True(fixture.Workspace.IsGalleryActive);
            Assert.Equal(fixture.Draft.SaveTarget!.TemplateId, first.WatermarkInstance!.Source.TemplateId);
            Assert.Equal("Saved and applied", first.WatermarkInstance.Metadata.Description);
            Assert.Same(oldSecond, second.WatermarkInstance);
        });

    [Fact]
    public Task Save_and_apply_on_untitled_draft_prompts_naming_then_applies_on_confirm_and_aborts_on_cancel() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var       photo   = fixture.AddPhoto("one");
            var       oldInst = photo.WatermarkInstance;
            fixture.Studio.CloseDraftCommand.Execute(null);
            fixture.Studio.NewCommand.Execute(null);
            Assert.True(fixture.Studio.HasDraft);

            // 点取消：打开命名弹窗后取消，不保存也不应用。
            Assert.False(await fixture.Workspace.SaveAndApplyStudioToGalleryAsync(TestContext.Current.CancellationToken));
            Assert.True(fixture.Studio.IsNamingDialogOpen);
            fixture.Studio.CancelDialogCommand.Execute(null);
            Assert.False(fixture.Studio.IsNamingDialogOpen);
            Assert.Equal(0, fixture.Repository.Calls);
            Assert.Same(oldInst, photo.WatermarkInstance);
            Assert.True(fixture.Workspace.IsStudioActive);

            // 再次触发并确认命名：自动保存并在保存成功后应用到勾选照片且切回 Gallery。
            Assert.False(await fixture.Workspace.SaveAndApplyStudioToGalleryAsync(TestContext.Current.CancellationToken));
            Assert.True(fixture.Studio.IsNamingDialogOpen);
            fixture.Studio.SaveName = "My Saved Layout";
            await fixture.Studio.ConfirmNameCommand.ExecuteAsync(null);
            Assert.Equal(1, fixture.Repository.Calls);
            Assert.True(fixture.Workspace.IsGalleryActive);
            Assert.Equal("My Saved Layout", photo.WatermarkInstance!.Metadata.Name);
            Assert.NotNull(photo.WatermarkInstance.Source.TemplateId);
        });

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider         _services;
        private readonly TemplateLibraryDocument _document = StudioTestFixtures.Document();

        public Fixture()
        {
            Repository = new ControlledStudioRepository(_document);
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(Repository)
                .AddSingleton<IGalleryTemplateRenderService>(Renderer)
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            Workspace = _services.GetRequiredService<WorkspaceViewModel>();
            Instances = _services.GetRequiredService<GalleryInstanceService>();
            Draft     = StudioDraft.FromLibrary(_document);
            Studio.OpenDraft(Draft);
            Workspace.ShowStudioCommand.Execute(null);
        }

        public ControlledStudioRepository Repository
        {
            get;
        }

        public ControlledRenderer Renderer
        {
            get;
        } = new();

        public WorkspaceViewModel Workspace
        {
            get;
        }

        public GalleryWorkspaceViewModel    Gallery => Workspace.Gallery;
        public StudioWorkspaceViewModel     Studio  => Workspace.Studio;
        public GalleryPhotoSessionViewModel Session => Gallery.Session;

        public GalleryInstanceService Instances
        {
            get;
        }

        public StudioDraft Draft
        {
            get;
        }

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

        public void Dispose() => _services.Dispose();
    }

    private sealed class ControlledRenderer : IGalleryTemplateRenderService
    {
        public List<GalleryPhotoRenderInput> Validations
        {
            get;
        } = [];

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
            CancellationToken cancellationToken = default) =>
            Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExportResult(inputs.Count, inputs.Count, 0, false, []));
    }
}
