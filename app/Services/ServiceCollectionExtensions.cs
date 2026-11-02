using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Icons;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;

namespace Parergon.App.Services;

public static class ServiceCollectionExtensions {
    public static IServiceCollection AddWatermarkApplication(this IServiceCollection services) {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<ApplicationConfigurationService>();
        services.AddSingleton(provider => {
            var defaults = provider.GetRequiredService<ApplicationConfigurationService>().Configuration.TemplateDefaults;
            return new BuiltInTemplateDefaults {
                BorderPercent = defaults.BorderPercent,
                BorderColor = defaults.BorderColor,
                Background = new BackgroundSettings {
                    Mode = defaults.Background.Mode,
                    Blur = NormalizedIntensity.FromPercent(defaults.Background.Blur),
                    Shadow = NormalizedIntensity.FromPercent(defaults.BackgroundShadowPercent),
                },
                MetadataDefaults = new MetadataDefaults { OnMissing = defaults.MetadataDefaults.OnMissing },
            };
        });
        services.AddSingleton<TemplateJsonSerializer>();
        services.AddSingleton<WatermarkTemplateValidator>();
        services.AddSingleton<CapabilityPropertyKeyParser>();
        services.AddSingleton<CapabilityModeParser>();
        services.AddSingleton<CapabilityLoader>();
        services.AddSingleton<WatermarkPropertySupportRegistry>();
        services.AddSingleton<CapabilityResolver>();
        services.AddSingleton<TemplateLoader>();
        services.AddSingleton<UserTemplateSerializer>();
        services.AddSingleton<TemplateExitPreferences>();
        services.AddSingleton<TemplateDocumentSerializer>();
        services.AddSingleton(new TemplateLibraryStoreOptions {
            DirectoryPath = new ApplicationDataPaths().TemplateLibraryDirectory,
        });
        services.AddSingleton<TemplateLibraryRepository>();
        services.AddSingleton(new BundledTemplateLibraryOptions {
            DirectoryPath = Path.Combine(AppContext.BaseDirectory, "templates"),
        });
        services.AddSingleton<ITemplateLibraryRepository, BundledTemplateLibraryRepository>();
        services.AddSingleton<StudioSaveService>();
        services.AddSingleton<StudioDraftFactory>();
        services.AddSingleton<StudioStructureEditor>();
        services.AddSingleton<StudioCompositionEditor>();
        services.AddSingleton<GalleryInstanceService>();
        services.AddSingleton<EffectiveTemplateBuilder>();
        services.AddSingleton<TemplateThumbnailSettings>();
        services.AddSingleton<TemplateThumbnailRequestFactory>();
        services.AddSingleton<TemplatePreviewRegistry>();
        services.AddSingleton<TemplateThumbnailRenderer>();
        services.AddSingleton<ITemplateThumbnailRenderer, RegisteredTemplateThumbnailRenderer>();
        services.AddSingleton<TemplatePreviewGenerationService>();
        services.AddSingleton<TemplateThumbnailService>();
        services.AddSingleton<WatermarkOverrideReducer>();
        services.AddSingleton<WatermarkPropertyImpactResolver>();
        services.AddSingleton<WatermarkPropertyEditService>();
        services.AddSingleton<ContentSectionEditService>();
        services.AddSingleton<WatermarkResetService>();
        services.AddSingleton<FontRegistry>();
        services.AddSingleton<LogoRegistry>();
        services.AddSingleton<LogoContentBoundsReader>();
        services.AddSingleton<IconRegistry>();
        services.AddSingleton<LogoBrandResolver>();
        services.AddSingleton<LogoSourceResolver>();
        services.AddSingleton<NativeRenderContractSerializer>();
        services.AddSingleton<NativeRenderRequestBuilder>();
        services.AddSingleton<NativeImageExportWriter>();
        services.AddSingleton<NativePreviewBitmapRenderer>();
        services.AddSingleton<NativeThumbnailBitmapRenderer>();
        services.AddSingleton<PreviewQualitySettings>();
        services.AddSingleton<PreviewPerformanceDiagnostics>();
        services.AddSingleton<PreviewResolutionEvaluator>();
        services.AddSingleton<PreviewLevelSelector>();
        services.AddSingleton<PreviewRenderScheduler>();
        services.AddSingleton<NativeReviewRequestService>();
        services.AddSingleton<ExifToolProcess>();
        services.AddSingleton<IImageMetadataSource, ExifToolImageMetadataSource>();
        services.AddSingleton<ImageService>();
        services.AddSingleton<ImageColorProfileResolver>();
        services.AddSingleton<ImageDataFormatter>();
        services.AddSingleton<ImageProbeService>();
        services.AddSingleton<OutputPathPlanner>();
        services.AddSingleton<IImageExportService, ImageExportService>();
        services.AddSingleton<ThumbnailSettings>();
        services.AddSingleton<ThumbnailCache>();
        services.AddSingleton<ThumbnailScheduler>();
        services.AddSingleton<TemplateLayoutCalculator>();
        services.AddSingleton<MetadataFormatter>();
        services.AddSingleton<MetadataTextResolver>();
        services.AddSingleton<NativeTextMeasurementService>();
        services.AddSingleton<ITextMeasurementService>(provider => provider.GetRequiredService<NativeTextMeasurementService>());
        services.AddSingleton<IFontFallbackDiagnosticsService>(provider => provider.GetRequiredService<NativeTextMeasurementService>());
        services.AddSingleton<IFontFallbackHintService, FontFallbackHintService>();
        services.AddSingleton<VisualScaleResolver>();
        services.AddSingleton<TemplateGeometryResolver>();
        services.AddSingleton<InfoBarGridResolver>();
        services.AddSingleton<InfoBarPlanBuilder>();
        services.AddSingleton<ContainerLayoutEngine>();
        services.AddSingleton<ContainerPlacementResolver>();
        services.AddSingleton<ContainerNativePlanBuilder>();
        services.AddSingleton<ContainerNativeRenderer>();
        services.AddSingleton<TemplateDefinitionEvaluator>();
        services.AddSingleton<TemplatePreviewService>();
        services.AddSingleton<GalleryTemplateRenderService>();
        services.AddSingleton<IGalleryTemplateRenderService>(provider => provider.GetRequiredService<GalleryTemplateRenderService>());
        services.AddSingleton<ITemplatePreviewService>(provider => provider.GetRequiredService<TemplatePreviewService>());
        services.AddSingleton<MinimalTemplateRenderer>();
        services.AddSingleton<V8TemplateFileRenderService>();
        services.AddSingleton<MinimalImageRenderPipeline>();
        services.AddSingleton<GalleryPhotoSessionViewModel>();
        services.AddSingleton<GalleryWorkspaceViewModel>();
        services.AddSingleton<StudioWorkspaceViewModel>();
        services.AddSingleton<WorkspaceViewModel>();

        return services;
    }
}
