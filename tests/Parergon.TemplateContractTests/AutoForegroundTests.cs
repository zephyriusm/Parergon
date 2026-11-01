using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class AutoForegroundTests {
    static AutoForegroundTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("impression_frame")]
    [InlineData("bury_frame")]
    [InlineData("card_frame")]
    [InlineData("overlay_frame")]
    public void Built_in_text_defaults_are_automatic_and_the_native_plan_preserves_that_intent(string preset) {
        using var fixture = new Fixture(preset);
        Assert.All(fixture.Loaded.Template.InfoBars, bar => {
            Assert.True(bar.AutoForeground);
            Assert.All(bar.Items.OfType<TextInfoBarItem>(), text => Assert.Null(text.Font.Color));
            Assert.All(bar.Items.OfType<CombinationInfoBarItem>().SelectMany(item => item.Items).OfType<CombinationTextInfoBarItem>(),
                text => Assert.Null(text.Font.Color));
        });
        var template = fixture.Build(new RuntimeTemplateOverrides());
        var plan = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, fixture.Source).Composition;
        var texts = plan.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>().ToArray();
        Assert.NotEmpty(texts);
        Assert.All(texts, text => Assert.True(text.AutoForeground));
        Assert.All(plan.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>(),
            logo => Assert.True(logo.Logo.AutoForeground));
        Assert.Equal(AutoForegroundPalette.Default, plan.ForegroundPalette);
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("card_frame")]
    [InlineData("bury_frame")]
    public void Default_logo_connectors_join_the_automatic_group_and_decorative_dividers_keep_their_color(string preset) {
        using var fixture = new Fixture(preset);
        var infoBar = fixture.Loaded.Template.InfoBars.Single();
        Assert.Null(infoBar.Items.OfType<ConnectorInfoBarItem>().Single().Color);
        var template = fixture.Build(new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = infoBar.Id,
                Items = [new InfoBarItemRuntimeOverride { ItemId = "logo-connector", Active = true }],
            }],
            Logos = [new LogoSourceRuntimeOverride { Slot = LogoSlot.Logo2, InfoBarId = infoBar.Id,
                ItemId = "secondary-logo", Source = LogoSource.Registered("brand.xiaomi") }],
        });
        var plan = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, fixture.Source).Composition;
        Assert.True(plan.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeConnectorInfoBarItem>().Single().AutoForeground);
        Assert.Equal(ArgbColor.Parse("#FF000000"), plan.ForegroundPalette!.Dark);
        Assert.Equal(ArgbColor.Parse("#FFFFFFFF"), plan.ForegroundPalette.Light);
        foreach (var divider in infoBar.Items.OfType<DividerInfoBarItem>()) {
            Assert.Equal(divider.Color, plan.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeDividerInfoBarItem>().Single(item => item.Id == divider.Id).Color);
        }
    }

    [Fact]
    public void Explicit_connector_color_remains_explicit_in_saved_templates() {
        using var fixture = new Fixture("classic_camera");
        var serializer = fixture.Services.GetRequiredService<TemplateJsonSerializer>();
        var root = JsonNode.Parse(serializer.Serialize(fixture.Loaded.Template))!;
        root["infoBars"]![0]!["items"]!.AsArray().Single(item => item!["type"]!.GetValue<string>() == "connector")!["color"] = "#FFFF0080";
        var template = fixture.Services.GetRequiredService<EffectiveTemplateBuilder>().Build(serializer.Deserialize(root.ToJsonString()));
        var connector = template.InfoBars.Single().Items.OfType<EffectiveConnectorInfoBarItem>().Single();
        Assert.False(connector.AutoForeground);
        Assert.Equal(ArgbColor.Parse("#FFFF0080"), connector.Color);
    }

    [Fact]
    public void Mixed_background_keeps_text_labels_and_monochrome_frames_uniform_in_preview_and_export() {
        using var fixture = new Fixture("impression_frame", mixedPhoto: true);
        var template = fixture.Build(new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Blurry });
        fixture.VerifyPreviewAndExport(template, (bitmap, plan) => {
            var pixels = ReadPixels(bitmap);
            foreach (var item in plan.InfoBarPlacements.SelectMany(bar => bar.Items)) {
                if (item is NativeTextInfoBarItem { AutoForeground: true }
                    || item is NativeLogoInfoBarItem { Logo.AutoForeground: true }) {
                    AssertColorInBounds(bitmap, pixels, item.Bounds, item.ClipBounds, AutoForegroundPalette.Default.Light,
                        item.Id, minimumContrast: 15);
                }
            }
        }, requirePixelEquality: true);
    }

    [Fact]
    public void Color_editor_shows_auto_and_restores_it_after_a_manual_color() {
        using var fixture = new Fixture("impression_frame");
        var target = new WatermarkPropertyTarget("left-info", "iso-value");
        var manual = fixture.Services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            fixture.Loaded.Template, new RuntimeTemplateOverrides(), fixture.Loaded.Capabilities, 0,
            new PropertyEditCommand(new TextColorKey(), new ColorValue(ArgbColor.Parse("#FFFF0080")), target));
        Assert.Equal(PropertyEditStatus.Committed, manual.Status);
        using var typography = new TypographyEditorViewModel(
            fixture.Services.GetRequiredService<Parergon.App.Services.Fonts.FontRegistry>(), _ => { },
            new LocalizationService("zh-CN", preferencePath: null));
        var selected = fixture.Loaded.Capabilities.First(capability => capability.PropertyKey is TextColorKey
            && capability.Target?.ItemId == "iso-value").Target!;
        Assert.True(selected.DefaultAutoForeground);
        typography.Configure(manual.CandidateEffectiveTemplate!, fixture.Loaded.Capabilities, target);
        var editor = typography.CurrentTarget!.ColorEditor!;
        Assert.False(editor.IsAutomatic);
        Assert.True(editor.IsTemplateDefaultAutomatic);
        Assert.Equal("自动", editor.TemplateDefaultLabel);
        var reset = fixture.Services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            fixture.Loaded.Template, manual.CandidateOverrides!, fixture.Loaded.Capabilities, manual.Revision!.Value,
            new PropertyEditCommand(new TextColorKey(), new ColorDefaultValue(), target));
        Assert.Equal(PropertyEditStatus.Committed, reset.Status);
        typography.Configure(reset.CandidateEffectiveTemplate!, fixture.Loaded.Capabilities, target);
        Assert.True(typography.CurrentTarget!.ColorEditor!.IsAutomatic);
        Assert.Empty(typography.CurrentTarget.ColorEditor.HexText);
        var items = fixture.Builder.CreatePreviewCompositionWithDiagnostics(reset.CandidateEffectiveTemplate!,
            fixture.Source).Composition.InfoBarPlacements.Single().Items;
        Assert.True(Assert.IsType<NativeTextInfoBarItem>(items.Single(item => item.Id == "iso-value")).AutoForeground);
        Assert.True(Assert.IsType<NativeTextInfoBarItem>(items.Single(item => item.Id == "iso-icon.label")).AutoForeground);
        Assert.True(Assert.IsType<NativeLogoInfoBarItem>(items.Single(item => item.Id == "iso-icon")).Logo.AutoForeground);
    }

    [Theory]
    [InlineData("impression_frame", BackgroundMode.Blurry, false)]
    [InlineData("impression_frame", BackgroundMode.Blurry, true)]
    [InlineData("impression_frame", BackgroundMode.White, false)]
    [InlineData("impression_frame", BackgroundMode.Black, true)]
    [InlineData("overlay_frame", BackgroundMode.White, false)]
    [InlineData("overlay_frame", BackgroundMode.White, true)]
    [InlineData("classic_camera", BackgroundMode.Black, false)]
    [InlineData("card_frame", BackgroundMode.Black, false)]
    [InlineData("bury_frame", BackgroundMode.Blurry, true)]
    public void Native_preview_and_export_choose_text_color_from_the_actual_background(
        string preset, BackgroundMode mode, bool brightPhoto) {
        using var fixture = new Fixture(preset, brightPhoto);
        var template = fixture.Build(new RuntimeTemplateOverrides {
            BackgroundModeOverride = mode,
        });
        var expected = preset == "overlay_frame" || mode == BackgroundMode.Blurry
            ? brightPhoto ? AutoForegroundPalette.Default.Dark : AutoForegroundPalette.Default.Light
            : mode == BackgroundMode.White ? AutoForegroundPalette.Default.Dark : AutoForegroundPalette.Default.Light;
        fixture.VerifyPreviewAndExport(template, (bitmap, plan) => {
            var pixels = ReadPixels(bitmap);
            foreach (var text in plan.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>()) {
                AssertColorInBounds(bitmap, pixels, text.Bounds, text.ClipBounds, expected, text.Id);
            }
        });
    }

    [Theory]
    [InlineData("brand.sony.alpha", false)]
    [InlineData("brand.sony.alpha", true)]
    [InlineData("brand.dji", false)]
    [InlineData("brand.dji", true)]
    public void Monochrome_logos_keep_their_shape_and_adapt_without_a_solid_rectangle(string assetId, bool brightPhoto) {
        using var fixture = new Fixture("impression_frame", brightPhoto);
        var template = fixture.Build(new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Blurry,
            Logos = [new LogoSourceRuntimeOverride { Slot = LogoSlot.Logo1, InfoBarId = "left-info",
                ItemId = "primary-logo", Source = LogoSource.Registered(assetId) }],
        });
        var expected = brightPhoto ? AutoForegroundPalette.Default.Dark : AutoForegroundPalette.Default.Light;
        fixture.VerifyPreviewAndExport(template, (bitmap, plan) => {
            var logo = Assert.IsType<NativeLogoInfoBarItem>(plan.InfoBarPlacements.Single().Items
                .Single(item => item.Id == "primary-logo"));
            var matched = AssertColorInBounds(bitmap, ReadPixels(bitmap), logo.Bounds, logo.ClipBounds, expected, assetId);
            Assert.True(matched < logo.Bounds.Width * logo.Bounds.Height * 0.8,
                $"{assetId} became a solid color rectangle.");
        });
    }

    [Theory]
    [InlineData("brand.xiaomi", false, 180, 40, 180)]
    [InlineData("brand.xiaomi", true, 180, 40, 180)]
    [InlineData("brand.nikon", false, 180, 180, 255)]
    [InlineData("brand.nikon", true, 180, 180, 255)]
    public void Colored_brands_keep_their_original_colors_on_both_backgrounds(
        string assetId, bool brightPhoto, int minimumRed, int minimumGreen, int maximumGreen) {
        using var fixture = new Fixture("impression_frame", brightPhoto);
        var template = fixture.Build(new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Blurry,
            Logos = [new LogoSourceRuntimeOverride { Slot = LogoSlot.Logo1, InfoBarId = "left-info",
                ItemId = "primary-logo", Source = LogoSource.Registered(assetId) }],
        });
        fixture.VerifyPreviewAndExport(template, (bitmap, plan) => {
            var logo = Assert.IsType<NativeLogoInfoBarItem>(plan.InfoBarPlacements.Single().Items
                .Single(item => item.Id == "primary-logo"));
            Assert.Equal(assetId, logo.Logo.AssetId);
            var pixels = ReadPixels(bitmap);
            var colored = 0;
            for (var y = (int)Math.Ceiling(logo.Bounds.Y); y < (int)(logo.Bounds.Y + logo.Bounds.Height); y++) {
                for (var x = (int)Math.Ceiling(logo.Bounds.X); x < (int)(logo.Bounds.X + logo.Bounds.Width); x++) {
                    var offset = (y * bitmap.PixelSize.Width + x) * 4;
                    if (pixels[offset + 2] >= minimumRed && pixels[offset + 1] >= minimumGreen
                        && pixels[offset + 1] <= maximumGreen && pixels[offset] < 140) {
                        colored++;
                    }
                }
            }
            Assert.True(colored > logo.Bounds.Width * logo.Bounds.Height * 0.1,
                $"{assetId} lost its original brand colors.");
        });
    }

    [Fact]
    public void Explicit_template_colors_keep_priority_over_automatic_foreground() {
        using var fixture = new Fixture("impression_frame");
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(fixture.Loaded.Template))!;
        var definitions = root["infoBars"]![0]!["items"]!.AsArray();
        definitions.Single(item => item!["id"]!.GetValue<string>() == "iso-value")!["font"]!["color"] = "#FF123456";
        definitions.Single(item => item!["id"]!.GetValue<string>() == "primary-logo")!["tintColor"] = "#FF123456";
        var template = fixture.Services.GetRequiredService<EffectiveTemplateBuilder>()
            .Build(serializer.Deserialize(root.ToJsonString()));
        var items = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, fixture.Source)
            .Composition.InfoBarPlacements.Single().Items;
        var text = Assert.IsType<NativeTextInfoBarItem>(items.Single(item => item.Id == "iso-value"));
        var logo = Assert.IsType<NativeLogoInfoBarItem>(items.Single(item => item.Id == "primary-logo"));
        Assert.False(text.AutoForeground);
        Assert.False(logo.Logo.AutoForeground);
        Assert.Equal(ArgbColor.Parse("#FF123456"), text.Color);
        Assert.Equal(text.Color, logo.Logo.TintColor);
    }

    [Fact]
    public void Manual_color_wins_for_values_labels_and_parameter_frames_on_dark_background() {
        using var fixture = new Fixture("impression_frame");
        var pink = ArgbColor.Parse("#FFFF0080");
        var template = fixture.Build(new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Blurry,
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "left-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "iso-value", Color = pink }],
            }],
        });
        fixture.VerifyPreviewAndExport(template, (bitmap, plan) => {
            var pixels = ReadPixels(bitmap);
            foreach (var id in new[] { "iso-value", "iso-icon.label", "iso-icon" }) {
                var item = plan.InfoBarPlacements.Single().Items.Single(item => item.Id == id);
                AssertColorInBounds(bitmap, pixels, item.Bounds, item.ClipBounds, pink, id);
                if (item is NativeTextInfoBarItem text) {
                    Assert.False(text.AutoForeground);
                } else {
                    Assert.False(Assert.IsType<NativeLogoInfoBarItem>(item).Logo.AutoForeground);
                }
            }
        });
    }

    private static int AssertColorInBounds(Bitmap bitmap, byte[] pixels, ContentPixelRect bounds,
        ContentPixelRect clip, ArgbColor expected, string id, int minimumContrast = 30) {
        var matched = 0;
        var left = (int)Math.Max(0, Math.Ceiling(Math.Max(bounds.X, clip.X)));
        var top = (int)Math.Max(0, Math.Ceiling(Math.Max(bounds.Y, clip.Y)));
        var right = (int)Math.Min(bitmap.PixelSize.Width, Math.Floor(Math.Min(bounds.X + bounds.Width, clip.X + clip.Width)));
        var bottom = (int)Math.Min(bitmap.PixelSize.Height, Math.Floor(Math.Min(bounds.Y + bounds.Height, clip.Y + clip.Height)));
        var tones = new List<int>();
        for (var y = top; y < bottom; y++) {
            for (var x = left; x < right; x++) {
                var offset = (y * bitmap.PixelSize.Width + x) * 4;
                tones.Add((pixels[offset] + pixels[offset + 1] + pixels[offset + 2]) / 3);
            }
        }
        tones.Sort();
        Assert.NotEmpty(tones);
        var background = expected == AutoForegroundPalette.Default.Light
            ? tones[tones.Count / 10] : tones[tones.Count * 9 / 10];
        for (var y = top; y < bottom; y++) {
            for (var x = left; x < right; x++) {
                var offset = (y * bitmap.PixelSize.Width + x) * 4;
                var red = (int)pixels[offset + 2];
                var green = (int)pixels[offset + 1];
                var blue = (int)pixels[offset];
                var tone = (red + green + blue) / 3;
                // Small preview glyphs can have no fully covered pixel. Check
                // contrast direction and hue after antialiasing, while native
                // unit tests verify the exact selected palette candidates.
                var matches = expected == AutoForegroundPalette.Default.Light
                    ? tone > background + minimumContrast
                    : expected == AutoForegroundPalette.Default.Dark
                        ? tone < background - minimumContrast
                        : red > green + 30 && blue > green + 15;
                if (matches) {
                    matched++;
                }
            }
        }
        Assert.True(matched > 0, $"{id} did not render the expected {expected} foreground.");
        return matched;
    }

    private static byte[] ReadPixels(Bitmap bitmap) {
        var stride = bitmap.PixelSize.Width * 4;
        var pixels = new byte[stride * bitmap.PixelSize.Height];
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
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "watermark-auto-color", Guid.NewGuid().ToString("N"));
        private readonly bool _brightPhoto;
        private readonly bool _mixedPhoto;
        public ServiceProvider Services { get; }
        public TemplateLoadResult Loaded { get; }
        public LoadedImage Source { get; }
        public NativeRenderRequestBuilder Builder => Services.GetRequiredService<NativeRenderRequestBuilder>();

        public Fixture(string preset, bool brightPhoto = false, bool mixedPhoto = false) {
            _brightPhoto = brightPhoto;
            _mixedPhoto = mixedPhoto;
            Directory.CreateDirectory(_directory);
            Services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
            Loaded = Services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", preset, "template.json"));
            var input = Path.Combine(_directory, "source.png");
            const int width = 360;
            const int height = 240;
            using (var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul)) {
                using (var buffer = bitmap.Lock()) {
                    for (var y = 0; y < height; y++) {
                        for (var x = 0; x < width; x++) {
                            var tone = mixedPhoto ? 32 + 148 * y / (height - 1) : brightPhoto ? 238 : 24;
                            Marshal.WriteInt32(buffer.Address, y * buffer.RowBytes + x * 4,
                                unchecked((int)0xff000000) | tone << 16 | tone << 8 | tone);
                        }
                    }
                }
                bitmap.Save(input, PngBitmapEncoderOptions.Default);
            }
            Source = new LoadedImage(input, ImageFileFormat.Png, new RasterImageSize(width, height), null,
                new ImageMetadata { CameraMake = "SONY", CameraModel = "ILCE-7M4", LensModel = "Test Lens",
                    FocalLengthMillimeters = 50, Aperture = 2.8, ShutterSpeedSeconds = 1m / 125m, Iso = 400,
                    DateTimeOriginal = new DateTime(2026, 10, 5, 12, 0, 0),
                });
        }

        public EffectiveTemplate Build(RuntimeTemplateOverrides overrides) =>
            Services.GetRequiredService<EffectiveTemplateBuilder>().Build(Loaded.Template, overrides);

        public void VerifyPreviewAndExport(EffectiveTemplate template, Action<Bitmap, NativeCompositionPlan> verify,
            bool requirePixelEquality = false) {
            var output = Path.Combine(_directory, "export.png");
            var request = Builder.Create(template, Source, new NativeOutputImage(output, NativeImageFormat.Png));
            Services.GetRequiredService<NativeImageExportWriter>().Write(request, 1);
            using var exported = new Bitmap(output);
            using var preview = Services.GetRequiredService<NativePreviewBitmapRenderer>().Render(template, Source);
            var reviewDirectory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "artifacts", "unified-color-tests", "renders"));
            Directory.CreateDirectory(reviewDirectory);
            var brand = template.InfoBars.SelectMany(bar => bar.Items).OfType<EffectiveLogoInfoBarItem>()
                .Select(logo => (logo.ConfiguredSource as RegisteredLogoSource)?.AssetId).FirstOrDefault() ?? "auto";
            var colorMode = template.InfoBars.SelectMany(bar => bar.Items).OfType<EffectiveTextInfoBarItem>()
                .Any(text => !text.Font.AutoForeground) ? "manual" : "auto";
            var reviewName = $"{Loaded.Template.Id}-{template.Background.Mode}-{(_mixedPhoto ? "mixed" : _brightPhoto ? "bright" : "dark")}-{brand}-{colorMode}";
            exported.Save(Path.Combine(reviewDirectory, reviewName + "-export.png"), PngBitmapEncoderOptions.Default);
            preview.Save(Path.Combine(reviewDirectory, reviewName + "-preview.png"), PngBitmapEncoderOptions.Default);
            verify(exported, request.Composition);
            verify(preview, request.Composition);
            if (requirePixelEquality) {
                Assert.Equal(exported.PixelSize, preview.PixelSize);
                Assert.Equal(ReadPixels(exported), ReadPixels(preview));
            }
        }

        public void Dispose() {
            Services.Dispose();
            Directory.Delete(_directory, recursive: true);
        }
    }
}
