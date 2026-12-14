using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Services;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Themes;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.Updates;

namespace Parergon.App;

public static class DesktopServiceCollectionExtensions
{
    /// <summary>
    /// 组合注册无头核心服务与桌面工作区组件（主题、缩略图调度、各工作区 ViewModel）。
    /// </summary>
    public static IServiceCollection AddWatermarkApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddWatermarkCoreServices();

        services.AddSingleton<IThemeResourceApplier, AvaloniaThemeResourceApplier>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<ThumbnailSettings>();
        services.AddSingleton<ThumbnailCache>();
        services.AddSingleton<ThumbnailScheduler>();
        services.AddSingleton<GalleryPhotoSessionViewModel>();
        services.AddSingleton<GalleryWorkspaceViewModel>();
        services.AddSingleton<StudioWorkspaceViewModel>();
        services.AddSingleton<WorkspaceViewModel>();

        return services;
    }

    /// <summary>
    /// 仅注册桌面窗口生命周期专用服务（如应用更新器），避免 CLI 子命令或工作区测试构造更新器或发起网络请求。
    /// </summary>
    public static IServiceCollection AddWatermarkDesktopServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(provider =>
        {
            var config      = provider.GetRequiredService<ApplicationConfigurationService>();
            var diagnostics = provider.GetRequiredService<IDiagnosticReporter>();
            var options = new UpdateOptions
            {
                MirrorPrefix         = config.Configuration.Update.MirrorPrefix,
                UpdatesDirectory     = new ApplicationDataPaths().UpdatesDirectory,
                ApplicationDirectory = AppContext.BaseDirectory,
                ExecutablePath       = Environment.ProcessPath,
                Log                  = message => diagnostics.ReportInfo("App.Updates", message),
            };
            return new UpdateManager(UpdatesViewModel.ResolveCurrentApplicationVersion(), options);
        });

        services.AddSingleton(provider => new UpdatesViewModel(
            provider.GetRequiredService<UpdateManager>(),
            provider.GetRequiredService<ApplicationConfigurationService>(),
            provider.GetRequiredService<ILocalizationService>(),
            provider.GetRequiredService<IDiagnosticReporter>()));

        return services;
    }
}
