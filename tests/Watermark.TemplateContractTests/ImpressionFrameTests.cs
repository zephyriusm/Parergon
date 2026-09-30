using Microsoft.Extensions.DependencyInjection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Watermark.App.Models.Images;
using Watermark.App.Models.Native;
using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services;
using Watermark.App.Services.Native;
using Watermark.App.Services.Rendering;
using Watermark.App.Services.Templates;
using Watermark.App.Services.Localization;
using Watermark.App.ViewModels;
using Xunit;

namespace Watermark.TemplateContractTests;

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

        Assert.NotNull(fixture.Template.Canvas.FixedLayout!.SourceSize);
        Assert.Equal(geometry.CanvasSize, resolver.ResolveCanvasSize(fixture.Template, new RasterImageSize(width, height)));
        Assert.Equal(width, geometry.ImageBounds.Width);
        Assert.Equal(height, geometry.ImageBounds.Height);
        AssertSourceSizeAndContentFit(composition, width, height);
        // Degenerate aspect ratios must remain finite without a near-zero
        // denominator producing an impractically tall design canvas.
        Assert.InRange(composition.Layout.CanvasSize.Height, height + 1, height * 4);
        Assert.InRange(composition.Layout.CanvasSize.Width, width + 1, width + height * 10);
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
        var icons = landscapeItems.OfType<NativeLogoInfoBarItem>()
            .Where(item => item.Logo.AssetId.StartsWith("icon.camera.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, icons.Length);
        Assert.All(icons, item => {
            Assert.Equal(57m / 41m, item.Logo.IntrinsicSize.WidthPx / item.Logo.IntrinsicSize.HeightPx);
            Assert.True(File.Exists(item.Logo.ResourcePath));
        });
        Assert.Contains(landscapeItems.OfType<NativeLogoInfoBarItem>(), item =>
            item.Logo.AssetId.StartsWith("brand.", StringComparison.Ordinal) && item.Logo.TintColor == new ArgbColor(255, 255, 255, 255));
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
        var logoBottomInsetPercent = fixture.Template.Canvas.FixedLayout!.InfoLayout!.LogoBottomInsetPercent;
        var opticalLogoBottom = logo.Bounds.Y + logo.Bounds.Height * (1d - (double)logoBottomInsetPercent / 100d);
        var logoGap = icons[0].Bounds.Y - opticalLogoBottom;
        Assert.Equal(parameterGap * (double)fixture.Template.Canvas.FixedLayout.InfoLayout.LogoGapMultiplier,
            logoGap, 4);
        Assert.True(logo.Bounds.Y >= infoBounds.Y);
    }

    [Theory]
    [InlineData(45)]
    [InlineData(55)]
    public void Independent_logo_anchor_moves_only_the_logo_when_the_existing_region_has_space(int centerPercent) {
        using var fixture = new Fixture();
        var source = Source(1600, 2400);
        var original = fixture.Builder.CreatePreviewCompositionWithDiagnostics(fixture.Template, source).Composition;
        var shifted = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            WithLogoPosition(fixture, centerPercent), source).Composition;
        var originalItems = Assert.Single(original.InfoBarPlacements).Items;
        var shiftedItems = Assert.Single(shifted.InfoBarPlacements).Items;
        var logo = shiftedItems.Single(item => item.Id == "primary-logo");
        var originalLogo = originalItems.Single(item => item.Id == "primary-logo");
        var info = shifted.Layout.Frame.Left.Bounds;

        Assert.Equal(original.Layout.CanvasSize, shifted.Layout.CanvasSize);
        Assert.Equal(original.Layout.ImageBounds, shifted.Layout.ImageBounds);
        Assert.Equal(info.X + info.Width * centerPercent / 100d,
            logo.Bounds.X + logo.Bounds.Width / 2d, 5);
        Assert.NotEqual(originalLogo.Bounds.X, logo.Bounds.X);
        Assert.Equal(originalLogo.Bounds.Y, logo.Bounds.Y);
        Assert.Equal(originalLogo.Bounds.Width, logo.Bounds.Width);
        Assert.Equal(originalLogo.Bounds.Height, logo.Bounds.Height);
        foreach (var item in originalItems.Where(item => item.Id != "primary-logo")) {
            Assert.Equal(item.Bounds, shiftedItems.Single(shiftedItem => shiftedItem.Id == item.Id).Bounds);
        }
        AssertSourceSizeAndContentFit(shifted, 1600, 2400);
    }

    [Theory]
    [InlineData(45)]
    [InlineData(50)]
    [InlineData(55)]
    public void Fixed_contain_layout_can_position_the_logo_without_moving_parameter_rows(int centerPercent) {
        using var fixture = new Fixture();
        var source = Source(2400, 1600);
        var original = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            WithLogoPosition(fixture, null, sourceSize: false), source).Composition;
        var shifted = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            WithLogoPosition(fixture, centerPercent, sourceSize: false), source).Composition;
        var originalItems = Assert.Single(original.InfoBarPlacements).Items;
        var shiftedItems = Assert.Single(shifted.InfoBarPlacements).Items;
        var logo = shiftedItems.Single(item => item.Id == "primary-logo");
        var originalLogo = originalItems.Single(item => item.Id == "primary-logo");

        Assert.Equal(original.Layout.CanvasSize, shifted.Layout.CanvasSize);
        Assert.Equal(original.Layout.ImageBounds, shifted.Layout.ImageBounds);
        Assert.Equal(logo.ClipBounds.X + logo.ClipBounds.Width * centerPercent / 100d,
            logo.Bounds.X + logo.Bounds.Width / 2d, 5);
        Assert.Equal(originalLogo.Bounds.Y, logo.Bounds.Y);
        Assert.Equal(originalLogo.Bounds.Width, logo.Bounds.Width);
        Assert.Equal(originalLogo.Bounds.Height, logo.Bounds.Height);
        AssertRectContains(logo.ClipBounds, logo.Bounds, logo.Id);
        foreach (var item in originalItems.Where(item => item.Id != "primary-logo")) {
            Assert.Equal(item.Bounds, shiftedItems.Single(shiftedItem => shiftedItem.Id == item.Id).Bounds);
        }
    }

    [Theory]
    [InlineData(10, 20)]
    [InlineData(90, 20)]
    [InlineData(20, 160)]
    [InlineData(80, 160)]
    public void Independent_logo_anchor_expands_information_region_to_keep_the_full_logo_inside(int centerPercent, int logoHeight) {
        using var fixture = new Fixture();
        var template = WithLogoPosition(fixture, centerPercent, logoHeight);
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, Source(2400, 1600)).Composition;
        var logo = Assert.Single(composition.InfoBarPlacements).Items.Single(item => item.Id == "primary-logo");
        var info = composition.Layout.Frame.Left.Bounds;

        Assert.Equal(info.X + info.Width * centerPercent / 100d,
            logo.Bounds.X + logo.Bounds.Width / 2d, 5);
        AssertSourceSizeAndContentFit(composition, 2400, 1600);
        var padding = 1600d * (double)template.Canvas.FixedLayout!.SourceSize!.InfoPaddingPercent / 100d;
        Assert.True(logo.Bounds.X >= info.X + padding - 0.01d);
        Assert.True(logo.Bounds.X + logo.Bounds.Width <= info.X + info.Width - padding + 0.01d);
    }

    [Fact]
    public void Missing_logo_anchor_preserves_legacy_shared_left_boundary() {
        using var fixture = new Fixture();
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            WithLogoPosition(fixture, null), Source(2400, 1600)).Composition;
        var items = Assert.Single(composition.InfoBarPlacements).Items;

        Assert.Equal(items.Single(item => item.Id == "primary-logo").Bounds.X,
            items.Single(item => item.Id == "aperture-icon").Bounds.X, 5);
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
        foreach (var id in new[] { "primary-logo", "aperture-icon", "shutter-icon", "iso-icon", "aperture-value" }) {
            var before = originalItems.Single(item => item.Id == id);
            var after = expandedItems.Single(item => item.Id == id);
            Assert.Equal(before.Bounds.Width, after.Bounds.Width, 5);
            Assert.Equal(before.Bounds.Height, after.Bounds.Height, 5);
        }
        Assert.Equal(original.Photo, expanded.Photo);
    }

    [Fact]
    public void Background_editor_exposes_all_three_modes_and_solid_modes_tint_the_fixed_canvas() {
        using var fixture = new Fixture();
        var capability = Assert.Single(fixture.Loaded.Capabilities,
            item => item.PropertyKey is BackgroundModeKey);
        Assert.Equal(CapabilityMode.Editable, capability.Mode);
        Assert.Equal([BackgroundMode.White, BackgroundMode.Blurry, BackgroundMode.Black],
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
                ? new ArgbColor(255, 32, 33, 36)
                : new ArgbColor(255, 255, 255, 255);
            var items = Assert.Single(composition.InfoBarPlacements).Items;
            Assert.All(items.OfType<NativeTextInfoBarItem>(), item => Assert.Equal(expectedForeground, item.Color));
            Assert.All(items.OfType<NativeLogoInfoBarItem>(), item => Assert.Equal(
                mode == BackgroundMode.White || item.Id == "primary-logo"
                    ? expectedForeground
                    : (ArgbColor?)null,
                item.Logo.TintColor));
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
    public void Thumbnail_uses_the_formal_native_fixed_composition() {
        using var fixture = new Fixture();
        var request = fixture.Services.GetRequiredService<TemplateThumbnailRequestFactory>().CreateForPreset(fixture.Loaded);
        var composition = fixture.Builder.CreatePreviewCompositionWithDiagnostics(
            request.Template, TemplateThumbnailSample.Image).Composition;
        using var thumbnail = fixture.Services.GetRequiredService<ITemplateThumbnailRenderer>().Render(request);

        Assert.Equal(384, thumbnail.PixelSize.Width);
        Assert.InRange(Math.Abs(thumbnail.PixelSize.Height - 384d * composition.Layout.CanvasSize.Height
            / composition.Layout.CanvasSize.Width), 0d, 1d);
        Assert.Contains(Assert.Single(composition.InfoBarPlacements).Items.OfType<NativeLogoInfoBarItem>(),
            item => item.Logo.AssetId == "brand.sony-alpha");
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
        Assert.Equal(6, stored.BaseTemplateSnapshot.FormatVersion);
        Assert.Equal(fixture.Template.Canvas.FixedLayout!.PhotoBounds, stored.BaseTemplateSnapshot.Canvas.FixedLayout!.PhotoBounds);
        Assert.Equal(fixture.Template.Canvas.FixedLayout.InfoLayout!.LogoGapMultiplier,
            stored.BaseTemplateSnapshot.Canvas.FixedLayout.InfoLayout!.LogoGapMultiplier);
        Assert.Equal(fixture.Template.Canvas.FixedLayout.InfoLayout.LogoBottomInsetPercent,
            stored.BaseTemplateSnapshot.Canvas.FixedLayout.InfoLayout.LogoBottomInsetPercent);
        Assert.Equal(fixture.Template.Canvas.FixedLayout.InfoLayout.LogoCenterXPercent,
            stored.BaseTemplateSnapshot.Canvas.FixedLayout.InfoLayout.LogoCenterXPercent);
        Assert.NotNull(stored.BaseTemplateSnapshot.Canvas.FixedLayout.SourceSize);
        Assert.Equal(JsonSerializer.Serialize(fixture.Template.Canvas.FixedLayout.SourceSize),
            JsonSerializer.Serialize(stored.BaseTemplateSnapshot.Canvas.FixedLayout.SourceSize));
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
        using var preview = fixture.Services.GetRequiredService<NativePreviewBitmapRenderer>().Render(template, source);
        using var original = new Bitmap(input);

        var composition = request.Composition;
        AssertSourceSizeAndContentFit(composition, width, height);
        if (multiline) {
            var items = Assert.Single(composition.InfoBarPlacements).Items;
            var textItems = items.OfType<NativeTextInfoBarItem>().ToArray();
            Assert.Equal(5, textItems.Length);
            Assert.Contains(textItems, item => item.Text == "Third line");
            var metrics = fixture.Services.GetRequiredService<ITextMeasurementService>();
            var ink = textItems.Select(item => GetInkBounds(metrics, item)).ToArray();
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

    private static EffectiveTemplate WithLogoPosition(Fixture fixture, decimal? centerPercent,
        decimal? logoHeight = null, bool sourceSize = true) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(fixture.Loaded.Template))!;
        var infoLayout = root["canvas"]!["fixedLayout"]!["infoLayout"]!.AsObject();
        if (centerPercent.HasValue) {
            infoLayout["logoCenterXPercent"] = centerPercent.Value;
        } else {
            infoLayout.Remove("logoCenterXPercent");
        }
        if (logoHeight.HasValue) {
            root["infoBars"]![0]!["items"]![0]!["logoHeightLogical"] = logoHeight.Value;
        }
        if (!sourceSize) {
            root["canvas"]!["fixedLayout"]!.AsObject().Remove("sourceSize");
        }
        return fixture.Services.GetRequiredService<EffectiveTemplateBuilder>().Build(serializer.Deserialize(root.ToJsonString()));
    }

    private static LoadedImage Source(int width, int height) => new("sample.png", ImageFileFormat.Png,
        new RasterImageSize(width, height), null, new ImageMetadata {
            CameraMake = "SONY", CameraModel = "ILCE-7M4", Aperture = 2.8,
            ShutterSpeedSeconds = 1m / 125m, Iso = 400,
        });

    private static ContentPixelRect GetInkBounds(ITextMeasurementService service, NativeTextInfoBarItem item) {
        var metrics = service.Measure(item.FontPath, item.Text, item.FontSizePx);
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
        Assert.Equal(photo.Y, canvas.Height - photo.Y - photo.Height);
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
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .BuildServiceProvider();
            Loaded = Services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "templates", "impression_frame", "template.json"));
            Template = Services.GetRequiredService<EffectiveTemplateBuilder>().Build(Loaded.Template);
        }

        public void Dispose() {
            Services.Dispose();
            Directory.Delete(DirectoryPath, recursive: true);
        }
    }
}
