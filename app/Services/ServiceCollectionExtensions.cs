using Microsoft.Extensions.DependencyInjection;
using Watermark.App.Models.Rendering;
using Watermark.App.Services.Fonts;
using Watermark.App.Services.Icons;
using Watermark.App.Services.Exporting;
using Watermark.App.Services.Logos;
using Watermark.App.Services.Native;
using Watermark.App.Services.Images;
using Watermark.App.Services.Localization;
using Watermark.App.Services.Rendering;
using Watermark.App.Services.Templates;
using Watermark.App.Services.Templates.Capabilities;
using Watermark.App.Services.WatermarkEditing;
using Watermark.App.ViewModels;

namespace Watermark.App.Services;

public static class ServiceCollectionExtensions {
    public static IServiceCollection AddWatermarkApplication(this IServiceCollection services) {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<TemplateJsonSerializer>();
        services.AddSingleton<WatermarkTemplateValidator>();
        services.AddSingleton<CapabilityPropertyKeyParser>();
        services.AddSingleton<CapabilityModeParser>();
        services.AddSingleton<CapabilityLoader>();
        services.AddSingleton<WatermarkPropertySupportRegistry>();
        services.AddSingleton<CapabilityResolver>();
        services.AddSingleton<TemplateLoader>();
        services.AddSingleton<UserTemplateSerializer>();
        services.AddSingleton<UserTemplateStoreOptions>();
        services.AddSingleton<IUserTemplateRepository, UserTemplateRepository>();
        services.AddSingleton<UserTemplateService>();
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
        services.AddSingleton<IconRegistry>();
        services.AddSingleton<LogoBrandResolver>();
        services.AddSingleton<LogoSourceResolver>();
        services.AddSingleton<NativeRenderContractSerializer>();
        services.AddSingleton<NativeRenderRequestBuilder>();
        services.AddSingleton<NativeImageExportWriter>();
        services.AddSingleton<NativePreviewBitmapRenderer>();
        services.AddSingleton<NativeThumbnailBitmapRenderer>();
        services.AddSingleton<PreviewQualitySettings>();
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
        services.AddSingleton<ITextMeasurementService, NativeTextMeasurementService>();
        services.AddSingleton<VisualScaleResolver>();
        services.AddSingleton<TemplateGeometryResolver>();
        services.AddSingleton<InfoBarGridResolver>();
        services.AddSingleton<InfoBarPlanBuilder>();
        services.AddSingleton<MinimalTemplateRenderer>();
        services.AddSingleton<MinimalImageRenderPipeline>();
        services.AddSingleton<MainViewModel>();

        return services;
    }
}
