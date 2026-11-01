using Microsoft.Extensions.DependencyInjection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImpressionFrameTests {
    static ImpressionFrameTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Theory]
    [InlineData(3060, 4080)]
    [InlineData(4080, 3060)]
    [InlineData(7141, 4550)]
    [InlineData(2400, 2400)]
    [InlineData(6000, 600)]
    [InlineData(600, 6000)]
    [InlineData(6000, 300)]
    [InlineData(300, 6000)]
    public void Source_photo_remains_unscaled_and_all_information_fits_a_landscape_canvas(int width, int height) {
        using var fixture = new Fixture();
        var resolver = new TemplateGeometryResolver();
        var geometry = resolver.Resolve(fixture.Template, new RasterImageSize(width, height));
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            fixture.Template, Source(width, height)).Composition;

        Assert.Equal(FrameSizing.Content, fixture.Template.Frame.Left.Sizing);
        Assert.Equal(geometry.CanvasSize, resolver.ResolveCanvasSize(fixture.Template, new RasterImageSize(width, height)));
        Assert.Equal(width, geometry.ImageBounds.Width);
        Assert.Equal(height, geometry.ImageBounds.Height);
        AssertSourceSizeAndContentFit(composition, width, height);
        // Degenerate aspect ratios must remain finite without a near-zero
        // denominator producing an impractically tall design canvas.
        Assert.InRange(composition.Layout.CanvasSize.Height, height + 1, height + Math.Max(width, height) * 3);
        Assert.InRange(composition.Layout.CanvasSize.Width, width + 1, width + Math.Max(width, height) * 10);
    }

    [Fact]
    public void Landscape_and_portrait_preserve_bare_metadata_values_and_registered_assets() {
        using var fixture = new Fixture();
        var landscape = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, Source(2400, 1600)).Composition;
        var portrait = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, Source(1600, 2400)).Composition;
        var landscapeItems = Assert.Single(landscape.InfoBarPlacements).Items;
        var portraitItems = Assert.Single(portrait.InfoBarPlacements).Items;

        Assert.NotNull(landscape.Photo);
        Assert.Equal(landscapeItems.Count, portraitItems.Count);
        var texts = landscapeItems.OfType<NativeTextInfoBarItem>().Select(item => item.Text).ToArray();
        Assert.Equal(texts, portraitItems.OfType<NativeTextInfoBarItem>().Select(item => item.Text));
        Assert.Contains("2.8", texts);
        Assert.Contains("1/125", texts);
        Assert.Contains("400", texts);
        Assert.Contains("F", texts);
        Assert.Contains("S", texts);
        Assert.Contains("ISO", texts);
        var icons = landscapeItems.OfType<NativeLogoInfoBarItem>()
            .Where(item => item.Logo.AssetId.StartsWith("icon.camera.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, icons.Length);
        Assert.All(icons, item => {
            Assert.Equal("icon.camera.parameter-frame", item.Logo.AssetId);
            Assert.Equal(57m / 41m, item.Logo.IntrinsicSize.WidthPx / item.Logo.IntrinsicSize.HeightPx);
            Assert.True(File.Exists(item.Logo.ResourcePath));
        });
        Assert.Contains(landscapeItems.OfType<NativeLogoInfoBarItem>(), item =>
            item.Logo.AssetId.StartsWith("brand.", StringComparison.Ordinal) && item.Logo.TintColor is null);
    }

    [Fact]
    public void Missing_metadata_preserves_three_parameter_rows() {
        using var fixture = new Fixture();
        var image = new LoadedImage("sample.png", ImageFileFormat.Png, new RasterImageSize(1200, 800), null, new ImageMetadata());
        var plan = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, image).Composition;

        Assert.Equal(3, Assert.Single(plan.InfoBarPlacements).Items.OfType<NativeTextInfoBarItem>().Count(item => item.Text == "—"));
        AssertSourceSizeAndContentFit(plan, 1200, 800);
    }

    [Fact]
    public void Parameter_values_center_independently_of_logo_and_use_shared_horizontal_anchors() {
        using var fixture = new Fixture();
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            fixture.Template, Source(2400, 1600)).Composition;
        var items = Assert.Single(composition.InfoBarPlacements).Items;
        var logo = Assert.IsType<NativeLogoInfoBarItem>(items.Single(item => item.Id == "primary-logo"));
        var icons = new[] { "aperture-icon", "shutter-icon", "iso-icon" }
            .Select(id => Assert.IsType<NativeLogoInfoBarItem>(items.Single(item => item.Id == id))).ToArray();
        var values = new[] { "aperture-value", "shutter-value", "iso-value" }
            .Select(id => Assert.IsType<NativeTextInfoBarItem>(items.Single(item => item.Id == id))).ToArray();
        var measurement = fixture.Services.GetRequiredService<ITextMeasurementService>();
        var inkBounds = values.Select(value => GetInkBounds(measurement, value)).ToArray();
        var infoBounds = composition.Layout.Frame.Left.Bounds;
        var infoCenterY = infoBounds.Y + infoBounds.Height / 2d;
        var valuesCenterY = (inkBounds.Min(bounds => bounds.Y)
            + inkBounds.Max(bounds => bounds.Y + bounds.Height)) / 2d;

        Assert.Equal(infoCenterY, valuesCenterY, 5);
        Assert.All(icons, icon => Assert.Equal(icons[0].Bounds.X, icon.Bounds.X, 5));
        Assert.Equal(infoBounds.X + infoBounds.Width / 2d,
            logo.Bounds.X + logo.Bounds.Width / 2d, 5);
        var valueCenterX = inkBounds[0].X + inkBounds[0].Width / 2d;
        Assert.All(inkBounds, bounds => Assert.Equal(valueCenterX,
            bounds.X + bounds.Width / 2d, 5));
        for (var index = 0; index < icons.Length; index++) {
            Assert.Equal(icons[index].Bounds.Y + icons[index].Bounds.Height / 2d,
                inkBounds[index].Y + inkBounds[index].Height / 2d, 5);
        }
        Assert.NotEqual(values[0].Bounds.X - (icons[0].Bounds.X + icons[0].Bounds.Width),
            values[1].Bounds.X - (icons[1].Bounds.X + icons[1].Bounds.Width));
        var parameterGap = icons[1].Bounds.Y - (icons[0].Bounds.Y + icons[0].Bounds.Height);
        var bar = Assert.Single(fixture.Template.InfoBars);
        Assert.Equal((double)bar.RowGapLogical * 2.4d, parameterGap, 4);
        var logoGap = icons[0].Bounds.Y - (logo.Bounds.Y + logo.Bounds.Height);
        var minimumLogoGap = (double)bar.Layout!.HeaderGapLogical * 2.4d;
        var reservedLogoHeight = 75d * (1d + (double)bar.LogoScalePercent / 100d) * 2.4d;
        // The header keeps its complete envelope while its artwork is aligned
        // and fitted inside it. Padding must never consume the configured gap.
        Assert.InRange(logoGap, minimumLogoGap - 0.0001d,
            minimumLogoGap + Math.Max(0d, reservedLogoHeight - logo.Bounds.Height) + 0.0001d);
        Assert.True(logo.Bounds.Y >= infoBounds.Y);
    }

    [Theory]
    [InlineData("start", 0d)]
    [InlineData("center", 0.5d)]
    [InlineData("end", 1d)]
    public void Header_alignment_moves_only_the_header(string alignment, double fraction) {
        using var fixture = new Fixture();
        var source = Source(1600, 2400);
        var original = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, source).Composition;
        var template = WithConfiguration(fixture, root => root["infoBars"]![0]!["layout"]!["headerAlignment"] = alignment);
        var shifted = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, source).Composition;
        var originalItems = Assert.Single(original.InfoBarPlacements).Items;
        var shiftedItems = Assert.Single(shifted.InfoBarPlacements).Items;
        var logo = shiftedItems.Single(item => item.Id == "primary-logo");
        var info = shifted.Layout.Frame.Left.Bounds;
        var padding = (double)template.InfoBars[0].Layout!.PaddingLogical * 2.4d;

        Assert.Equal(original.Layout.CanvasSize, shifted.Layout.CanvasSize);
        Assert.Equal(info.X + padding + (info.Width - 2d * padding - logo.Bounds.Width) * fraction, logo.Bounds.X, 5);
        foreach (var item in originalItems.Where(item => item.Id != "primary-logo")) {
            Assert.Equal(item.Bounds, shiftedItems.Single(shiftedItem => shiftedItem.Id == item.Id).Bounds);
        }
        AssertSourceSizeAndContentFit(shifted, 1600, 2400);
    }

    [Fact]
    public void Standard_row_and_column_gaps_change_spacing_without_rescaling_text() {
        using var fixture = new Fixture();
        var source = Source(2400, 1600);
        var original = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, source).Composition;
        var template = WithConfiguration(fixture, root => {
            root["infoBars"]![0]!["itemGapLogical"] = 90;
            root["infoBars"]![0]!["rowGapLogical"] = 80;
        });
        var changed = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, source).Composition;
        var before = Assert.Single(original.InfoBarPlacements).Items;
        var after = Assert.Single(changed.InfoBarPlacements).Items;
        var icons = after.OfType<NativeLogoInfoBarItem>().Where(item => item.Id.EndsWith("-icon", StringComparison.Ordinal)).ToArray();
        Assert.Equal(80d * 2.4d, icons[1].Bounds.Y - icons[0].Bounds.Y - icons[0].Bounds.Height, 4);
        var metrics = fixture.Services.GetRequiredService<ITextMeasurementService>();
        var values = after.OfType<NativeTextInfoBarItem>().Where(item => item.Id.EndsWith("-value", StringComparison.Ordinal)).ToArray();
        var leftmostInk = values.Select(item => GetInkBounds(metrics, item).X).Min();
        Assert.Equal(90d * 2.4d, leftmostInk - icons[0].Bounds.X - icons[0].Bounds.Width, 4);
        foreach (var value in values) {
            Assert.Equal(Assert.IsType<NativeTextInfoBarItem>(before.Single(item => item.Id == value.Id)).FontSizePx, value.FontSizePx);
        }
        AssertSourceSizeAndContentFit(changed, 2400, 1600);
    }

    [Fact]
    public void Text_header_uses_visible_ink_for_centering_and_keeps_italic_bounds_inside_with_zero_padding() {
        using var fixture = new Fixture();
        var template = WithConfiguration(fixture, root => {
            root["infoBars"]![0]!["layout"]!["paddingLogical"] = 0;
            root["infoBars"]![0]!["items"]![0] = JsonNode.Parse("""
                {"type":"text","id":"primary-logo","order":0,"row":0,"column":"left",
                 "content":{"segments":[{"type":"literal","value":"Impression"}]},
                 "font":{"fontId":"font.italianno.regular","fontSizePt":72,"bold":true,"italic":true}}
                """);
        });
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, Source(2400, 1600)).Composition;
        var header = Assert.IsType<NativeTextInfoBarItem>(Assert.Single(composition.InfoBarPlacements).Items
            .Single(item => item.Id == "primary-logo"));
        var ink = GetInkBounds(fixture.Services.GetRequiredService<ITextMeasurementService>(), header);
        Assert.Equal(composition.Layout.Frame.Left.Bounds.Width / 2d, ink.X + ink.Width / 2d, 5);
        AssertRectContains(header.ClipBounds, ink, header.Id);
        AssertSourceSizeAndContentFit(composition, 2400, 1600);
    }

    [Fact]
    public void Right_content_side_with_zero_minimum_expands_without_rescaling_content() {
        using var fixture = new Fixture();
        var template = WithConfiguration(fixture, root => {
            root["frame"]!["right"] = root["frame"]!["left"]!.DeepClone();
            root["frame"]!["right"]!["percent"] = 0;
            root["frame"]!["left"] = JsonNode.Parse("""{"type":"border","percent":7,"color":"#00000000"}""");
        });
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, Source(1600, 2400)).Composition;
        var photo = composition.Layout.ImageBounds;
        var right = composition.Layout.Frame.Right.Bounds;
        Assert.Equal(1600, photo.Width);
        Assert.Equal(2400, photo.Height);
        Assert.Equal(photo.X + photo.Width, right.X);
        Assert.True(right.Width > 0);
        Assert.True(composition.Layout.CanvasSize.Width >= composition.Layout.CanvasSize.Height * 1.05d);
        Assert.All(Assert.Single(composition.InfoBarPlacements).Items, item => AssertRectContains(item.ClipBounds, item.Bounds, item.Id));
        var text = Assert.IsType<NativeTextInfoBarItem>(composition.InfoBarPlacements[0].Items.Single(item => item.Id == "iso-value"));
        Assert.Equal(26d * 96d / 72d * 2.4d, text.FontSizePx, 6);
    }

    [Theory]
    [InlineData("#FFFF5500")]
    [InlineData("#FFFFFFFF")]
    public void Explicit_user_color_survives_white_background_and_is_inherited_by_label_and_frame(string color) {
        using var fixture = new Fixture();
        var expected = ArgbColor.Parse(color);
        var template = fixture.Services.GetRequiredService<EffectiveTemplateBuilder>().Build(fixture.Loaded.Template,
            new RuntimeTemplateOverrides {
                BackgroundModeOverride = BackgroundMode.White,
                InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "left-info",
                    Items = [new InfoBarItemRuntimeOverride { ItemId = "iso-value", Color = expected }],
                }],
            });
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, Source(2400, 1600)).Composition;
        var items = Assert.Single(composition.InfoBarPlacements).Items;
        Assert.Equal(expected, Assert.IsType<NativeTextInfoBarItem>(items.Single(item => item.Id == "iso-value")).Color);
        Assert.Equal(expected, Assert.IsType<NativeTextInfoBarItem>(items.Single(item => item.Id == "iso-icon.label")).Color);
        Assert.Equal(expected, Assert.IsType<NativeLogoInfoBarItem>(items.Single(item => item.Id == "iso-icon")).Logo.TintColor);
        Assert.Equal(ArgbColor.Parse("#FF000000"), Assert.IsType<NativeTextInfoBarItem>(items.Single(item => item.Id == "aperture-value")).Color);
    }

    [Theory]
    [InlineData(22)]
    [InlineData(72)]
    public void Long_user_values_expand_the_canvas_without_clipping_or_enlarging_other_content(int fontSize) {
        using var fixture = new Fixture();
        var source = Source(4080, 3060);
        var original = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, source).Composition;
        const string customValue = "CUSTOM EXPOSURE VALUE 1234567890 / CAMERA PROFILE";
        var effective = fixture.Services.GetRequiredService<EffectiveTemplateBuilder>().Build(
            fixture.Loaded.Template, new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "left-info",
                    Items = [new InfoBarItemRuntimeOverride {
                        ItemId = "iso-value", FontSizePt = fontSize,
                        ContentOverride = new TextContent { Segments = [new LiteralText { Value = customValue }] },
                    }],
                }],
            });
        var expanded = fixture.Builder.CreatePreviewCompositionWithDiagnostics(effective, source).Composition;

        Assert.True(expanded.Layout.CanvasSize.Width > original.Layout.CanvasSize.Width);
        AssertSourceSizeAndContentFit(expanded, 4080, 3060);
        var originalItems = Assert.Single(original.InfoBarPlacements).Items;
        var expandedItems = Assert.Single(expanded.InfoBarPlacements).Items;
        var value = Assert.IsType<NativeTextInfoBarItem>(expandedItems.Single(item => item.Id == "iso-value"));
        Assert.Equal(customValue, value.Text);
        foreach (var id in new[] { "primary-logo", "aperture-value" }) {
            var before = originalItems.Single(item => item.Id == id);
            var after = expandedItems.Single(item => item.Id == id);
            Assert.Equal(before.Bounds.Width, after.Bounds.Width, 5);
            Assert.Equal(before.Bounds.Height, after.Bounds.Height, 5);
        }
        var parameterFrames = new[] { "aperture-icon", "shutter-icon", "iso-icon" }
            .Select(id => expandedItems.Single(item => item.Id == id)).ToArray();
        Assert.All(parameterFrames, frame => {
            Assert.Equal(parameterFrames[0].Bounds.Width, frame.Bounds.Width, 5);
            Assert.Equal(parameterFrames[0].Bounds.Height, frame.Bounds.Height, 5);
            Assert.True(frame.Bounds.Width >= originalItems.Single(item => item.Id == frame.Id).Bounds.Width);
        });
        Assert.Equal(original.Photo, expanded.Photo);
    }

    [Fact]
    public void Background_editor_exposes_configured_modes_and_default_foreground_follows_background() {
        using var fixture = new Fixture();
        var capability = Assert.Single(fixture.Loaded.Capabilities,
            item => item.PropertyKey is BackgroundModeKey);
        Assert.Equal(CapabilityMode.Editable, capability.Mode);
        Assert.Equal([BackgroundMode.White, BackgroundMode.Blurry],
            capability.AllowedBackgroundModes);

        foreach (var mode in new[] { BackgroundMode.White, BackgroundMode.Blurry, BackgroundMode.Black }) {
            var effective = fixture.Services.GetRequiredService<EffectiveTemplateBuilder>().Build(
                fixture.Loaded.Template, new RuntimeTemplateOverrides { BackgroundModeOverride = mode });
            var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
                effective, Source(2400, 1600)).Composition;
            AssertSourceSizeAndContentFit(composition, 2400, 1600);
            Assert.Equal(mode == BackgroundMode.Blurry ? NativeBackgroundMode.Image : NativeBackgroundMode.Solid,
                composition.Background.Mode);
            Assert.Equal(mode switch {
                BackgroundMode.White => new ArgbColor(255, 255, 255, 255),
                BackgroundMode.Black => new ArgbColor(255, 0, 0, 0),
                _ => (ArgbColor?)null,
            }, composition.Background.SolidColor);
            var expectedForeground = mode == BackgroundMode.White
                ? new ArgbColor(255, 0, 0, 0)
                : new ArgbColor(255, 255, 255, 255);
            var items = Assert.Single(composition.InfoBarPlacements).Items;
            Assert.All(items.OfType<NativeTextInfoBarItem>(), item => Assert.Equal(expectedForeground, item.Color));
            Assert.All(items.OfType<NativeLogoInfoBarItem>().Where(item => item.Id != "primary-logo"),
                item => Assert.Equal(expectedForeground, item.Logo.TintColor));
            Assert.Null(Assert.IsType<NativeLogoInfoBarItem>(items.Single(item => item.Id == "primary-logo")).Logo.TintColor);
        }
    }

    [Theory]
    [InlineData("brand.xiaomi", BackgroundMode.Blurry)]
    [InlineData("brand.xiaomi", BackgroundMode.White)]
    [InlineData("brand.nikon", BackgroundMode.Blurry)]
    [InlineData("brand.nikon", BackgroundMode.White)]
    [InlineData("brand.dji", BackgroundMode.Blurry)]
    [InlineData("brand.sony.alpha", BackgroundMode.White)]
    public void Switching_registered_brands_preserves_the_selected_asset_and_its_colors(
        string assetId, BackgroundMode background) {
        using var fixture = new Fixture();
        var edit = fixture.Services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            fixture.Loaded.Template,
            new RuntimeTemplateOverrides { BackgroundModeOverride = background },
            fixture.Loaded.Capabilities, 0,
            new PropertyEditCommand(new LogoSourceKey(1), new LogoSourceValue(LogoSource.Registered(assetId))));

        Assert.True(edit.Status == PropertyEditStatus.Committed, edit.Error ?? edit.Status.ToString());
        var plan = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            edit.CandidateEffectiveTemplate!, Source(1200, 800)).Composition;
        var logo = Assert.IsType<NativeLogoInfoBarItem>(Assert.Single(plan.InfoBarPlacements).Items
            .Single(item => item.Id == "primary-logo"));
        Assert.Equal(assetId, logo.Logo.AssetId);
        Assert.Null(logo.Logo.TintColor);
    }

    [Theory]
    [InlineData("brand.xiaomi", 200, 50, 180, 60)]
    [InlineData("brand.nikon", 180, 180, 255, 140)]
    public void Native_preview_and_export_keep_colored_logos_when_photo_make_is_different(
        string assetId, int minimumRed, int minimumGreen, int maximumGreen, int maximumBlue) {
        using var fixture = new Fixture();
        const int width = 360;
        const int height = 240;
        var input = Path.Combine(fixture.DirectoryPath, "logo-source.png");
        var output = Path.Combine(fixture.DirectoryPath, "logo-export.png");
        using (var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul)) {
            using (var buffer = bitmap.Lock()) {
                for (var y = 0; y < height; y++) {
                    for (var x = 0; x < width; x++) {
                        Marshal.WriteInt32(buffer.Address, y * buffer.RowBytes + x * 4, unchecked((int)0xff304050));
                    }
                }
            }
            bitmap.Save(input, PngBitmapEncoderOptions.Default);
        }
        var source = new LoadedImage(input, ImageFileFormat.Png,
            new RasterImageSize(width, height), null, Source(width, height).Metadata);
        var edit = fixture.Services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            fixture.Loaded.Template, new RuntimeTemplateOverrides(), fixture.Loaded.Capabilities, 0,
            new PropertyEditCommand(new LogoSourceKey(1), new LogoSourceValue(LogoSource.Registered(assetId))));
        Assert.True(edit.Status == PropertyEditStatus.Committed, edit.Error ?? edit.Status.ToString());
        var template = edit.CandidateEffectiveTemplate!;
        var request = fixture.Builder.Create(template, source, new NativeOutputImage(output, NativeImageFormat.Png));
        var logo = Assert.IsType<NativeLogoInfoBarItem>(Assert.Single(request.Composition.InfoBarPlacements).Items
            .Single(item => item.Id == "primary-logo"));
        Assert.Equal(assetId, logo.Logo.AssetId);
        fixture.Services.GetRequiredService<NativeImageExportWriter>().Write(request, 1);
        using var exported = new Bitmap(output);
        using var preview = fixture.Services.GetRequiredService<NativePreviewBitmapRenderer>().Render(template, source,
            cancellationToken: TestContext.Current.CancellationToken);

        foreach (var bitmap in new Bitmap[] { exported, preview }) {
            var pixels = ReadPixels(bitmap);
            var coloredPixels = 0;
            for (var y = (int)Math.Ceiling(logo.Bounds.Y); y < Math.Floor(logo.Bounds.Y + logo.Bounds.Height); y++) {
                for (var x = (int)Math.Ceiling(logo.Bounds.X); x < Math.Floor(logo.Bounds.X + logo.Bounds.Width); x++) {
                    var offset = (y * bitmap.PixelSize.Width + x) * 4;
                    if (pixels[offset + 2] >= minimumRed
                        && pixels[offset + 1] >= minimumGreen && pixels[offset + 1] <= maximumGreen
                        && pixels[offset] <= maximumBlue) {
                        coloredPixels++;
                    }
                }
            }
            Assert.True(coloredPixels > logo.Bounds.Width * logo.Bounds.Height / 10d,
                $"{assetId} lost its source colors in the rendered logo bounds.");
        }
    }

    [Fact]
    public void Exif_rotation_is_applied_before_the_source_size_canvas_is_resolved() {
        using var fixture = new Fixture();
        var source = new LoadedImage("rotated.jpg", ImageFileFormat.Jpeg,
            new RasterImageSize(2400, 1600), null, new ImageMetadata { Orientation = 6 });
        var oriented = PreviewImageGeometry.CreateOrientedVariant(source);
        var geometry = new TemplateGeometryResolver().Resolve(fixture.Template, oriented.PixelSize);

        Assert.Equal(new RasterImageSize(1600, 2400), oriented.PixelSize);
        Assert.Equal(1600, geometry.ImageBounds.Width);
        Assert.Equal(2400, geometry.ImageBounds.Height);
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, oriented).Composition;
        AssertSourceSizeAndContentFit(composition, 1600, 2400);
    }

    [Fact]
    public void Near_square_portrait_proxy_keeps_the_original_orientation_and_design_ratio() {
        using var fixture = new Fixture();
        var original = Source(4095, 4096);
        var proxy = new LoadedImage("proxy.png", ImageFileFormat.Png,
            new RasterImageSize(2048, 2048), null, original.Metadata) {
            LayoutReferenceSize = original.PixelSize,
        };
        var originalPlan = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, original).Composition;
        var proxyPlan = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, proxy).Composition;
        var originalRight = originalPlan.Layout.CanvasSize.Width
            - originalPlan.Layout.ImageBounds.X - originalPlan.Layout.ImageBounds.Width;
        var proxyRight = proxyPlan.Layout.CanvasSize.Width
            - proxyPlan.Layout.ImageBounds.X - proxyPlan.Layout.ImageBounds.Width;

        Assert.InRange(Math.Abs(originalRight / 2d - proxyRight), 0d, 1d);
        Assert.Equal(original.PixelSize, PreviewImageGeometry.CreateOrientedVariant(proxy).LayoutReferenceSize);
        AssertSourceSizeAndContentFit(proxyPlan, 2048, 2048);
    }

    [Fact]
    public void Thumbnail_uses_the_formal_native_composition() {
        using var fixture = new Fixture();
        var request = fixture.Services.GetRequiredService<TemplateThumbnailRequestFactory>().CreateForPreset(fixture.Loaded);
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            request.Template, TemplateThumbnailSample.Image).Composition;
        using var thumbnail = fixture.Services.GetRequiredService<TemplateThumbnailRenderer>().Render(request);

        Assert.Equal(384, thumbnail.PixelSize.Width);
        Assert.InRange(Math.Abs(thumbnail.PixelSize.Height - 384d * composition.Layout.CanvasSize.Height
            / composition.Layout.CanvasSize.Width), 0d, 1d);
        Assert.Contains(Assert.Single(composition.InfoBarPlacements).Items.OfType<NativeLogoInfoBarItem>(),
            item => item.Logo.AssetId == "brand.nikon");
    }

    [Fact]
    public async Task Browser_lists_the_new_preset_and_saves_a_child_with_the_same_layout() {
        using var fixture = new Fixture();
        var host = fixture.Services.GetRequiredService<MainViewModel>();
        var browser = host.TemplateBrowser;
        await browser.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.Contains(browser.Groups, group => group.PresetId == "classic-camera");
        var group = Assert.Single(browser.Groups, group => group.PresetId == "impression-frame");
        group.Preset!.SelectCommand.Execute(null);
        Assert.Equal("impression-frame", host.ActiveTemplateEntryId);
        Assert.False(group.IsExpanded);
        browser.SaveAsCommand.Execute(null);
        browser.NameInput = "My impression frame";
        await browser.ConfirmCommand.ExecuteAsync(null);

        Assert.False(browser.HasDialogError);
        Assert.False(browser.IsDialogOpen);
        var child = Assert.Single(group.Children);
        Assert.Equal("impression-frame", child.PresetId);
        Assert.Equal("My impression frame", child.Name);
        Assert.Equal(child.Id, host.ActiveTemplateEntryId);
        var stored = await fixture.Services.GetRequiredService<IUserTemplateRepository>()
            .LoadAsync(child.Id, TestContext.Current.CancellationToken);
        Assert.Equal(7, stored.BaseTemplateSnapshot.FormatVersion);
        Assert.Equal(fixture.Template.Canvas.PhotoCornerRadiusLogical, stored.BaseTemplateSnapshot.Canvas.PhotoCornerRadiusLogical);
        Assert.Equal(fixture.Template.Canvas.MinimumAspectRatio, stored.BaseTemplateSnapshot.Canvas.MinimumAspectRatio);
        Assert.Equal(FrameSizing.Content, stored.BaseTemplateSnapshot.Frame.Left.Sizing);
        Assert.Equal(JsonSerializer.Serialize(fixture.Template.InfoBars[0].Layout),
            JsonSerializer.Serialize(stored.BaseTemplateSnapshot.InfoBars[0].Layout));
        Assert.Equal(3, stored.BaseTemplateSnapshot.InfoBars.SelectMany(bar => bar.Items).OfType<IconInfoBarItem>().Count());
    }

    [Theory]
    [InlineData(360, 240, false)]
    [InlineData(240, 360, false)]
    [InlineData(360, 240, true)]
    public void Native_export_and_preview_keep_source_pixels_and_use_the_same_canvas(int width, int height, bool multiline) {
        using var fixture = new Fixture();
        var template = multiline
            ? fixture.Services.GetRequiredService<EffectiveTemplateBuilder>().Build(fixture.Loaded.Template,
                new RuntimeTemplateOverrides { InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "left-info", Items = [new InfoBarItemRuntimeOverride {
                        ItemId = "iso-value", FontSizePt = 72,
                        ContentOverride = new TextContent { Segments = [new LiteralText { Value = "ISO 400\nCustom value\nThird line" }] },
                    }],
                }] })
            : fixture.Template;
        var input = Path.Combine(fixture.DirectoryPath, "source.png");
        var output = Path.Combine(fixture.DirectoryPath, "export.png");
        using (var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul)) {
            using (var buffer = bitmap.Lock()) {
                for (var y = 0; y < height; y++) {
                    for (var x = 0; x < width; x++) {
                        System.Runtime.InteropServices.Marshal.WriteInt32(buffer.Address, y * buffer.RowBytes + x * 4,
                            unchecked((int)0xff000000) | ((x * 255 / width) << 16) | ((y * 255 / height) << 8) | 80);
                    }
                }
            }
            bitmap.Save(input, PngBitmapEncoderOptions.Default);
        }
        var source = new LoadedImage(input, ImageFileFormat.Png, new RasterImageSize(width, height), null, Source(width, height).Metadata);
        var request = fixture.Builder.Create(template, source, new NativeOutputImage(output, NativeImageFormat.Png));
        fixture.Services.GetRequiredService<NativeImageExportWriter>().Write(request, 1);
        using var result = new Bitmap(output);
        using var preview = fixture.Services.GetRequiredService<NativePreviewBitmapRenderer>().Render(template, source,
            cancellationToken: TestContext.Current.CancellationToken);
        using var original = new Bitmap(input);

        var composition = request.Composition;
        AssertSourceSizeAndContentFit(composition, width, height);
        if (multiline) {
            var items = Assert.Single(composition.InfoBarPlacements).Items;
            var textItems = items.OfType<NativeTextInfoBarItem>().ToArray();
            var values = textItems.Where(item => !item.Id.EndsWith(".label", StringComparison.Ordinal)).ToArray();
            Assert.Equal(8, textItems.Length);
            Assert.Equal(5, values.Length);
            Assert.Contains(textItems, item => item.Text == "Third line");
            var metrics = fixture.Services.GetRequiredService<ITextMeasurementService>();
            var ink = values.Select(item => GetInkBounds(metrics, item)).ToArray();
            var valueCenterY = (ink.Min(bounds => bounds.Y) + ink.Max(bounds => bounds.Y + bounds.Height)) / 2d;
            Assert.Equal(composition.Layout.CanvasSize.Height / 2d, valueCenterY, 5);
            Assert.All(textItems, item => AssertRectContains(item.ClipBounds, GetInkBounds(metrics, item), item.Id));
            Assert.True(composition.Layout.CanvasSize.Height > height * 1.2d);
        }
        Assert.Equal(new PixelSize(composition.Layout.CanvasSize.Width, composition.Layout.CanvasSize.Height), result.PixelSize);
        Assert.Equal(result.PixelSize, preview.PixelSize);
        var sourcePixels = ReadPixels(original);
        var exportPixels = ReadPixels(result);
        var previewPixels = ReadPixels(preview);
        var photo = composition.Layout.ImageBounds;
        // Sample the interior, where the rounded-corner mask does not modify
        // the source. A contained/downsampled photo cannot pass this check.
        foreach (var x in new[] { width / 4, width / 2, width * 3 / 4 }) {
            foreach (var y in new[] { height / 4, height / 2, height * 3 / 4 }) {
                var sourceOffset = (y * width + x) * 4;
                var outputOffset = ((photo.Y + y) * result.PixelSize.Width + photo.X + x) * 4;
                for (var channel = 0; channel < 4; channel++) {
                    Assert.Equal(sourcePixels[sourceOffset + channel], exportPixels[outputOffset + channel]);
                    Assert.Equal(exportPixels[outputOffset + channel], previewPixels[outputOffset + channel]);
                }
            }
        }
    }

    [Fact]
    public void Content_editors_preserve_value_only_format_when_rebuilding_tokens() {
        var field = new MetadataField { Source = "exposure.iso", ValueFormat = "valueOnly" };
        using var draft = new ContentDraftTokenViewModel(field, _ => { }, (_, _) => { }, () => { });
        using var token = new ContentTokenEditorViewModel(field, _ => { }, (_, _) => { }, () => { });

        Assert.Equal("valueOnly", Assert.IsType<MetadataField>(draft.BuildSegment()).ValueFormat);
        Assert.Equal("valueOnly", Assert.IsType<MetadataField>(token.BuildSegment()).ValueFormat);
    }

    private static EffectiveTemplate WithConfiguration(Fixture fixture, Action<JsonNode> change) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(fixture.Loaded.Template))!;
        change(root);
        return fixture.Services.GetRequiredService<EffectiveTemplateBuilder>().Build(serializer.Deserialize(root.ToJsonString()));
    }

    private static LoadedImage Source(int width, int height) => new("sample.png", ImageFileFormat.Png,
        new RasterImageSize(width, height), null, new ImageMetadata {
            CameraMake = "SONY", CameraModel = "ILCE-7M4", Aperture = 2.8,
            ShutterSpeedSeconds = 1m / 125m, Iso = 400,
        });

    private static ContentPixelRect GetInkBounds(ITextMeasurementService service, NativeTextInfoBarItem item) {
        var metrics = service.Measure(item.FontPath, item.Text, item.FontSizePx, item.FontFaceIndex,
            item.SyntheticItalic, item.SyntheticBold);
        var ink = metrics.InkBounds;
        return new ContentPixelRect(item.Bounds.X + ink.LeftPx,
            item.Bounds.Y + metrics.AscenderPx + ink.TopPx, ink.WidthPx, ink.HeightPx);
    }

    private static void AssertSourceSizeAndContentFit(NativeCompositionPlan composition, int width, int height) {
        var canvas = composition.Layout.CanvasSize;
        var photo = composition.Layout.ImageBounds;
        var info = composition.Layout.Frame.Left.Bounds;
        Assert.Equal(width, photo.Width);
        Assert.Equal(height, photo.Height);
        Assert.True(canvas.Width > canvas.Height);
        Assert.True(photo.X > 0 && photo.Y > 0);
        Assert.True(photo.X + photo.Width < canvas.Width);
        Assert.InRange(Math.Abs(photo.Y - (canvas.Height - photo.Y - photo.Height)), 0, 1);
        Assert.Equal(photo.X, info.Width);
        Assert.All(Assert.Single(composition.InfoBarPlacements).Items, item => {
            AssertRectContains(new ContentPixelRect(info.X, info.Y, info.Width, info.Height), item.ClipBounds, item.Id);
            AssertRectContains(item.ClipBounds, item.Bounds, item.Id);
        });
    }

    private static void AssertRectContains(ContentPixelRect outer, ContentPixelRect inner, string itemId) {
        const double tolerance = 0.01d;
        Assert.True(double.IsFinite(inner.X) && double.IsFinite(inner.Y)
            && double.IsFinite(inner.Width) && double.IsFinite(inner.Height), $"{itemId} has non-finite bounds.");
        Assert.True(inner.Width > 0d && inner.Height > 0d, $"{itemId} has empty bounds.");
        Assert.True(inner.X >= outer.X - tolerance && inner.Y >= outer.Y - tolerance
            && inner.X + inner.Width <= outer.X + outer.Width + tolerance
            && inner.Y + inner.Height <= outer.Y + outer.Height + tolerance,
            $"{itemId}: {inner} is outside {outer}.");
    }

    private static byte[] ReadPixels(Bitmap bitmap) {
        var stride = checked(bitmap.PixelSize.Width * 4);
        var pixels = new byte[checked(stride * bitmap.PixelSize.Height)];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try {
            bitmap.CopyPixels(new Avalonia.PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                pin.AddrOfPinnedObject(), pixels.Length, stride);
            return pixels;
        }
        finally {
            pin.Free();
        }
    }

    private sealed class Fixture : IDisposable {
        public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), "watermark-impression-tests", Guid.NewGuid().ToString("N"));
        public ServiceProvider Services { get; }
        public TemplateLoadResult Loaded { get; }
        public EffectiveTemplate Template { get; }
        public NativeRenderRequestBuilder Builder => Services.GetRequiredService<NativeRenderRequestBuilder>();

        public Fixture() {
            Directory.CreateDirectory(DirectoryPath);
            Services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton(new UserTemplateStoreOptions { DirectoryPath = Path.Combine(DirectoryPath, "user-templates") })
                .AddSingleton<IUserTemplateRepository, UserTemplateRepository>()
                .AddSingleton<UserTemplateService>()
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .BuildServiceProvider();
            Loaded = Services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "impression_frame", "template.json"));
            Template = Services.GetRequiredService<EffectiveTemplateBuilder>().Build(Loaded.Template);
        }

        public void Dispose() {
            Services.Dispose();
            Directory.Delete(DirectoryPath, recursive: true);
        }
    }
}
