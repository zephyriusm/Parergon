using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Watermark.App.Services;
using Watermark.App.Services.Localization;
using Watermark.App.ViewModels;
using Watermark.App.Views;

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
            mainViewModel.EnableLiveContentEditing();
            desktop.MainWindow = new MainWindow(localizationService) {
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

}
