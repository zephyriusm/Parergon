using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateThumbnailRendererTests {
    static TemplateThumbnailRendererTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    [InlineData("bury_frame")]
    [InlineData("overlay_frame")]
    [InlineData("card_frame")]
    public void Render_creates_a_bounded_real_composition_without_a_source_file(string presetDirectory) {
        using var fixture = new Fixture();
        var template = fixture.Build(presetDirectory);

        Assert.False(File.Exists(TemplateThumbnailSample.Image.SourcePath));
        using var bitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("sample", template, 384));

        Assert.Equal(384, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        Assert.True(bitmap.PixelSize.Width > 0 && bitmap.PixelSize.Height > 0);
        Assert.True(ReadPixels(bitmap).Distinct().Count() > 32);
    }

    [Theory]
    [InlineData("font.montserrat.regular", "font.montserrat.bold", "Montserrat-VariableFont_wght.ttf", 458752)]
    [InlineData("font.montserrat.regular", "font.montserrat.italic", "Montserrat-Italic-VariableFont_wght.ttf", 262144)]
    [InlineData("font.montserrat.regular", "font.montserrat.bold-italic", "Montserrat-Italic-VariableFont_wght.ttf", 458752)]
    [InlineData("font.eb-garamond.regular", "font.eb-garamond.bold", "EBGaramond-VariableFont_wght.ttf", 262144)]
    [InlineData("font.eb-garamond.regular", "font.eb-garamond.italic", "EBGaramond-Italic-VariableFont_wght.ttf", 65536)]
    [InlineData("font.eb-garamond.regular", "font.eb-garamond.bold-italic", "EBGaramond-Italic-VariableFont_wght.ttf", 262144)]
    [InlineData("font.source-han-sans-sc.regular", "font.source-han-sans-sc.bold", "SourceHanSans-VF.otf.ttc", 393218)]
    [InlineData("font.source-han-serif-sc.regular", "font.source-han-serif-sc.bold", "SourceHanSerif-VF.otf.ttc", 393218)]
    public void Registered_variable_styles_render_through_the_native_pipeline(
        string regularFontId, string fontId, string fileName, int faceIndex) {
        using var fixture = new Fixture();
        var original = fixture.Build("card_frame", new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "camera-make", FontId = regularFontId }],
            }],
        });
        var changed = fixture.Build("card_frame", new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "camera-make", FontId = fontId }],
            }],
        });
        var plan = fixture.RequestBuilder.CreatePreviewCompositionWithDiagnostics(changed, TemplateThumbnailSample.Image).Composition;
        var text = Assert.Single(plan.InfoBarPlacements.SelectMany(placement => placement.Items).OfType<NativeTextInfoBarItem>());
        Assert.EndsWith(fileName, text.FontPath, StringComparison.Ordinal);
        Assert.Equal(faceIndex, text.FontFaceIndex);
        using var originalBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("original", original, 384));
        using var changedBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("italic", changed, 384));
        Assert.False(ReadPixels(originalBitmap).AsSpan().SequenceEqual(ReadPixels(changedBitmap)));
    }

    [Theory]
    [InlineData("font.alibaba-puhuiti-3.regular")]
    [InlineData("font.alibaba-puhuiti-3.bold")]
    [InlineData("font.source-han-sans-sc.regular")]
    [InlineData("font.source-han-sans-sc.bold")]
    [InlineData("font.source-han-serif-sc.regular")]
    [InlineData("font.source-han-serif-sc.bold")]
    public void Synthetic_italic_changes_native_pixels_for_each_Chinese_font_and_weight(string fontId) {
        using var fixture = new Fixture();
        EffectiveTemplate Build(bool italic) => fixture.Build("card_frame", new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "camera-make", FontId = fontId, Italic = italic,
                    ContentOverride = new TextContent { Segments = [new LiteralText { Value = "照片水印 HHHH" }] },
                }],
            }],
        });
        var original = Build(false);
        var italic = Build(true);
        var composition = fixture.RequestBuilder.CreatePreviewCompositionWithDiagnostics(italic, TemplateThumbnailSample.Image).Composition;
        var text = Assert.Single(composition.InfoBarPlacements.SelectMany(placement => placement.Items).OfType<NativeTextInfoBarItem>());
        var font = fixture.Services.GetRequiredService<FontRegistry>().ResolveRequired(fontId);
        Assert.Equal(font.AbsolutePath, text.FontPath);
        Assert.Equal(font.FreeTypeFaceIndex, text.FontFaceIndex);
        Assert.True(text.SyntheticItalic);
        var export = fixture.RequestBuilder.Create(italic, TemplateThumbnailSample.Image,
            new NativeOutputImage(Path.Combine(AppContext.BaseDirectory, "italic-test.png"), NativeImageFormat.Png));
        AssertTextPlanEqual(text, Assert.Single(export.Composition.InfoBarPlacements.SelectMany(placement => placement.Items)
            .OfType<NativeTextInfoBarItem>()));
        var metrics = fixture.Services.GetRequiredService<ITextMeasurementService>().Measure(
            text.FontPath, text.Text, text.FontSizePx, text.FontFaceIndex, text.SyntheticItalic);
        Assert.True(text.Bounds.X + metrics.InkBounds.LeftPx >= text.ClipBounds.X);
        Assert.True(text.Bounds.X + metrics.InkBounds.RightPx <= text.ClipBounds.X + text.ClipBounds.Width);
        var logo = Assert.Single(composition.InfoBarPlacements.SelectMany(placement => placement.Items).OfType<NativeLogoInfoBarItem>());
        var left = Math.Min(logo.Bounds.X, text.Bounds.X + Math.Min(0d, metrics.InkBounds.LeftPx));
        var right = Math.Max(logo.Bounds.X + logo.Bounds.Width,
            text.Bounds.X + Math.Max(metrics.AdvanceWidthPx, metrics.InkBounds.RightPx));
        Assert.InRange(Math.Abs((left + right) / 2d - composition.Layout.CanvasSize.Width / 2d), 0d, 1d);
        using var uprightBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("upright", original, 384));
        using var italicBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("oblique", italic, 384));
        using var uprightAgain = fixture.Renderer.Render(new TemplateThumbnailRequest("upright-again", original, 384));
        Assert.False(ReadPixels(uprightBitmap).AsSpan().SequenceEqual(ReadPixels(italicBitmap)));
        Assert.True(ReadPixels(uprightBitmap).AsSpan().SequenceEqual(ReadPixels(uprightAgain)));
    }

    [Theory]
    [InlineData("card_frame", null, "camera-make", false)]
    [InlineData("classic_camera", "shooting-metadata", "shooting-params", true)]
    [InlineData("overlay_frame", null, "shooting-params", true)]
    [InlineData("impression_frame", null, "aperture-value", false)]
    public void Synthetic_bold_reaches_measurement_preview_and_export_for_each_text_layout(
        string preset, string? combinationId, string itemId, bool italic) {
        using var fixture = new Fixture();
        var infoBarId = Assert.Single(fixture.Build(preset).Definition.InfoBars).Id;
        var content = new TextContent { Segments = [new LiteralText { Value = "Watermark" }] };
        EffectiveTemplate Build(bool bold) => fixture.Build(preset, new RuntimeTemplateOverrides {
            // A spanning Combination shares the row heights with the left column.
            // Give this large-font fixture enough room to check the complete ink.
            InfoBarSize = combinationId is not null
                ? new InfoBarSizeRuntimeOverride { InfoBarId = infoBarId, Percent = 20m } : null,
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = infoBarId,
                Items = combinationId is null ? [new InfoBarItemRuntimeOverride {
                    ItemId = itemId, FontId = "font.italianno.regular", Bold = bold,
                    Italic = italic, FontSizePt = 24m, ContentOverride = content,
                }] : [new InfoBarItemRuntimeOverride { ItemId = "lens-model", FontSizePt = 30m },
                    new InfoBarItemRuntimeOverride { ItemId = "camera-model", FontSizePt = 30m }],
                Leaves = combinationId is not null ? [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = combinationId, LeafId = itemId,
                    FontId = "font.italianno.regular", Bold = bold, Italic = italic,
                    FontSizePt = 24m, ContentOverride = content,
                }] : [],
            }],
        });
        var regular = Build(false);
        var bold = Build(true);
        var composition = fixture.RequestBuilder.CreatePreviewCompositionWithDiagnostics(bold, TemplateThumbnailSample.Image).Composition;
        var text = Assert.Single(composition.InfoBarPlacements.SelectMany(placement => placement.Items)
            .OfType<NativeTextInfoBarItem>(), item => item.Text == "Watermark");
        Assert.True(text.SyntheticBold);
        Assert.Equal(italic, text.SyntheticItalic);
        var metrics = fixture.Services.GetRequiredService<ITextMeasurementService>().Measure(
            text.FontPath, text.Text, text.FontSizePx, text.FontFaceIndex, text.SyntheticItalic, text.SyntheticBold);
        Assert.True(text.Bounds.X + metrics.InkBounds.LeftPx >= text.ClipBounds.X - 0.01d);
        Assert.True(text.Bounds.X + metrics.InkBounds.RightPx <= text.ClipBounds.X + text.ClipBounds.Width + 0.01d);
        var baseline = text.Bounds.Y + (text.Bounds.Height - metrics.LineHeightPx) / 2d + metrics.AscenderPx;
        Assert.True(baseline + metrics.InkBounds.TopPx >= text.ClipBounds.Y - 0.01d);
        Assert.True(baseline + metrics.InkBounds.BottomPx <= text.ClipBounds.Y + text.ClipBounds.Height + 0.01d);
        var export = fixture.RequestBuilder.Create(bold, TemplateThumbnailSample.Image,
            new NativeOutputImage(Path.Combine(AppContext.BaseDirectory, "bold-test.png"), NativeImageFormat.Png));
        AssertTextPlanEqual(text, Assert.Single(export.Composition.InfoBarPlacements.SelectMany(placement => placement.Items)
            .OfType<NativeTextInfoBarItem>(), item => item.Text == "Watermark"));
        var serialized = fixture.Services.GetRequiredService<NativeRenderContractSerializer>().Serialize(export);
        Assert.Contains("\"syntheticBold\": true", serialized);
        using var regularBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("regular", regular, 768));
        using var boldBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("bold", bold, 768));
        using var regularAgain = fixture.Renderer.Render(new TemplateThumbnailRequest("regular-again", regular, 768));
        Assert.False(ReadPixels(regularBitmap).AsSpan().SequenceEqual(ReadPixels(boldBitmap)));
        Assert.True(ReadPixels(regularBitmap).AsSpan().SequenceEqual(ReadPixels(regularAgain)));
    }

    [Theory]
    [InlineData("font.montserrat.bold")]
    [InlineData("font.alibaba-puhuiti-3.bold")]
    public void A_native_bold_face_is_not_emboldened_twice_by_the_saved_bold_flag(string fontId) {
        using var fixture = new Fixture();
        EffectiveTemplate Build(bool bold) => fixture.Build("card_frame", new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "camera-make", FontId = fontId, Bold = bold }],
            }],
        });
        var original = Build(false);
        var additional = Build(true);
        var composition = fixture.RequestBuilder.CreatePreviewCompositionWithDiagnostics(additional, TemplateThumbnailSample.Image).Composition;
        Assert.All(composition.InfoBarPlacements.SelectMany(placement => placement.Items).OfType<NativeTextInfoBarItem>(),
            item => Assert.False(item.SyntheticBold));
        using var originalBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("native-bold", original, 384));
        using var additionalBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("native-bold-flag", additional, 384));
        Assert.True(ReadPixels(originalBitmap).AsSpan().SequenceEqual(ReadPixels(additionalBitmap)));
    }

    [Theory]
    [InlineData("font.montserrat.italic")]
    [InlineData("font.eb-garamond.bold-italic")]
    public void A_native_italic_face_is_not_obliqued_twice_by_the_saved_italic_flag(string fontId) {
        using var fixture = new Fixture();
        var template = fixture.Build("card_frame", new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "camera-make", FontId = fontId, Italic = true }],
            }],
        });
        var composition = fixture.RequestBuilder.CreatePreviewCompositionWithDiagnostics(template, TemplateThumbnailSample.Image).Composition;
        Assert.False(Assert.Single(composition.InfoBarPlacements.SelectMany(placement => placement.Items)
            .OfType<NativeTextInfoBarItem>()).SyntheticItalic);
    }

    [Fact]
    public void Fixed_metadata_resolves_real_camera_lens_exposure_and_auto_logo() {
        using var fixture = new Fixture();
        var metadata = TemplateThumbnailSample.Image.Metadata;
        var template = fixture.Build("classic_camera", new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = LogoSource.Auto,
            }],
        });
        var plan = fixture.RequestBuilder.CreatePreviewCompositionWithDiagnostics(
            template, TemplateThumbnailSample.Image).Composition;
        var items = plan.InfoBarPlacements.SelectMany(placement => placement.Items).ToArray();
        var text = string.Join(" ", items.OfType<NativeTextInfoBarItem>().Select(item => item.Text));

        Assert.Equal("NIKON CORPORATION", metadata.CameraMake);
        Assert.Equal("Nikon Z 8", metadata.CameraModel);
        Assert.Equal("NIKKOR Z 24-70mm f/2.8 S", metadata.LensModel);
        Assert.Equal(35d, metadata.FocalLengthMillimeters);
        Assert.Equal(2.8d, metadata.Aperture);
        Assert.Equal(1m / 250m, metadata.ShutterSpeedSeconds);
        Assert.Equal(100, metadata.Iso);
        Assert.Equal(new DateTime(2025, 4, 12), metadata.DateTimeOriginal!.Value.Date);
        Assert.Contains("Nikon Z 8", text, StringComparison.Ordinal);
        Assert.Contains("NIKKOR Z", text, StringComparison.Ordinal);
        Assert.Contains("1/250", text, StringComparison.Ordinal);
        Assert.Contains(items.OfType<NativeLogoInfoBarItem>(), item => item.Logo.AssetId == "brand.nikon");
    }

    [Theory]
    [InlineData(CanvasSide.Top)]
    [InlineData(CanvasSide.Left)]
    [InlineData(CanvasSide.Right)]
    public void Saved_position_changes_the_rendered_card(CanvasSide side) {
        using var fixture = new Fixture();
        var original = fixture.Build("classic_camera");
        var changed = fixture.Build("classic_camera", new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = side,
            },
        });

        using var originalBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("original", original, 384));
        using var changedBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("changed", changed, 384));

        Assert.False(ReadPixels(originalBitmap).AsSpan().SequenceEqual(ReadPixels(changedBitmap)));
        Assert.InRange(Math.Max(changedBitmap.PixelSize.Width, changedBitmap.PixelSize.Height), 1, 384);
    }

    [Theory]
    [InlineData(BackgroundMode.Black)]
    [InlineData(BackgroundMode.Blurry)]
    public void Saved_background_changes_the_rendered_card(BackgroundMode mode) {
        using var fixture = new Fixture();
        var original = fixture.Build("minimal");
        var changed = fixture.Build("minimal", new RuntimeTemplateOverrides {
            BackgroundModeOverride = mode,
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(40m),
        });

        using var originalBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("original", original, 384));
        using var changedBitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("changed", changed, 384));

        Assert.Equal(originalBitmap.PixelSize, changedBitmap.PixelSize);
        Assert.False(ReadPixels(originalBitmap).AsSpan().SequenceEqual(ReadPixels(changedBitmap)));
    }

    [Fact]
    public void Overlay_only_draws_selected_text_and_preserves_other_photo_pixels() {
        using var fixture = new Fixture();
        var template = fixture.Build("overlay_frame");
        var empty = fixture.Build("overlay_frame", new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "overlay-info",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "shooting-params", Active = false,
                }],
            }],
        });
        var composition = fixture.RequestBuilder
            .CreatePreviewCompositionWithDiagnostics(template, TemplateThumbnailSample.Image).Composition;
        var bounds = Assert.Single(composition.Layout.Overlays).Bounds;
        var plan = Assert.Single(composition.InfoBarPlacements);
        Assert.Equal((byte)0, plan.BackgroundColor!.Value.Alpha);
        Assert.Equal(4, plan.Items.Count);
        Assert.All(plan.Items, item => Assert.True(Assert.IsType<NativeTextInfoBarItem>(item).AutoForeground));

        using var original = fixture.Renderer.Render(new TemplateThumbnailRequest("empty-overlay", empty, 1000));
        using var rendered = fixture.Renderer.Render(new TemplateThumbnailRequest("overlay", template, 1000));
        Assert.Equal(TemplateThumbnailSample.Width, rendered.PixelSize.Width);
        Assert.Equal(TemplateThumbnailSample.Height, rendered.PixelSize.Height);
        var expected = ReadPixels(original);
        var actual = ReadPixels(rendered);
        var changedInside = 0;
        var changedOutside = 0;
        for (var y = 0; y < rendered.PixelSize.Height; y++) {
            for (var x = 0; x < rendered.PixelSize.Width; x++) {
                var offset = (y * rendered.PixelSize.Width + x) * 4;
                if (expected.AsSpan(offset, 4).SequenceEqual(actual.AsSpan(offset, 4))) {
                    continue;
                }
                if (x >= bounds.X && x < bounds.X + bounds.Width
                    && y >= bounds.Y && y < bounds.Y + bounds.Height) {
                    changedInside++;
                }
                else {
                    changedOutside++;
                }
            }
        }
        Assert.True(changedInside > 0);
        Assert.Equal(0, changedOutside);
    }

    [Fact]
    public void Repeated_renders_are_identical_and_bitmap_ownership_is_independent() {
        using var fixture = new Fixture();
        var request = new TemplateThumbnailRequest("repeat", fixture.Build("classic_camera"), 384);
        var first = fixture.Renderer.Render(request);
        var expected = ReadPixels(first);
        using var second = fixture.Renderer.Render(request);
        first.Dispose();

        Assert.Equal(expected, ReadPixels(second));
    }

    [Fact]
    public async Task Render_can_run_on_a_worker_and_uses_the_requested_card_size() {
        using var fixture = new Fixture();
        var request = new TemplateThumbnailRequest("worker", fixture.Build("classic_camera"), 192);

        using var bitmap = await Task.Run(
            () => fixture.Renderer.Render(request), TestContext.Current.CancellationToken);

        Assert.Equal(192, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        Assert.NotEmpty(ReadPixels(bitmap));
    }

    [Fact]
    public void Render_does_not_upscale_a_smaller_native_composition() {
        using var fixture = new Fixture();

        using var bitmap = fixture.Renderer.Render(
            new TemplateThumbnailRequest("original-size", fixture.Build("minimal"), 2048));

        Assert.InRange(Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height), 769, 2047);
        Assert.NotEmpty(ReadPixels(bitmap));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Render_rejects_nonpositive_target_sizes(int targetLongEdge) {
        using var fixture = new Fixture();
        var request = new TemplateThumbnailRequest("invalid", fixture.Build("minimal"), targetLongEdge);

        Assert.Throws<ArgumentOutOfRangeException>(() => fixture.Renderer.Render(request));
    }

    private static void AssertTextPlanEqual(NativeTextInfoBarItem expected, NativeTextInfoBarItem actual) {
        Assert.Equal(expected with { FontFallbacks = null }, actual with { FontFallbacks = null });
        if (expected.FontFallbacks is null) {
            Assert.Null(actual.FontFallbacks);
            return;
        }

        Assert.NotNull(actual.FontFallbacks);
        Assert.Equal<NativeFontFace>(expected.FontFallbacks.Chinese, actual.FontFallbacks.Chinese);
        Assert.Equal<NativeFontFace>(expected.FontFallbacks.Latin, actual.FontFallbacks.Latin);
    }

    private static byte[] ReadPixels(Bitmap bitmap) {
        var size = bitmap.PixelSize;
        var stride = checked(size.Width * 4);
        var pixels = new byte[checked(stride * size.Height)];
        var pixelsPin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try {
            bitmap.CopyPixels(new PixelRect(0, 0, size.Width, size.Height),
                pixelsPin.AddrOfPinnedObject(), pixels.Length, stride);
            return pixels;
        }
        finally {
            pixelsPin.Free();
        }
    }

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();

        public Fixture() {
            RequestBuilder = _services.GetRequiredService<NativeRenderRequestBuilder>();
            Renderer = new TemplateThumbnailRenderer(
                RequestBuilder, _services.GetRequiredService<NativeRenderContractSerializer>());
        }

        public NativeRenderRequestBuilder RequestBuilder { get; }

        public IServiceProvider Services => _services;

        public TemplateThumbnailRenderer Renderer { get; }

        public EffectiveTemplate Build(string presetDirectory, RuntimeTemplateOverrides? overrides = null) {
            var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", presetDirectory, "template.json");
            var definition = _services.GetRequiredService<TemplateLoader>().Load(path);
            return _services.GetRequiredService<EffectiveTemplateBuilder>().Build(definition, overrides);
        }

        public void Dispose() => _services.Dispose();
    }
}
