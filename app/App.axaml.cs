using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Services;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Parergon.App.Views;

namespace Parergon.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _serviceProvider = new ServiceCollection()
                .AddWatermarkApplication()
                .BuildServiceProvider();

            var localizationService = _serviceProvider.GetRequiredService<ILocalizationService>();
            localizationService.Initialize();
            _serviceProvider.GetRequiredService<IThemeService>().Initialize();
            var workspace = _serviceProvider.GetRequiredService<WorkspaceViewModel>();
            desktop.MainWindow = new MainWindow(localizationService)
            {
                DataContext = workspace,
            };
            desktop.Exit += OnDesktopExit;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        _serviceProvider = null;
    }

}
