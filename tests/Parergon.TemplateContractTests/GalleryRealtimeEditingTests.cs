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
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryRealtimeEditingTests
{
    [Fact]
    public Task Photos_imported_before_the_library_are_initialized_before_export_becomes_available() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var       photo   = fixture.AddPhoto("before-library");
            fixture.Gallery.Session.SelectedImage                  = photo;
            fixture.Gallery.Session.OutputEditor.DestinationFolder = AppContext.BaseDirectory;
            Assert.False(fixture.Gallery.CanExport);
            await fixture.InitializeAsync();
            Assert.NotNull(photo.WatermarkInstance);
            Assert.NotEmpty(fixture.Gallery.Fields);
            Assert.True(fixture.Gallery.CanExport);
        });

    [Fact]
    public Task Template_choice_applies_to_every_selected_photo_and_only_the_previewed_one_after_a_plain_click() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            var third  = fixture.AddPhoto("third");
            third.IsSelected = false;
            var originalThird = third.WatermarkInstance;
            fixture.Gallery.Session.SelectedImage = first;
            fixture.Gallery.SelectTemplateForPreview(fixture.Alternative);

            Assert.Equal(fixture.Alternative.TemplateId, first.WatermarkInstance!.Source.TemplateId);
            Assert.Equal(fixture.Alternative.TemplateId, second.WatermarkInstance!.Source.TemplateId);
            Assert.Same(originalThird, third.WatermarkInstance);
            Assert.Equal(2, fixture.Gallery.UndoAffectedPhotoCount);
            Assert.NotEmpty(fixture.Gallery.Fields);

            fixture.Focus(first);
            Assert.False(second.IsSelected);
            var secondInstance = second.WatermarkInstance;
            fixture.Gallery.SelectTemplateForPreview(fixture.Original);
            Assert.Equal(fixture.Original.TemplateId, first.WatermarkInstance!.Source.TemplateId);
            Assert.Same(secondInstance, second.WatermarkInstance);
        });

    [Fact]
    public Task Switching_photos_and_templates_restores_each_branch_and_its_invalid_input() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            fixture.Gallery.Session.SelectedImage = first;
            var original = first.WatermarkInstance;
            fixture.SetCaption("First caption");
            await fixture.Gallery.AutoEditWork;
            var font = fixture.Field("text.fontSize");
            font.SelectedMode = font.ModeOptions.Single(option => option.Value == "explicit");
            font.FontSizeText = "-";
            await fixture.Gallery.AutoEditWork;
            Assert.True(font.HasValidationError);

            fixture.Gallery.SelectTemplateForPreview(fixture.Alternative);
            Assert.NotSame(original, first.WatermarkInstance);
            Assert.False(fixture.Gallery.HasPendingInputs);
            Assert.True(fixture.Gallery.HasClosePendingInputs);
            fixture.Gallery.Session.SelectedImage = second;
            Assert.Equal(fixture.Alternative.TemplateId, second.WatermarkInstance!.Source.TemplateId);
            fixture.Gallery.SelectTemplateForPreview(fixture.Original);
            fixture.Gallery.Session.SelectedImage = first;

            Assert.Same(original, first.WatermarkInstance);
            Assert.Equal("First caption", fixture.Caption(first));
            Assert.Same(font, fixture.Field("text.fontSize"));
            Assert.Equal("-", font.FontSizeText);
            Assert.True(fixture.Gallery.HasClosePendingInputs);
        });

    [Fact]
    public Task Debounced_edits_keep_editor_identity_and_accept_typing_during_validation() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var photo = fixture.AddPhoto("typing");
            fixture.Gallery.Session.SelectedImage = photo;
            var field = fixture.Field("text.content");
            var gate  = fixture.Renderer.PauseNextValidation();
            fixture.SetCaption("First");
            var stale = fixture.Gallery.AutoEditWork;
            await gate.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
            Assert.False(fixture.Gallery.IsBusy);
            field.LiteralText = "Final";
            gate.Completion.SetResult(null!);
            await stale;
            await fixture.Gallery.AutoEditWork;

            Assert.Same(field, fixture.Field("text.content"));
            Assert.Equal("Final", fixture.Caption(photo));
            Assert.False(field.IsDirty);
            Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
        });

    [Fact]
    public Task A_late_validation_cannot_edit_the_previous_photo_or_replace_the_new_photo_fields() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            fixture.Focus(first);
            var gate = fixture.Renderer.PauseNextValidation();
            fixture.SetCaption("Old photo input");
            var stale = fixture.Gallery.AutoEditWork;
            await gate.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
            fixture.Focus(second);
            fixture.SetCaption("Second photo");
            gate.Completion.SetResult(null!);
            await stale;
            await fixture.Gallery.AutoEditWork;

            Assert.Empty(first.WatermarkInstance!.Overrides);
            Assert.Equal("Second photo", fixture.Caption(second));
            fixture.Focus(first);
            Assert.Equal("Old photo input", fixture.Field("text.content").LiteralText);
            await fixture.Gallery.AutoEditWork;
            Assert.Equal("Old photo input", fixture.Caption(first));
        });

    [Fact]
    public Task Invalid_input_remains_visible_while_other_valid_fields_update_then_recovers() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var photo = fixture.AddPhoto("partial");
            fixture.Gallery.Session.SelectedImage = photo;
            var font = fixture.Field("text.fontSize");
            font.SelectedMode = font.ModeOptions.Single(option => option.Value == "explicit");
            font.FontSizeText = "-";
            fixture.SetCaption("Valid caption");
            await fixture.Gallery.AutoEditWork;
            Assert.Equal("Valid caption", fixture.Caption(photo));
            Assert.True(font.HasValidationError);
            Assert.Equal("-", font.FontSizeText);
            Assert.True(fixture.Gallery.HasPendingInputs);
            font.FontSizeText = "32";
            await fixture.Gallery.AutoEditWork;
            Assert.False(font.HasValidationError);
            Assert.False(fixture.Gallery.HasPendingInputs);
            Assert.False(fixture.Gallery.HasError, fixture.Gallery.Error);
        });

    [Fact]
    public Task Undo_targets_the_current_photo_and_template_undo_keeps_library_selection_in_sync() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            fixture.Focus(first);
            fixture.SetCaption("First edit");
            await fixture.Gallery.AutoEditWork;
            fixture.Focus(second);
            fixture.SetCaption("Second edit");
            await fixture.Gallery.AutoEditWork;
            fixture.Focus(first);
            fixture.Gallery.UndoCommand.Execute(null);
            Assert.NotEqual("First edit", fixture.Caption(first));
            Assert.Equal("Second edit", fixture.Caption(second));
            fixture.Gallery.RedoCommand.Execute(null);
            Assert.Equal("First edit", fixture.Caption(first));
            fixture.Gallery.SelectTemplateForPreview(fixture.Alternative);
            fixture.Gallery.UndoCommand.Execute(null);
            Assert.Same(fixture.Original, fixture.Gallery.SelectedTemplate);
            Assert.Equal(fixture.Original.TemplateId, first.WatermarkInstance!.Source.TemplateId);
            Assert.Equal("First edit", fixture.Caption(first));
            fixture.Gallery.RestorePhotoCommand.Execute(null);
            Assert.NotEqual("First edit", fixture.Caption(first));
            Assert.Equal("Second edit", fixture.Caption(second));
        });

    [Fact]
    public Task Field_edits_write_only_the_changed_field_to_every_selected_photo_in_one_undo_step() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            var third  = fixture.AddPhoto("third");
            fixture.Focus(second);
            fixture.SetCaption("Second own");
            await fixture.Gallery.AutoEditWork;
            fixture.Focus(first);
            fixture.Gallery.Session.SelectPhoto(second, PhotoSelectionMode.Toggle);

            Assert.Same(first, fixture.Gallery.Session.SelectedImage);
            Assert.False(third.IsSelected);
            Assert.Equal(2, fixture.Gallery.BatchEditCount);
            Assert.NotEmpty(fixture.Gallery.BatchEditStatus);
            Assert.True(fixture.Field("text.content").IsMixed);
            var font = fixture.Field("text.fontSize");
            Assert.False(font.IsMixed);

            font.SelectedMode = font.ModeOptions.Single(option => option.Value == "explicit");
            font.FontSizeText = "33";
            await fixture.Gallery.AutoEditWork;

            Assert.Equal(33, FontSize(fixture, first));
            Assert.Equal(33, FontSize(fixture, second));
            Assert.Null(FontSize(fixture, third));
            Assert.Equal("Second own", fixture.Caption(second));
            Assert.True(fixture.Field("text.content").IsMixed);
            Assert.Equal(2, fixture.Gallery.UndoAffectedPhotoCount);

            fixture.Gallery.UndoCommand.Execute(null);
            Assert.Null(FontSize(fixture, first));
            Assert.Null(FontSize(fixture, second));
            Assert.Equal("Second own", fixture.Caption(second));

            fixture.SetCaption("Shared");
            await fixture.Gallery.AutoEditWork;
            Assert.Equal("Shared", fixture.Caption(first));
            Assert.Equal("Shared", fixture.Caption(second));
            Assert.NotEqual("Shared", fixture.Caption(third));
            Assert.False(fixture.Field("text.content").IsMixed);
        });

    [Fact]
    public Task Reset_shows_only_for_fields_the_photo_overrides_or_is_editing() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var photo = fixture.AddPhoto("only");
            fixture.Focus(photo);
            var caption = fixture.Field("text.content");
            Assert.False(caption.IsOverridden);
            Assert.False(caption.ShowReset);

            fixture.SetCaption("Edited");
            Assert.True(caption.ShowReset);
            await fixture.Gallery.AutoEditWork;
            Assert.True(caption.IsOverridden);
            Assert.True(caption.ShowReset);

            await caption.ResetCommand.ExecuteAsync(null);
            var resetCaption = fixture.Field("text.content");
            Assert.False(resetCaption.IsOverridden);
            Assert.False(resetCaption.ShowReset);
        });

    [Fact]
    public Task Thumbnail_clicks_select_one_toggle_or_a_range_while_keeping_the_previewed_photo() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var photos = new[]
            {
                fixture.AddPhoto("a"), fixture.AddPhoto("b"), fixture.AddPhoto("c"), fixture.AddPhoto("d")
            };
            var session = fixture.Gallery.Session;

            session.SelectPhoto(photos[1], PhotoSelectionMode.Single);
            Assert.Same(photos[1], session.SelectedImage);
            Assert.Equal([false, true, false, false], photos.Select(photo => photo.IsSelected));
            Assert.True(photos[1].IsCurrent);

            session.SelectPhoto(photos[3], PhotoSelectionMode.Toggle);
            Assert.Same(photos[1], session.SelectedImage);
            Assert.Equal([false, true, false, true], photos.Select(photo => photo.IsSelected));
            Assert.Equal(1, fixture.Gallery.BatchEditCount - 1);

            session.SelectPhoto(photos[3], PhotoSelectionMode.Toggle);
            Assert.False(photos[3].IsSelected);

            session.SelectPhoto(photos[3], PhotoSelectionMode.Range);
            Assert.Same(photos[1], session.SelectedImage);
            Assert.Equal([false, true, true, true], photos.Select(photo => photo.IsSelected));
            Assert.Equal(3, session.SelectedImageCount);

            session.SelectPhoto(photos[1], PhotoSelectionMode.Toggle);
            Assert.Equal(0, fixture.Gallery.BatchEditCount - 1);
            Assert.False(fixture.Gallery.IsBatchEditing);

            // Stepping moves only the previewed photo and wraps around; the selection stays as it was.
            session.SelectPhoto(photos[3], PhotoSelectionMode.Single);
            var selection = photos.Select(photo => photo.IsSelected).ToArray();
            session.SelectNextPhotoCommand.Execute(null);
            Assert.Same(photos[0], session.SelectedImage);
            session.SelectPreviousPhotoCommand.Execute(null);
            session.SelectPreviousPhotoCommand.Execute(null);
            Assert.Same(photos[2], session.SelectedImage);
            Assert.Equal(selection, photos.Select(photo => photo.IsSelected));
            Assert.True(photos[2].IsCurrent);
            Assert.False(photos[3].IsCurrent);
        });

    private static double? FontSize(Fixture fixture, ImageItemViewModel photo)
    {
        var field = fixture.Instances.GetFields(photo.WatermarkInstance!)
            .Single(field => field.Rule.Property == "text.fontSize");
        return fixture.Instances.GetDeclaredValue(photo.WatermarkInstance!, field.Target, field.Rule.Property) is
            GalleryValue<DesignFontSize> size
            ? (double)size.Value.Value
            : null;
    }

    [Fact]
    public Task Group_undo_cannot_jump_over_a_later_edit_on_another_batch_edited_photo() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            fixture.Gallery.Session.SelectedImage = first;
            Assert.True(fixture.Gallery.IsBatchEditing);
            var font = fixture.Field("text.fontSize");
            font.SelectedMode = font.ModeOptions.Single(option => option.Value == "explicit");
            font.FontSizeText = "33";
            await fixture.Gallery.AutoEditWork;
            Assert.Equal(33, FontSize(fixture, second));
            fixture.Focus(second);
            fixture.SetCaption("Later second edit");
            await fixture.Gallery.AutoEditWork;
            fixture.Gallery.Session.SelectedImage = first;
            Assert.False(fixture.Gallery.UndoCommand.CanExecute(null));
            Assert.Equal("Later second edit", fixture.Caption(second));
            fixture.Gallery.Session.SelectedImage = second;
            fixture.Gallery.UndoCommand.Execute(null);
            fixture.Gallery.Session.SelectedImage = first;
            Assert.True(fixture.Gallery.UndoCommand.CanExecute(null));
            Assert.Equal(2, fixture.Gallery.UndoAffectedPhotoCount);
        });

    [Fact]
    public Task Export_flushes_all_checked_photo_buffers_and_uses_300_ppi_without_changing_pt_intent() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            fixture.Focus(first);
            fixture.SetCaption("First export");
            await fixture.Gallery.AutoEditWork;
            fixture.Focus(second);
            fixture.SetCaption("Second export");
            var font = fixture.Field("text.fontSize");
            font.SelectedMode = font.ModeOptions.Single(option => option.Value == "explicit");
            font.FontSizeText = "12";
            await fixture.Gallery.AutoEditWork;
            // Checking the first photo after its edits were committed keeps each photo's own caption.
            first.IsSelected                                       = true;
            fixture.Gallery.Session.OutputEditor.DestinationFolder = AppContext.BaseDirectory;
            await fixture.Gallery.ExportSelectedAsync();

            Assert.Equal("First export", fixture.Caption(first));
            Assert.Equal("Second export", fixture.Caption(second));
            Assert.Equal(2, fixture.Renderer.Exported.Count);
            Assert.All(fixture.Renderer.Exported, input => Assert.Equal(300d, input.OutputPpi));
            var size = Assert.IsType<GalleryValue<DesignFontSize>>(
                    fixture.Instances.GetDeclaredValue(second.WatermarkInstance!, font.Field.Target, "text.fontSize"))
                .Value;
            Assert.Equal(12, size.Value);
        });

    [Fact]
    public Task Closing_is_blocked_during_export_flush_and_actual_close_cancels_late_commit_and_export() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var photo = fixture.AddPhoto("closing-flush");
            fixture.Gallery.Session.SelectedImage = photo;
            fixture.SetCaption("Do not publish after the window closes");
            fixture.Gallery.Session.OutputEditor.DestinationFolder = AppContext.BaseDirectory;
            var instance  = photo.WatermarkInstance!;
            var gate      = fixture.Renderer.PauseNextValidation();
            var exporting = fixture.Gallery.ExportSelectedAsync();
            await gate.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
            Assert.True(fixture.Gallery.IsFlushingEdits);
            Assert.False(fixture.Workspace.RequestClose());
            Assert.False(fixture.Workspace.IsCloseConfirmationOpen);

            // Exercise the terminal Closed boundary independently of disposal (for
            // example, shutdown can close the main window despite an ongoing task).
            fixture.Workspace.CompleteClose();
            gate.Completion.SetResult(null!);
            await exporting;

            Assert.Empty(instance.Overrides);
            Assert.Empty(fixture.Renderer.Exported);
            Assert.Empty(fixture.Gallery.Fields);
            Assert.False(fixture.Gallery.IsFlushingEdits);
            Assert.False(fixture.Gallery.HasClosePendingInputs);
        });

    [Fact]
    public Task Invalid_buffer_on_a_different_checked_photo_blocks_export_of_old_effects() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            Assert.Equal(0, fixture.Gallery.SelectedInspectorTabIndex);
            var first = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            fixture.Gallery.Session.SelectedImage = first;
            var font = fixture.Field("text.fontSize");
            font.SelectedMode = font.ModeOptions.Single(option => option.Value == "explicit");
            font.FontSizeText = "-";
            fixture.Gallery.Session.SelectedImage = second;
            fixture.Gallery.Session.OutputEditor.DestinationFolder = AppContext.BaseDirectory;
            fixture.Gallery.SelectedInspectorTabIndex = 0;
            await fixture.Gallery.ExportSelectedAsync();
            Assert.Empty(fixture.Renderer.Exported);
            Assert.True(font.HasValidationError);
            Assert.True(fixture.Gallery.HasError);
            Assert.Equal(2, fixture.Gallery.SelectedInspectorTabIndex);
        });

    [Fact]
    public Task Reverting_an_invalid_field_to_its_prior_value_clears_the_error() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            var photo = fixture.AddPhoto("revert");
            fixture.Focus(photo);
            var font         = fixture.Field("text.fontSize");
            var originalMode = font.SelectedMode;
            var originalText = font.FontSizeText;

            font.SelectedMode = font.ModeOptions.Single(option => option.Value == "explicit");
            font.FontSizeText = "-";
            await Task.Delay(400, TestContext.Current.CancellationToken);
            await fixture.Gallery.AutoEditWork;
            Assert.True(font.HasValidationError);
            Assert.True(fixture.Gallery.HasError);

            font.FontSizeText = originalText;
            font.SelectedMode = originalMode;
            Assert.False(font.IsDirty);
            Assert.False(font.HasValidationError);
            Assert.False(fixture.Gallery.HasError);
            Assert.Equal("", fixture.Gallery.Error);
            Assert.Same(photo, fixture.Gallery.Session.SelectedImage);
        });

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider _services;

        public Fixture()
        {
            var document = StudioTestFixtures.Document();
            var snapshot = document.CurrentRevision.Snapshot;
            document = document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(document))
                .AddSingleton<IGalleryTemplateRenderService>(Renderer)
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null)).BuildServiceProvider();
            Gallery   = _services.GetRequiredService<GalleryWorkspaceViewModel>();
            Instances = _services.GetRequiredService<GalleryInstanceService>();
        }

        public GalleryWorkspaceViewModel Gallery
        {
            get;
        }

        public WorkspaceViewModel Workspace => _services.GetRequiredService<WorkspaceViewModel>();

        public GalleryInstanceService Instances
        {
            get;
        }

        public LiveRenderer Renderer
        {
            get;
        } = new();

        public StudioLibraryEntryViewModel Original
        {
            get;
            private set;
        } = null!;

        public StudioLibraryEntryViewModel Alternative
        {
            get;
            private set;
        } = null!;

        public async Task InitializeAsync()
        {
            await Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            Original = Gallery.SelectedTemplate!;
            var id = Guid.NewGuid().ToString("N");
            Alternative = new(Original.Document with
            {
                TemplateId = id,
                Name = "Alternative",
                CurrentRevision = Original.Document.CurrentRevision with { TemplateId = id },
            });
            Gallery.LibraryEntries.Add(Alternative);
        }

        public ImageItemViewModel AddPhoto(string name)
        {
            var size = new RasterImageSize(100, 100);
            var path = Path.GetFullPath(Path.Combine("build", "unavailable-live-photos", Guid.NewGuid().ToString("N"),
                name + ".jpg"));
            var photo = new ImageItemViewModel(
                new ImageProbe(path, new(1, 1), name, ImageFileFormat.Jpeg, size, size, 1), 100) { IsSelected = true };
            Gallery.Session.Images.Add(photo);
            return photo;
        }

        /// <summary>A plain thumbnail click: select only this photo and preview it.</summary>
        public void Focus(ImageItemViewModel photo) => Gallery.Session.SelectPhoto(photo, PhotoSelectionMode.Single);

        public GalleryFieldEditorViewModel Field(string property) =>
            Gallery.Fields.Single(field => field.Field.Rule.Property == property);

        public void SetCaption(string text)
        {
            var field = Field("text.content");
            field.LiteralText = text;
        }

        public DesignTextContent TextContent(ImageItemViewModel photo)
        {
            var field = Instances.GetFields(photo.WatermarkInstance!)
                .Single(field => field.Rule.Property == "text.content");
            return Assert
                .IsType<GalleryValue<DesignTextContent>>(Instances.GetDeclaredValue(photo.WatermarkInstance!,
                    field.Target, field.Rule.Property)).Value;
        }

        public string Caption(ImageItemViewModel photo) => string.Join("",
            TextContent(photo).Segments.OfType<LiteralSegment>().Select(segment => segment.Value));

        public void Dispose() => _services.Dispose();
    }

    private sealed class ValidationGate
    {
        public TaskCompletionSource<GalleryPhotoRenderInput> Started
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<GalleryPhotoValidationResult> Completion
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class LiveRenderer : IGalleryTemplateRenderService
    {
        private ValidationGate? _next;

        public List<GalleryPhotoRenderInput> Exported
        {
            get;
        } = [];

        public ValidationGate PauseNextValidation() => _next = new();

        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
            CancellationToken cancellationToken = default)
        {
            if (_next is not { } gate)
            {
                return Task.FromResult<GalleryPhotoValidationResult>(null!);
            }

            _next = null;
            gate.Started.TrySetResult(input);
            // Deliberately ignore cancellation to exercise late-result guards.
            return gate.Completion.Task;
        }

        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default) =>
            Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode,
            int jpegQuality, IProgress<ExportProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Exported.AddRange(inputs);
            return Task.FromResult(new ExportResult(inputs.Count, inputs.Count, 0, false, []));
        }
    }
}
