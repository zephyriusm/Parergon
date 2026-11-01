using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Services;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class NativePreviewBitmapRendererTests
{
    static NativePreviewBitmapRendererTests()
    {
        AvaloniaTestRuntime.EnsureInitialized();
    }

    [Fact]
    public void Render_creates_a_watermarked_preview_for_the_default_template()
    {
        using var serviceProvider = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();
        var templateLoader = serviceProvider.GetRequiredService<TemplateLoader>();
        var effectiveTemplateBuilder = serviceProvider.GetRequiredService<EffectiveTemplateBuilder>();
        var imageService = serviceProvider.GetRequiredService<ImageService>();
        var renderer = serviceProvider.GetRequiredService<NativePreviewBitmapRenderer>();
        var templatePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json");
        var imagePath = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");

        var template = templateLoader.Load(templatePath);
        var effectiveTemplate = effectiveTemplateBuilder.Build(template);
        var sourceImage = imageService.Open(imagePath);

        using var previewBitmap = renderer.Render(effectiveTemplate, sourceImage,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(previewBitmap.PixelSize.Width > sourceImage.PixelSize.Width);
        Assert.True(previewBitmap.PixelSize.Height > sourceImage.PixelSize.Height);
        Assert.NotEqual(default(PixelSize), previewBitmap.PixelSize);
    }

    [Fact]
    public async Task Render_creates_a_watermarked_preview_from_a_worker_thread()
    {
        using var serviceProvider = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();
        var templateLoader = serviceProvider.GetRequiredService<TemplateLoader>();
        var effectiveTemplateBuilder = serviceProvider.GetRequiredService<EffectiveTemplateBuilder>();
        var imageService = serviceProvider.GetRequiredService<ImageService>();
        var renderer = serviceProvider.GetRequiredService<NativePreviewBitmapRenderer>();
        var templatePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json");
        var imagePath = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var effectiveTemplate = effectiveTemplateBuilder.Build(templateLoader.Load(templatePath));
        var sourceImage = imageService.Open(imagePath);

        using var previewBitmap = await Task.Run(() => renderer.Render(effectiveTemplate, sourceImage));

        Assert.True(previewBitmap.PixelSize.Width > sourceImage.PixelSize.Width);
        Assert.True(previewBitmap.PixelSize.Height > sourceImage.PixelSize.Height);
    }

    [Fact]
    public void Render_creates_a_watermarked_preview_for_the_classic_camera_template()
    {
        using var serviceProvider = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();
        var templateLoader = serviceProvider.GetRequiredService<TemplateLoader>();
        var effectiveTemplateBuilder = serviceProvider.GetRequiredService<EffectiveTemplateBuilder>();
        var imageService = serviceProvider.GetRequiredService<ImageService>();
        var renderer = serviceProvider.GetRequiredService<NativePreviewBitmapRenderer>();
        var templatePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json");
        var imagePath = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var effectiveTemplate = effectiveTemplateBuilder.Build(templateLoader.Load(templatePath));
        var sourceImage = imageService.Open(imagePath);

        using var previewBitmap = renderer.Render(effectiveTemplate, sourceImage,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(previewBitmap.PixelSize.Width > sourceImage.PixelSize.Width);
        Assert.True(previewBitmap.PixelSize.Height > sourceImage.PixelSize.Height);
    }
}
