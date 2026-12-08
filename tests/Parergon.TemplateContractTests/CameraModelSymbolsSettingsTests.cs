using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class CameraModelSymbolsSettingsTests
{
    [Fact]
    public Task Global_switch_persists_and_requests_preview_once() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var       directory     = CreateArtifactDirectory();
            var       settingsPath  = Path.Combine(directory, "settings.json");
            var       configuration = new ApplicationConfigurationService(null, settingsPath);
            using var services      = CreateServices(configuration);
            var       host          = services.GetRequiredService<GalleryPhotoSessionViewModel>();
            var       previews      = 0;
            host.PreviewRequested += _ => previews++;
            var changes = 0;
            configuration.Changed += (_, _) => changes++;

            host.CameraModelSymbolsEnabled = true;

            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.True(configuration.Configuration.Global.CameraModelSymbols);
            Assert.True(new ApplicationConfigurationService(null, settingsPath).Configuration.Global
                .CameraModelSymbols);
            Assert.Equal(1, changes);
            Assert.Equal(1, previews);

            host.CameraModelSymbolsEnabled = true;
            Assert.Equal(1, changes);
            Assert.Equal(1, previews);

            host.CameraModelSymbolsEnabled = false;

            Assert.False(
                new ApplicationConfigurationService(null, settingsPath).Configuration.Global.CameraModelSymbols);
            Assert.Equal(2, changes);
            Assert.Equal(2, previews);
        });

    [Fact]
    public Task External_configuration_changes_update_the_switch_once_and_dispose_unsubscribes() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var       configuration = new ApplicationConfigurationService(null, null);
            using var services      = CreateServices(configuration);
            var       host          = services.GetRequiredService<GalleryPhotoSessionViewModel>();
            var       changes       = 0;
            host.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(GalleryPhotoSessionViewModel.CameraModelSymbolsEnabled))
                {
                    changes++;
                }
            };

            configuration.SetCameraModelSymbols(true);
            configuration.SetCameraModelSymbols(true);

            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.Equal(1, changes);
            host.Dispose();

            configuration.SetCameraModelSymbols(false);

            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.Equal(1, changes);
        });

    [Fact]
    public Task Failed_save_restores_the_switch_and_reports_the_error_without_refreshing_the_preview() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var       directory     = CreateArtifactDirectory();
            var       configuration = new ApplicationConfigurationService(null, directory);
            using var services      = CreateServices(configuration);
            var       host          = services.GetRequiredService<GalleryPhotoSessionViewModel>();
            var       previews      = 0;
            host.PreviewRequested += _ => previews++;
            var restoredBindings = 0;
            host.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(GalleryPhotoSessionViewModel.CameraModelSymbolsEnabled))
                {
                    restoredBindings++;
                }
            };

            host.CameraModelSymbolsEnabled = true;

            Assert.False(host.CameraModelSymbolsEnabled);
            Assert.False(configuration.Configuration.Global.CameraModelSymbols);
            Assert.Contains("Unable to save application settings:", host.StatusMessage);
            Assert.Equal(1, restoredBindings);
            Assert.Equal(0, previews);
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("zh-CN")]
    public Task Gallery_uses_published_instance_fields_and_photo_corner_design_belongs_to_studio(string culture) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var previousCulture        = CultureInfo.CurrentUICulture;
            var previousDefaultCulture = CultureInfo.DefaultThreadCurrentUICulture;
            var localization           = new LocalizationService(culture, preferencePath: null);
            localization.Initialize();
            using var services  = CreateServices(new ApplicationConfigurationService(null, null), localization);
            var       workspace = services.GetRequiredService<WorkspaceViewModel>();
            var       document  = StudioTestFixtures.Document();
            var       size      = new RasterImageSize(100, 100);
            var photo = new ImageItemViewModel(new ImageProbe("unavailable-corner-test.jpg", new ImageFileVersion(1, 1),
                "unavailable-corner-test.jpg", ImageFileFormat.Jpeg, size, size, 1), 100);
            photo.WatermarkInstance =
                services.GetRequiredService<GalleryInstanceService>().Apply(document, photo.PhotoId);
            workspace.Gallery.Session.Images.Add(photo);
            workspace.Gallery.Session.SelectedImage = photo;
            var originalInstance = photo.WatermarkInstance;
            var originalHash     = originalInstance.Snapshot.ContentHash;
            var window           = new MainWindow(localization) { DataContext = workspace };
            try
            {
                window.Measure(new Size(1280, 800));
                window.Arrange(new Rect(0, 0, 1280, 800));
                window.UpdateLayout();
                var gallery = window.FindControl<GalleryView>("GalleryWorkspaceView")!;
                Assert.Null(gallery.FindControl<Control>("CameraModelSymbolsRow"));
                Assert.Null(gallery.FindControl<Control>("CameraModelSymbolsToggle"));
                Assert.Null(gallery.FindControl<Control>("PhotoCornersToggle"));
                Assert.Null(gallery.FindControl<Control>("PhotoCornerSizeInput"));
                Assert.Single(gallery.GetVisualDescendants().OfType<GalleryInspectorView>());
                Assert.NotEmpty(workspace.Gallery.Fields);

                workspace.Studio.OpenDraft(StudioDraft.FromLibrary(document));
                workspace.Studio.SelectCanvasCommand.Execute(null);
                workspace.Studio.LayoutPanel!.PhotoRadius = "12";
                Assert.True(workspace.Studio.TryApplyInputs());
                Assert.Equal(12, workspace.Studio.ActiveDraft!.WorkingDefinition.Canvas.PhotoCornerRadius);
                Assert.Same(originalInstance, photo.WatermarkInstance);
                Assert.Equal(originalHash, originalInstance.Snapshot.ContentHash);
                Assert.Empty(originalInstance.Overrides);
                Assert.Equal(0, originalInstance.EditRevision);
            }
            finally
            {
                window.DataContext = null;
                window.Close();
                new LocalizationService(previousCulture.Name, preferencePath: null).Initialize();
                CultureInfo.CurrentUICulture              = previousCulture;
                CultureInfo.DefaultThreadCurrentUICulture = previousDefaultCulture;
            }
        });

    private static string CreateArtifactDirectory() => Directory.CreateDirectory(Path.Combine(
        AppContext.BaseDirectory, "test-artifacts", "model-symbol-settings", Guid.NewGuid().ToString("N"))).FullName;

    private static ServiceProvider CreateServices(
        ApplicationConfigurationService configuration,
        ILocalizationService? localization = null) => new ServiceCollection()
        .AddWatermarkApplication()
        .AddSingleton(configuration)
        .AddSingleton(localization ?? new LocalizationService("en-US", preferencePath: null))
        .BuildServiceProvider();
}
