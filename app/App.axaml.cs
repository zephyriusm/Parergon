using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Watermark.App.Services;
using Watermark.App.Services.Localization;
using Watermark.App.Services.Templates;
using Watermark.App.ViewModels;
using Watermark.App.Views;
using System.Diagnostics;

namespace Watermark.App;

public partial class App : Application {
    private ServiceProvider? _serviceProvider;

    public override void Initialize() {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted() {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            _serviceProvider = new ServiceCollection()
                .AddWatermarkApplication()
                .BuildServiceProvider();

            var localizationService = _serviceProvider.GetRequiredService<ILocalizationService>();
            localizationService.Initialize();
            var mainViewModel = _serviceProvider.GetRequiredService<MainViewModel>();
            var templateLoader = _serviceProvider.GetRequiredService<TemplateLoader>();
            LoadDefaultTemplate(templateLoader, mainViewModel);

            desktop.MainWindow = new MainWindow(templateLoader, localizationService) {
                DataContext = mainViewModel,
            };
            desktop.Exit += OnDesktopExit;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e) {
        _serviceProvider?.Dispose();
        _serviceProvider = null;
    }

    private static void LoadDefaultTemplate(TemplateLoader templateLoader, MainViewModel mainViewModel) {
        var templatePath = Path.Combine(
            AppContext.BaseDirectory,
            "templates",
            "minimal",
            "template.json");

        try {
            var loadResult = templateLoader.LoadWithCapabilities(templatePath);
            mainViewModel.SetActiveTemplate(loadResult.Template, loadResult.Capabilities);
            Trace.WriteLine(
                $"Template loaded: id={loadResult.Template.Id}; name={loadResult.Template.Name}; "
                + $"infoBars={loadResult.Template.InfoBars.Count}; capabilities={loadResult.Capabilities.Count}; file={templatePath}");
        }
        catch (TemplateLoadException exception) {
            mainViewModel.SetTemplateLoadFailure();
            Trace.WriteLine($"Template load failed: {exception}");
        }
    }
}
