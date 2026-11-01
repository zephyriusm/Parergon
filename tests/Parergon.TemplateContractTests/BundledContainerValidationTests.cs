using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class BundledContainerValidationTests {
    private static readonly Lazy<string> Artifacts = new(() => Directory.CreateDirectory(Path.Combine(
        Environment.GetEnvironmentVariable("PARERGON_BUNDLED_CONTAINER_ARTIFACT_DIR") ?? Path.GetTempPath(),
        "bundled-containers-" + Guid.NewGuid().ToString("N"))).FullName);

    public static IEnumerable<object[]> Matrix() {
        foreach (var name in new[] { "classic", "impression", "overlay" }) {
            foreach (var size in new[] { (1200, 800), (800, 1200), (1000, 1000), (1800, 400), (400, 1800) }) {
                yield return [name, size.Item1, size.Item2];
            }
        }
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Bundled_designs_keep_photo_size_and_apply_explicit_clipping_across_aspect_ratios(string name, int width, int height) {
        using var fixture = new Fixture();
        var output = Context(width, height);
        var document = Create(name, fixture, Metadata(name), output);
        var plan = fixture.Builder.Build(document, output);
        AssertPhoto(plan, width, height);
        var texts = Texts(plan);
        Assert.All(texts, text => {
            Assert.False(text.SyntheticBold);
            Assert.False(text.SyntheticItalic);
            Assert.True(text.Bounds.Width > 0 && text.Bounds.Height > 0);
        });
        var placement = Assert.Single(plan.Layout.Placements);
        if (name == "classic") {
            Assert.Equal(30, plan.Layout.Photo.X, 6);
            Assert.Equal(30, plan.Layout.Photo.Y, 6);
            Assert.Equal(output.PhotoSizeDu.Height * 0.1, placement.Bounds.Height, 6);
            Assert.Equal(plan.Layout.Photo.Width, placement.Bounds.Width, 6);
            Assert.Contains(texts, item => item.Text == "NIKKOR Z 24-70mm f/2.8 S");
            Assert.Contains(texts, item => item.Text == "NIKON Z 8");
            Assert.Contains(texts, item => item.Text.Contains("2026-10-27", StringComparison.Ordinal));
            Assert.Equal(4, texts.Length);
            Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>());
        }
        else if (name == "impression") {
            Assert.Equal(58, plan.Layout.Photo.Y, 6);
            Assert.Equal(plan.Layout.Canvas.Height, placement.Bounds.Height, 6);
            Assert.Equal(0, placement.Bounds.Y, 6);
            Assert.Equal(placement.Bounds, placement.Clip);
            Assert.True(plan.Layout.CanvasPixelSize.Width >= Math.Ceiling(plan.Layout.CanvasPixelSize.Height * 1.05),
                "The finished canvas must preserve the template's 1.05 minimum aspect ratio after pixel rounding.");
            Assert.Equal(["F", "S", "ISO"], texts.Where(text => text.Text is "F" or "S" or "ISO").Select(text => text.Text));
            Assert.Equal(6, texts.Length);
            var logo = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>());
            // The existing default is Auto: SONY currently resolves to the
            // registered color S logo, ahead of the black Alpha asset.
            Assert.Equal("brand.sony.s", logo.Logo.AssetId);
            Assert.Equal(12 * output.PixelsPerDu, plan.Composition.Photo!.CornerRadiusPx, 6);
            Assert.Equal(NativeBackgroundMode.Image, plan.Composition.Background.Mode);
            Assert.Equal(3, plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeDividerInfoBarItem>().Count(item => item.Decoration?.CornerRadiusPx > 0));
            var body = Boxes(placement.Root).Single(box => box.NodeId == "impression-parameters");
            var header = Boxes(placement.Root).Single(box => box.NodeId == "primary-logo");
            if (output.PhotoSizeDu.Height > 500) {
                Assert.True(header.HasArea, "The default logo must remain visible on normal aspect ratios.");
                Assert.Equal(plan.Layout.Canvas.Height / 2,
                    body.Bounds.Y + body.Bounds.Height / 2, 6);
            }
            else {
                Assert.False(header.HasArea, "The wide-photo header is intentionally clipped; the canvas must not grow to fit it.");
                Assert.Equal(58 * 2 + output.PhotoSizeDu.Height, plan.Layout.Canvas.Height, 6);
                Assert.Equal(body.Bounds.X, body.VisibleBounds.X, 6);
                Assert.Equal(body.Bounds.Y, body.VisibleBounds.Y, 6);
                Assert.Equal(body.Bounds.Width, body.VisibleBounds.Width, 6);
                Assert.Equal(body.Bounds.Height, body.VisibleBounds.Height, 6);
            }
        }
        else {
            Assert.Equal(output.TargetPhotoSize, plan.Layout.CanvasPixelSize);
            Assert.Equal(["50mm", "F 2.8", "1/125s", "ISO 400"], texts.Select(text => text.Text));
            Assert.Equal(plan.Layout.Photo.Right - 30, placement.Bounds.Right, 6);
            Assert.Equal(plan.Layout.Photo.Bottom - 30, placement.Bounds.Bottom, 6);
            Assert.All(texts, text => Assert.EndsWith("Oxanium-Regular.ttf", text.FontPath, StringComparison.Ordinal));
            Assert.All(texts, text => Assert.Equal(32 * output.PixelsPerDu, text.FontSizePx, 6));
        }
        Assert.All(Boxes(placement.Root), box => {
            Assert.True(double.IsFinite(box.Bounds.X) && double.IsFinite(box.Bounds.Y));
            Assert.True(double.IsFinite(box.Bounds.Width) && double.IsFinite(box.Bounds.Height));
            Assert.True(box.Clip.X >= placement.Clip.X - 0.00001);
            Assert.True(box.Clip.Right <= placement.Clip.Right + 0.00001);
            Assert.True(box.Clip.Y >= placement.Clip.Y - 0.00001);
            Assert.True(box.Clip.Bottom <= placement.Clip.Bottom + 0.00001);
        });
        File.WriteAllText(Path.Combine(Artifacts.Value, $"{name}-{width}x{height}-visibility.json"), JsonSerializer.Serialize(
            Boxes(placement.Root).Select(box => new {
                box.NodeId, box.Participates, box.Bounds, box.VisibleBounds, box.Clip,
                Clipped = box.Participates && box.Bounds.HasArea && box.VisibleBounds != box.Bounds,
                FullyClipped = box.Participates && box.Bounds.HasArea && !box.VisibleBounds.HasArea,
            }), new JsonSerializerOptions { WriteIndented = true }));
    }

    [Theory]
    [InlineData("classic")]
    [InlineData("impression")]
    [InlineData("overlay")]
    public void Missing_metadata_follows_each_bundled_content_policy(string name) {
        using var fixture = new Fixture();
        var context = Context(1200, 800);
        var plan = fixture.Builder.Build(Create(name, fixture, new ImageMetadata { Orientation = 1 }, context), context);
        AssertPhoto(plan, 1200, 800);
        var texts = Texts(plan);
        if (name == "impression") {
            Assert.Equal(3, texts.Count(text => text.Text == "—"));
            Assert.Equal(3, texts.Count(text => text.Text is "F" or "S" or "ISO"));
        }
        else {
            Assert.Empty(texts);
            if (name == "overlay") {
                Assert.False(Assert.Single(plan.Layout.Placements).Bounds.HasArea);
                Assert.Empty(plan.Composition.InfoBarPlacements);
            }
        }
    }

    [Theory]
    [InlineData("classic")]
    [InlineData("impression")]
    [InlineData("overlay")]
    public void Doubling_output_scales_all_declared_du_sizes_and_keeps_the_container_geometry(string name) {
        using var fixture = new Fixture();
        var firstContext = Context(1000, 750);
        var secondContext = Context(2000, 1500);
        var first = fixture.Builder.Build(Create(name, fixture, Metadata(name), firstContext), firstContext);
        var second = fixture.Builder.Build(Create(name, fixture, Metadata(name), secondContext), secondContext);
        var firstText = Texts(first);
        var secondText = Texts(second);
        Assert.Equal(firstText.Select(text => text.Text), secondText.Select(text => text.Text));
        for (var index = 0; index < firstText.Length; index++) {
            Assert.Equal(firstText[index].FontSizePx * 2, secondText[index].FontSizePx, 6);
        }
        // Font hinting is pixel based, so natural content widths may differ
        // slightly in du. Structural border and photo dimensions may not.
        Assert.Equal(first.Layout.Photo.Y, second.Layout.Photo.Y, 6);
        Assert.Equal(first.Layout.Photo.Width, second.Layout.Photo.Width, 6);
        Assert.Equal(first.Layout.Photo.Height, second.Layout.Photo.Height, 6);
    }

    [Theory]
    [InlineData(OverlayAnchor.TopLeft)]
    [InlineData(OverlayAnchor.TopCenter)]
    [InlineData(OverlayAnchor.TopRight)]
    [InlineData(OverlayAnchor.CenterLeft)]
    [InlineData(OverlayAnchor.Center)]
    [InlineData(OverlayAnchor.CenterRight)]
    [InlineData(OverlayAnchor.BottomLeft)]
    [InlineData(OverlayAnchor.BottomCenter)]
    [InlineData(OverlayAnchor.BottomRight)]
    public void Parameter_column_uses_real_selected_lines_at_all_nine_anchors(OverlayAnchor anchor) {
        using var fixture = new Fixture();
        var context = Context(1200, 800);
        var plan = fixture.Builder.Build(BundledOverlayContainerFixture.Create(fixture.Template("overlay"), Metadata(), context, anchor), context);
        var placement = Assert.Single(plan.Layout.Placements);
        var boxes = placement.Root.Children;
        Assert.Equal(4, boxes.Count);
        var column = anchor switch {
            OverlayAnchor.TopLeft or OverlayAnchor.CenterLeft or OverlayAnchor.BottomLeft => 0,
            OverlayAnchor.TopCenter or OverlayAnchor.Center or OverlayAnchor.BottomCenter => 1,
            _ => 2,
        };
        var row = anchor switch {
            OverlayAnchor.TopLeft or OverlayAnchor.TopCenter or OverlayAnchor.TopRight => 0,
            OverlayAnchor.CenterLeft or OverlayAnchor.Center or OverlayAnchor.CenterRight => 1,
            _ => 2,
        };
        Assert.Equal(column switch { 0 => 30, 1 => (plan.Layout.Photo.Width - placement.Bounds.Width) / 2,
            _ => plan.Layout.Photo.Right - 30 - placement.Bounds.Width }, placement.Bounds.X, 6);
        Assert.Equal(row switch { 0 => 30, 1 => (plan.Layout.Photo.Height - placement.Bounds.Height) / 2,
            _ => plan.Layout.Photo.Bottom - 30 - placement.Bounds.Height }, placement.Bounds.Y, 6);
        foreach (var box in boxes) {
            if (anchor is OverlayAnchor.TopLeft or OverlayAnchor.CenterLeft or OverlayAnchor.BottomLeft) {
                Assert.Equal(placement.Bounds.X, box.Bounds.X, 6);
            }
            else if (anchor is OverlayAnchor.TopCenter or OverlayAnchor.Center or OverlayAnchor.BottomCenter) {
                Assert.Equal(placement.Bounds.X + placement.Bounds.Width / 2, box.Bounds.X + box.Bounds.Width / 2, 6);
            }
            else {
                Assert.Equal(placement.Bounds.Right, box.Bounds.Right, 6);
            }
        }
        AssertPhoto(plan, 1200, 800);
    }

    [Fact]
    public void Long_multiline_impression_values_expand_only_the_normal_axis_and_keep_fixed_font_sizes() {
        using var fixture = new Fixture();
        var template = fixture.Template("impression");
        var context = Context(1200, 800);
        var bar = template.InfoBars.Single();
        var changed = bar with { Items = bar.Items.Select(item => item is EffectiveTextInfoBarItem text
            ? text with { Content = new TextContent { Segments = [new LiteralText { Value = "A very long value\nSecond line\nThird line" }] } }
            : item).ToArray() };
        var altered = WithBar(template, changed);
        var normal = fixture.Builder.Build(BundledImpressionContainerFixture.Create(template, Metadata("impression"), context, fixture.Fonts, fixture.Logos), context);
        var longPlan = fixture.Builder.Build(BundledImpressionContainerFixture.Create(altered, Metadata("impression"), context, fixture.Fonts, fixture.Logos), context);
        Assert.True(longPlan.Layout.Canvas.Width > normal.Layout.Canvas.Width);
        Assert.Equal(normal.Layout.Canvas.Height, longPlan.Layout.Canvas.Height, 6);
        AssertPhoto(longPlan, 1200, 800);
        Assert.Equal(9, Texts(longPlan).Count(text => text.Text is "A very long value" or "Second line" or "Third line"));
        Assert.All(Texts(longPlan).Where(text => text.Text == "Third line"), text =>
            Assert.Equal(26d * 96 / 72 * context.PixelsPerDu, text.FontSizePx, 6));
    }

    [Fact]
    public void A_capped_impression_sidebar_clips_content_without_scaling_text_or_changing_photo_height() {
        using var fixture = new Fixture();
        var context = Context(1200, 800);
        var document = Create("impression", fixture, Metadata("impression"), context);
        var placement = (FrameContainerPlacement)document.Layout.Placements.Single();
        var capped = document with { Layout = document.Layout with {
            Canvas = document.Layout.Canvas with { MinimumAspectRatio = null },
            Placements = [placement with { Thickness = LayoutAxisSize.Content(max: 180) }],
        } };
        var normal = fixture.Builder.Build(document, context);
        var result = fixture.Builder.Build(capped, context);
        Assert.Equal(180, Assert.Single(result.Layout.Placements).Bounds.Width, 6);
        Assert.Equal(normal.Layout.Canvas.Height, result.Layout.Canvas.Height, 6);
        Assert.Equal(Texts(normal).Select(text => text.FontSizePx), Texts(result).Select(text => text.FontSizePx));
        Assert.Contains(Boxes(result.Layout.Placements.Single().Root), box => box.Bounds.Width > box.VisibleBounds.Width);
    }

    [Fact]
    public void Overlay_selection_order_and_missing_fields_change_only_the_parameter_column() {
        using var fixture = new Fixture();
        var template = fixture.Template("overlay");
        var bar = template.InfoBars.Single();
        var text = (EffectiveTextInfoBarItem)bar.Items.Single();
        var content = new TextContent { Separator = text.Content.Separator,
            Segments = [text.Content.Segments[3], text.Content.Segments[0], text.Content.Segments[1]] };
        var color = new ArgbColor(255, 30, 190, 210);
        var changed = WithBar(template, bar with { Items = [text with { Content = content,
            Font = new FontSpec { FontId = text.Font.FontId, FontSizePt = text.Font.FontSizePt,
                Bold = text.Font.Bold, Italic = text.Font.Italic, Color = color } }] });
        var context = Context(1200, 800);
        var metadata = new ImageMetadata { Orientation = 1, Iso = 800, Aperture = 4 };
        var result = fixture.Builder.Build(BundledOverlayContainerFixture.Create(changed, metadata, context), context);
        Assert.Equal(["ISO 800", "F 4.0"], Texts(result).Select(line => line.Text));
        Assert.All(Texts(result), line => Assert.Equal(color, line.Color));
        Assert.Equal(context.TargetPhotoSize, result.Layout.CanvasPixelSize);
        var rows = result.Layout.Placements.Single().Root.Children;
        Assert.Equal(3, rows[1].Bounds.Y - rows[0].Bounds.Bottom, 6);
    }

    [Theory]
    [InlineData("classic", "landscape")]
    [InlineData("impression", "landscape")]
    [InlineData("overlay", "landscape")]
    [InlineData("classic", "portrait")]
    [InlineData("impression", "portrait")]
    [InlineData("overlay", "portrait")]
    [InlineData("impression", "wide")]
    public Task Actual_photo_baselines_and_container_outputs_are_saved_with_identical_preview_export_pixels(string name, string scenario) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var source = Photo(name, scenario);
            var stem = name + "-" + scenario;
            var context = new ContainerOutputContext(source.PixelSize, source.PixelSize);
            var document = Create(name, fixture, source.Metadata, context);
            var plan = fixture.Builder.Build(document, context);
            var template = fixture.Template(name);
            var baseline = fixture.Services.GetRequiredService<NativeRenderRequestBuilder>()
                .CreatePreviewCompositionWithDiagnostics(template, source).Composition;
            using var oldPreview = fixture.Services.GetRequiredService<NativePreviewBitmapRenderer>()
                .Render(template, source, cancellationToken: TestContext.Current.CancellationToken);
            oldPreview.Save(Path.Combine(Artifacts.Value, stem + "-legacy.png"), PngBitmapEncoderOptions.Default);
            using var preview = fixture.Renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
            preview.Save(Path.Combine(Artifacts.Value, stem + "-container-preview.png"), PngBitmapEncoderOptions.Default);
            var exportPath = Path.Combine(Artifacts.Value, stem + "-container.png");
            fixture.Renderer.Export(plan, source, new(exportPath, NativeImageFormat.Png));
            using var exported = new NativeThumbnailBitmapRenderer().Render(exportPath, ImageFileFormat.Png, 1,
                Math.Max(plan.Layout.CanvasPixelSize.Width, plan.Layout.CanvasPixelSize.Height));
            Assert.Equal(preview.PixelSize, exported.PixelSize);
            Assert.Equal(Pixels(preview), Pixels(exported));
            AssertPhoto(plan, source.PixelSize.Width, source.PixelSize.Height);
            if (name == "impression" && scenario == "portrait") {
                Assert.Equal(new RasterImageSize(1056, 1005), plan.Layout.CanvasPixelSize);
                Assert.InRange(plan.Layout.Placements.Single().Bounds.Width * context.PixelsPerDu, 392.9, 394);
            }
            File.WriteAllText(Path.Combine(Artifacts.Value, stem + "-geometry.json"), JsonSerializer.Serialize(new {
                Source = source.PixelSize, source.Metadata, Scenario = scenario, Legacy = baseline, Containers = plan,
                Notes = new[] {
                    "Existing template content and spacing are evaluated into ordinary containers; no legacy item coordinates are reused.",
                    "Legacy relative pt migrates to du. Real font faces replace synthesized style; Overlay currently uses real Oxanium regular.",
                    "Impression explicitly enables the existing 1.05 minimum canvas aspect ratio, allocates added width to the left content sidebar and spans that sidebar across both left corners. No content-driven canvas-height growth is applied.",
                    "Natural line boxes replace legacy ink centering. Foreground is explicitly evaluated here; autoContrast policies are not validated by these images.",
                },
            }, new JsonSerializerOptions { WriteIndented = true }));
            WriteIndex();
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task Impression_portrait_options_separate_horizontal_whitespace_from_corner_spanning(bool minimumAspectRatio, bool spanCorners) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var source = Photo("impression", "portrait");
            var output = new ContainerOutputContext(source.PixelSize, source.PixelSize);
            var original = Create("impression", fixture, source.Metadata, output);
            var placement = (FrameContainerPlacement)original.Layout.Placements.Single();
            var document = original with { Layout = original.Layout with {
                Canvas = original.Layout.Canvas with { MinimumAspectRatio = minimumAspectRatio ? 1.05 : null },
                Placements = [placement with { Span = spanCorners ? LayoutFrameSpan.Canvas : LayoutFrameSpan.Photo }],
            } };
            var plan = fixture.Builder.Build(document, output);
            var full = fixture.Builder.Build(original, output);
            AssertPhoto(plan, 600, 900);
            Assert.Equal(Texts(full).Select(text => text.FontSizePx), Texts(plan).Select(text => text.FontSizePx));
            Assert.Equal(full.Layout.Canvas.Height, plan.Layout.Canvas.Height, 6);
            Assert.Equal(spanCorners ? plan.Layout.Canvas.Height : plan.Layout.Photo.Height,
                plan.Layout.Placements.Single().Bounds.Height, 6);
            if (minimumAspectRatio) {
                Assert.Equal(full.Layout.CanvasPixelSize.Width, plan.Layout.CanvasPixelSize.Width);
            }
            else {
                Assert.True(plan.Layout.CanvasPixelSize.Width < full.Layout.CanvasPixelSize.Width);
            }
            var mode = minimumAspectRatio ? "ratio-only" : spanCorners ? "span-only" : "neither";
            var stem = "impression-portrait-policy-" + mode;
            using var preview = fixture.Renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
            preview.Save(Path.Combine(Artifacts.Value, stem + ".png"), PngBitmapEncoderOptions.Default);
            File.WriteAllText(Path.Combine(Artifacts.Value, stem + "-geometry.json"), JsonSerializer.Serialize(new {
                Source = source.PixelSize, MinimumAspectRatioEnabled = minimumAspectRatio,
                SpanCorners = spanCorners, Containers = plan,
            }, new JsonSerializerOptions { WriteIndented = true }));
            WriteIndex();
        });

    [Theory]
    [InlineData(LayoutFrameSpan.Photo)]
    [InlineData(LayoutFrameSpan.Canvas)]
    public Task Sidebar_surface_paints_corners_only_when_its_placement_spans_the_canvas(LayoutFrameSpan span) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var source = Photo("corner-surface-" + span, "landscape");
            var output = new ContainerOutputContext(source.PixelSize, source.PixelSize);
            var red = new ArgbColor(255, 220, 25, 45);
            var white = new ArgbColor(255, 255, 255, 255);
            var document = new ContainerPaintDocument {
                Layout = new ContainerLayoutDocument {
                    InfoBars = [new("surface-bar", new LayoutContainer("surface-root") {
                        EmptyBehavior = LayoutEmptyBehavior.Keep,
                    })],
                    Placements = [new FrameContainerPlacement("surface-left", "surface-bar", LayoutAxisSize.Content(min: 100)) {
                        Span = span,
                    }],
                    Frame = new ContainerFrame {
                        Top = ContainerFrameEdge.Border(new(50)),
                        Bottom = ContainerFrameEdge.Border(new(50)),
                        Left = ContainerFrameEdge.InfoBar("surface-left"),
                    },
                },
                SurfaceColors = new Dictionary<string, ArgbColor>(StringComparer.Ordinal) { ["surface-left"] = red },
                CanvasColor = white,
            };
            var plan = fixture.Builder.Build(document, output);
            using var preview = fixture.Renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
            var rendered = Pixels(preview);
            var k = output.PixelsPerDu;
            var sidebarX = (int)Math.Floor(50 * k);
            var topY = (int)Math.Floor(25 * k);
            var bottomY = (int)Math.Floor((plan.Layout.Canvas.Height - 25) * k);
            var middleY = (int)Math.Floor((plan.Layout.Photo.Y + plan.Layout.Photo.Height / 2) * k);
            var cornerColor = span == LayoutFrameSpan.Canvas ? red : white;
            Assert.Equal(cornerColor, Pixel(rendered, preview.PixelSize.Width, sidebarX, topY));
            Assert.Equal(cornerColor, Pixel(rendered, preview.PixelSize.Width, sidebarX, bottomY));
            Assert.Equal(red, Pixel(rendered, preview.PixelSize.Width, sidebarX, middleY));
            using var sourceBitmap = new NativeThumbnailBitmapRenderer().Render(source.SourcePath, source.Format, 1,
                Math.Max(source.PixelSize.Width, source.PixelSize.Height));
            var sourceX = source.PixelSize.Width / 2;
            var sourceY = source.PixelSize.Height / 2;
            var photo = plan.Composition.Layout.ImageBounds;
            Assert.Equal(Pixel(Pixels(sourceBitmap), sourceBitmap.PixelSize.Width, sourceX, sourceY),
                Pixel(rendered, preview.PixelSize.Width, photo.X + sourceX, photo.Y + sourceY));
            AssertPhoto(plan, source.PixelSize.Width, source.PixelSize.Height);
            preview.Save(Path.Combine(Artifacts.Value, "surface-corners-" + span.ToString().ToLowerInvariant() + ".png"),
                PngBitmapEncoderOptions.Default);
        });

    private static ContainerPaintDocument Create(string name, Fixture fixture, ImageMetadata metadata, ContainerOutputContext output) => name switch {
        "classic" => BundledClassicContainerFixture.Create(metadata, output).Document with {
            Background = new NativeBackgroundPlan(NativeBackgroundMode.Solid,
                (double)fixture.Template(name).Background.Blur.Value, (double)fixture.Template(name).Background.Shadow.Value) {
                SolidColor = new ArgbColor(255, 255, 255, 255),
            },
        },
        "impression" => BundledImpressionContainerFixture.Create(fixture.Template(name), metadata, output, fixture.Fonts, fixture.Logos),
        _ => BundledOverlayContainerFixture.Create(fixture.Template(name), metadata, output),
    };

    private static ContainerOutputContext Context(int width, int height) => new(new(width, height), new(width, height));
    private static EffectiveTemplate WithBar(EffectiveTemplate template, EffectiveInfoBar bar) => new() {
        Definition = template.Definition, Frame = template.Frame, Background = template.Background,
        ResolvedPhotoCorners = template.PhotoCorners, ResolvedOverlays = template.Overlays, InfoBars = [bar],
    };
    private static NativeTextInfoBarItem[] Texts(ContainerNativePlan plan) => plan.Composition.InfoBarPlacements
        .SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>().ToArray();
    private static IEnumerable<LayoutBox> Boxes(LayoutBox box) => new[] { box }.Concat(box.Children.SelectMany(Boxes));
    private static void AssertPhoto(ContainerNativePlan plan, int width, int height) {
        Assert.Equal(width, plan.Composition.Layout.ImageBounds.Width);
        Assert.Equal(height, plan.Composition.Layout.ImageBounds.Height);
        Assert.Equal(width, plan.Layout.Photo.Width * plan.OutputContext.PixelsPerDu, 6);
        Assert.Equal(height, plan.Layout.Photo.Height * plan.OutputContext.PixelsPerDu, 6);
    }

    private static ImageMetadata Metadata(string? name = null) => new() {
        Orientation = 1, CameraMake = name == "impression" ? "SONY" : "NIKON", CameraModel = name == "impression" ? "ILCE-7M4" : "NIKON Z 8", LensModel = "NIKKOR Z 24-70mm f/2.8 S",
        Aperture = 2.8, FocalLengthMillimeters = 50, ShutterSpeedSeconds = 1m / 125m, Iso = 400,
        DateTimeOriginal = new DateTime(2026, 10, 27, 14, 30, 0),
    };

    private static LoadedImage Photo(string name, string scenario) {
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", "sample.png");
        // The tracked 1536x1024 sample scales to 1350x900. Normalize the
        // validation source before either planner sees it, without requiring
        // ignored personal photographs from TestsPhotos on a fresh checkout.
        using var thumb = new NativeThumbnailBitmapRenderer().Render(sourcePath, ImageFileFormat.Png, 1, 1350);
        var path = Path.Combine(Artifacts.Value, name + "-" + scenario + "-source.png");
        var width = scenario == "portrait" ? 600 : 1200;
        var height = scenario == "wide" ? 266 : 900;
        // These are explicit source-photo crops for aspect-ratio validation,
        // made before either planner sees the source. Neither renderer crops it.
        using var cropped = new WriteableBitmap(new(width, height), new Vector(96, 96),
            Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        using (var pixels = cropped.Lock()) {
            thumb.CopyPixels(new Avalonia.PixelRect((thumb.PixelSize.Width - width) / 2,
                (thumb.PixelSize.Height - height) / 2, width, height), pixels.Address,
                checked(pixels.RowBytes * height), pixels.RowBytes);
        }
        cropped.Save(path, PngBitmapEncoderOptions.Default);
        return new LoadedImage(path, ImageFileFormat.Png, new(width, height), null, Metadata(name));
    }

    private static byte[] Pixels(Bitmap bitmap) {
        var data = new byte[checked(bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4)];
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try {
            bitmap.CopyPixels(new Avalonia.PixelRect(bitmap.PixelSize), pin.AddrOfPinnedObject(), data.Length, bitmap.PixelSize.Width * 4);
            return data;
        }
        finally { pin.Free(); }
    }

    private static ArgbColor Pixel(byte[] pixels, int width, int x, int y) {
        var offset = (y * width + x) * 4;
        return new ArgbColor(pixels[offset + 3], pixels[offset + 2], pixels[offset + 1], pixels[offset]);
    }

    private static void WriteIndex() {
        var rows = string.Join("", new[] { ("classic", "经典相机"), ("impression", "印象边框"), ("overlay", "Overlay") }
            .SelectMany(item => new[] { "landscape", "portrait" }.Concat(item.Item1 == "impression" ? ["wide"] : Array.Empty<string>())
                .Select(scenario => {
                    var stem = item.Item1 + "-" + scenario;
                    return $"<h2>{item.Item2} · {scenario}</h2><div><figure><img src='{stem}-legacy.png'><figcaption>现有模板 / 旧布局</figcaption></figure><figure><img src='{stem}-container.png'><figcaption>同一照片与元数据 / 新容器</figcaption></figure></div><a href='{stem}-geometry.json'>几何与绘制计划</a>";
                })));
        var controls = "<h2>印象边框 · portrait 构图开关对照</h2><p>四图照片、字号、内容与间距一致。比例下限控制横向留白，跨角控制纵向放置与裁切范围。</p>"
            + "<div><figure><img src='impression-portrait-policy-neither.png'><figcaption>两项关闭</figcaption></figure><figure><img src='impression-portrait-policy-ratio-only.png'><figcaption>仅启用 1.05:1 比例下限</figcaption></figure></div>"
            + "<div><figure><img src='impression-portrait-policy-span-only.png'><figcaption>仅启用左栏跨角</figcaption></figure><figure><img src='impression-portrait-container.png'><figcaption>两项开启（本轮印象模板）</figcaption></figure></div>";
        File.WriteAllText(Path.Combine(Artifacts.Value, "index.html"), "<!doctype html><meta charset='utf-8'><title>现有模板容器验证</title><style>body{font:16px system-ui;margin:24px;background:#202124;color:#eee}div{display:flex;align-items:flex-start;gap:16px}figure{margin:0;width:50%}img{width:100%;height:auto}a{color:#9dd4ff}figcaption{padding:8px}</style><h1>现有模板容器验证</h1><p>每组旧/新图使用完全相同的照片与元数据。portrait/wide 是对样本照片预先裁出的验证源图，渲染器不裁照片。印象模板显式保留 1.05:1 最小画布宽高比，额外宽度分配左栏，并让左栏跨上下角落；内容过高时仍不联动增高画布。旧相对字号转 du，采用真实字体与自然行盒对齐。此页不验证 autoContrast 选色政策。</p>" + controls + rows);
    }

    private sealed class Fixture : IDisposable {
        public ServiceProvider Services { get; } = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null)).BuildServiceProvider();
        public FontRegistry Fonts => Services.GetRequiredService<FontRegistry>();
        public LogoRegistry Logos => Services.GetRequiredService<LogoRegistry>();
        public ContainerNativePlanBuilder Builder => new(new(new()), Fonts, Logos, Services.GetRequiredService<ITextMeasurementService>());
        public ContainerNativeRenderer Renderer => new(Services.GetRequiredService<NativeRenderContractSerializer>(),
            Services.GetRequiredService<NativeImageExportWriter>());
        public EffectiveTemplate Template(string name) {
            var directory = name switch { "classic" => "classic_camera", "impression" => "impression_frame", _ => "overlay_frame" };
            var definition = Services.GetRequiredService<TemplateLoader>().Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", directory, "template.json"));
            return Services.GetRequiredService<EffectiveTemplateBuilder>().Build(definition);
        }
        public void Dispose() => Services.Dispose();
    }
}
