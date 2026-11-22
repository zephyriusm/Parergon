using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerPreviewCompositionScalerTests
{
    [Fact]
    public void Offset_photo_keeps_its_source_ratio_after_display_rounding()
    {
        var none = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var layout = new NativeResolvedLayout(new RasterImageSize(6003, 4012), new PixelRect(1, 12, 6000, 4000),
            new NativeResolvedFrame(none, none, none, none), []);
        var scaled = ContainerPreviewCompositionScaler.Scale(new NativeCompositionPlan(layout, []), 1280,
            new RasterImageSize(6000, 4000));
        var photo = scaled.Layout.ImageBounds;
        Assert.InRange(Math.Abs(photo.Height - photo.Width / 1.5), 0, 0.5);
        Assert.InRange(photo.X + photo.Width, 1, scaled.Layout.CanvasSize.Width);
        Assert.InRange(photo.Y + photo.Height, 1, scaled.Layout.CanvasSize.Height);
    }

    [Fact]
    public void Borders_smaller_than_one_display_pixel_collapse_without_creating_invalid_native_sides()
    {
        var none  = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var color = new ArgbColor(255, 255, 255, 255);
        var left  = new NativeResolvedFrameSide(FrameSideType.Border, new PixelRect(0, 0, 1, 4000), color, null);
        var right = new NativeResolvedFrameSide(FrameSideType.Border, new PixelRect(6001, 0, 1, 4000), color, null);
        var layout = new NativeResolvedLayout(new RasterImageSize(6002, 4000), new PixelRect(1, 0, 6000, 4000),
            new NativeResolvedFrame(none, right, none, left), []);
        var scaled = ContainerPreviewCompositionScaler.Scale(new NativeCompositionPlan(layout, []), 1280,
            new RasterImageSize(6000, 4000));
        Assert.Equal(FrameSideType.None, scaled.Layout.Frame.Left.Type);
        Assert.Equal(FrameSideType.None, scaled.Layout.Frame.Right.Type);
        Assert.Equal(PixelRect.Empty, scaled.Layout.Frame.Left.Bounds);
        Assert.Null(scaled.Layout.Frame.Right.Color);
    }
}
