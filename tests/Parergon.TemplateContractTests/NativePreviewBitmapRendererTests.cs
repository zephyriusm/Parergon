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
        var imageService = serviceProvider.GetRequiredService<ImageService>();
        var renderer     = serviceProvider.GetRequiredService<ContainerNativeRenderer>();
        var templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "minimal", "template.json");
        var imagePath    = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");

        var sourceImage = imageService.Open(imagePath);

        var plan = serviceProvider.GetRequiredService<Parergon.App.Services.Rendering.TemplateFileRenderService>()
            .BuildPlan(templatePath, sourceImage, 300);
        using var previewBitmap =
            renderer.RenderPreview(plan, sourceImage, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(previewBitmap.PixelSize.Width >= sourceImage.PixelSize.Width);
        Assert.True(previewBitmap.PixelSize.Height > sourceImage.PixelSize.Height);
        Assert.Equal(new PixelSize(plan.Layout.CanvasPixelSize.Width, plan.Layout.CanvasPixelSize.Height),
            previewBitmap.PixelSize);
        Assert.NotEqual(default(PixelSize), previewBitmap.PixelSize);
    }

    [Fact]
    public async Task Render_creates_a_watermarked_preview_from_a_worker_thread()
    {
        using var serviceProvider = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();
        var imageService = serviceProvider.GetRequiredService<ImageService>();
        var renderer     = serviceProvider.GetRequiredService<ContainerNativeRenderer>();
        var templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "minimal", "template.json");
        var imagePath    = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var sourceImage  = imageService.Open(imagePath);

        var plan = serviceProvider.GetRequiredService<Parergon.App.Services.Rendering.TemplateFileRenderService>()
            .BuildPlan(templatePath, sourceImage, 300);
        using var previewBitmap = await Task.Run(() => renderer.RenderPreview(plan, sourceImage));

        Assert.True(previewBitmap.PixelSize.Width >= sourceImage.PixelSize.Width);
        Assert.True(previewBitmap.PixelSize.Height > sourceImage.PixelSize.Height);
        Assert.Equal(new PixelSize(plan.Layout.CanvasPixelSize.Width, plan.Layout.CanvasPixelSize.Height),
            previewBitmap.PixelSize);
    }

    [Fact]
    public void Render_creates_a_watermarked_preview_for_the_classic_camera_template()
    {
        using var serviceProvider = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();
        var imageService = serviceProvider.GetRequiredService<ImageService>();
        var renderer     = serviceProvider.GetRequiredService<ContainerNativeRenderer>();
        var templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json");
        var imagePath    = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var sourceImage  = imageService.Open(imagePath);

        var plan = serviceProvider.GetRequiredService<Parergon.App.Services.Rendering.TemplateFileRenderService>()
            .BuildPlan(templatePath, sourceImage, 300);
        using var previewBitmap =
            renderer.RenderPreview(plan, sourceImage, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(previewBitmap.PixelSize.Width >= sourceImage.PixelSize.Width);
        Assert.True(previewBitmap.PixelSize.Height > sourceImage.PixelSize.Height);
        Assert.Equal(new PixelSize(plan.Layout.CanvasPixelSize.Width, plan.Layout.CanvasPixelSize.Height),
            previewBitmap.PixelSize);
    }
}
