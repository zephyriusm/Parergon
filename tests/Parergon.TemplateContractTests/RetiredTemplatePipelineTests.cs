using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class RetiredTemplatePipelineTests
{
    [Fact]
    public void Legacy_template_execution_types_are_absent_while_shared_native_contracts_remain()
    {
        var assembly = typeof(GalleryWorkspaceViewModel).Assembly;
        foreach (var name in new[]
                 {
                     "Models.Templates.WatermarkTemplate", "Models.Templates.EffectiveTemplate",
                     "Models.Templates.RuntimeTemplateOverrides", "Models.Templates.BuiltInTemplateDefaults",
                     "Models.Templates.FontSpec", "Models.Templates.BackgroundSettings",
                     "Models.Templates.TemplateBackgroundSettings", "Models.Templates.BackgroundMode",
                     "Models.Configuration.TemplateDefaults", "Models.Exporting.ExportJob",
                     "Models.Rendering.PreviewRequestKey", "Services.Templates.TemplateLoader",
                     "Services.Templates.TemplateJsonSerializer", "Services.Templates.EffectiveTemplateBuilder",
                     "Services.Templates.UserTemplateService", "Services.Templates.TemplateThumbnailService",
                     "Services.Templates.TemplateThumbnailRenderer", "Services.Rendering.TemplateLayoutCalculator",
                     "Services.Rendering.InfoBarPlanBuilder", "Services.Rendering.PreviewRenderScheduler",
                     "Services.Rendering.MinimalTemplateRenderer", "Services.Native.NativeRenderRequestBuilder",
                     "Services.Native.NativePreviewBitmapRenderer", "Services.Exporting.ImageExportService",
                     "Services.Logos.LogoSourceResolver",
                 })
        {
            Assert.Null(assembly.GetType("Parergon.App." + name));
        }

        Assert.DoesNotContain(assembly.GetTypes(), type => type.Namespace is { } ns && (
            ns.StartsWith("Parergon.App.Models.WatermarkEditing", StringComparison.Ordinal)
            || ns.StartsWith("Parergon.App.Services.WatermarkEditing", StringComparison.Ordinal)
            || ns.StartsWith("Parergon.App.Models.Templates.Capabilities", StringComparison.Ordinal)
            || ns.StartsWith("Parergon.App.Services.Templates.Capabilities", StringComparison.Ordinal)));
        foreach (var name in new[]
                 {
                     "Models.Native.NativeRenderRequest", "Models.Native.NativeInfoBarItem",
                     "Models.Native.NativeAssetReference", "Models.Exporting.ExportResult",
                     "Models.Templates.ArgbColor", "Services.Native.NativeThumbnailBitmapRenderer",
                     "Services.Images.ThumbnailScheduler",
                     "Services.Templates.Documents.TemplateDocumentSerializer",
                 })
        {
            Assert.NotNull(assembly.GetType("Parergon.App." + name));
        }
    }

    [Fact]
    public Task Production_registration_resolves_workspaces_and_tools_without_legacy_services() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var registrations = new ServiceCollection().AddWatermarkApplication();
            registrations.AddSingleton(new ApplicationConfigurationService(null, null));
            Assert.DoesNotContain(registrations, registration => registration.ServiceType.FullName is { } name && (
                name.Contains("WatermarkEditing", StringComparison.Ordinal)
                || name.Contains("Templates.Capabilities", StringComparison.Ordinal)
                || name.EndsWith("TemplateLoader", StringComparison.Ordinal)
                || name.EndsWith("PreviewRenderScheduler", StringComparison.Ordinal)
                || name.EndsWith("ImageExportService", StringComparison.Ordinal)));
            using var services =
                registrations.BuildServiceProvider(new ServiceProviderOptions
                {
                    ValidateOnBuild = true, ValidateScopes = true
                });
            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            Assert.Same(services.GetRequiredService<GalleryPhotoSessionViewModel>(), workspace.Gallery.Session);
            Assert.Same(services.GetRequiredService<StudioWorkspaceViewModel>(), workspace.Studio);
            Assert.NotNull(services.GetRequiredService<MinimalImageRenderPipeline>());
            Assert.NotNull(services.GetRequiredService<NativeReviewRequestService>());
            Assert.NotNull(services.GetRequiredService<TemplatePreviewGenerationService>());
            Assert.NotNull(services.GetRequiredService<ContainerNativeRenderer>());
        });

    [Fact]
    public void File_tools_require_the_single_v8_execution_chain_and_have_no_version_probe()
    {
        Assert.Null(typeof(TemplateFileRenderService).GetMethod("IsV8"));
        var render = Assert.Single(typeof(MinimalImageRenderPipeline).GetConstructors());
        Assert.Contains(render.GetParameters(),
            parameter => parameter.ParameterType == typeof(TemplateFileRenderService) && !parameter.HasDefaultValue);
        var review = Assert.Single(typeof(NativeReviewRequestService).GetConstructors());
        Assert.Contains(review.GetParameters(),
            parameter => parameter.ParameterType == typeof(TemplateFileRenderService) && !parameter.HasDefaultValue);
        var previews = Assert.Single(typeof(TemplatePreviewGenerationService).GetConstructors());
        Assert.All(previews.GetParameters(), parameter => Assert.False(parameter.HasDefaultValue));
    }
}
