using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GallerySessionArchitectureTests
{
    private static readonly string[] RetiredHostsAndEditors =
    [
        "MainViewModel", "TemplateBrowserViewModel", "TemplateBrowserEntryViewModel", "TemplateBrowserGroupViewModel",
        "InfoBarPositionEditorViewModel", "InfoBarPositionOptionViewModel", "OverlayPositionEditorViewModel",
        "OverlayPositionOptionViewModel", "LogoEditorViewModel", "LogoSlotEditorViewModel",
        "LogoConnectorEditorViewModel",
        "LogoPickerOptionViewModel", "ContentEditorViewModel", "ContentSectionEditorViewModel",
        "TypographyEditorViewModel",
        "FontSizeEditorViewModel", "TextColorEditorViewModel", "SpacingEditorViewModel",
        "PercentagePropertyEditorViewModel",
        "BackgroundEditorViewModel", "BackgroundModeOptionViewModel", "PhotoCornersEditorViewModel",
    ];

    [Fact]
    public void Retired_hosts_are_absent_from_the_application_assembly_and_service_registration()
    {
        var types         = typeof(GalleryWorkspaceViewModel).Assembly.GetTypes();
        var registrations = new ServiceCollection().AddWatermarkApplication();
        foreach (var name in RetiredHostsAndEditors)
        {
            Assert.DoesNotContain(types, type => (type.Namespace == "Parergon.App.ViewModels" || (type.Namespace?.StartsWith("Parergon.App.ViewModels.", StringComparison.Ordinal) == true)) && type.Name == name);
            Assert.DoesNotContain(registrations, service => service.ServiceType.Name == name);
        }

        Assert.DoesNotContain(typeof(GalleryPhotoSessionViewModel).GetConstructors().SelectMany(c => c.GetParameters()),
            parameter =>
                parameter.ParameterType.Namespace?.StartsWith("Parergon.App.Services.Templates",
                    StringComparison.Ordinal) == true
                || parameter.ParameterType.Name is "PreviewRenderScheduler" or "NativeRenderRequestBuilder");
        foreach (var name in new[]
                 {
                     "V8Gallery", "UsesV8Gallery", "TemplateBrowser", "ContentEditor", "TypographyEditor"
                 })
        {
            Assert.Null(typeof(GalleryPhotoSessionViewModel).GetProperty(name));
        }
    }

    [Fact]
    public void Photos_hold_one_template_instance_of_the_published_model()
    {
        var property = Assert.Single(typeof(ImageItemViewModel).GetProperties(),
            property => property.PropertyType == typeof(GalleryWatermarkInstance));
        Assert.Equal("WatermarkInstance", property.Name);
        Assert.Null(typeof(ImageItemViewModel).GetProperty("V8WatermarkInstance"));
        Assert.DoesNotContain(typeof(ImageItemViewModel).GetProperties(), property =>
            property.PropertyType.Namespace == "Parergon.App.Models.WatermarkEditing");
    }

    [Fact]
    public Task Gallery_view_binds_to_its_workspace_and_reuses_the_one_registered_photo_session() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .BuildServiceProvider();
            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            var window    = new MainWindow { DataContext = workspace };
            try
            {
                window.Measure(new Size(1280, 800));
                window.Arrange(new Rect(0, 0, 1280, 800));
                window.UpdateLayout();
                var view = window.FindControl<GalleryView>("GalleryWorkspaceView")!;
                Assert.Same(workspace.Gallery, view.DataContext);
                Assert.Same(services.GetRequiredService<GalleryPhotoSessionViewModel>(), workspace.Gallery.Session);
                Assert.Single(view.GetVisualDescendants().OfType<GalleryStyleStripView>());
                Assert.Single(view.GetVisualDescendants().OfType<GalleryInspectorView>());
            }
            finally
            {
                window.DataContext = null;
                window.Close();
            }
        });

    [Fact]
    public Task Disposing_the_photo_session_cancels_export_and_ignores_its_late_failure() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var renderer = new LateExportRenderer();
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<IGalleryTemplateRenderService>(renderer)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .BuildServiceProvider();
            var gallery = services.GetRequiredService<WorkspaceViewModel>().Gallery;
            var session = gallery.Session;
            var size    = new RasterImageSize(100, 100);
            var path    = Path.GetFullPath(Path.Combine("build", "late-export-photo.jpg"));
            var photo = new ImageItemViewModel(new ImageProbe(path, new ImageFileVersion(1, 1), path,
                ImageFileFormat.Jpeg, size, size, 1), 100) { IsSelected = true };
            photo.WatermarkInstance = services.GetRequiredService<GalleryInstanceService>()
                .Apply(StudioTestFixtures.Document(), photo.PhotoId);
            session.Images.Add(photo);
            session.OutputEditor.DestinationFolder = AppContext.BaseDirectory;
            var exporting = session.ExportSelectedCommand.ExecuteAsync(null);
            Assert.True(session.IsExporting);
            Assert.False(session.RemoveSelectedImagesCommand.CanExecute(null));
            session.RemoveSelectedImagesCommand.Execute(null);
            Assert.Same(photo, Assert.Single(session.Images));

            session.Dispose();
            var status = session.StatusMessage;
            Assert.True(renderer.Cancellation.IsCancellationRequested);
            Assert.Empty(session.Images);
            Assert.Null(session.SelectedImage);
            Assert.False(session.IsExporting);
            renderer.Completion.SetException(new IOException("Late backend failure"));
            await exporting;

            Assert.Equal(status, session.StatusMessage);
            Assert.False(gallery.HasError);
            Assert.False(session.IsExporting);
            Assert.Null(session.PreviewBitmap);
        });

    private sealed class LateExportRenderer : IGalleryTemplateRenderService
    {
        public TaskCompletionSource<ExportResult> Completion
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken Cancellation
        {
            get;
            private set;
        }

        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GalleryPhotoValidationResult>(null!);

        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default) =>
            Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Cancellation = cancellationToken;
            return Completion.Task;
        }
    }
}
