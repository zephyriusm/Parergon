using Watermark.App.Models.Images;
using Watermark.App.Services.Native;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class NativeThumbnailBitmapRendererTests
{
    static NativeThumbnailBitmapRendererTests()
    {
        AvaloniaTestRuntime.EnsureInitialized();
    }

    [Theory]
    [InlineData("DSC_0411-3.jpg", ImageFileFormat.Jpeg, 1)]
    [InlineData("_DSC9219.png", ImageFileFormat.Png, 6)]
    public void Render_returns_a_bounded_bgra_thumbnail_for_supported_sources(
        string fileName,
        ImageFileFormat format,
        int orientation)
    {
        var renderer = new NativeThumbnailBitmapRenderer();
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "photos", fileName);

        using var bitmap = renderer.Render(sourcePath, format, orientation, 128);

        Assert.True(bitmap.PixelSize.Width > 0);
        Assert.True(bitmap.PixelSize.Height > 0);
        Assert.True(Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height) <= 128);
    }
}
