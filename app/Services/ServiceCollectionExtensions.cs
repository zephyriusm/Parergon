using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.Themes;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.Updates;

namespace Parergon.App.Services;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWatermarkApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<ApplicationConfigurationService>();
        services.AddSingleton<IDiagnosticReporter>(provider =>
            new AppDiagnosticReporter(provider.GetRequiredService<ApplicationConfigurationService>()));
        services.AddSingleton<ApplicationLogOptions>();
        services.AddSingleton<ApplicationLogService>();
        services.AddSingleton<NativeDiagnosticBridge>();
        services.AddSingleton<IThemeResourceApplier, AvaloniaThemeResourceApplier>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<TemplateDocumentSerializer>();
        services.AddSingleton(new TemplateLibraryStoreOptions
        {
            DirectoryPath = new ApplicationDataPaths().TemplateLibraryDirectory,
        });
        services.AddSingleton<TemplateLibraryRepository>();
        services.AddSingleton(new BundledTemplateLibraryOptions
        {
            DirectoryPath = Path.Combine(AppContext.BaseDirectory, "templates"),
        });
        services.AddSingleton<ITemplateLibraryRepository, BundledTemplateLibraryRepository>();
        services.AddSingleton<StudioSaveService>();
        services.AddSingleton<StudioDraftFactory>();
        services.AddSingleton<StudioStructureEditor>();
        services.AddSingleton<StudioSamplePhoto>();
        services.AddSingleton<StudioOverflowCheckService>();
        services.AddSingleton(provider =>
            new UserTemplateThumbnailStore(provider.GetRequiredService<TemplateLibraryStoreOptions>()));
        services.AddSingleton<StudioCompositionEditor>();
        services.AddSingleton<GalleryInstanceService>();
        services.AddSingleton<SamplePhotoRegistry>();
        services.AddSingleton<LibraryThumbnailService>();
        services.AddSingleton<TemplatePreviewGenerationService>();
        services.AddSingleton<FontRegistry>();
        services.AddSingleton(_ => new LogoRegistry(new Models.Logos.LogoRegistryOptions(
            Path.Combine(AppContext.BaseDirectory, "assets", "logos"),
            UserLogoDirectory: new ApplicationDataPaths().UserLogosDirectory)));
        services.AddSingleton<LogoContentBoundsReader>();
        services.AddSingleton<NativeRenderContractSerializer>();
        services.AddSingleton<NativeImageExportWriter>();
        services.AddSingleton<NativeThumbnailBitmapRenderer>();
        services.AddSingleton<PreviewQualitySettings>();
        services.AddSingleton<PreviewPerformanceDiagnostics>();
        services.AddSingleton<PreviewResolutionEvaluator>();
        services.AddSingleton<PreviewLevelSelector>();
        services.AddSingleton<NativeReviewRequestService>();
        services.AddSingleton<ExifToolProcess>();
        services.AddSingleton<IImageMetadataSource, ExifToolImageMetadataSource>();
        services.AddSingleton<ImageService>();
        services.AddSingleton<ImageColorProfileResolver>();
        services.AddSingleton<ImageDataFormatter>();
        services.AddSingleton<ImageProbeService>();
        services.AddSingleton<OutputPathPlanner>();
        services.AddSingleton<ThumbnailSettings>();
        services.AddSingleton<ThumbnailCache>();
        services.AddSingleton<ThumbnailScheduler>();
        services.AddSingleton<NativeTextMeasurementService>();
        services.AddSingleton<ITextMeasurementService>(provider =>
            provider.GetRequiredService<NativeTextMeasurementService>());
        services.AddSingleton<IFontFallbackDiagnosticsService>(provider =>
            provider.GetRequiredService<NativeTextMeasurementService>());
        services.AddSingleton<IFontFallbackHintService, FontFallbackHintService>();
        services.AddSingleton<ContainerLayoutEngine>();
        services.AddSingleton<ContainerPlacementResolver>();
        // Exported and previewed images fit long text (see ContainerNativePlanBuilder.FitsText).
        services.AddSingleton(provider => new ContainerNativePlanBuilder(
            provider.GetRequiredService<ContainerPlacementResolver>(),
            provider.GetRequiredService<FontRegistry>(), provider.GetRequiredService<LogoRegistry>(),
            provider.GetRequiredService<ITextMeasurementService>()) { FitsText = true });
        services.AddSingleton<ContainerNativeRenderer>();
        services.AddSingleton<TemplateDefinitionEvaluator>();
        services.AddSingleton<TemplatePreviewService>();
        services.AddSingleton<GalleryTemplateRenderService>();
        services.AddSingleton<IGalleryTemplateRenderService>(provider =>
            provider.GetRequiredService<GalleryTemplateRenderService>());
        services.AddSingleton<ITemplatePreviewService>(provider =>
            provider.GetRequiredService<TemplatePreviewService>());
        services.AddSingleton<TemplateFileRenderService>();
        services.AddSingleton<MinimalImageRenderPipeline>();
        services.AddSingleton<GalleryPhotoSessionViewModel>();
        services.AddSingleton<GalleryWorkspaceViewModel>();
        services.AddSingleton<StudioWorkspaceViewModel>();
        services.AddSingleton<WorkspaceViewModel>();

        return services;
    }

    /// <summary>
    /// 仅注册桌面窗口生命周期专用服务（如应用更新器），避免 CLI 子命令构造更新器或发起网络请求。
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
