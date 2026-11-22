using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LayeredPreviewRenderingTests
{
    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    [InlineData("bury_frame")]
    [InlineData("card_frame")]
    [InlineData("impression_frame")]
    [InlineData("overlay_frame")]
    public void Cached_preview_matches_full_pixels_for_all_templates_and_metadata_edits(string name)
    {
        AvaloniaTestRuntime.EnsureInitialized();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton<IImageMetadataSource, SampleMetadata>().BuildServiceProvider();
        var source = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        using var proxy    = V8PipelineTestFixtures.Proxy(source);
        var       plan     = V8PipelineTestFixtures.Plan(services, source, name);
        var       expected = Render(services, plan, proxy, layers: false);
        var       cold     = Render(services, plan, proxy, layers: true);
        var       warm     = Render(services, plan, proxy, layers: true);
        Assert.Equal(expected.Pixels, cold.Pixels);
        Assert.Equal(expected.Pixels, warm.Pixels);
        Assert.Null(expected.Layers);
        Assert.False(cold.Layers!.BaseReused);
        Assert.True(warm.Layers!.BaseReused);
        Assert.InRange(warm.Layers.CachedPixelBytes, 1UL, 128UL * 1024 * 1024);
        Assert.Equal(1U, warm.Layers.CachedBases);

        var edited = source.WithMetadata(new ImageMetadata
        {
            CameraMake             = "NIKON CORPORATION",
            CameraModel            = "NIKON Z fc",
            Iso                    = 800,
            FocalLengthMillimeters = 50,
            Aperture               = 8,
            ShutterSpeedSeconds    = 0.008m,
        });
        var editedPlan    = V8PipelineTestFixtures.Plan(services, edited, name);
        var editedFull    = Render(services, editedPlan, proxy, layers: false);
        var editedLayered = Render(services, editedPlan, proxy, layers: true);
        Assert.Equal(editedFull.Pixels, editedLayered.Pixels);
        Assert.Equal("NIKON Z50_2", source.Metadata.CameraModel);
        if (name == "classic_camera")
        {
            Assert.True(editedLayered.Layers!.BaseReused);
            Assert.NotEqual(expected.Pixels, editedLayered.Pixels);
        }

        // A newly created proxy cannot see another source owner's cached base.
        using var freshProxy = V8PipelineTestFixtures.Proxy(source);
        Assert.False(Render(services, plan, freshProxy, layers: true).Layers!.BaseReused);
    }

    [Fact]
    public async Task Direct_ui_alpha_composition_changes_the_current_linear_light_result()
    {
        await AvaloniaTestRuntime.RunAsync(() =>
        {
            var panel = new Border
            {
                Width      = 16,
                Height     = 16,
                Background = Brushes.Black,
                Child      = new Border { Background = new SolidColorBrush(Color.FromArgb(128, 255, 255, 255)) },
            };
            panel.Measure(new Size(16, 16));
            panel.Arrange(new Rect(0, 0, 16, 16));
            using var bitmap = new RenderTargetBitmap(new PixelSize(16, 16), new Vector(96, 96));
            bitmap.Render(panel);
            var pixels = ReadPixels(bitmap);
            var center = (8 * 16 + 8) * 4;
            // The native color-compositor regression checks ~188 here. UI
            // source-over on encoded sRGB gives ~128, so transparent UI layers
            // cannot replace the existing compositor without changing output.
            Assert.InRange(pixels[center], (byte)127, (byte)129);
            Assert.InRange(pixels[center + 1], (byte)127, (byte)129);
            Assert.InRange(pixels[center + 2], (byte)127, (byte)129);
            Assert.Equal(255, pixels[center + 3]);
        });
    }

    [Fact]
    public void Layer_statistics_match_the_fixed_native_ABI()
    {
        Assert.Equal(32, Marshal.SizeOf<NativePreviewLayerStatisticsRaw>());
        Assert.Equal(28,
            Marshal.OffsetOf<NativePreviewLayerStatisticsRaw>(nameof(NativePreviewLayerStatisticsRaw.BaseReused))
                .ToInt32());
    }

    private static (byte[] Pixels, PreviewLayerTiming? Layers) Render(
        IServiceProvider services, ContainerNativePlan plan, ManagedNativePreviewProxy proxy, bool layers)
    {
        var       rendered = V8PipelineTestFixtures.Render(services, plan, proxy, layers);
        using var bitmap   = rendered.Bitmap;
        var       stats    = rendered.Layers;
        return (ReadPixels(bitmap), layers
            ? new PreviewLayerTiming(stats.BaseReused != 0, stats.CachedPixelBytes,
                stats.CachedBases, stats.BaseRenderMicroseconds / 1000d, stats.ContentRenderMicroseconds / 1000d)
            : null);
    }

    private static byte[] ReadPixels(Bitmap bitmap)
    {
        var stride = bitmap.PixelSize.Width * 4;
        var pixels = new byte[stride * bitmap.PixelSize.Height];
        var pin    = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new Avalonia.PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                pin.AddrOfPinnedObject(), pixels.Length, stride);
            return pixels;
        }
        finally
        {
            pin.Free();
        }
    }

    private sealed class SampleMetadata : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => new()
        {
            CameraMake             = "NIKON CORPORATION",
            CameraModel            = "NIKON Z50_2",
            Iso                    = 100,
            FocalLengthMillimeters = 35,
            Aperture               = 5.6,
            ShutterSpeedSeconds    = 0.004m,
        };
    }
}
