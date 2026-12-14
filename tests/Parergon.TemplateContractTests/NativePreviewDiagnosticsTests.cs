using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class NativePreviewDiagnosticsTests
{
    [Fact]
    public void Diagnostic_ABI_and_inclusive_stage_mapping_are_explicit()
    {
        Assert.Equal(280U, NativePreviewDiagnosticsRaw.Size);
        Assert.Equal(8,
            Marshal.OffsetOf<NativePreviewDiagnosticsRaw>(nameof(NativePreviewDiagnosticsRaw.Layers)).ToInt32());
        Assert.Equal(40,
            Marshal.OffsetOf<NativePreviewDiagnosticsRaw>(nameof(NativePreviewDiagnosticsRaw.TotalMicroseconds))
                .ToInt32());
        Assert.Equal(272,
            Marshal.OffsetOf<NativePreviewDiagnosticsRaw>(nameof(NativePreviewDiagnosticsRaw.FramePublishMicroseconds))
                .ToInt32());
        Assert.Equal(368U, NativePreviewDiagnosticsV2Raw.Size);
        Assert.Equal(280,
            Marshal.OffsetOf<NativePreviewDiagnosticsV2Raw>(nameof(NativePreviewDiagnosticsV2Raw
                .ProfileResolveMicroseconds)).ToInt32());
        Assert.Equal(360,
            Marshal.OffsetOf<NativePreviewDiagnosticsV2Raw>(nameof(NativePreviewDiagnosticsV2Raw.MixedRows)).ToInt32());
        var raw = new NativePreviewDiagnosticsRaw
        {
            TotalMicroseconds                        = 100_000,
            BackgroundBlurMicroseconds               = 50_000,
            BackgroundDownsampleMicroseconds         = 10_000,
            BackgroundGaussianHorizontalMicroseconds = 15_000,
            BackgroundGaussianVerticalMicroseconds   = 15_000,
            BackgroundUpsampleMicroseconds           = 10_000,
        };
        var timing = raw.ToTiming();
        Assert.Equal(100, timing.TotalMilliseconds);
        Assert.Equal(50, Assert.Single(timing.Stages, stage => stage.Stage == "background_blur").Milliseconds);
        Assert.True(Assert.Single(timing.Stages, stage => stage.Stage == "background_blur").IncludesChildren);
        Assert.True(Assert.Single(timing.Stages, stage => stage.Stage == "source_place").IncludesChildren);
        Assert.False(Assert.Single(timing.Stages, stage => stage.Stage == "output_pack").IncludesChildren);
        var detailed = new NativePreviewDiagnosticsV2Raw
        {
            Preview = new NativePreviewDiagnosticsRaw { Version = 2, SourcePlaceMicroseconds = 10_000 },
            OpaqueRows = 10,
            TransformCreateMicroseconds = 20_000,
        }.ToTiming();
        Assert.Equal(10UL, detailed.PhotoComposite!.OpaqueRows);
        Assert.Equal("cumulative-worker-duration", detailed.PhotoComposite.TimingSemantics);
        Assert.Equal(10, Assert.Single(detailed.Stages, stage => stage.Stage == "source_place").Milliseconds);
        // Worker durations are preserved even when they exceed the parent wall time.
        Assert.Equal(20,
            Assert.Single(detailed.PhotoComposite.Stages, stage => stage.Stage == "transform_create").Milliseconds);
        Assert.Null(new NativePreviewDiagnosticsV2Raw { Preview = new NativePreviewDiagnosticsRaw { Version = 1 } }
            .ToTiming().PhotoComposite);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Detailed_diagnostics_preserve_pixels_and_report_actual_native_work(bool useLayers)
    {
        AvaloniaTestRuntime.EnsureInitialized();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton<IImageMetadataSource, SampleMetadata>().BuildServiceProvider();
        var source = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        using var proxy       = V8PipelineTestFixtures.Proxy(source);
        var       plan        = V8PipelineTestFixtures.Plan(services, source, "blur_frame");
        var       full        = V8PipelineTestFixtures.Render(services, plan, proxy, layers: false);
        using var reference   = full.Bitmap;
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        for (var round = 0; round < 2; round++)
        {
            using var operation = diagnostics.Start("native-detail", "builtin.blur-frame")!;
            using var context   = operation.Enter("worker");
            var       result    = V8PipelineTestFixtures.RenderDiagnostic(services, plan, proxy, useLayers);
            using var measured  = result.Bitmap;
            PreviewTimingOperation.RecordCurrentNative(result.Diagnostics.ToTiming());
            var layers = result.Diagnostics.Preview.Layers;
            if (useLayers)
            {
                PreviewTimingOperation.RecordCurrentLayers(new PreviewLayerTiming(layers.BaseReused != 0,
                    layers.CachedPixelBytes, layers.CachedBases, layers.BaseRenderMicroseconds / 1000d,
                    layers.ContentRenderMicroseconds / 1000d));
            }

            operation.Complete("completed");
            Assert.Equal(ReadPixels(reference), ReadPixels(measured));
            var report       = diagnostics.RecentReports[^1];
            var native       = Assert.IsType<PreviewNativeTiming>(report.Native);
            var photo        = Assert.IsType<PreviewPhotoCompositeTiming>(native.PhotoComposite);
            var sourcePlace  = Assert.Single(native.Stages, stage => stage.Stage == "source_place").Milliseconds;
            var photoPrepare = Assert.Single(native.Stages, stage => stage.Stage == "photo_prepare").Milliseconds;
            Assert.Equal("cumulative-worker-duration", photo.TimingSemantics);
            Assert.All(photo.Stages, stage => Assert.InRange(stage.Milliseconds, 0, double.MaxValue));
            Assert.InRange(photoPrepare, 0, sourcePlace);
            Assert.True(native.TotalMilliseconds > 0);
            Assert.All(native.Stages, stage => Assert.InRange(stage.Milliseconds, 0, native.TotalMilliseconds));
            var cover = Assert.Single(native.Stages, stage => stage.Stage == "background_cover");
            if (useLayers && round == 1)
            {
                Assert.True(report.Layers!.BaseReused);
                Assert.Equal(0, cover.Milliseconds);
                Assert.True(Assert.Single(native.Stages, stage => stage.Stage == "base_clone").Milliseconds > 0);
                Assert.Equal(0UL, photo.OpaqueRows + photo.TransparentRows + photo.MixedRows);
                Assert.All(photo.Stages, stage => Assert.Equal(0, stage.Milliseconds));
            }
            else
            {
                Assert.True(cover.Milliseconds > 0);
                Assert.True(Assert.Single(native.Stages, stage => stage.Stage == "background_downsample").Milliseconds >
                            0);
                Assert.True(Assert.Single(native.Stages, stage => stage.Stage == "background_gaussian_horizontal")
                    .Milliseconds > 0);
                Assert.True(Assert.Single(native.Stages, stage => stage.Stage == "background_gaussian_vertical")
                    .Milliseconds > 0);
                Assert.True(
                    Assert.Single(native.Stages, stage => stage.Stage == "background_upsample").Milliseconds > 0);
            }

            Assert.True(Assert.Single(native.Stages, stage => stage.Stage == "output_pack").Milliseconds > 0);
            Assert.Contains(report.Stages, stage => stage.Stage == "worker.bitmap_copy");
        }
    }

    private static byte[] ReadPixels(WriteableBitmap bitmap)
    {
        using var pixels = bitmap.Lock();
        var       stride = pixels.Size.Width * 4;
        var       copy   = new byte[stride * pixels.Size.Height];
        for (var y = 0; y < pixels.Size.Height; y++)
        {
            Marshal.Copy(IntPtr.Add(pixels.Address, y * pixels.RowBytes), copy, y * stride, stride);
        }

        return copy;
    }

    private sealed class SampleMetadata : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => new()
        {
            CameraMake = "NIKON CORPORATION", CameraModel = "NIKON Z50_2", Iso = 100,
        };
    }
}
