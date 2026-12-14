using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Rendering;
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

namespace Parergon.App.Services;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册纯无头 / CLI 共享核心服务（不依赖桌面主题、ViewModel 或应用更新器）。
    /// </summary>
    public static IServiceCollection AddWatermarkCoreServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<ApplicationConfigurationService>();
        services.AddSingleton<IDiagnosticReporter>(provider =>
            new AppDiagnosticReporter(provider.GetRequiredService<ApplicationConfigurationService>()));
        services.AddSingleton<ApplicationLogOptions>();
        services.AddSingleton<ApplicationLogService>();
        services.AddSingleton<NativeDiagnosticBridge>();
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
            provider.GetRequiredService<ITextMeasurementService>(),
            provider.GetRequiredService<LogoContentBoundsReader>()) { FitsText = true });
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

        return services;
    }
}
