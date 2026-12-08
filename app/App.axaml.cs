using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Services;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.App.Themes;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Shell;
using Parergon.Updates;

namespace Parergon.App;

public partial class App : Application
{
    private ServiceProvider?         _serviceProvider;
    private IDiagnosticReporter?     _diagnostics;
    private ApplicationLogService?   _logService;
    private NativeDiagnosticBridge?  _nativeDiagnosticBridge;
    private UpdatesViewModel?        _updatesViewModel;
    private CancellationTokenSource? _appLifetimeCts;
    private UpdateInstallPlan?       _approvedInstallPlan;

    public override void Initialize()
    {
        DiagnosticEntry.ConfigureUiThreadProbe(static () => Dispatcher.UIThread.CheckAccess());
        ThemeService.ConfigureDefaultResourceApplierFactory(static () => new AvaloniaThemeResourceApplier());
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _serviceProvider = new ServiceCollection()
                .AddWatermarkApplication()
                .AddWatermarkDesktopServices()
                .BuildServiceProvider();

            var configService = _serviceProvider.GetRequiredService<ApplicationConfigurationService>();
            var cliDevMode    = DeveloperModeCommandLineOptions.ApplyIfPresent(desktop.Args, configService, out _);

            _diagnostics = _serviceProvider.GetRequiredService<IDiagnosticReporter>();
            _diagnostics.SetDebugLoggingEnabled(configService.Configuration.Global.DeveloperMode, logChange: false);

            _logService = _serviceProvider.GetRequiredService<ApplicationLogService>();
            _logService.StartSession();
            _nativeDiagnosticBridge = _serviceProvider.GetRequiredService<NativeDiagnosticBridge>();
            _nativeDiagnosticBridge.Start();
            AttachGlobalExceptionHandlers();

            if (cliDevMode is { } explicitDevMode)
            {
                _diagnostics.ReportInfo(
                    "App.DeveloperMode",
                    $"Startup '--dev-mode {(explicitDevMode ? "on" : "off")}' applied to settings.json.");
            }

            foreach (var warning in configService.Warnings)
            {
                _diagnostics.ReportWarning("App.Configuration", warning);
            }

            var localizationService = _serviceProvider.GetRequiredService<ILocalizationService>();
            localizationService.Initialize();
            var themeService = _serviceProvider.GetRequiredService<IThemeService>();
            themeService.Initialize();

            _diagnostics.ReportInfo(
                "App.Lifecycle",
                $"Application initialized (Theme={themeService.Theme}/{themeService.ActiveThemeId}, Culture={localizationService.Culture.Name}, DevMode={configService.Configuration.Global.DeveloperMode}).");

            var workspace = _serviceProvider.GetRequiredService<WorkspaceViewModel>();
            _updatesViewModel = _serviceProvider.GetRequiredService<UpdatesViewModel>();
            _appLifetimeCts   = new CancellationTokenSource();

            var mainWindow = new MainWindow(localizationService, _updatesViewModel) { DataContext = workspace, };
            mainWindow.InstallPlanApprovedForExit += plan => _approvedInstallPlan = plan;
            if (configService.Configuration.Update.AutoCheck)
            {
                var lifetimeToken = _appLifetimeCts.Token;
                mainWindow.Opened += (_, _) => _ = RunDelayedSilentUpdateCheckAsync(_updatesViewModel, lifetimeToken);
            }

            desktop.MainWindow =  mainWindow;
            desktop.Exit       += OnDesktopExit;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task RunDelayedSilentUpdateCheckAsync(
        UpdatesViewModel updatesViewModel,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            await updatesViewModel.CheckForUpdatesSilentAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void AttachGlobalExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException      += OnUnobservedTaskException;
        Dispatcher.UIThread.UnhandledException     += OnUiThreadUnhandledException;
    }

    private void DetachGlobalExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException      -= OnUnobservedTaskException;
        Dispatcher.UIThread.UnhandledException     -= OnUiThreadUnhandledException;
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _diagnostics?.ReportCritical(
            "App.Crash",
            $"Unhandled AppDomain exception (IsTerminating={e.IsTerminating}).",
            e.ExceptionObject as Exception);
        _logService?.Flush();
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _diagnostics?.ReportError("App.AsyncTask", "Unobserved background task exception.", e.Exception);
    }

    private void OnUiThreadUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _diagnostics?.ReportCritical("App.UIThread", "Unhandled UI dispatcher exception.", e.Exception);
        _logService?.Flush();
    }

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        var pendingInstall = _approvedInstallPlan;
        _approvedInstallPlan = null;

        _appLifetimeCts?.Cancel();
        _appLifetimeCts?.Dispose();
        _appLifetimeCts = null;

        _diagnostics?.ReportInfo("App.Lifecycle", $"Application exiting normally (ExitCode={e.ApplicationExitCode}).");
        _logService?.Flush();
        DetachGlobalExceptionHandlers();
        _nativeDiagnosticBridge = null;
        _logService             = null;
        _diagnostics            = null;
        _updatesViewModel       = null;
        _serviceProvider?.Dispose();
        _serviceProvider = null;

        if (pendingInstall is not null)
        {
            try
            {
                PlatformUpdateLauncher.ExecuteInstallPlan(pendingInstall);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Trace.TraceError($"Failed to launch update installer on exit: {exception}");
            }
        }
    }
}
