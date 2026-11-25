using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PreviewPipelinePerformanceCachingTests
{
    [Fact]
    public async Task Layered_preview_and_proxy_cache_reuse_proxy_and_base_on_edits()
    {
        AvaloniaTestRuntime.EnsureInitialized();
        var photoPath = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        using var services    = BuildServices(diagnostics);
        var templates   = services.GetRequiredService<TemplateFileRenderService>();
        var previews    = services.GetRequiredService<TemplatePreviewService>();
        var renderer    = services.GetRequiredService<ContainerNativeRenderer>();
        var       snapshot    = WithSolidRootForeground(services,
            templates.LoadSnapshot(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera",
                "template.json")));

        var       first = await previews.RenderAsync(snapshot, photoPath, outputPpi: 300, previewLongEdge: 1280,
            TestContext.Current.CancellationToken);
        using var firstBitmap = first.Bitmap;
        var       firstReport = diagnostics.RecentReports[^1];
        Assert.Equal("studio-preview", firstReport.Kind);
        Assert.Equal("committed", firstReport.Outcome);
        Assert.False(firstReport.ProxyReused);
        Assert.Equal(nameof(PreviewProxyLevel.LongEdge1536), firstReport.ProxyLevel);
        Assert.Equal(1, renderer.ProxyCreationCount);
        Assert.Equal(1, renderer.CachedProxyCount);
        Assert.NotNull(firstReport.Native);
        Assert.NotNull(firstReport.Layers);
        Assert.False(firstReport.Layers!.BaseReused);

        var metadataEdit = new ImageMetadataOverride
        {
            CameraModel = "NIKON Z8_CUSTOM",
            Iso         = 640,
        };
        var       second = await previews.RenderWithMetadataAsync(snapshot, photoPath, metadataEdit, outputPpi: 300,
            previewLongEdge: 1280, TestContext.Current.CancellationToken);
        using var secondBitmap = second.Bitmap;
        var       secondReport = diagnostics.RecentReports[^1];
        Assert.Equal("committed", secondReport.Outcome);
        Assert.True(secondReport.ProxyReused);
        Assert.Equal(1, renderer.ProxyCreationCount);
        Assert.NotNull(secondReport.Layers);
        Assert.True(secondReport.Layers!.BaseReused);
        Assert.Equal(0d, Assert.Single(secondReport.Native!.Stages, s => s.Stage == "background_cover").Milliseconds);
        Assert.Equal(firstBitmap.PixelSize, secondBitmap.PixelSize);
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("bury_frame")]
    public async Task Layered_preview_toggle_and_env_parser_keep_pixels_identical(string templateName)
    {
        AvaloniaTestRuntime.EnsureInitialized();
        Assert.True(ContainerNativeRenderer.ParseLayeredPreviewSetting(null));
        Assert.True(ContainerNativeRenderer.ParseLayeredPreviewSetting(""));
        Assert.True(ContainerNativeRenderer.ParseLayeredPreviewSetting("1"));
        Assert.True(ContainerNativeRenderer.ParseLayeredPreviewSetting("true"));
        Assert.False(ContainerNativeRenderer.ParseLayeredPreviewSetting("0"));
        Assert.False(ContainerNativeRenderer.ParseLayeredPreviewSetting("false"));
        Assert.False(ContainerNativeRenderer.ParseLayeredPreviewSetting(" FALSE "));

        var photoPath = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        using var services    = BuildServices(diagnostics);
        var templates   = services.GetRequiredService<TemplateFileRenderService>();
        var previews    = services.GetRequiredService<TemplatePreviewService>();
        var renderer    = services.GetRequiredService<ContainerNativeRenderer>();
        var snapshot    = templates.LoadSnapshot(Path.Combine(AppContext.BaseDirectory, "templates", templateName,
            "template.json"));

        renderer.LayeredPreviewOverride = false;
        var       unlayered = await previews.RenderAsync(snapshot, photoPath, outputPpi: 300, previewLongEdge: 1280,
            TestContext.Current.CancellationToken);
        using var unlayeredBitmap = unlayered.Bitmap;
        var       unlayeredReport = diagnostics.RecentReports[^1];
        Assert.Null(unlayeredReport.Layers);

        renderer.LayeredPreviewOverride = true;
        var       layered = await previews.RenderAsync(snapshot, photoPath, outputPpi: 300, previewLongEdge: 1280,
            TestContext.Current.CancellationToken);
        using var layeredBitmap = layered.Bitmap;
        var       layeredReport = diagnostics.RecentReports[^1];
        Assert.NotNull(layeredReport.Layers);
        Assert.Equal(ReadPixels(unlayeredBitmap), ReadPixels(layeredBitmap));
    }

    [Fact]
    public async Task Auto_contrast_downsamples_and_shares_preview_proxy_on_bury_frame()
    {
        AvaloniaTestRuntime.EnsureInitialized();
        var photoPath = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        using var services    = BuildServices(diagnostics);
        var templates   = services.GetRequiredService<TemplateFileRenderService>();
        var previews    = services.GetRequiredService<TemplatePreviewService>();
        var renderer    = services.GetRequiredService<ContainerNativeRenderer>();
        var images      = services.GetRequiredService<ImageService>();
        var snapshot    = templates.LoadSnapshot(Path.Combine(AppContext.BaseDirectory, "templates", "bury_frame",
            "template.json"));

        var       preview = await previews.RenderAsync(snapshot, photoPath, outputPpi: 300, previewLongEdge: 1280,
            TestContext.Current.CancellationToken);
        using var previewBitmap = preview.Bitmap;
        var       report        = diagnostics.RecentReports[^1];
        Assert.Contains(report.Stages, s => s.Stage == "worker.auto_contrast");
        Assert.Equal(1, renderer.ProxyCreationCount);
        // 自动对比色先用共享代理档位渲染 256px 采样图并缓存代理，随后主预览直接命中该代理。
        Assert.True(report.ProxyReused);
        Assert.Equal(nameof(PreviewProxyLevel.LongEdge1536), report.ProxyLevel);

        // 验证降采样后计算出的文字前景色与全分辨率参考一致。
        var source       = images.Open(photoPath);
        var size         = PreviewImageGeometry.GetOrientedPixelSize(source);
        var fullPlan     = previews.BuildPlan(snapshot, source, new ContainerOutputContext(size, size, 300),
            TestContext.Current.CancellationToken);
        var expectedText = fullPlan.Composition.InfoBarPlacements.SelectMany(b => b.Items)
            .OfType<NativeTextInfoBarItem>().First().Color;
        var actualText = preview.Plan.Composition.InfoBarPlacements.SelectMany(b => b.Items)
            .OfType<NativeTextInfoBarItem>().First().Color;
        Assert.Equal(expectedText, actualText);
    }

    [Fact]
    public async Task File_modification_invalidates_proxy_and_loaded_image_caches()
    {
        AvaloniaTestRuntime.EnsureInitialized();
        var sourcePhoto = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var tempRoot    = Path.Combine(Path.GetTempPath(), "ParergonCacheTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var tempPhoto = Path.Combine(tempRoot, "sample_secret_name.jpg");
            File.Copy(sourcePhoto, tempPhoto);

            var metadataCounter = new CountingMetadataSource();
            using var diagnostics = new PreviewPerformanceDiagnostics(true);
            using var services    = BuildServices(diagnostics, metadataCounter);
            var templates   = services.GetRequiredService<TemplateFileRenderService>();
            var previews    = services.GetRequiredService<TemplatePreviewService>();
            var renderer    = services.GetRequiredService<ContainerNativeRenderer>();
            var       snapshot    = WithSolidRootForeground(services,
                templates.LoadSnapshot(Path.Combine(AppContext.BaseDirectory, "templates",
                    "classic_camera", "template.json")));

            var first = await previews.RenderAsync(snapshot, tempPhoto, outputPpi: 300, previewLongEdge: 1280,
                TestContext.Current.CancellationToken);
            using (first.Bitmap)
            {
                Assert.Equal(1, metadataCounter.Calls);
                Assert.Equal(1, renderer.ProxyCreationCount);
                Assert.Equal(1, previews.CachedSourceCount);
            }

            // 未修改文件的第二次渲染同时复用 LoadedImage 与 PreviewProxy。
            var second = await previews.RenderAsync(snapshot, tempPhoto, outputPpi: 300, previewLongEdge: 1280,
                TestContext.Current.CancellationToken);
            using (second.Bitmap)
            {
                Assert.Equal(1, metadataCounter.Calls);
                Assert.Equal(1, renderer.ProxyCreationCount);
                Assert.True(diagnostics.RecentReports[^1].ProxyReused);
            }

            // 更新文件修改时间戳以模拟磁盘文件替换，两个缓存都必须失效重建。
            var nextTimestamp = File.GetLastWriteTimeUtc(tempPhoto).AddSeconds(5);
            File.SetLastWriteTimeUtc(tempPhoto, nextTimestamp);
            var third = await previews.RenderAsync(snapshot, tempPhoto, outputPpi: 300, previewLongEdge: 1280,
                TestContext.Current.CancellationToken);
            using (third.Bitmap)
            {
                Assert.Equal(2, metadataCounter.Calls);
                Assert.Equal(2, renderer.ProxyCreationCount);
                Assert.False(diagnostics.RecentReports[^1].ProxyReused);
                Assert.Equal(1, renderer.CachedProxyCount);
                Assert.Equal(1, previews.CachedSourceCount);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Gallery_and_studio_emit_complete_sanitized_timing_reports_and_cancel_status()
    {
        AvaloniaTestRuntime.EnsureInitialized();
        var photoPath = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        using var services    = BuildServices(diagnostics);
        var templates = services.GetRequiredService<TemplateFileRenderService>();
        var previews  = services.GetRequiredService<TemplatePreviewService>();
        var gallery   = services.GetRequiredService<GalleryTemplateRenderService>();
        var snapshot  = templates.LoadSnapshot(Path.Combine(AppContext.BaseDirectory, "templates", "bury_frame",
            "template.json"));

        var studioResult = await previews.RenderAsync(snapshot, photoPath, outputPpi: 300,
            previewLongEdge: 1280, TestContext.Current.CancellationToken);
        using (studioResult.Bitmap)
        {
            var studioReport = diagnostics.RecentReports[^1];
            AssertSanitizedCompleteReport(studioReport, "studio-preview", photoPath);
        }

        var galleryInput  = new GalleryPhotoRenderInput("gallery-item-1", photoPath, snapshot);
        var galleryResult = await gallery.PreviewAsync(galleryInput, previewLongEdge: 1280,
            TestContext.Current.CancellationToken);
        using (galleryResult.Bitmap)
        {
            var galleryReport = diagnostics.RecentReports[^1];
            AssertSanitizedCompleteReport(galleryReport, "gallery-preview", photoPath);
        }

        // 测试工作线程内部取消路径能记录 canceled 结局。
        using var cancelCts      = new CancellationTokenSource();
        var       cancelingSource = new CancelingMetadataSource(cancelCts);
        using var cancelDiag      = new PreviewPerformanceDiagnostics(true);
        using var cancelServices  = BuildServices(cancelDiag, cancelingSource);
        var       cancelPreviews  = cancelServices.GetRequiredService<TemplatePreviewService>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cancelPreviews.RenderAsync(snapshot, photoPath, outputPpi: 300, previewLongEdge: 1280,
                cancelCts.Token));
        var canceledReport = Assert.Single(cancelDiag.RecentReports);
        Assert.Equal("canceled", canceledReport.Outcome);
    }

    private static void AssertSanitizedCompleteReport(PreviewTimingReport report, string expectedKind, string photoPath)
    {
        Assert.Equal(expectedKind, report.Kind);
        Assert.Equal("committed", report.Outcome);
        Assert.Contains(report.Stages, s => s.Stage == "worker.source_load");
        Assert.Contains(report.Stages, s => s.Stage == "worker.evaluate_plan");
        Assert.Contains(report.Stages, s => s.Stage == "worker.render_preview");
        Assert.Contains(report.Stages, s => s.Stage == "worker.proxy_acquire");
        Assert.Contains(report.Stages, s => s.Stage == "worker.composition_scale_serialize");
        Assert.Contains(report.Stages, s => s.Stage == "worker.bitmap_copy");
        Assert.NotNull(report.Native);
        Assert.NotNull(report.Layers);
        var json = JsonSerializer.Serialize(report);
        Assert.DoesNotContain("DSC_0411-3", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(photoPath, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CameraModel", json, StringComparison.Ordinal);
    }

    private static TemplateSnapshot WithSolidRootForeground(IServiceProvider services, TemplateSnapshot snapshot) =>
        services.GetRequiredService<TemplateDocumentSerializer>().CreateSnapshot(snapshot.Definition with
        {
            RootTextStyle = snapshot.Definition.RootTextStyle with
            {
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF222222" })
            }
        });

    private static ServiceProvider BuildServices(PreviewPerformanceDiagnostics diagnostics,
        IImageMetadataSource? metadataSource = null)
    {
        var collection = new ServiceCollection()
            .AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton(diagnostics);
        if (metadataSource is not null)
        {
            collection.AddSingleton(metadataSource);
        }
        else
        {
            collection.AddSingleton<IImageMetadataSource, SampleMetadata>();
        }

        return collection.BuildServiceProvider();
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
            CameraMake             = "NIKON CORPORATION",
            CameraModel            = "NIKON Z50_2",
            Iso                    = 100,
            FocalLengthMillimeters = 35,
            Aperture               = 5.6,
            ShutterSpeedSeconds    = 0.004m,
        };
    }

    private sealed class CountingMetadataSource : IImageMetadataSource
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public ImageMetadata Read(ImageMetadataReadRequest request)
        {
            Interlocked.Increment(ref _calls);
            return new ImageMetadata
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

    private sealed class CancelingMetadataSource(CancellationTokenSource cts) : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request)
        {
            cts.Cancel();
            return new ImageMetadata { CameraMake = "NIKON CORPORATION" };
        }
    }
}
