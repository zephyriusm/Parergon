using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Images;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using SkiaSharp;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoContentAlignmentTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void Raster_measurement_handles_white_matte_and_transparent_white_artwork(
        bool transparent, bool whiteArtwork, bool jpeg)
    {
        var fixture  = CreateRaster(20, 40, transparent, whiteArtwork, jpeg);
        var logo     = fixture.ResolveRequired("brand.fixture.symbol");
        var original = File.ReadAllBytes(logo.AbsolutePath);

        var status = Measure(logo, out var top, out var bottom);

        Assert.Equal(0, status);
        Assert.InRange(top, 0.18d, 0.21d);
        Assert.InRange(bottom, 0.39d, 0.42d);
        Assert.Equal(original, File.ReadAllBytes(logo.AbsolutePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_sources_retain_the_complete_canvas(bool transparent)
    {
        var logo = CreateRaster(0, 0, transparent).ResolveRequired("brand.fixture.symbol");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    [Fact]
    public void Colored_opaque_background_is_part_of_the_artwork()
    {
        var logo = CreateRaster(20, 40, background: SKColors.Gold).ResolveRequired("brand.fixture.symbol");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    [Fact]
    public void Svg_measurement_keeps_white_artwork_on_a_transparent_background()
    {
        var directory = Directory.CreateTempSubdirectory("ParergonLogoSvg-").FullName;
        File.WriteAllText(Path.Combine(directory, "图形.svg"),
            """<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100"><rect x="20" y="20" width="60" height="20" fill="white"/></svg>""");
        var logo = CreateRegistry(directory, LogoFormat.Svg).ResolveRequired("brand.fixture.symbol");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.InRange(top, 0.198d, 0.201d);
        Assert.InRange(bottom, 0.399d, 0.402d);
    }

    [Fact]
    public void Content_cache_ignores_tint_and_refreshes_when_the_source_changes()
    {
        var logo   = CreateRaster(20, 40).ResolveRequired("brand.fixture.symbol");
        var reader = new LogoContentBoundsReader();
        var first  = reader.Read(logo);
        Assert.Equal(new LogoVerticalContentBounds(0.2d, 0.4d), first);
        Assert.Equal(first,
            reader.Read(logo with { TintColor = new ArgbColor(255, 255, 255, 255), }));

        var previousWrite = File.GetLastWriteTimeUtc(logo.AbsolutePath);
        WriteRaster(logo.AbsolutePath, 60, 80, false, false, false, SKColors.White);
        File.SetLastWriteTimeUtc(logo.AbsolutePath, previousWrite.AddSeconds(2));

        Assert.Equal(new LogoVerticalContentBounds(0.6d, 0.8d), reader.Read(logo));
    }

    [Fact]
    public void Unreadable_or_mismatched_sources_fall_back_to_canvas_center()
    {
        var logo   = CreateRaster(20, 40).ResolveRequired("brand.fixture.symbol");
        var reader = new LogoContentBoundsReader();

        Assert.Equal(LogoVerticalContentBounds.Full,
            reader.Read(logo with { IntrinsicSize = new LogoIntrinsicSize(50, 100) }));
        Assert.Equal(LogoVerticalContentBounds.Full,
            reader.Read(logo with
            {
                AbsolutePath = Path.Combine(Path.GetDirectoryName(logo.AbsolutePath)!, "missing.png")
            }));
    }

    [Theory]
    [InlineData(-1, 100d, 100d)]
    [InlineData(3, 100d, 100d)]
    [InlineData(0, 0d, 100d)]
    [InlineData(0, 100d, double.NaN)]
    public void Native_measurement_rejects_invalid_arguments(int format, double width, double height)
    {
        var status = NativeLogoMeasurementInterop.MeasureContentBounds("unused", (LogoFormat)format,
            width, height, out var top, out var bottom);

        Assert.Equal(1, status);
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task Off_center_raster_logo_aligns_artwork_center_in_full_and_preview_renders_without_overflow(
        bool transparent, bool jpeg)
    {
        return AvaloniaTestRuntime.RunAsync(() =>
        {
            var registry = CreateRaster(20, 40, transparent: transparent, whiteArtwork: false, jpeg: jpeg);
            var builder = new ContainerNativePlanBuilder(
                new ContainerPlacementResolver(new ContainerLayoutEngine()),
                new FontRegistry(),
                registry,
                new NativeTextMeasurementService(),
                new LogoContentBoundsReader());
            var document = CreateSingleLogoDocument("brand.fixture.symbol", slotHeightDu: 100d);
            var source   = CreateTestPhoto(1000, 600);
            var plan     = builder.Build(document, new ContainerOutputContext(source.PixelSize, source.PixelSize));

            var logoBox  = FindLayoutBox(Assert.Single(plan.Layout.Placements).Root, "logo");
            var logoItem = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeLogoInfoBarItem>());
            var k = plan.OutputContext.PixelsPerDu;
            var slotTopPx    = Math.Ceiling(logoBox.Bounds.Y * k);
            var slotBottomPx = Math.Floor(logoBox.Bounds.Bottom * k);
            var slotCenterPx = (logoBox.Bounds.Y + logoBox.Bounds.Height / 2d) * k;

            // 验证物理边界与 C++ 中心锚定取整结果均严格位于槽位安全区间内。
            AssertLogoWithinPhysicalBounds(logoItem.Bounds, slotTopPx, slotBottomPx);

            var serializer = new NativeRenderContractSerializer();
            using var renderer = new ContainerNativeRenderer(serializer, new NativeImageExportWriter(serializer));

            // 1. 全画布渲染路径
            using (var fullPreview = renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken))
            {
                AssertRenderedArtworkAligned(fullPreview, slotTopPx, slotBottomPx, slotCenterPx,
                    checkWhiteMatte: !transparent);
            }

            // 2. 经 ContainerPreviewPlanProjector 缩放后的预览路径
            const int previewLongEdge = 600;
            var projected = ContainerPreviewPlanProjector.ProjectFullCanvas(plan, previewLongEdge, source.PixelSize);
            var scale     = (double)projected.Layout.CanvasSize.Width / plan.Layout.CanvasPixelSize.Width;
            var projTopPx    = Math.Floor(slotTopPx * scale);
            var projBottomPx = Math.Ceiling(slotBottomPx * scale);
            var projCenterPx = slotCenterPx * scale;
            using (var scaledPreview = renderer.RenderPreview(plan, source, previewLongEdge,
                       TestContext.Current.CancellationToken))
            {
                Assert.Equal(projected.Layout.CanvasSize.Width, scaledPreview.PixelSize.Width);
                Assert.Equal(projected.Layout.CanvasSize.Height, scaledPreview.PixelSize.Height);
                AssertRenderedArtworkAligned(scaledPreview, projTopPx, projBottomPx, projCenterPx,
                    checkWhiteMatte: !transparent);
            }
        });
    }

    [Fact]
    public Task Extreme_margin_raster_logo_shrinks_safely_within_slot_bounds()
    {
        return AvaloniaTestRuntime.RunAsync(() =>
        {
            // 图案位于 y ∈ [0.02, 0.12]（极度偏上，center ≈ 0.07）。
            var registry = CreateRaster(2, 12, transparent: false, whiteArtwork: false, jpeg: false);
            var builder = new ContainerNativePlanBuilder(
                new ContainerPlacementResolver(new ContainerLayoutEngine()),
                new FontRegistry(),
                registry,
                new NativeTextMeasurementService(),
                new LogoContentBoundsReader());
            var document = CreateSingleLogoDocument("brand.fixture.symbol", slotHeightDu: 100d);
            var source   = CreateTestPhoto(1000, 600);
            var plan     = builder.Build(document, new ContainerOutputContext(source.PixelSize, source.PixelSize));

            var logoBox  = FindLayoutBox(Assert.Single(plan.Layout.Placements).Root, "logo");
            var logoItem = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeLogoInfoBarItem>());
            var k            = plan.OutputContext.PixelsPerDu;
            var slotTopPx    = Math.Ceiling(logoBox.Bounds.Y * k);
            var slotBottomPx = Math.Floor(logoBox.Bounds.Bottom * k);
            var slotCenterPx = (logoBox.Bounds.Y + logoBox.Bounds.Height / 2d) * k;

            Assert.True(logoItem.Bounds.Height < logoBox.Bounds.Height * k);
            AssertLogoWithinPhysicalBounds(logoItem.Bounds, slotTopPx, slotBottomPx);

            var serializer = new NativeRenderContractSerializer();
            using var renderer = new ContainerNativeRenderer(serializer, new NativeImageExportWriter(serializer));
            using var preview = renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
            AssertRenderedArtworkAligned(preview, slotTopPx, slotBottomPx, slotCenterPx, checkWhiteMatte: true);
        });
    }

    [Fact]
    public void Asymmetric_clip_and_narrow_box_guards_stay_within_safe_bounds()
    {
        // 1. 单侧部分裁切：box.Clip 非对称截断 box.Bounds 上半部分。
        var boxBounds = new DuRect(100d, 100d, 100d, 100d);
        var upperClip = new DuRect(100d, 130d, 100d, 70d); // 有效区域 [130, 200]，boxCenterY = 150
        var bounds    = new LogoVerticalContentBounds(0.2d, 0.4d); // center = 0.3
        const double k = 2.0;

        var aligned = ContainerNativePlanBuilder.ResolveGraphicImageRect(boxBounds, upperClip, 1.0, k, bounds);
        Assert.NotNull(aligned);
        var availTopPx    = Math.Ceiling(130d * k);
        var availBottomPx = Math.Floor(200d * k);
        var physical = new ContentPixelRect(
            aligned.Value.X * k, aligned.Value.Y * k, aligned.Value.Width * k, aligned.Value.Height * k);
        AssertLogoWithinPhysicalBounds(physical, availTopPx, availBottomPx);
        // 有效图案中心对齐 boxCenterY = 150 -> 300px
        Assert.InRange(Math.Abs((aligned.Value.Y + aligned.Value.Height * bounds.Center) * k - 150d * k), 0d, 1d);

        // 2. 极小像素窄盒早退保护：availBottomPx - availTopPx < 1 时退回原有几何居中路径。
        var tinyBox   = new DuRect(10d, 10.2d, 50d, 0.6d);
        var tinyClip  = tinyBox;
        var fallback  = ContainerNativePlanBuilder.ResolveGraphicImageRect(tinyBox, tinyClip, 1.0, 1.0, bounds);
        var expectedW = Math.Min(tinyBox.Width, tinyBox.Height);
        var expected  = new DuRect(
            tinyBox.X + (tinyBox.Width - expectedW) / 2d,
            tinyBox.Y + (tinyBox.Height - expectedW) / 2d,
            expectedW,
            expectedW);
        Assert.Equal(expected, fallback);

        // 3. 极端偏心 + 窄宽高比导致缩容后物理宽度 < 1 px 时安全跳过（返回 null）。
        var extremeBounds = new LogoVerticalContentBounds(0.01d, 0.03d); // center = 0.02
        var skipped = ContainerNativePlanBuilder.ResolveGraphicImageRect(
            new DuRect(0d, 0d, 1d, 1d), new DuRect(0d, 0d, 1d, 1d), ratio: 0.5d, pixelsPerDu: 1.0d, extremeBounds);
        Assert.Null(skipped);
    }

    [Fact]
    public void Svg_logo_takes_fast_path_and_preserves_exact_geometric_coordinates()
    {
        var directory = Directory.CreateTempSubdirectory("ParergonLogoSvgFastPath-").FullName;
        // 故意构造偏心 SVG（图案位于 y ∈ [0.2, 0.4]），确认 SVG 走快路径不做像素重心偏移。
        File.WriteAllText(Path.Combine(directory, "图形.svg"),
            """<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100"><rect x="20" y="20" width="60" height="20" fill="#8B0000"/></svg>""");
        var registry = CreateRegistry(directory, LogoFormat.Svg);
        var builder = new ContainerNativePlanBuilder(
            new ContainerPlacementResolver(new ContainerLayoutEngine()),
            new FontRegistry(),
            registry,
            new NativeTextMeasurementService(),
            new LogoContentBoundsReader());
        var document = CreateSingleLogoDocument("brand.fixture.symbol", slotHeightDu: 100d);
        var source   = CreateTestPhoto(1000, 600);
        var plan     = builder.Build(document, new ContainerOutputContext(source.PixelSize, source.PixelSize));

        var logoBox  = FindLayoutBox(Assert.Single(plan.Layout.Placements).Root, "logo");
        var logoItem = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeLogoInfoBarItem>());
        var k = plan.OutputContext.PixelsPerDu;

        // 1:1 SVG 在 100×100 DU 槽位中应精确保持几何居中坐标，无任何偏移或缩容。
        Assert.Equal(logoBox.Bounds.X * k, logoItem.Bounds.X, 6);
        Assert.Equal(logoBox.Bounds.Y * k, logoItem.Bounds.Y, 6);
        Assert.Equal(logoBox.Bounds.Width * k, logoItem.Bounds.Width, 6);
        Assert.Equal(logoBox.Bounds.Height * k, logoItem.Bounds.Height, 6);
    }

    private static ContainerPaintDocument CreateSingleLogoDocument(string assetId, double slotHeightDu)
    {
        var root = new LayoutContainer("root")
        {
            Direction      = LayoutStackDirection.Vertical,
            MainAlignment  = LayoutAlignment.Center,
            CrossAlignment = LayoutAlignment.Center,
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("logo"))
                {
                    Width  = LayoutAxisSize.Fixed(slotHeightDu),
                    Height = LayoutAxisSize.Fixed(slotHeightDu),
                }
            ],
        };
        return new ContainerPaintDocument
        {
            Layout = new ContainerLayoutDocument
            {
                InfoBars = [new("bar", root)],
                Placements =
                [
                    new FrameContainerPlacement("bottom", "bar", LayoutAxisSize.Fixed(slotHeightDu + 40d))
                ],
                Frame = new ContainerFrame { Bottom = ContainerFrameEdge.InfoBar("bottom") },
            },
            CanvasColor = new ArgbColor(255, 200, 200, 200),
            Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["logo"] = new ContainerGraphicPaint(assetId, new DuSize(slotHeightDu, slotHeightDu))
                {
                    PreserveColor = true,
                },
            },
            Decorations = new Dictionary<string, ContainerDecoration>(StringComparer.Ordinal)
            {
                ["root"] = new(new ArgbColor(255, 200, 200, 200)),
            },
        };
    }

    private static LoadedImage CreateTestPhoto(int width, int height)
    {
        var directory = Directory.CreateTempSubdirectory("ParergonLogoAlignPhoto-").FullName;
        var path      = Path.Combine(directory, "photo.png");
        using (var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque))
        {
            bitmap.Erase(new SKColor(40, 80, 120));
            using var data   = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(path);
            data.SaveTo(stream);
        }

        return new ImageService(new NormalOrientationMetadataSource()).Open(path);
    }

    private sealed class NormalOrientationMetadataSource : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => new() { Orientation = 1 };
    }

    private static LayoutBox FindLayoutBox(LayoutBox box, string nodeId)
    {
        if (string.Equals(box.NodeId, nodeId, StringComparison.Ordinal))
        {
            return box;
        }

        foreach (var child in box.Children)
        {
            if (FindLayoutBoxOrNull(child, nodeId) is { } found)
            {
                return found;
            }
        }

        throw new InvalidOperationException($"Layout box '{nodeId}' not found.");

        static LayoutBox? FindLayoutBoxOrNull(LayoutBox current, string id)
        {
            if (string.Equals(current.NodeId, id, StringComparison.Ordinal))
            {
                return current;
            }

            foreach (var child in current.Children)
            {
                if (FindLayoutBoxOrNull(child, id) is { } match)
                {
                    return match;
                }
            }

            return null;
        }
    }

    private static void AssertLogoWithinPhysicalBounds(ContentPixelRect bounds, double availTopPx, double availBottomPx)
    {
        Assert.True(bounds.Y >= availTopPx - 1e-6,
            $"Logical top {bounds.Y} is above safe top {availTopPx}.");
        Assert.True(bounds.Y + bounds.Height <= availBottomPx + 1e-6,
            $"Logical bottom {bounds.Y + bounds.Height} exceeds safe bottom {availBottomPx}.");

        var hPx = Math.Round(bounds.Height, MidpointRounding.AwayFromZero);
        var yPx = Math.Round(bounds.Y + (bounds.Height - hPx) * 0.5d, MidpointRounding.AwayFromZero);
        Assert.True(yPx >= availTopPx, $"Raster top {yPx} is above safe top {availTopPx}.");
        Assert.True(yPx + hPx <= availBottomPx,
            $"Raster bottom {yPx + hPx} exceeds safe bottom {availBottomPx}.");
    }

    private static void AssertRenderedArtworkAligned(WriteableBitmap bitmap, double slotTopPx, double slotBottomPx,
        double slotCenterPx, bool checkWhiteMatte)
    {
        var width  = bitmap.PixelSize.Width;
        var height = bitmap.PixelSize.Height;
        var pixels = new byte[width * height * 4];
        using (var locked = bitmap.Lock())
        {
            Marshal.Copy(locked.Address, pixels, 0, pixels.Length);
        }

        var artworkTop    = height;
        var artworkBottom = -1;
        var matteTop      = height;
        var matteBottom   = -1;

        // 扫描底部信息栏区域（BGRA 像素布局）
        var scanStartY = Math.Max(0, (int)Math.Floor(slotTopPx) - 20);
        var scanEndY   = Math.Min(height, (int)Math.Ceiling(slotBottomPx) + 20);
        for (var y = scanStartY; y < scanEndY; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 4;
                var b      = pixels[offset];
                var g      = pixels[offset + 1];
                var r      = pixels[offset + 2];

                // 深红图案像素（R 明显高于 G/B）
                if (r >= 90 && r - g >= 60 && r - b >= 60)
                {
                    artworkTop    = Math.Min(artworkTop, y);
                    artworkBottom = Math.Max(artworkBottom, y);
                }

                // 不透明白底像素（明显亮于 (200,200,200) 信息栏底色）
                if (checkWhiteMatte && r >= 235 && g >= 235 && b >= 235)
                {
                    matteTop    = Math.Min(matteTop, y);
                    matteBottom = Math.Max(matteBottom, y);
                }
            }
        }

        Assert.True(artworkBottom >= artworkTop, "Expected rendered dark-red logo artwork pixels.");
        var artworkCenterPx = (artworkTop + artworkBottom + 1) / 2d;
        Assert.InRange(Math.Abs(artworkCenterPx - slotCenterPx), 0d, 1.0d);
        Assert.True(artworkTop >= Math.Floor(slotTopPx),
            $"Artwork top {artworkTop} overflowed slot top {slotTopPx}.");
        Assert.True(artworkBottom + 1 <= Math.Ceiling(slotBottomPx),
            $"Artwork bottom {artworkBottom + 1} overflowed slot bottom {slotBottomPx}.");

        if (checkWhiteMatte)
        {
            Assert.True(matteBottom >= matteTop, "Expected opaque white matte pixels.");
            Assert.True(matteTop >= Math.Floor(slotTopPx),
                $"White matte top {matteTop} overflowed slot top {slotTopPx}.");
            Assert.True(matteBottom + 1 <= Math.Ceiling(slotBottomPx),
                $"White matte bottom {matteBottom + 1} overflowed slot bottom {slotBottomPx}.");
        }
    }

    private static int Measure(ResolvedLogo logo, out double top, out double bottom) =>
        NativeLogoMeasurementInterop.MeasureContentBounds(logo.AbsolutePath, logo.Format,
            (double)logo.IntrinsicSize.WidthPx, (double)logo.IntrinsicSize.HeightPx, out top, out bottom);

    private static LogoRegistry CreateRaster(int top, int bottom, bool transparent = false,
        bool whiteArtwork = false, bool jpeg = false, SKColor? background = null)
    {
        var directory = Directory.CreateTempSubdirectory("ParergonLogoContent-").FullName;
        var path      = Path.Combine(directory, jpeg ? "图形.jpg" : "图形.png");
        WriteRaster(path, top, bottom, transparent, whiteArtwork, jpeg,
            background ?? (transparent ? SKColors.Transparent : new SKColor(250, 250, 250)));
        return CreateRegistry(directory, jpeg ? LogoFormat.Jpeg : LogoFormat.Png);
    }

    private static void WriteRaster(string path, int top, int bottom, bool transparent,
        bool whiteArtwork, bool jpeg, SKColor background)
    {
        using var bitmap = new SKBitmap(100, 100, SKColorType.Rgba8888,
            transparent ? SKAlphaType.Unpremul : SKAlphaType.Opaque);
        bitmap.Erase(background);
        for (var y = top; y < bottom; y++)
        {
            for (var x = 20; x < 80; x++)
            {
                bitmap.SetPixel(x, y, whiteArtwork ? SKColors.White : SKColors.DarkRed);
            }
        }

        if (transparent)
        {
            // Hidden RGB and almost-transparent specks must not move the reference.
            bitmap.SetPixel(0, 99, new SKColor(0, 255, 0, 1));
        }

        using var data   = bitmap.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static LogoRegistry CreateRegistry(string directory, LogoFormat format, bool includeSecond = false)
    {
        var file = format == LogoFormat.Svg ? "图形.svg" : format == LogoFormat.Jpeg ? "图形.jpg" : "图形.png";
        object brand = includeSecond
            ? new { name = "Fixture", symbol = new { color = file }, wordmark = new { color = "second.png" } }
            : new { name = "Fixture", symbol = new { color = file } };

        File.WriteAllText(Path.Combine(directory, "logos.json"),
            JsonSerializer.Serialize(new
            {
                version = 4, brands = new[] { brand },
            }));
        return new LogoRegistry(new LogoRegistryOptions(directory));
    }
}
