using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using SkiaSharp;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PhotoCropAndPaddingTests
{
    [Fact]
    public void PhotoCropGeometry_auto_swaps_portrait_and_supports_square_and_original_flip()
    {
        var landscape = new RasterImageSize(6000, 4000);
        var portrait  = new RasterImageSize(4000, 6000);
        var square    = new RasterImageSize(4000, 4000);

        Assert.Equal(16d / 9d, PhotoCropGeometry.ResolveEffectiveAspectRatio(landscape, CropAspectPreset.Ratio16x9, CropOrientationMode.Auto), 6);
        Assert.Equal(9d / 16d, PhotoCropGeometry.ResolveEffectiveAspectRatio(portrait, CropAspectPreset.Ratio16x9, CropOrientationMode.Auto), 6);
        Assert.Equal(16d / 9d, PhotoCropGeometry.ResolveEffectiveAspectRatio(square, CropAspectPreset.Ratio16x9, CropOrientationMode.Auto), 6);
        Assert.Equal(9d / 16d, PhotoCropGeometry.ResolveEffectiveAspectRatio(square, CropAspectPreset.Ratio16x9, CropOrientationMode.Portrait), 6);
        Assert.Equal(16d / 9d, PhotoCropGeometry.ResolveEffectiveAspectRatio(portrait, CropAspectPreset.Ratio16x9, CropOrientationMode.Landscape), 6);
        Assert.Equal(3d / 2d, PhotoCropGeometry.ResolveEffectiveAspectRatio(landscape, CropAspectPreset.Original, CropOrientationMode.Auto), 6);
        Assert.Equal(2d / 3d, PhotoCropGeometry.ResolveEffectiveAspectRatio(landscape, CropAspectPreset.Original, CropOrientationMode.Portrait), 6);

        var crop16x9 = PhotoCropGeometry.ComputeCenteredCrop(landscape, CropAspectPreset.Ratio16x9, CropOrientationMode.Auto);
        Assert.Equal(0d, crop16x9.X, 6);
        Assert.Equal(1d, crop16x9.Width, 6);
        Assert.Equal(0.75d * 1.125d, crop16x9.Height, 6); // (3/2) / (16/9) = 27/32 = 0.84375
        Assert.Equal((1d - crop16x9.Height) / 2d, crop16x9.Y, 6);

        var translated = PhotoCropGeometry.Translate(crop16x9, 0.5d, -1.0d);
        Assert.Equal(0d, translated.X, 6);
        Assert.Equal(0d, translated.Y, 6);

        var alignedBottom = PhotoCropGeometry.AlignAxis(crop16x9, CropAlignAxis.Bottom);
        Assert.Equal(1d - crop16x9.Height, alignedBottom.Y, 6);

        // 四角锁定比例缩放：绝不破比例、不越界。
        var resized = PhotoCropGeometry.ResizeCornerLocked(
            crop16x9, landscape, 16d / 9d, CropCornerHandle.BottomRight, 0.5d, 0.5d);
        var resizedPx = resized.ToPixelRect(landscape);
        Assert.InRange(Math.Abs((double)resizedPx.Width / resizedPx.Height - 16d / 9d), 0d, 0.01d);
        Assert.True(resized.X >= 0d && resized.Y >= 0d && resized.X + resized.Width <= 1d + 1e-6 && resized.Y + resized.Height <= 1d + 1e-6);
    }

    [Fact]
    public void ContainerOutputContext_validates_cropped_dimensions_and_quantizes_source_crop()
    {
        var source = new RasterImageSize(6000, 4000);
        var crop   = PhotoCropGeometry.ComputeCenteredCrop(source, CropAspectPreset.Ratio1x1, CropOrientationMode.Auto);
        var size   = crop.ToPixelRect(source).Size;
        Assert.Equal(new RasterImageSize(4000, 4000), size);

        var context = new ContainerOutputContext(source, size, 300d, crop, 1d);
        Assert.Equal(source, context.OrientedSourceSize);
        Assert.Equal(size, context.CroppedSourceSize);
        Assert.Equal(size, context.TargetPhotoSize);
        Assert.Equal(4d, context.PixelsPerDu, 6);
        Assert.Equal(new DuSize(1000d, 1000d), context.PhotoSizeDu);
        Assert.NotNull(context.SourceCrop);
        Assert.Equal(1d, context.TargetCanvasAspectRatio);

        // 旧 3 参数构造保持完全兼容。
        var legacy = new ContainerOutputContext(source, source, 300d);
        Assert.Null(legacy.SourceCrop);
        Assert.Null(legacy.TargetCanvasAspectRatio);
        Assert.Equal(source, legacy.CroppedSourceSize);

        // 目标尺寸与裁后比例不一致时抛出异常。
        Assert.Throws<ContainerLayoutException>(() =>
            new ContainerOutputContext(source, new RasterImageSize(4000, 2000), 300d, crop));
    }

    [Fact]
    public void OuterMatSymmetric_padding_respects_template_minimum_aspect_precedence_and_preserves_origins()
    {
        var engine   = new ContainerLayoutEngine();
        var resolver = new ContainerPlacementResolver(engine);
        var measurer = new FixedLeafMeasurer();

        // 1. 常规带底栏模板（无 minimumAspectRatio）：3:2 照片 + 底栏，开启补白回 3:2 -> 外装裱对称补白生效。
        var classicDoc = new ContainerLayoutDocument
        {
            Frame = new ContainerFrame
            {
                Top    = ContainerFrameEdge.Border(new LayoutLength(20)),
                Right  = ContainerFrameEdge.Border(new LayoutLength(20)),
                Left   = ContainerFrameEdge.Border(new LayoutLength(20)),
                Bottom = ContainerFrameEdge.InfoBar("bottom"),
            },
            InfoBars   = [new LayoutInfoBar("bar", new LayoutContainer("root") { Children = [new LayoutChildSlot(new LayoutLeaf("leaf"))] })],
            Placements = [new FrameContainerPlacement("bottom", "bar", LayoutAxisSize.Fixed(80))],
        };

        var padded = resolver.Resolve(classicDoc, new RasterImageSize(1500, 1000), measurer, targetCanvasAspectRatio: 1.5d);
        Assert.Equal(CanvasPaddingAppliedSource.OuterMatSymmetric, padded.PaddingSource);
        Assert.Null(padded.AppliedTemplateMinimumAspectRatio);
        Assert.Equal(0d, padded.Canvas.X, 9);
        Assert.Equal(0d, padded.Canvas.Y, 9);
        Assert.True(padded.OuterPadLeftPx > 0);
        Assert.Equal(0, padded.OuterPadTopPx);
        var paddedRatio = (double)padded.CanvasPixelSize.Width / padded.CanvasPixelSize.Height;
        Assert.InRange(Math.Abs(paddedRatio - 1.5d), 0d, 0.002d);

        // 验证底栏与内部节点整体随 OuterPadLeftPx 对称右移，宽度保持为照片宽 1000 du。
        var bottomBar = Assert.Single(padded.Placements);
        Assert.Equal(padded.Photo.X, bottomBar.Bounds.X, 6);
        Assert.Equal(padded.Photo.Width, bottomBar.Bounds.Width, 6);

        // 2. 带 minimumAspectRatio = 1.05 的模板（如 Impression Frame）：
        // 竖图触发模板补白 -> 成片补白自动让位；横图未触发模板补白 -> 外装裱对称补白生效。
        var impressionDoc = new ContainerLayoutDocument
        {
            Canvas = new ContainerCanvasPolicy { MinimumAspectRatio = 1.05d, WidthExpansionSide = CanvasSide.Left },
            Frame = new ContainerFrame
            {
                Top    = ContainerFrameEdge.Border(new LayoutLength(58)),
                Bottom = ContainerFrameEdge.Border(new LayoutLength(58)),
                Right  = ContainerFrameEdge.Border(new LayoutLength(70)),
                Left   = ContainerFrameEdge.InfoBar("left"),
            },
            InfoBars   = [new LayoutInfoBar("bar", new LayoutContainer("root") { Children = [new LayoutChildSlot(new LayoutLeaf("leaf"))] })],
            Placements = [new FrameContainerPlacement("left", "bar", LayoutAxisSize.Content(280, 1200)) { Span = LayoutFrameSpan.Canvas }],
        };

        var portraitLayout = resolver.Resolve(impressionDoc, new RasterImageSize(800, 1200), measurer, targetCanvasAspectRatio: 800d / 1200d);
        Assert.Equal(CanvasPaddingAppliedSource.TemplateMinimumAspect, portraitLayout.PaddingSource);
        Assert.Equal(1.05d, portraitLayout.AppliedTemplateMinimumAspectRatio);
        Assert.Equal(0, portraitLayout.OuterPadLeftPx);
        Assert.Equal(0, portraitLayout.OuterPadTopPx);

        var landscapeLayout = resolver.Resolve(impressionDoc, new RasterImageSize(1500, 1000), measurer, targetCanvasAspectRatio: 1.5d);
        Assert.Equal(CanvasPaddingAppliedSource.OuterMatSymmetric, landscapeLayout.PaddingSource);
        Assert.Null(landscapeLayout.AppliedTemplateMinimumAspectRatio);
        Assert.True(landscapeLayout.OuterPadTopPx > 0 || landscapeLayout.OuterPadLeftPx > 0);
        // Span == Canvas 的左侧栏高度应严格对齐 innerCanvas（不伸入上下外装裱补白区）。
        var leftBar = Assert.Single(landscapeLayout.Placements);
        Assert.Equal(landscapeLayout.Photo.Height + 116d, leftBar.Bounds.Height, 6);
    }

    [Fact]
    public async Task Builtin_templates_support_original_plus_follow_photo_crop_and_canvas_budget_limits()
    {
        using var services = CreateServices();
        var fileRenderer = services.GetRequiredService<TemplateFileRenderService>();
        var previews     = services.GetRequiredService<TemplatePreviewService>();
        var gallery      = services.GetRequiredService<GalleryTemplateRenderService>();
        var serializer   = services.GetRequiredService<NativeRenderContractSerializer>();
        var ct           = TestContext.Current.CancellationToken;

        var templatesDir = Path.Combine(AppContext.BaseDirectory, "templates");
        var templateFiles = Directory.GetFiles(templatesDir, "template.json", SearchOption.AllDirectories);
        Assert.NotEmpty(templateFiles);

        var tempDir = Path.Combine(Path.GetTempPath(), "parergon-batch2-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var photoPath = WriteSplitColorPng(Path.Combine(tempDir, "landscape.png"), 600, 400);

            TemplateSnapshot? overlaySnapshot = null;
            foreach (var file in templateFiles)
            {
                var snapshot = fileRenderer.LoadSnapshot(file);
                if (file.Contains("overlay", StringComparison.OrdinalIgnoreCase))
                {
                    overlaySnapshot = snapshot;
                }

                var input = new GalleryPhotoRenderInput(
                    "p1", photoPath, snapshot,
                    Crop: PhotoCropSpec.None with { CanvasPadMode = CanvasAspectPadMode.FollowPhotoCrop });
                var result = await gallery.ValidateAsync(input, ct);
                var canvas = result.Plan.Layout.CanvasPixelSize;
                Assert.Equal(0d, result.Plan.Layout.Canvas.X, 9);
                Assert.Equal(0d, result.Plan.Layout.Canvas.Y, 9);

                // 无裁剪请求不序列化 sourceCrop（JsonIgnoreCondition.WhenWritingNull）。
                var json = Encoding.UTF8.GetString(serializer.SerializeCompositionUtf8(result.Plan.Composition));
                Assert.DoesNotContain("sourceCrop", json, StringComparison.Ordinal);

                if (result.Plan.Layout.PaddingSource == CanvasPaddingAppliedSource.OuterMatSymmetric)
                {
                    var ratio = (double)canvas.Width / canvas.Height;
                    Assert.InRange(Math.Abs(ratio - 1.5d), 0d, 0.01d);
                }
            }

            Assert.NotNull(overlaySnapshot);

            // 128MP 预算与单边 32768px 守卫测试。
            var okSource = new LoadedImage(photoPath, ImageFileFormat.Png, new RasterImageSize(12000, 10000), null, new ImageMetadata());
            var okPlan   = previews.BuildPlan(overlaySnapshot!, okSource, new ContainerOutputContext(okSource.PixelSize, okSource.PixelSize), ct);
            Assert.Equal(120_000_000L, (long)okPlan.Layout.CanvasPixelSize.Width * okPlan.Layout.CanvasPixelSize.Height);

            var overBudgetSource = new LoadedImage(photoPath, ImageFileFormat.Png, new RasterImageSize(13000, 10000), null, new ImageMetadata());
            var budgetEx = Assert.Throws<ContainerLayoutException>(() =>
                previews.BuildPlan(overlaySnapshot!, overBudgetSource, new ContainerOutputContext(overBudgetSource.PixelSize, overBudgetSource.PixelSize), ct));
            Assert.Equal("outputContext.canvas.budget", budgetEx.Path);

            var overEdgeSource = new LoadedImage(photoPath, ImageFileFormat.Png, new RasterImageSize(33000, 1000), null, new ImageMetadata());
            var edgeEx = Assert.Throws<ContainerLayoutException>(() =>
                previews.BuildPlan(overlaySnapshot!, overEdgeSource, new ContainerOutputContext(overEdgeSource.PixelSize, overEdgeSource.PixelSize), ct));
            Assert.Equal("outputContext.canvas.budget", edgeEx.Path);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Preview_projector_and_SelectProxyLevel_account_for_crop_factor_accurately()
    {
        using var services = CreateServices();
        var renderer = services.GetRequiredService<ContainerNativeRenderer>();

        // 6000x4000 横图裁成 9:16 竖图（2250x4000）：cropW = 0.375, cropH = 1.0。
        var sourceSize = new RasterImageSize(6000, 4000);
        var crop       = new NormalizedCropRect(0.3125d, 0d, 0.375d, 1d);
        var croppedPx  = crop.ToPixelRect(sourceSize).Size;
        var output     = new ContainerOutputContext(sourceSize, croppedPx, null, crop);
        var layout = new ContainerCompositionLayout(
            new DuRect(0, 0, croppedPx.Width / output.PixelsPerDu, croppedPx.Height / output.PixelsPerDu),
            new DuRect(0, 0, croppedPx.Width / output.PixelsPerDu, croppedPx.Height / output.PixelsPerDu),
            [],
            croppedPx);
        var none = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var composition = new NativeCompositionPlan(
            new NativeResolvedLayout(croppedPx, new PixelRect(0, 0, croppedPx.Width, croppedPx.Height),
                new NativeResolvedFrame(none, none, none, none), []),
            [],
            NativeBackgroundPlan.Default,
            new NativePhotoPlan(0d, new NativeNormalizedCropRect(crop.X, crop.Y, crop.Width, crop.Height)));
        var plan = new ContainerNativePlan(output, layout, composition);

        // FullCanvas 投影必须按裁后 9:16（2250x4000）比例缩放，而不是按未裁剪 3:2 比例。
        var projected = ContainerPreviewPlanProjector.ProjectFullCanvas(plan, 1280, new RasterImageSize(2048, 1365));
        Assert.Equal(720, projected.Layout.ImageBounds.Width);
        Assert.Equal(1280, projected.Layout.ImageBounds.Height);
        Assert.NotNull(projected.Photo?.SourceCrop);

        // SelectProxyLevel 精确等效公式：
        // reqPhoto = (720, 1280), source*crop = (2250, 4000) -> max(720/2250, 1280/4000) = 0.32 -> effectiveLong = ceil(6000 * 0.32) = 1920 -> LongEdge2048。
        var level = renderer.SelectProxyLevel(plan, 1280);
        Assert.Equal(PreviewProxyLevel.LongEdge2048, level);

        // 深度 20% 裁剪（1200x800），请求 1280 显示 -> effectiveLong = 6000 -> 提升至 Original 保证清晰度。
        var deepCrop = new NormalizedCropRect(0.4d, 0.4d, 0.2d, 0.2d);
        var deepSize = deepCrop.ToPixelRect(sourceSize).Size;
        var deepOut  = new ContainerOutputContext(sourceSize, deepSize, null, deepCrop);
        var deepComp = new NativeCompositionPlan(
            new NativeResolvedLayout(deepSize, new PixelRect(0, 0, deepSize.Width, deepSize.Height),
                new NativeResolvedFrame(none, none, none, none), []),
            [],
            NativeBackgroundPlan.Default,
            new NativePhotoPlan(0d, new NativeNormalizedCropRect(deepCrop.X, deepCrop.Y, deepCrop.Width, deepCrop.Height)));
        var deepPlan = new ContainerNativePlan(deepOut,
            new ContainerCompositionLayout(new DuRect(0, 0, 1000, 666.67), new DuRect(0, 0, 1000, 666.67), [], deepSize),
            deepComp);
        Assert.Equal(PreviewProxyLevel.Original, renderer.SelectProxyLevel(deepPlan, 1280));
    }

    [Fact]
    public Task AutoContrast_samples_cropped_region_only_and_RenderRawPreview_reuses_proxy() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var services = CreateServices();
            var fileRenderer = services.GetRequiredService<TemplateFileRenderService>();
            var gallery      = services.GetRequiredService<GalleryTemplateRenderService>();
            var renderer     = services.GetRequiredService<ContainerNativeRenderer>();
            var images       = services.GetRequiredService<ImageService>();

            var tempDir = Path.Combine(Path.GetTempPath(), "parergon-crop-contrast-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // 左半纯黑、右半纯白。
                var photoPath   = WriteSplitColorPng(Path.Combine(tempDir, "split.png"), 600, 300);
                var overlayFile = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "templates"),
                    "template.json", SearchOption.AllDirectories)
                    .First(path => path.Contains("overlay", StringComparison.OrdinalIgnoreCase));
                var overlay = fileRenderer.LoadSnapshot(overlayFile);

                var leftCrop = new PhotoCropSpec(CropAspectPreset.Ratio1x1, CropOrientationMode.Auto,
                    new NormalizedCropRect(0d, 0d, 0.5d, 1d), CropReviewState.Manual, CanvasAspectPadMode.None);
                var rightCrop = new PhotoCropSpec(CropAspectPreset.Ratio1x1, CropOrientationMode.Auto,
                    new NormalizedCropRect(0.5d, 0d, 0.5d, 1d), CropReviewState.Manual, CanvasAspectPadMode.None);

                var metadata = new ImageMetadataOverride
                {
                    HasCamera = true, CameraMake = "NIKON", CameraModel = "Z 8",
                };
                var leftResult  = await gallery.ValidateAsync(new GalleryPhotoRenderInput("l", photoPath, overlay, MetadataOverride: metadata, Crop: leftCrop), TestContext.Current.CancellationToken);
                var rightResult = await gallery.ValidateAsync(new GalleryPhotoRenderInput("r", photoPath, overlay, MetadataOverride: metadata, Crop: rightCrop), TestContext.Current.CancellationToken);

                var leftTextColor  = leftResult.Plan.Composition.InfoBarPlacements.SelectMany(b => b.Items).OfType<NativeTextInfoBarItem>().First().Color;
                var rightTextColor = rightResult.Plan.Composition.InfoBarPlacements.SelectMany(b => b.Items).OfType<NativeTextInfoBarItem>().First().Color;
                // 左半纯黑 -> 自动浅色前景色；右半纯白 -> 自动深色前景色。
                Assert.Equal(PerceptualColor.DefaultLightForeground, leftTextColor);
                Assert.Equal(PerceptualColor.DefaultDarkForeground, rightTextColor);

                // RenderRawPreview 零重解码复用代理且正确缩至目标长边。
                var source = images.Open(photoPath);
                using var fullRaw = renderer.RenderRawPreview(source, maximumLongEdge: 0);
                Assert.Equal(600, fullRaw.PixelSize.Width);
                Assert.Equal(300, fullRaw.PixelSize.Height);
                var proxyCountAfterFull = renderer.ProxyCreationCount;

                using var scaledRaw = renderer.RenderRawPreview(source, maximumLongEdge: 200);
                Assert.Equal(200, scaledRaw.PixelSize.Width);
                Assert.Equal(100, scaledRaw.PixelSize.Height);
                Assert.Equal(proxyCountAfterFull, renderer.ProxyCreationCount);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        });

    private static ServiceProvider CreateServices()
    {
        var collection = new ServiceCollection();
        collection.AddWatermarkApplication();
        return collection.BuildServiceProvider();
    }

    private static string WriteSplitColorPng(string path, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Black);
            using var white = new SKPaint { Color = SKColors.White };
            canvas.DrawRect(new SKRect(width / 2f, 0, width, height), white);
        }

        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream  = File.Create(path);
        encoded.SaveTo(stream);
        return path;
    }

    private sealed class FixedLeafMeasurer : ILayoutLeafMeasurer
    {
        public LayoutLeafMeasurement Measure(LayoutLeaf leaf) => new(new DuSize(100d, 30d), true);
    }
}
