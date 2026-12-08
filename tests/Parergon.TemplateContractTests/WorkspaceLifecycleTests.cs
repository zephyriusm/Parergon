using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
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
using Parergon.App.Views.Controls;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shared;
using Parergon.App.Views.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class WorkspaceLifecycleTests
{
    [Fact]
    public Task Gallery_initialization_requires_the_workspace_and_never_loads_the_retired_browser() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var detachedHost = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            using (detachedHost)
            {
                var host         = detachedHost.GetRequiredService<GalleryPhotoSessionViewModel>();
                var detachedView = new GalleryView { DataContext = host };
                await Assert.ThrowsAsync<InvalidOperationException>(() => detachedView.InitializeAsync());
                Assert.Empty(host.Images);
            }

            var view = new GalleryView { DataContext = fixture.Gallery };
            await view.InitializeAsync();
            Assert.Single(fixture.Gallery.LibraryEntries);
            Assert.Empty(fixture.Session.Images);
            view.DataContext = null;
        });

    [Fact]
    public Task Shell_creates_only_current_template_views_and_keeps_shared_output_and_metadata_controls() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            var       window  = new MainWindow { DataContext = fixture.Workspace };
            try
            {
                window.Measure(new Size(1280, 800));
                window.Arrange(new Rect(0, 0, 1280, 800));
                window.UpdateLayout();
                var gallery = window.FindControl<GalleryView>("GalleryWorkspaceView")!;
                Assert.Single(gallery.GetVisualDescendants().OfType<GalleryStyleStripView>());
                Assert.Single(gallery.GetVisualDescendants().OfType<GalleryInspectorView>());
                var imageDataPanel = Assert.Single(gallery.GetLogicalDescendants().OfType<ImageDataPanelView>());
                Assert.NotEmpty(gallery.GetLogicalDescendants().OfType<SliderValueEditor>());
                Assert.NotNull(imageDataPanel.FindControl<Control>("ImageDataCopyStatus"));

                foreach (var typeName in new[] { "TemplateBrowserView", "TemplateDialogView", "TemplateThumbnailView" })
                {
                    Assert.DoesNotContain(typeof(MainWindow).Assembly.GetTypes(), type => type.Name == typeName && type.Namespace?.StartsWith("Parergon.App.Views", StringComparison.Ordinal) == true);
                    Assert.DoesNotContain(gallery.GetLogicalDescendants(),
                        control => control.GetType().Name == typeName);
                }
            }
            finally
            {
                window.DataContext = null;
                window.Close();
            }
        });

    [Fact]
    public Task Cancelling_close_preserves_gallery_input_after_visiting_another_photo_and_workspace() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture  = new Fixture();
            var       first    = fixture.AddPhoto("first");
            var       field    = fixture.EditCaption(first, "Unapplied first caption");
            var       instance = first.WatermarkInstance!;
            var       second   = fixture.AddPhoto("second");
            fixture.Session.SelectedImage = second;
            Assert.False(fixture.Gallery.HasPendingInputs);
            Assert.True(fixture.Gallery.HasClosePendingInputs);
            fixture.Workspace.ShowStudioCommand.Execute(null);
            fixture.Workspace.ShowGalleryCommand.Execute(null);
            Assert.Same(second, fixture.Session.SelectedImage);
            var window = new MainWindow { DataContext = fixture.Workspace };
            try
            {
                window.Close();
                Assert.True(fixture.Workspace.IsCloseConfirmationOpen);
                Assert.Contains("Gallery", fixture.Workspace.CloseConfirmationMessage);
                Assert.False(fixture.Workspace.ShowStudioCommand.CanExecute(null));
                fixture.Workspace.CancelCloseCommand.Execute(null);
                Assert.False(fixture.Workspace.IsCloseConfirmationOpen);
                fixture.Session.SelectedImage = first;
                Assert.Same(field, fixture.Gallery.Fields.Single(editor => editor.IsTextContent));
                Assert.Equal("Unapplied first caption", field.LiteralText);
                Assert.Same(instance, first.WatermarkInstance);
                Assert.Empty(instance.Overrides);
                Assert.Equal(0, instance.EditRevision);
            }
            finally
            {
                window.DataContext = null;
                window.Close();
            }
        });

    [Fact]
    public Task Explicit_discard_closes_both_workspaces_without_applying_gallery_inputs_or_saving_the_studio_draft() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            var       photo   = fixture.AddPhoto("discard");
            fixture.EditCaption(photo, "Do not apply this");
            var instance = photo.WatermarkInstance!;
            var snapshot = instance.Snapshot.ContentHash;
            var draft    = StudioDraft.FromLibrary(fixture.Document);
            fixture.Workspace.Studio.OpenDraft(draft);
            draft.SetInputBuffer("name", "Do not save this");
            var window = new MainWindow { DataContext = fixture.Workspace };

            window.Close();
            Assert.True(fixture.Workspace.IsCloseConfirmationOpen);
            Assert.Contains("Gallery", fixture.Workspace.CloseConfirmationMessage);
            Assert.Contains("Studio", fixture.Workspace.CloseConfirmationMessage);
            Assert.True(fixture.Gallery.HasClosePendingInputs);
            Assert.False(draft.IsClosed);

            fixture.Workspace.DiscardAndCloseCommand.Execute(null);

            Assert.True(draft.IsClosed);
            Assert.False(fixture.Gallery.HasClosePendingInputs);
            Assert.Empty(fixture.Gallery.Fields);
            Assert.Same(instance, photo.WatermarkInstance);
            Assert.Equal(snapshot, instance.Snapshot.ContentHash);
            Assert.Empty(instance.Overrides);
            Assert.Equal(0, instance.EditRevision);
            Assert.Equal(0, fixture.Repository.Calls);
        });

    [Fact]
    public Task An_external_closing_guard_cannot_erase_inputs_after_discard_confirmation() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            var       photo   = fixture.AddPhoto("other-guard");
            var       field   = fixture.EditCaption(photo, "Still pending");
            var       draft   = StudioDraft.FromLibrary(fixture.Document);
            fixture.Workspace.Studio.OpenDraft(draft);
            draft.SetInputBuffer("name", "Still unsaved");
            var window = new MainWindow { DataContext = fixture.Workspace };
            window.Closing += RejectClose;
            try
            {
                window.Close();
                Assert.True(fixture.Workspace.IsCloseConfirmationOpen);
                fixture.Workspace.DiscardAndCloseCommand.Execute(null);
                Assert.False(draft.IsClosed);
                Assert.True(fixture.Gallery.HasClosePendingInputs);
                Assert.Equal("Still pending", field.LiteralText);
                Assert.Equal("Still unsaved", draft.InputBuffers["name"]);
                Assert.False(fixture.Workspace.RequestClose());
                Assert.True(fixture.Workspace.IsCloseConfirmationOpen);
                fixture.Workspace.CancelCloseCommand.Execute(null);
            }
            finally
            {
                window.Closing     -= RejectClose;
                window.DataContext =  null;
                window.Close();
            }

            static void RejectClose(object? sender, WindowClosingEventArgs e) => e.Cancel = true;
        });

    [Theory]
    [InlineData("removed")]
    [InlineData("replaced")]
    [InlineData("revision")]
    public Task Stale_photo_instance_or_revision_does_not_keep_a_close_prompt(string change) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            var       photo   = fixture.AddPhoto("stale");
            var       field   = fixture.EditCaption(photo, "Obsolete input");
            var       other   = fixture.AddPhoto("current");
            fixture.Session.SelectedImage = other;
            Assert.True(fixture.Gallery.HasClosePendingInputs);
            if (change == "replaced")
            {
                photo.WatermarkInstance = fixture.Instances.Apply(fixture.Document, photo.PhotoId);
            }
            else if (change == "revision")
            {
                var instance = photo.WatermarkInstance!;
                fixture.Instances.Commit(instance, fixture.Instances.CaptureCandidate(instance, [field.Capture()]));
            }
            else
            {
                fixture.Session.Images.Remove(photo);
            }

            Assert.False(fixture.Gallery.HasClosePendingInputs);
            Assert.True(fixture.Workspace.RequestClose());
            Assert.False(fixture.Workspace.IsCloseConfirmationOpen);
        });

    [Fact]
    public Task Discard_confirmation_does_not_bypass_a_transaction_started_after_the_prompt() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            var first = fixture.AddPhoto("pending-before-operation");
            var field = fixture.EditCaption(first, "Keep until the window closes");
            fixture.Session.SelectedImage = fixture.AddPhoto("current-operation");
            var window = new MainWindow { DataContext = fixture.Workspace };
            var closed = false;
            window.Closed += (_, _) => closed = true;
            Task? applying = null;
            try
            {
                window.Close();
                Assert.True(fixture.Workspace.IsCloseConfirmationOpen);
                fixture.Renderer.ValidationGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                applying                        = ApplyDraftToCheckedPhotosAsync(fixture);
                Assert.True(fixture.Gallery.IsBusy);

                fixture.Workspace.DiscardAndCloseCommand.Execute(null);
                Assert.False(closed);
                Assert.True(fixture.Gallery.HasClosePendingInputs);
                Assert.Equal("Keep until the window closes", field.LiteralText);

                fixture.Renderer.ValidationGate.SetException(new InvalidOperationException("Validation refused"));
                await applying;
                Assert.False(fixture.Gallery.IsBusy);
                Assert.False(fixture.Workspace.RequestClose());
                Assert.True(fixture.Workspace.IsCloseConfirmationOpen);
                fixture.Workspace.CancelCloseCommand.Execute(null);
            }
            finally
            {
                fixture.Renderer.ValidationGate?.TrySetException(new InvalidOperationException("Test finished"));
                if (applying is not null)
                {
                    await applying;
                }

                window.DataContext = null;
                window.Close();
            }
        });

    [Fact]
    public Task Metadata_editing_has_close_protection_and_cancel_preserves_the_unapplied_draft() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            fixture.Session.ImageData.SetImage(
                new ImageDataPresentation("metadata.jpg", [new ImageDataField("ISO", "100")], "ISO 100"),
                new ImageMetadata { Iso = 100 });
            fixture.Session.ImageData.BeginEditCommand.Execute(null);
            var metadataDraft = fixture.Session.ImageData.Draft!;
            metadataDraft.IsoText = "400";
            var window = new MainWindow { DataContext = fixture.Workspace };
            try
            {
                window.Close();
                Assert.True(fixture.Workspace.IsCloseConfirmationOpen);
                fixture.Workspace.CancelCloseCommand.Execute(null);
                Assert.True(fixture.Session.ImageData.IsEditing);
                Assert.Same(metadataDraft, fixture.Session.ImageData.Draft);
                Assert.Equal("400", metadataDraft.IsoText);
                window.Close();
                fixture.Workspace.DiscardAndCloseCommand.Execute(null);
                Assert.False(fixture.Session.ImageData.IsEditing);
                Assert.Null(fixture.Session.ImageData.Draft);
            }
            finally
            {
                window.DataContext = null;
                window.Close();
            }
        });

    [Fact]
    public Task Applying_a_draft_blocks_close_until_its_captured_transaction_finishes() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            var photo = fixture.AddPhoto("applying");
            fixture.Renderer.ValidationGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var applying = ApplyDraftToCheckedPhotosAsync(fixture);
            Assert.True(fixture.Gallery.IsBusy);
            var window = new MainWindow { DataContext = fixture.Workspace };
            var closed = false;
            window.Closed += (_, _) => closed = true;
            try
            {
                fixture.Workspace.ShowStudioCommand.Execute(null);
                window.Close();
                Assert.False(closed);
                Assert.True(fixture.Workspace.IsGalleryActive);
                Assert.True(fixture.Gallery.HasError);
                Assert.False(fixture.Workspace.IsCloseConfirmationOpen);
            }
            finally
            {
                fixture.Renderer.ValidationGate!.TrySetResult(null!);
                await applying;
                Assert.False(fixture.Gallery.IsBusy);
                Assert.NotNull(photo.WatermarkInstance);
                window.Close();
            }

            Assert.True(closed);
        });

    [Fact]
    public Task Export_blocks_close_and_preserves_the_users_explicit_cancel_action() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            fixture.Session.SelectedImage                  = fixture.AddPhoto("exporting");
            fixture.Session.OutputEditor.DestinationFolder = AppContext.BaseDirectory;
            var exporting = fixture.Gallery.ExportSelectedAsync();
            Assert.True(fixture.Session.IsExporting);
            var window = new MainWindow { DataContext = fixture.Workspace };
            var closed = false;
            window.Closed += (_, _) => closed = true;
            try
            {
                window.Close();
                Assert.False(closed);
                Assert.True(fixture.Session.IsExporting);
                Assert.False(fixture.Renderer.ExportCancellation.IsCancellationRequested);
                Assert.True(fixture.Gallery.HasError);
                Assert.Contains("cancel", fixture.Gallery.Error, StringComparison.OrdinalIgnoreCase);
                Assert.False(fixture.Workspace.IsCloseConfirmationOpen);
                Assert.True(fixture.Session.CancelExportCommand.CanExecute(null));
                fixture.Session.CancelExportCommand.Execute(null);
                await exporting;
                Assert.True(fixture.Renderer.ExportCancellation.IsCancellationRequested);
                Assert.False(fixture.Session.IsExporting);
                Assert.True(fixture.Workspace.RequestClose());
            }
            finally
            {
                fixture.Session.CancelExportCommand.Execute(null);
                await exporting;
                window.Close();
            }

            Assert.True(closed);
        });

    /// <summary>Applies a captured draft to every checked photo through the shared Gallery batch transaction.</summary>
    private static Task<bool> ApplyDraftToCheckedPhotosAsync(Fixture fixture) =>
        fixture.Gallery.ApplyDraftAsync(fixture.Instances.CreateDraft(fixture.Session.Images
            .First(photo => photo.WatermarkInstance is not null).WatermarkInstance!));

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider _services;

        public Fixture()
        {
            Repository = new ControlledStudioRepository(Document);
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(Repository)
                .AddSingleton<IGalleryTemplateRenderService>(Renderer)
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            Workspace = _services.GetRequiredService<WorkspaceViewModel>();
            Instances = _services.GetRequiredService<GalleryInstanceService>();
        }

        public TemplateLibraryDocument Document
        {
            get;
        } = StudioTestFixtures.Document();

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
        public GalleryPhotoSessionViewModel Session => Gallery.Session;

        public GalleryInstanceService Instances
        {
            get;
        }

        public ImageItemViewModel AddPhoto(string name)
        {
            var size = new RasterImageSize(100, 100);
            var path = Path.GetFullPath(Path.Combine("build", "unavailable-lifecycle-photos",
                Guid.NewGuid().ToString("N"), name + ".jpg"));
            var photo = new ImageItemViewModel(
                new ImageProbe(path, new ImageFileVersion(1, 1), path, ImageFileFormat.Jpeg, size, size, 1), 100)
            {
                IsSelected = true,
            };
            photo.WatermarkInstance = Instances.Apply(Document, photo.PhotoId);
            Session.Images.Add(photo);
            return photo;
        }

        public GalleryFieldEditorViewModel EditCaption(ImageItemViewModel photo, string text)
        {
            Session.SelectedImage = photo;
            var field = Gallery.Fields.Single(editor => editor.IsTextContent);
            field.LiteralText = text;
            Assert.True(field.IsDirty);
            return field;
        }

        public void Dispose() => _services.Dispose();
    }

    private sealed class ControlledRenderer : IGalleryTemplateRenderService
    {
        public TaskCompletionSource<GalleryPhotoValidationResult>? ValidationGate
        {
            get;
            set;
        }

        public CancellationToken ExportCancellation
        {
            get;
            private set;
        }

        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
            CancellationToken cancellationToken = default) =>
            ValidationGate?.Task ?? Task.FromResult<GalleryPhotoValidationResult>(null!);

        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default) =>
            Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ExportCancellation = cancellationToken;
            var completion = new TaskCompletionSource<ExportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            cancellationToken.Register(() => completion.TrySetResult(new ExportResult(inputs.Count, 0, 0, true, [])));
            return completion.Task;
        }
    }
}
