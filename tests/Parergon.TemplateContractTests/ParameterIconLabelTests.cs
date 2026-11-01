using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ParameterIconLabelTests {
    private static readonly string[] ParameterNames = ["aperture", "shutter", "iso"];

    static ParameterIconLabelTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_label_inherits_its_own_value_font_size_color_and_effective_styles(bool sourceSize) {
        using var fixture = new Fixture();
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "left-info",
                Items = [
                    new InfoBarItemRuntimeOverride {
                        ItemId = "aperture-value", FontId = "font.italianno.regular", FontSizePt = 30m,
                        Bold = true, Italic = true, Color = ArgbColor.Parse("#FFFF00FF"),
                    },
                    new InfoBarItemRuntimeOverride {
                        ItemId = "shutter-value", FontId = "font.montserrat.bold", FontSizePt = 24m,
                        Bold = true, Italic = true, Color = ArgbColor.Parse("#FF00FFFF"),
                    },
                    new InfoBarItemRuntimeOverride {
                        ItemId = "iso-value", FontId = "font.eb-garamond.bold-italic", FontSizePt = 36m,
                        Bold = true, Italic = true, Color = ArgbColor.Parse("#FFFFFF00"),
                    },
                ],
            }],
        };
        var definition = fixture.Definition(sourceSize);
        var items = fixture.Items(fixture.Build(definition, overrides));

        foreach (var name in ParameterNames) {
            var label = Text(items, name + "-icon.label");
            var value = Text(items, name + "-value");
            var spec = definition.InfoBars.Single().Items.OfType<IconInfoBarItem>().Single(item => item.Id == name + "-icon").Label!;
            Assert.Equal(value.FontPath, label.FontPath);
            Assert.Equal(value.FontFaceIndex, label.FontFaceIndex);
            Assert.Equal(value.FontSizePx * (double)spec.FontSizeScale, label.FontSizePx, 6);
            Assert.Equal(value.Color, label.Color);
            Assert.Equal(value.SyntheticBold, label.SyntheticBold);
            Assert.Equal(value.SyntheticItalic, label.SyntheticItalic);
        }
        Assert.True(Text(items, "aperture-icon.label").SyntheticBold);
        Assert.True(Text(items, "aperture-icon.label").SyntheticItalic);
        Assert.False(Text(items, "shutter-icon.label").SyntheticBold);
        Assert.True(Text(items, "shutter-icon.label").SyntheticItalic);
        Assert.False(Text(items, "iso-icon.label").SyntheticBold);
        Assert.False(Text(items, "iso-icon.label").SyntheticItalic);
        Assert.Equal(["F", "S", "ISO"], ParameterNames.Select(name => Text(items, name + "-icon.label").Text));
    }

    [Theory]
    [InlineData(true, "font.italianno.regular", true, true)]
    [InlineData(false, "font.italianno.regular", true, true)]
    [InlineData(true, "font.eb-garamond.bold-italic", false, false)]
    [InlineData(false, "font.eb-garamond.bold-italic", false, false)]
    public void Frames_have_one_size_and_contain_visually_centered_label_ink(
        bool sourceSize, string fontId, bool bold, bool italic) {
        using var fixture = new Fixture();
        var definition = fixture.Definition(sourceSize);
        var items = fixture.Items(fixture.Build(definition, new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "left-info",
                Items = ParameterNames.Select((name, index) => new InfoBarItemRuntimeOverride {
                    ItemId = name + "-value", FontId = fontId, FontSizePt = 24m + index * 12m,
                    Bold = bold, Italic = italic,
                }).ToList(),
            }],
        }));
        var frames = ParameterNames.Select(name => Assert.IsType<NativeLogoInfoBarItem>(
            items.Single(item => item.Id == name + "-icon"))).ToArray();

        Assert.All(frames, frame => {
            Assert.Equal("icon.camera.parameter-frame", frame.Logo.AssetId);
            Assert.Equal(frames[0].Bounds.Width, frame.Bounds.Width, 6);
            Assert.Equal(frames[0].Bounds.Height, frame.Bounds.Height, 6);
        });
        foreach (var frame in frames) {
            var label = Text(items, frame.Id + ".label");
            var ink = GetInkBounds(fixture.Measurement, label);
            Assert.Equal(frame.Bounds.X + frame.Bounds.Width / 2d, ink.X + ink.Width / 2d, 5);
            Assert.Equal(frame.Bounds.Y + frame.Bounds.Height / 2d, ink.Y + ink.Height / 2d, 5);
            AssertInside(frame.Bounds, ink);
            AssertInside(label.ClipBounds, ink);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Legacy_static_icons_keep_their_assets_without_emitting_label_items(bool sourceSize) {
        using var fixture = new Fixture();
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(fixture.Definition(sourceSize)))!;
        foreach (var name in ParameterNames) {
            var icon = FindIcon(root, name + "-icon");
            icon.Remove("label");
            icon["assetId"] = "icon.camera." + name;
        }
        var definition = serializer.Deserialize(root.ToJsonString());
        Assert.Empty(new WatermarkTemplateValidator().Validate(definition));
        var items = fixture.Items(fixture.Build(definition));

        Assert.Equal(3, items.OfType<NativeTextInfoBarItem>().Count());
        Assert.DoesNotContain(items, item => item.Id.EndsWith(".label", StringComparison.Ordinal));
        foreach (var name in ParameterNames) {
            var icon = Assert.IsType<NativeLogoInfoBarItem>(items.Single(item => item.Id == name + "-icon"));
            Assert.Equal("icon.camera." + name, icon.Logo.AssetId);
            Assert.Equal(57d / 41d, icon.Bounds.Width / icon.Bounds.Height, 6);
        }
    }

    [Theory]
    [InlineData("missing-value")]
    [InlineData("primary-logo")]
    [InlineData("aperture-icon")]
    public void Label_references_must_resolve_to_a_text_item_in_the_same_info_bar(string sourceId) {
        using var fixture = new Fixture();
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(fixture.Loaded.Template))!;
        FindIcon(root, "aperture-icon")["label"]!["fontSourceItemId"] = sourceId;
        var errors = new WatermarkTemplateValidator().Validate(serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path.EndsWith(".label.fontSourceItemId", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3)]
    public void Label_font_scales_outside_the_supported_range_are_rejected(int scale) {
        using var fixture = new Fixture();
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(fixture.Loaded.Template))!;
        FindIcon(root, "aperture-icon")["label"]!["fontSizeScale"] = scale;
        var errors = new WatermarkTemplateValidator().Validate(serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path.EndsWith(".label.fontSizeScale", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("F\nS")]
    [InlineData("F\rS")]
    [InlineData("F\u0085S")]
    [InlineData("F\u2028S")]
    [InlineData("F\u2029S")]
    public void Labels_require_nonempty_single_line_text(string text) {
        using var fixture = new Fixture();
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(fixture.Loaded.Template))!;
        FindIcon(root, "aperture-icon")["label"]!["text"] = text;
        var errors = new WatermarkTemplateValidator().Validate(serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path.EndsWith(".label.text", StringComparison.Ordinal));
    }

    [Fact]
    public void Saved_label_bindings_and_value_edits_produce_the_same_preview_and_export_composition() {
        using var fixture = new Fixture();
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "left-info",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "iso-value", FontId = "font.italianno.regular", FontSizePt = 32m,
                    Bold = true, Italic = true, Color = ArgbColor.Parse("#FF123456"),
                }],
            }],
        };
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Parameter labels", fixture.Loaded.Template.Id,
            fixture.Loaded.Template, fixture.Loaded.Capabilities, fixture.EffectiveBuilder.DefaultsSnapshot,
            overrides, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var restored = serializer.Deserialize(serializer.Serialize(document));
        var effective = fixture.EffectiveBuilder.Build(restored.BaseTemplateSnapshot, restored.SavedOverrides, restored.DefaultsSnapshot);
        var original = fixture.Build(fixture.Loaded.Template, overrides);
        var preview = fixture.Builder.CreatePreviewCompositionWithDiagnostics(effective, TemplateThumbnailSample.Image).Composition;
        var export = fixture.Builder.Create(effective, TemplateThumbnailSample.Image,
            new NativeOutputImage(Path.Combine(AppContext.BaseDirectory, "parameter-label-export.png"), NativeImageFormat.Png));

        Assert.Equal(JsonSerializer.Serialize(fixture.Items(original)), JsonSerializer.Serialize(fixture.Items(effective)));
        Assert.Equal(JsonSerializer.Serialize(preview), JsonSerializer.Serialize(export.Composition));
        foreach (var name in ParameterNames) {
            var icon = restored.BaseTemplateSnapshot.InfoBars.Single().Items.OfType<IconInfoBarItem>()
                .Single(item => item.Id == name + "-icon");
            Assert.Equal(name + "-value", icon.Label!.FontSourceItemId);
            Assert.Equal(0.8m, icon.Label.FontSizeScale);
        }
    }

    [Fact]
    public void Native_render_draws_the_label_in_the_value_color_and_updates_its_glyphs_on_bold_change() {
        using var fixture = new Fixture();
        EffectiveTemplate Build(bool bold) => fixture.Build(fixture.Loaded.Template, new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Black,
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "left-info", Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "aperture-value", FontId = "font.italianno.regular", FontSizePt = 30m,
                    Color = ArgbColor.Parse("#FFFF00FF"), Bold = bold,
                }],
            }],
        });
        var regular = Build(false);
        var bold = Build(true);
        using var regularBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("label-regular", regular, 1200));
        using var boldBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("label-bold", bold, 1200));
        var regularCoverage = CountLabelPixels(fixture, regular, regularBitmap);
        var boldCoverage = CountLabelPixels(fixture, bold, boldBitmap);

        Assert.True(regularCoverage > 0, "The interior of the frame must contain the dynamic label in the value color.");
        Assert.True(boldCoverage > regularCoverage, "Synthetic bold must increase the rendered label coverage.");
    }

    private static int CountLabelPixels(Fixture fixture, EffectiveTemplate template, Bitmap bitmap) {
        var plan = fixture.Builder.CreatePreviewCompositionWithDiagnostics(template, TemplateThumbnailSample.Image).Composition;
        var frame = Assert.Single(plan.InfoBarPlacements).Items.Single(item => item.Id == "aperture-icon");
        var scaleX = bitmap.PixelSize.Width / (double)plan.Layout.CanvasSize.Width;
        var scaleY = bitmap.PixelSize.Height / (double)plan.Layout.CanvasSize.Height;
        var left = (int)Math.Ceiling((frame.Bounds.X + frame.Bounds.Width * 0.15d) * scaleX);
        var right = (int)Math.Floor((frame.Bounds.X + frame.Bounds.Width * 0.85d) * scaleX);
        var top = (int)Math.Ceiling((frame.Bounds.Y + frame.Bounds.Height * 0.15d) * scaleY);
        var bottom = (int)Math.Floor((frame.Bounds.Y + frame.Bounds.Height * 0.85d) * scaleY);
        var stride = bitmap.PixelSize.Width * 4;
        var pixels = new byte[stride * bitmap.PixelSize.Height];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try {
            bitmap.CopyPixels(new Avalonia.PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                pin.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally {
            pin.Free();
        }
        var count = 0;
        for (var y = top; y < bottom; y++) {
            for (var x = left; x < right; x++) {
                var offset = y * stride + x * 4;
                if (pixels[offset] > 100 && pixels[offset + 1] < 100 && pixels[offset + 2] > 100) {
                    count++;
                }
            }
        }
        return count;
    }

    private static JsonObject FindIcon(JsonNode root, string id) => root["infoBars"]![0]!["items"]!.AsArray()
        .Single(item => item!["id"]!.GetValue<string>() == id)!.AsObject();

    private static NativeTextInfoBarItem Text(IReadOnlyList<NativeInfoBarItem> items, string id) =>
        Assert.IsType<NativeTextInfoBarItem>(items.Single(item => item.Id == id));

    private static ContentPixelRect GetInkBounds(ITextMeasurementService measurement, NativeTextInfoBarItem text) {
        var metrics = measurement.Measure(text.FontPath, text.Text, text.FontSizePx, text.FontFaceIndex,
            text.SyntheticItalic, text.SyntheticBold);
        var baseline = text.Bounds.Y + (text.Bounds.Height - metrics.LineHeightPx) / 2d + metrics.AscenderPx;
        return new ContentPixelRect(text.Bounds.X + metrics.InkBounds.LeftPx,
            baseline + metrics.InkBounds.TopPx, metrics.InkBounds.WidthPx, metrics.InkBounds.HeightPx);
    }

    private static void AssertInside(ContentPixelRect outer, ContentPixelRect inner) {
        Assert.True(inner.Width > 0 && inner.Height > 0);
        Assert.True(inner.X >= outer.X - 0.01d && inner.Y >= outer.Y - 0.01d
            && inner.X + inner.Width <= outer.X + outer.Width + 0.01d
            && inner.Y + inner.Height <= outer.Y + outer.Height + 0.01d,
            $"Ink {inner} must fit in {outer}.");
    }

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        public TemplateLoadResult Loaded { get; }
        public EffectiveTemplateBuilder EffectiveBuilder => _services.GetRequiredService<EffectiveTemplateBuilder>();
        public NativeRenderRequestBuilder Builder => _services.GetRequiredService<NativeRenderRequestBuilder>();
        public ITextMeasurementService Measurement => _services.GetRequiredService<ITextMeasurementService>();
        public ITemplateThumbnailRenderer Renderer => _services.GetRequiredService<ITemplateThumbnailRenderer>();

        public Fixture() {
            Loaded = _services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "impression_frame", "template.json"));
        }

        public WatermarkTemplate Definition(bool sourceSize) {
            var serializer = new TemplateJsonSerializer();
            var root = JsonNode.Parse(serializer.Serialize(Loaded.Template))!;
            if (!sourceSize) {
                root["canvas"]!.AsObject().Remove("minimumAspectRatio");
                root["frame"]!["left"]!.AsObject().Remove("sizing");
                root["infoBars"]![0]!.AsObject().Remove("layout");
            }
            return serializer.Deserialize(root.ToJsonString());
        }

        public EffectiveTemplate Build(WatermarkTemplate template, RuntimeTemplateOverrides? overrides = null) =>
            EffectiveBuilder.Build(template, overrides);

        public IReadOnlyList<NativeInfoBarItem> Items(EffectiveTemplate template) =>
            Assert.Single(Builder.CreatePreviewCompositionWithDiagnostics(template,
                new LoadedImage("sample.png", ImageFileFormat.Png, new RasterImageSize(2400, 1600), null,
                    new ImageMetadata { Aperture = 2.8, ShutterSpeedSeconds = 1m / 125m, Iso = 400 })).Composition.InfoBarPlacements).Items;

        public void Dispose() => _services.Dispose();
    }
}
