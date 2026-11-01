using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class CameraModelSymbolsSettingsTests {
    [Fact]
    public Task Global_switch_persists_and_invalidates_preview_without_dirtying_template_sessions() =>
        AvaloniaTestRuntime.RunAsync(() => {
            var directory = CreateArtifactDirectory();
            var settingsPath = Path.Combine(directory, "settings.json");
            var configuration = new ApplicationConfigurationService(null, settingsPath);
            using var services = CreateServices(configuration);
            var host = services.GetRequiredService<MainViewModel>();
            var first = Load(services, "minimal");
            var second = Load(services, "classic_camera");
            host.SetActiveTemplate(first.Template, first.Capabilities);
            var entryId = host.ActiveTemplateEntryId;
            var revision = PreviewRevision(host);
            var changes = 0;
            configuration.Changed += (_, _) => changes++;

            host.CameraModelSymbolsEnabled = true;

            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.True(configuration.Configuration.Global.CameraModelSymbols);
            Assert.True(new ApplicationConfigurationService(null, settingsPath).Configuration.Global.CameraModelSymbols);
            Assert.Equal(1, changes);
            Assert.True(PreviewRevision(host) > revision);
            Assert.Equal(entryId, host.ActiveTemplateEntryId);
            Assert.False(host.HasAnyUnsavedTemplateChanges);

            host.CameraModelSymbolsEnabled = true;
            Assert.Equal(1, changes);
            host.SetActiveTemplate(second.Template, second.Capabilities);
            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.False(host.HasAnyUnsavedTemplateChanges);
            host.SetActiveTemplate(first.Template, first.Capabilities);
            Assert.True(host.CameraModelSymbolsEnabled);
            host.ResetWatermarkCommand.Execute(null);
            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.False(host.HasAnyUnsavedTemplateChanges);

            host.CameraModelSymbolsEnabled = false;

            Assert.False(new ApplicationConfigurationService(null, settingsPath).Configuration.Global.CameraModelSymbols);
            Assert.Equal(2, changes);
            Assert.False(host.HasAnyUnsavedTemplateChanges);
        });

    [Fact]
    public Task External_configuration_changes_update_the_switch_once_and_dispose_unsubscribes() =>
        AvaloniaTestRuntime.RunAsync(() => {
            var configuration = new ApplicationConfigurationService(null, null);
            using var services = CreateServices(configuration);
            var host = services.GetRequiredService<MainViewModel>();
            var changes = 0;
            host.PropertyChanged += (_, args) => {
                if (args.PropertyName == nameof(MainViewModel.CameraModelSymbolsEnabled)) {
                    changes++;
                }
            };

            configuration.SetCameraModelSymbols(true);
            configuration.SetCameraModelSymbols(true);

            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.Equal(1, changes);
            Assert.False(host.HasAnyUnsavedTemplateChanges);
            host.Dispose();

            configuration.SetCameraModelSymbols(false);

            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.Equal(1, changes);
        });

    [Fact]
    public Task Failed_save_restores_the_switch_and_reports_the_error_without_refreshing_the_preview() =>
        AvaloniaTestRuntime.RunAsync(() => {
            var directory = CreateArtifactDirectory();
            var configuration = new ApplicationConfigurationService(null, directory);
            using var services = CreateServices(configuration);
            var host = services.GetRequiredService<MainViewModel>();
            var loaded = Load(services, "minimal");
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            var revision = PreviewRevision(host);
            var restoredBindings = 0;
            host.PropertyChanged += (_, args) => {
                if (args.PropertyName == nameof(MainViewModel.CameraModelSymbolsEnabled)) {
                    restoredBindings++;
                }
            };

            host.CameraModelSymbolsEnabled = true;

            Assert.False(host.CameraModelSymbolsEnabled);
            Assert.False(configuration.Configuration.Global.CameraModelSymbols);
            Assert.Contains("Unable to save application settings:", host.StatusMessage);
            Assert.Equal(1, restoredBindings);
            Assert.Equal(revision, PreviewRevision(host));
            Assert.False(host.HasAnyUnsavedTemplateChanges);
        });

    [Theory]
    [InlineData("en-US", "Symbols", "Corners")]
    [InlineData("zh-CN", "型号符号化", "圆角")]
    public Task Real_controls_share_one_row_and_the_global_switch_survives_hidden_corner_controls(
        string culture, string symbolLabel, string cornerLabel) => AvaloniaTestRuntime.RunAsync(() => {
        var previousCulture = CultureInfo.CurrentUICulture;
        var previousDefaultCulture = CultureInfo.DefaultThreadCurrentUICulture;
        var localization = new LocalizationService(culture, preferencePath: null);
        localization.Initialize();
        using var services = CreateServices(new ApplicationConfigurationService(null, null), localization);
        var host = services.GetRequiredService<MainViewModel>();
        var loaded = Load(services, "minimal");
        host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
        var gallery = new GalleryView(localization) { DataContext = host };
        var window = new Window { Content = gallery };
        try {
            window.Measure(new Size(1280, 1000));
            window.Arrange(new Rect(0, 0, 1280, 1000));
            var row = gallery.FindControl<Grid>("CameraModelSymbolsRow")!;
            var symbols = gallery.FindControl<ToggleSwitch>("CameraModelSymbolsToggle")!;
            var corners = gallery.FindControl<ToggleSwitch>("PhotoCornersToggle")!;
            var radius = gallery.FindControl<TextBox>("PhotoCornerSizeInput")!;
            var labels = row.Children.OfType<TextBlock>().ToArray();

            Assert.Equal([symbolLabel, cornerLabel], labels.Select(label => label.Text));
            Assert.Equal(0, Grid.GetRow(symbols));
            Assert.Equal(0, Grid.GetRow(corners));
            Assert.Equal(0, Grid.GetRow(radius));
            Assert.True(symbols.Bounds.Right <= labels[1].Bounds.Left);
            Assert.True(corners.Bounds.Right <= radius.Bounds.Left,
                $"Corners end at {corners.Bounds.Right}; radius starts at {radius.Bounds.Left}; row width {row.Bounds.Width}.");
            Assert.True(radius.Bounds.Width >= 36d);
            Assert.True(radius.Bounds.Right <= row.Bounds.Width + 0.1d);
            Assert.NotNull(ToolTip.GetTip(symbols));

            symbols.IsChecked = true;

            Assert.True(host.CameraModelSymbolsEnabled);
            Assert.False(host.HasAnyUnsavedTemplateChanges);

            typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsExporting))!.SetValue(host, true);
            Assert.False(symbols.IsEnabled);
            host.CameraModelSymbolsEnabled = false;
            Assert.True(host.CameraModelSymbolsEnabled);
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsExporting))!.SetValue(host, false);
            Assert.True(symbols.IsEnabled);

            host.PhotoCornersEditor.Configure(null);
            Assert.True(row.IsVisible);
            Assert.True(symbols.IsVisible);
            Assert.False(corners.IsVisible);
            Assert.False(radius.IsVisible);
        }
        finally {
            gallery.DataContext = null;
            window.Close();
            new LocalizationService(previousCulture.Name, preferencePath: null).Initialize();
            CultureInfo.CurrentUICulture = previousCulture;
            CultureInfo.DefaultThreadCurrentUICulture = previousDefaultCulture;
        }
    });

    private static long PreviewRevision(MainViewModel host) =>
        (long)typeof(MainViewModel).GetField("_effectiveTemplateRevision", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(host)!;

    private static string CreateArtifactDirectory() => Directory.CreateDirectory(Path.Combine(
        AppContext.BaseDirectory, "test-artifacts", "model-symbol-settings", Guid.NewGuid().ToString("N"))).FullName;

    private static TemplateLoadResult Load(ServiceProvider services, string directory) =>
        services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", directory, "template.json"));

    private static ServiceProvider CreateServices(
        ApplicationConfigurationService configuration,
        ILocalizationService? localization = null) => new ServiceCollection()
        .AddWatermarkApplication()
        .AddSingleton(configuration)
        .AddSingleton(localization ?? new LocalizationService("en-US", preferencePath: null))
        .BuildServiceProvider();
}
