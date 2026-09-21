using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Watermark.App.Models.Logos;
using Watermark.App.Models.Native;
using Watermark.App.Models.Templates;
using Watermark.App.Services;
using Watermark.App.Services.Native;
using Watermark.App.Services.Templates;
using Xunit;

namespace Watermark.TemplateContractTests;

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
    public void Render_creates_a_bounded_real_composition_without_a_source_file(string presetDirectory) {
        using var fixture = new Fixture();
        var template = fixture.Build(presetDirectory);

        Assert.False(File.Exists(TemplateThumbnailSample.Image.SourcePath));
        using var bitmap = fixture.Renderer.Render(new TemplateThumbnailRequest("sample", template, 384));

        Assert.Equal(384, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        Assert.True(bitmap.PixelSize.Width > 0 && bitmap.PixelSize.Height > 0);
        Assert.True(ReadPixels(bitmap).Distinct().Count() > 32);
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

        public TemplateThumbnailRenderer Renderer { get; }

        public EffectiveTemplate Build(string presetDirectory, RuntimeTemplateOverrides? overrides = null) {
            var path = Path.Combine(AppContext.BaseDirectory, "templates", presetDirectory, "template.json");
            var definition = _services.GetRequiredService<TemplateLoader>().Load(path);
            return _services.GetRequiredService<EffectiveTemplateBuilder>().Build(definition, overrides);
        }

        public void Dispose() => _services.Dispose();
    }
}
