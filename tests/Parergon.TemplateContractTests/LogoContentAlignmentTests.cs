using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using SkiaSharp;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoContentAlignmentTests {
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void Raster_measurement_handles_white_matte_and_transparent_white_artwork(
        bool transparent, bool whiteArtwork, bool jpeg) {
        var fixture = CreateRaster(20, 40, transparent, whiteArtwork, jpeg);
        var logo = fixture.ResolveRequired("fixture.logo");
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
    public void Empty_sources_retain_the_complete_canvas(bool transparent) {
        var logo = CreateRaster(0, 0, transparent).ResolveRequired("fixture.logo");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    [Fact]
    public void Colored_opaque_background_is_part_of_the_artwork() {
        var logo = CreateRaster(20, 40, background: SKColors.Gold).ResolveRequired("fixture.logo");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    [Fact]
    public void Svg_measurement_keeps_white_artwork_on_a_transparent_background() {
        var directory = Directory.CreateTempSubdirectory("ParergonLogoSvg-").FullName;
        File.WriteAllText(Path.Combine(directory, "图形.svg"),
            """<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100"><rect x="20" y="20" width="60" height="20" fill="white"/></svg>""");
        var logo = CreateRegistry(directory, LogoFormat.Svg).ResolveRequired("fixture.logo");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.InRange(top, 0.198d, 0.201d);
        Assert.InRange(bottom, 0.399d, 0.402d);
    }

    [Fact]
    public void Content_cache_ignores_tint_and_refreshes_when_the_source_changes() {
        var logo = CreateRaster(20, 40).ResolveRequired("fixture.logo");
        var reader = new LogoContentBoundsReader();
        var first = reader.Read(logo);
        Assert.Equal(new LogoVerticalContentBounds(0.2d, 0.4d), first);
        Assert.Equal(first, reader.Read(logo with {
            TintColor = new ArgbColor(255, 255, 255, 255), AutoForeground = true,
        }));

        var previousWrite = File.GetLastWriteTimeUtc(logo.AbsolutePath);
        WriteRaster(logo.AbsolutePath, 60, 80, false, false, false, SKColors.White);
        File.SetLastWriteTimeUtc(logo.AbsolutePath, previousWrite.AddSeconds(2));

        Assert.Equal(new LogoVerticalContentBounds(0.6d, 0.8d), reader.Read(logo));
    }

    [Fact]
    public void Unreadable_or_mismatched_sources_fall_back_to_canvas_center() {
        var logo = CreateRaster(20, 40).ResolveRequired("fixture.logo");
        var reader = new LogoContentBoundsReader();

        Assert.Equal(LogoVerticalContentBounds.Full,
            reader.Read(logo with { IntrinsicSize = new LogoIntrinsicSize(50, 100) }));
        Assert.Equal(LogoVerticalContentBounds.Full,
            reader.Read(logo with { AbsolutePath = Path.Combine(Path.GetDirectoryName(logo.AbsolutePath)!, "missing.png") }));
    }

    [Theory]
    [InlineData(-1, 100d, 100d)]
    [InlineData(3, 100d, 100d)]
    [InlineData(0, 0d, 100d)]
    [InlineData(0, 100d, double.NaN)]
    public void Native_measurement_rejects_invalid_arguments(int format, double width, double height) {
        var status = NativeLogoMeasurementInterop.MeasureContentBounds("unused", (LogoFormat)format,
            width, height, out var top, out var bottom);

        Assert.Equal(1, status);
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    [Fact]
    public void Visible_center_alignment_preserves_size_when_the_row_has_room() {
        var registry = CreateRaster(20, 40);
        var plan = BuildPlan(registry, [Logo(height: 20), Icon(height: 60)], 80);
        var logo = GetLogo(plan);

        Assert.Equal(20d, logo.Bounds.Height);
        Assert.Equal(Center(logo.ClipBounds), logo.Bounds.Y + 0.3d * logo.Bounds.Height, 8);
        AssertContained(logo);
        var icon = Assert.IsType<ResolvedLogoInfoBarItem>(plan.Items.Single(item => item.Id == "anchor"));
        Assert.Equal(60d, icon.Bounds.Height);
        Assert.Equal(Center(icon.ClipBounds), Center(icon.Bounds), 8);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(20, 40)]
    [InlineData(60, 80)]
    [InlineData(98, 100)]
    public void Asymmetric_padding_shrinks_the_complete_canvas_and_keeps_artwork_centered(int top, int bottom) {
        var logo = GetLogo(BuildPlan(CreateRaster(top, bottom), [Logo()], 100));
        var center = (top + bottom) / 200d;

        Assert.Equal(100d / (2d * Math.Max(center, 1d - center)), logo.Bounds.Height, 8);
        Assert.InRange(Math.Abs(Center(logo.ClipBounds) - (logo.Bounds.Y + center * logo.Bounds.Height)), 0d, 0.5d);
        AssertContained(logo);
    }

    [Fact]
    public void Different_logos_share_the_visible_center_and_spacing_uses_the_fitted_width() {
        var registry = CreateRaster(20, 40);
        var directory = Path.GetDirectoryName(registry.ResolveRequired("fixture.logo").AbsolutePath)!;
        WriteRaster(Path.Combine(directory, "second.png"), 60, 80, true, true, false, SKColors.Transparent);
        registry = CreateRegistry(directory, LogoFormat.Png, includeSecond: true);
        var plan = BuildPlan(registry, [Logo(), Logo("second", "fixture.second")], 100);
        var first = GetLogo(plan);
        var second = Assert.IsType<ResolvedLogoInfoBarItem>(plan.Items.Single(item => item.Id == "second"));

        Assert.Equal(first.Bounds.Y + 0.3d * first.Bounds.Height,
            second.Bounds.Y + 0.7d * second.Bounds.Height, 8);
        Assert.Equal(second.Bounds.X + second.Bounds.Width + 5d, first.Bounds.X, 8);
        AssertContained(first);
        AssertContained(second);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(17)]
    [InlineData(35)]
    public void Multirow_logos_fit_the_intersection_with_a_small_information_bar(int barHeight) {
        var plan = BuildPlan(CreateRaster(20, 40), [
            Logo(rowSpan: 2), Icon(height: 30), Icon("row-two", row: 1, height: 20),
        ], barHeight);
        var logo = GetLogo(plan);

        Assert.Equal(barHeight, logo.ClipBounds.Height);
        Assert.InRange(logo.Bounds.Height, 0d, barHeight);
        Assert.InRange(Math.Abs(Center(logo.ClipBounds) - (logo.Bounds.Y + 0.3d * logo.Bounds.Height)), 0d, 0.5d);
        AssertContained(logo);
    }

    [Fact]
    public void Label_value_rows_reserve_complete_envelopes_for_padded_logos() {
        var registry = CreateRaster(20, 40);
        var builder = CreateBuilder(registry);
        var effective = CreateTemplate([
            Logo(), Logo("second", row: 1),
        ], new InfoBarLayout { Type = InfoBarLayoutKind.LabelValue });
        var measurement = builder.MeasureLabelValueContent(effective.MetadataDefaults, new ImageMetadata(),
            Assert.Single(effective.InfoBars), new VisualScale(1000));
        var plan = measurement.Arrange("test", new PixelRect(0, 0,
            (int)Math.Ceiling(measurement.MinimumWidthPx), (int)Math.Ceiling(measurement.MinimumHeightPx)));
        var first = GetLogo(plan);
        var second = Assert.IsType<ResolvedLogoInfoBarItem>(plan.Items.Single(item => item.Id == "second"));

        Assert.True(first.Bounds.Y + first.Bounds.Height + 5d <= second.Bounds.Y + 0.001d);
        Assert.Equal(105d, second.Bounds.Y - first.Bounds.Y, 8);
        AssertContained(first);
        AssertContained(second);
    }

    [Fact]
    public void Preview_and_export_receive_identical_logo_geometry() {
        var registry = CreateRaster(20, 40, transparent: true);
        var builder = new NativeRenderRequestBuilder(CreateBuilder(registry),
            new TemplateGeometryResolver(), new VisualScaleResolver());
        var effective = CreateTemplate([Logo()]);
        var source = new LoadedImage(registry.ResolveRequired("fixture.logo").AbsolutePath,
            ImageFileFormat.Png, new RasterImageSize(1000, 500), null, new ImageMetadata());

        var preview = builder.CreatePreviewCompositionWithDiagnostics(effective, source).Composition;
        var export = builder.Create(effective, source,
            new NativeOutputImage(Path.Combine(Path.GetTempPath(), "logo-alignment.png"), NativeImageFormat.Png));
        var previewLogo = Assert.Single(preview.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>());
        var exportLogo = Assert.Single(export.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>());

        Assert.Equal(previewLogo.Bounds, exportLogo.Bounds);
        Assert.Equal(previewLogo.ClipBounds, exportLogo.ClipBounds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Native_export_renders_the_artwork_centered_without_changing_the_asset(bool whiteArtwork) {
        var registry = CreateRaster(20, 40, transparent: whiteArtwork, whiteArtwork: whiteArtwork);
        var logo = registry.ResolveRequired("fixture.logo");
        var original = File.ReadAllBytes(logo.AbsolutePath);
        var directory = Path.GetDirectoryName(logo.AbsolutePath)!;
        var sourcePath = Path.Combine(directory, "source.png");
        using (var sourceBitmap = new SKBitmap(400, 400)) {
            sourceBitmap.Erase(SKColors.Silver);
            using var data = sourceBitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(sourcePath);
            data.SaveTo(stream);
        }
        var builder = new NativeRenderRequestBuilder(CreateBuilder(registry),
            new TemplateGeometryResolver(), new VisualScaleResolver());
        var effective = CreateTemplate([Logo()], background: BackgroundMode.Black);
        var source = new LoadedImage(sourcePath, ImageFileFormat.Png,
            new RasterImageSize(400, 400), null, new ImageMetadata());
        var outputPath = Path.Combine(directory, "alignment-render.png");
        var request = builder.Create(effective, source, new NativeOutputImage(outputPath, NativeImageFormat.Png));

        new NativeImageExportWriter(new NativeRenderContractSerializer()).Write(request, null);

        var renderedLogo = Assert.Single(request.Composition.InfoBarPlacements
            .SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>());
        using var rendered = SKBitmap.Decode(outputPath);
        Assert.True(rendered.GetPixel(rendered.Width - 1, (int)Center(renderedLogo.ClipBounds)).Red < 10);
        var foregroundRows = new List<int>();
        for (var y = (int)Math.Ceiling(renderedLogo.ClipBounds.Y);
            y < Math.Floor(renderedLogo.ClipBounds.Y + renderedLogo.ClipBounds.Height); y++) {
            for (var x = (int)Math.Floor(renderedLogo.Bounds.X);
                x < Math.Ceiling(renderedLogo.Bounds.X + renderedLogo.Bounds.Width); x++) {
                var pixel = rendered.GetPixel(x, y);
                if (whiteArtwork ? pixel.Red > 220 && pixel.Green > 220 && pixel.Blue > 220
                    : pixel.Red > 80 && pixel.Green < 80 && pixel.Blue < 80) {
                    foregroundRows.Add(y);
                    break;
                }
            }
        }
        Assert.NotEmpty(foregroundRows);
        Assert.InRange(Math.Abs((foregroundRows.Min() + foregroundRows.Max() + 1) / 2d
            - Center(renderedLogo.ClipBounds)), 0d, 1d);
        Assert.Equal(original, File.ReadAllBytes(logo.AbsolutePath));
    }

    [Theory]
    [InlineData(20.25)]
    [InlineData(20.75)]
    [InlineData(99.5)]
    public void Fractional_row_edges_fit_the_same_pixel_clip_as_native(double height) {
        var logo = GetLogo(BuildPlan(CreateRaster(20, 40), [Logo(height: (decimal)height)], 100));

        Assert.True(logo.Bounds.Height <= height);
        AssertContained(logo);
    }

    private static int Measure(ResolvedLogo logo, out double top, out double bottom) =>
        NativeLogoMeasurementInterop.MeasureContentBounds(logo.AbsolutePath, logo.Format,
            (double)logo.IntrinsicSize.WidthPx, (double)logo.IntrinsicSize.HeightPx, out top, out bottom);

    private static LogoRegistry CreateRaster(int top, int bottom, bool transparent = false,
        bool whiteArtwork = false, bool jpeg = false, SKColor? background = null) {
        var directory = Directory.CreateTempSubdirectory("ParergonLogoContent-").FullName;
        var path = Path.Combine(directory, jpeg ? "图形.jpg" : "图形.png");
        WriteRaster(path, top, bottom, transparent, whiteArtwork, jpeg,
            background ?? (transparent ? SKColors.Transparent : new SKColor(250, 250, 250)));
        return CreateRegistry(directory, jpeg ? LogoFormat.Jpeg : LogoFormat.Png);
    }

    private static void WriteRaster(string path, int top, int bottom, bool transparent,
        bool whiteArtwork, bool jpeg, SKColor background) {
        using var bitmap = new SKBitmap(100, 100, SKColorType.Rgba8888,
            transparent ? SKAlphaType.Unpremul : SKAlphaType.Opaque);
        bitmap.Erase(background);
        for (var y = top; y < bottom; y++) {
            for (var x = 20; x < 80; x++) {
                bitmap.SetPixel(x, y, whiteArtwork ? SKColors.White : SKColors.DarkRed);
            }
        }
        if (transparent) {
            // Hidden RGB and almost-transparent specks must not move the reference.
            bitmap.SetPixel(0, 99, new SKColor(0, 255, 0, 1));
        }
        using var data = bitmap.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static LogoRegistry CreateRegistry(string directory, LogoFormat format, bool includeSecond = false) {
        var file = format == LogoFormat.Svg ? "图形.svg" : format == LogoFormat.Jpeg ? "图形.jpg" : "图形.png";
        var entries = new List<object> {
            new { id = "fixture.logo", name = "Logo", variants = new { color = file } },
        };
        if (includeSecond) {
            entries.Add(new { id = "fixture.second", name = "Second", variants = new { color = "second.png" } });
        }
        File.WriteAllText(Path.Combine(directory, "logos.json"), JsonSerializer.Serialize(new {
            version = 3,
            brands = new[] { new { id = "brand.fixture", name = "Fixture", logos = entries } },
        }));
        return new LogoRegistry(new LogoRegistryOptions(directory));
    }

    [Theory]
    [InlineData(false, 100)]
    [InlineData(true, 100)]
    [InlineData(true, 101)]
    [InlineData(false, 400)]
    [InlineData(true, 400)]
    public void Wide_svg_logos_fit_their_group_without_losing_their_aspect_ratio(bool twoLogos, int width) {
        var directory = Directory.CreateTempSubdirectory("ParergonWideLogo-").FullName;
        const string vector = """<svg xmlns="http://www.w3.org/2000/svg" width="1000" height="100"><path d="M0 0H1000V100H0Z"/></svg>""";
        File.WriteAllText(Path.Combine(directory, "图形.svg"), vector);
        var registry = CreateRegistry(directory, LogoFormat.Svg);
        var items = new List<InfoBarItem> { Logo() };
        if (twoLogos) {
            items.Add(Logo("second"));
        }

        var logos = BuildPlan(registry, items, 120, width: width).Items.OfType<ResolvedLogoInfoBarItem>().ToArray();

        Assert.Equal(twoLogos ? 2 : 1, logos.Length);
        foreach (var logo in logos) {
            Assert.InRange(logo.Bounds.X, logo.ClipBounds.X, logo.ClipBounds.X + logo.ClipBounds.Width);
            Assert.True(logo.Bounds.X + logo.Bounds.Width <= logo.ClipBounds.X + logo.ClipBounds.Width + 0.000001d);
            Assert.Equal(10d, logo.Bounds.Width / logo.Bounds.Height, 8);
            Assert.True(Math.Round(logo.Bounds.X, MidpointRounding.AwayFromZero)
                + Math.Round(logo.Bounds.Width, MidpointRounding.AwayFromZero)
                <= Math.Floor(logo.ClipBounds.X + logo.ClipBounds.Width));
            AssertContained(logo);
        }
        if (twoLogos) {
            Assert.Equal(logos[0].Bounds.X + logos[0].Bounds.Width + 5d, logos[1].Bounds.X, 8);
        }
    }

    [Theory]
    [InlineData(0, 10, -75)]
    [InlineData(0, 10, 0)]
    [InlineData(0, 10, 75)]
    [InlineData(90, 100, -75)]
    [InlineData(90, 100, 0)]
    [InlineData(90, 100, 75)]
    public void Standard_logo_scaling_contains_asymmetric_padding_after_enlargement(int top, int bottom, int percent) {
        var registry = CreateRaster(top, bottom);
        var logo = GetLogo(BuildPlan(registry, [Logo(height: null)], 25, percent));

        AssertContained(logo);
        var content = new LogoContentBoundsReader().Read(logo.Logo);
        Assert.InRange(Math.Abs(logo.Bounds.Y + logo.Bounds.Height * content.Center
            - Center(logo.ClipBounds)), 0d, 1d);
    }

    private static LogoInfoBarItem Logo(string id = "logo", string assetId = "fixture.logo",
        uint row = 0, uint rowSpan = 1, decimal? height = 100) => new() {
        Id = id, AssetId = assetId, Order = id == "logo" ? 0u : 1u,
        Row = row, RowSpan = rowSpan, Column = InfoBarColumn.Left, LogoHeightLogical = height,
    };

    private static IconInfoBarItem Icon(string id = "anchor", uint row = 0, decimal height = 60) => new() {
        Id = id, AssetId = "icon.camera.aperture", Order = 2,
        Row = row, Column = InfoBarColumn.Right, HeightLogical = height,
    };

    private static EffectiveTemplate CreateTemplate(List<InfoBarItem> items, InfoBarLayout? layout = null,
        BackgroundMode background = BackgroundMode.White, decimal? logoScalePercent = null) =>
        new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(new WatermarkTemplate {
            FormatVersion = logoScalePercent is null ? 6 : 7, Id = "logo-alignment", Name = "Logo alignment",
            Background = new TemplateBackgroundSettings { Mode = background },
            Canvas = new CanvasDefinition { CoordinateSystem = CoordinateSystem.Percent, VisualReference = VisualReference.LongEdge },
            Frame = new FrameDefinition {
                Top = new FrameSideSpec { Type = FrameSideType.None },
                Right = new FrameSideSpec { Type = FrameSideType.None },
                Bottom = layout is null
                    ? new FrameSideSpec { Type = FrameSideType.InfoBar, Percent = 20, InfoBarId = "logos" }
                    : new FrameSideSpec { Type = FrameSideType.None },
                Left = layout is not null
                    ? new FrameSideSpec { Type = FrameSideType.InfoBar, Percent = 20, InfoBarId = "logos", Sizing = FrameSizing.Content }
                    : new FrameSideSpec { Type = FrameSideType.None },
            },
            InfoBars = [new InfoBar {
                Id = "logos",
                LogoScalePercent = logoScalePercent,
                ItemGapLogical = 5, RowGapLogical = 5, Layout = layout, Items = items,
            }],
        }, new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "logos",
                Items = items.OfType<LogoInfoBarItem>().Select(item => new InfoBarItemRuntimeOverride {
                    ItemId = item.Id, AssetId = item.AssetId,
                }).ToList(),
            }],
        });

    private static InfoBarPlanBuilder CreateBuilder(LogoRegistry registry) => new(
        new MetadataTextResolver(), new FontRegistry(), registry, new LogoBrandResolver(registry),
        new InfoBarGridResolver(), new StubTextMeasurementService());

    private static ResolvedInfoBarRenderPlan BuildPlan(LogoRegistry registry, List<InfoBarItem> items, int height,
        decimal? logoScalePercent = null, int width = 400) {
        var effective = CreateTemplate(items, logoScalePercent: logoScalePercent);
        var placement = new ResolvedInfoBarPlacement("test", "logos", Assert.Single(effective.InfoBars),
            new PixelRect(20, 100, width, height), height, height, 1d);
        return Assert.Single(CreateBuilder(registry).CreateContentPlans(effective, [placement],
            new ImageMetadata(), new VisualScale(1000)).Plans);
    }

    private static ResolvedLogoInfoBarItem GetLogo(ResolvedInfoBarRenderPlan plan) =>
        Assert.IsType<ResolvedLogoInfoBarItem>(plan.Items.Single(item => item.Id == "logo"));

    private static double Center(ContentPixelRect bounds) => bounds.Y + bounds.Height / 2d;

    private static void AssertContained(ResolvedLogoInfoBarItem logo) {
        var top = Math.Ceiling(logo.ClipBounds.Y);
        var bottom = Math.Floor(logo.ClipBounds.Y + logo.ClipBounds.Height);
        Assert.True(logo.Bounds.Y >= top - 0.000001d);
        Assert.True(logo.Bounds.Y + logo.Bounds.Height <= bottom + 0.000001d);
        var rasterTop = Math.Round(logo.Bounds.Y, MidpointRounding.AwayFromZero);
        Assert.True(rasterTop >= top);
        Assert.True(rasterTop + Math.Round(logo.Bounds.Height, MidpointRounding.AwayFromZero) <= bottom);
    }
}
