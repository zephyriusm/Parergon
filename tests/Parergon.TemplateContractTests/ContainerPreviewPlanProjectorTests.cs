using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerPreviewPlanProjectorTests
{
    [Fact]
    public void Offset_photo_keeps_its_source_ratio_after_display_rounding()
    {
        var none = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var layout = new NativeResolvedLayout(new RasterImageSize(6003, 4012), new PixelRect(1, 12, 6000, 4000),
            new NativeResolvedFrame(none, none, none, none), []);
        var scaled = ContainerPreviewPlanProjector.ProjectFullCanvas(new NativeCompositionPlan(layout, []), 1280,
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
        var scaled = ContainerPreviewPlanProjector.ProjectFullCanvas(new NativeCompositionPlan(layout, []), 1280,
            new RasterImageSize(6000, 4000));
        Assert.Equal(FrameSideType.None, scaled.Layout.Frame.Left.Type);
        Assert.Equal(FrameSideType.None, scaled.Layout.Frame.Right.Type);
        Assert.Equal(PixelRect.Empty, scaled.Layout.Frame.Left.Bounds);
        Assert.Null(scaled.Layout.Frame.Right.Color);
    }

    [Fact]
    public void ProjectViewport_upscales_narrow_infobar_to_physical_viewport_and_culls_outside_items()
    {
        // 模拟 1536x1024 样本图下，顶部有一条栏，底部有一个紧凑 Overlay（200x50 du）
        var output     = new ContainerOutputContext(new RasterImageSize(1536, 1024), new RasterImageSize(1536, 1024));
        var k          = output.PixelsPerDu; // 1.536
        var canvas     = new DuRect(0, 0, 1000, 766.6666667);
        var photo      = new DuRect(0, 100, 1000, 666.6666667);
        var compLayout = new ContainerCompositionLayout(canvas, photo, [], new RasterImageSize(1536, 1178));
        var none       = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var nativeLayout = new NativeResolvedLayout(
            compLayout.CanvasPixelSize,
            new PixelRect(0, (int)Math.Round(100 * k), 1536, 1024),
            new NativeResolvedFrame(none, none, none, none),
            [new NativeResolvedOverlay("container-paint", new PixelRect(0, 0, 1536, 1178), "container-paint")]);

        // 1) 在 1280 全图中仅有 0.45 px 宽的小 Logo（原 scaler 会直接丢弃）与一个视口外顶栏文本
        var smallLogoBounds = new ContentPixelRect(400 * k, 500 * k, 0.3 * k, 0.3 * k);
        var overlayText = new NativeTextInfoBarItem("ov-text",
            new ContentPixelRect(420 * k, 500 * k, 80 * k, 20 * k),
            new ContentPixelRect(380 * k, 480 * k, 200 * k, 50 * k),
            "SONY", "C:/font.ttf", new ArgbColor(255, 255, 255, 255), 16 * k);
        var smallLogo = new NativeLogoInfoBarItem("ov-logo",
            smallLogoBounds,
            new ContentPixelRect(380 * k, 480 * k, 200 * k, 50 * k),
            new NativeResolvedLogo("brand.sony.symbol", "C:/logo.svg", NativeLogoFormat.Svg,
                new NativeLogoIntrinsicSize(100, 100)));
        var topBarText = new NativeTextInfoBarItem("top-text",
            new ContentPixelRect(20 * k, 20 * k, 100 * k, 20 * k),
            new ContentPixelRect(0, 0, 1000 * k, 100 * k),
            "TOP", "C:/font.ttf", new ArgbColor(255, 0, 0, 0), 16 * k);
        var plan = new ContainerNativePlan(output, compLayout,
            new NativeCompositionPlan(nativeLayout,
                [new NativeInfoBarPlan("container-paint", null, [topBarText, smallLogo, overlayText])],
                new NativeBackgroundPlan(NativeBackgroundMode.Solid, 0)
                {
                    SolidColor = new ArgbColor(255, 255, 255, 255),
                },
                new NativePhotoPlan(10 * k, Shadow: new NativePhotoShadow(12 * k, 0.28))));

        var target =
            new PreviewRenderTarget.Viewport(new DuRect(380, 480, 200, 50), new RasterImageSize(1600, 900), 2.0);
        var projection = ContainerPreviewPlanProjector.ProjectViewport(plan, target);

        Assert.NotNull(projection.Composition.Viewport);
        Assert.Equal(1600, projection.OutputSize.Width);
        Assert.Equal(400, projection.OutputSize.Height);
        Assert.NotNull(projection.Composition.Photo?.Shadow);
        Assert.Equal(12 * 8.0, projection.Composition.Photo!.Shadow!.BlurRadiusPx, 6);
        Assert.Equal(0.28, projection.Composition.Photo!.Shadow!.Opacity, 6);

        var fullProjected = ContainerPreviewPlanProjector.ProjectFullCanvas(plan, 768, new RasterImageSize(1536, 1024));
        Assert.NotNull(fullProjected.Photo?.Shadow);
        Assert.Equal(12 * k * (768.0 / 1536.0), fullProjected.Photo!.Shadow!.BlurRadiusPx, 6);
        Assert.Equal(0.28, fullProjected.Photo!.Shadow!.Opacity, 6);

        var projectedItems = Assert.Single(projection.Composition.InfoBarPlacements).Items;
        // 顶栏文字在视口外被剔除；Overlay 的微小 Logo 在 8 px/du 密度下变为 2.4 px 并被保留
        Assert.DoesNotContain(projectedItems, i => i.Id == "top-text");
        Assert.Contains(projectedItems, i => i.Id == "ov-logo");
        var textItem = Assert.IsType<NativeTextInfoBarItem>(Assert.Single(projectedItems, i => i.Id == "ov-text"));
        Assert.Equal(16 * 8.0, textItem.FontSizePx, 6);
        Assert.Equal(40 * 8.0, textItem.Bounds.X, 6);
        Assert.Equal(20 * 8.0, textItem.Bounds.Y, 6);
    }

    [Fact]
    public void ProjectViewport_returns_null_RequiredPhotoSize_when_viewport_does_not_intersect_photo()
    {
        var output     = new ContainerOutputContext(new RasterImageSize(1536, 1024), new RasterImageSize(1536, 1024));
        var k          = output.PixelsPerDu;
        var canvas     = new DuRect(0, 0, 1000, 766.6666667);
        var photo      = new DuRect(0, 100, 1000, 666.6666667);
        var compLayout = new ContainerCompositionLayout(canvas, photo, [], new RasterImageSize(1536, 1178));
        var none       = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var nativeLayout = new NativeResolvedLayout(
            compLayout.CanvasPixelSize,
            new PixelRect(0, (int)Math.Round(100 * k), 1536, 1024),
            new NativeResolvedFrame(none, none, none, none),
            []);
        var plan = new ContainerNativePlan(output, compLayout,
            new NativeCompositionPlan(nativeLayout, [],
                new NativeBackgroundPlan(NativeBackgroundMode.Solid, 0)
                {
                    SolidColor = new ArgbColor(255, 255, 255, 255),
                },
                new NativePhotoPlan(0)));

        // 视口仅覆盖顶部信息栏区域（Y in [0, 80]），完全与 Y >= 100 的照片区域不相交
        var topBarOnly = new PreviewRenderTarget.Viewport(
            new DuRect(50, 10, 200, 60),
            new RasterImageSize(800, 240),
            1.0);
        var projection = ContainerPreviewPlanProjector.ProjectViewport(plan, topBarOnly);

        Assert.Null(projection.RequiredPhotoSize);
        Assert.True(projection.OutputSize.Width > 0 && projection.OutputSize.Height > 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => new RasterImageSize(0, 0));

        var contractSerializer = new Parergon.App.Services.Native.NativeRenderContractSerializer();
        using var renderer = new Parergon.App.Services.Native.ContainerNativeRenderer(
            contractSerializer,
            new Parergon.App.Services.Native.NativeImageExportWriter(contractSerializer),
            PreviewPerformanceDiagnostics.Disabled,
            new PreviewLevelSelector(new PreviewQualitySettings()));
        Assert.Equal(PreviewProxyLevel.LongEdge1024, renderer.SelectProxyLevel(plan, topBarOnly));
    }
}
