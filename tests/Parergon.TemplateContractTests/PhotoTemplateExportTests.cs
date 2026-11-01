using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PhotoTemplateExportTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_photo_template_fails_without_using_the_shared_template(bool includeFileNameOnly) {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var template = services.GetRequiredService<TemplateLoader>().Load(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json"));
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>().Build(template);
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
        var templates = new Dictionary<string, EffectiveTemplate>(StringComparer.OrdinalIgnoreCase);
        if (includeFileNameOnly) {
            templates.Add(Path.GetFileName(sourcePath), effective);
        }
        var job = new ExportJob([sourcePath], effective, AppContext.BaseDirectory,
            OutputFormatMode.Png, NativeRenderContract.DefaultJpegQuality, PhotoTemplates: templates);

        var result = await services.GetRequiredService<IImageExportService>()
            .ExportAsync(job, null, CancellationToken.None);

        Assert.Equal(0, result.Succeeded);
        Assert.Equal(1, result.Failed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(sourcePath, failure.SourcePath);
        Assert.Equal("This photo has no watermark template instance.", failure.Message);
    }
}
