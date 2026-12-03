using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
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
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

// Opt-in measurements, with no fragile machine-speed assertion in the normal
// suite. Both producers use the same proxy, source, composition rules and fonts.
public sealed class LayeredPreviewPerformanceTests
{
    [Fact(Explicit = true)]
    public async Task Measure_template_switching()
    {
#if DEBUG
        await Task.CompletedTask;
        throw new InvalidOperationException("Run this measurement in Release with the Release native renderer.");
#else
        await AvaloniaTestRuntime.InitializeAsync();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton<IImageMetadataSource, SampleMetadata>().BuildServiceProvider();
        var renderer = services.GetRequiredService<IGalleryTemplateRenderService>();
        var documents =
 (await services.GetRequiredService<Parergon.App.Services.Templates.Documents.ITemplateLibraryRepository>()
            .LoadAllAsync(TestContext.Current.CancellationToken)).Where(result => result.Document is not null)
            .Select(result => result.Document!).ToArray();
        Assert.NotEmpty(documents);
        var path = Environment.GetEnvironmentVariable("PARERGON_PERFORMANCE_PHOTO")
            ?? Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var source = services.GetRequiredService<ImageService>().Open(path);
        var file = new FileInfo(path);
        var coldOnly = Environment.GetEnvironmentVariable("PARERGON_PERFORMANCE_COLD_ONLY") == "1";
        var results = new List<object>();
        using var process = Process.GetCurrentProcess();
        for (var round = 0; round < (coldOnly ? 1 : 6); round++) {
            foreach (var document in documents) {
                var input = new GalleryPhotoRenderInput("measurement", path, document.CurrentRevision.Snapshot) {
                    PreviewSource = source, PreviewSourceVersion =
 new ImageFileVersion(file.Length, file.LastWriteTimeUtc.Ticks),
                };
                var cpuStarted = process.TotalProcessorTime;
                var started = Stopwatch.GetTimestamp();
                var preview =
 await renderer.PreviewAsync(input, cancellationToken: TestContext.Current.CancellationToken);
                using (preview.Bitmap) {
                    process.Refresh();
                    results.Add(new { Round = round, document.TemplateId,
                        Milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                        CpuMilliseconds = (process.TotalProcessorTime - cpuStarted).TotalMilliseconds,
                        PrivateBytes = process.PrivateMemorySize64, WorkingSetBytes = process.WorkingSet64 });
                }
            }
        }
        Save("template-switch", new { Runtime = Environment.Version.ToString(), ColdOnly = coldOnly,
            MeasurementBoundary = "v8 physical-plan preview with a captured source, not the retired UI scheduler",
            SourceWidth = source.PixelSize.Width, SourceHeight = source.PixelSize.Height, Results = results,
            AssemblyHash = Hash(Path.Combine(AppContext.BaseDirectory, "Parergon.dll")),
            RendererHash = Hash(Path.Combine(AppContext.BaseDirectory, NativeRendererFileName())) });
#endif
    }

    [Fact(Explicit = true)]
    public async Task Measure_rapid_template_switching()
    {
#if DEBUG
        await Task.CompletedTask;
        throw new InvalidOperationException("Run this measurement in Release with the Release native renderer.");
#else
        await AvaloniaTestRuntime.InitializeAsync();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton<IImageMetadataSource, SampleMetadata>().BuildServiceProvider();
        var renderer = services.GetRequiredService<IGalleryTemplateRenderService>();
        var documents =
 (await services.GetRequiredService<Parergon.App.Services.Templates.Documents.ITemplateLibraryRepository>()
            .LoadAllAsync(TestContext.Current.CancellationToken)).Where(result => result.Document is not null)
            .Select(result => result.Document!).Take(3).ToArray();
        Assert.NotEmpty(documents);
        var path = Environment.GetEnvironmentVariable("PARERGON_PERFORMANCE_PHOTO")
            ?? Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var source = services.GetRequiredService<ImageService>().Open(path);
        var file = new FileInfo(path);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var pending = new List<(CancellationTokenSource Cancellation, Task<TemplatePreviewResult> Work)>();
        var started = Stopwatch.GetTimestamp();
        var completed = 0;
        var cancelled = 0;
        try {
            foreach (var document in documents) {
                if (pending.Count != 0) pending[^1].Cancellation.Cancel();
                var cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                var input = new GalleryPhotoRenderInput("measurement", path, document.CurrentRevision.Snapshot) {
                    PreviewSource = source, PreviewSourceVersion =
 new ImageFileVersion(file.Length, file.LastWriteTimeUtc.Ticks),
                };
                pending.Add((cancellation, renderer.PreviewAsync(input, cancellationToken: cancellation.Token)));
                await Task.Delay(120, timeout.Token);
            }
            foreach (var request in pending) {
                try {
                    await request.Work;
                    completed++;
                } catch (OperationCanceledException) when (request.Cancellation.IsCancellationRequested) { cancelled++; }
            }
            Assert.True(pending[^1].Work.IsCompletedSuccessfully);
            Save("rapid-template-switch", new { Runtime = Environment.Version.ToString(),
                MeasurementBoundary = "v8 preview producer cancellation, not the retired UI scheduler",
                TemplateSequence = documents.Select(document => document.TemplateId).ToArray(),
                Milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds, Completed = completed, Cancelled =
 cancelled,
                AssemblyHash = Hash(Path.Combine(AppContext.BaseDirectory, "Parergon.dll")),
                RendererHash = Hash(Path.Combine(AppContext.BaseDirectory, NativeRendererFileName())) });
        } finally {
            foreach (var request in pending) {
                request.Cancellation.Cancel();
                try { var preview =
 await request.Work; preview.Bitmap.Dispose(); } catch (OperationCanceledException) { }
                request.Cancellation.Dispose();
            }
        }
#endif
    }

    [Fact(Explicit = true)]
    public void Measure_full_and_layered_preview_edits()
    {
#if DEBUG
        throw new InvalidOperationException("Run this measurement in Release with the Release native renderer.");
#else
        AvaloniaTestRuntime.EnsureInitialized();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton<IImageMetadataSource, SampleMetadata>().BuildServiceProvider();
        var serializer = services.GetRequiredService<TemplateDocumentSerializer>();
        var templates = services.GetRequiredService<TemplateFileRenderService>();
        var sourcePath = Environment.GetEnvironmentVariable("PARERGON_PERFORMANCE_PHOTO")
            ?? Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var source = services.GetRequiredService<ImageService>().Open(sourcePath);
        var results = new List<object>();
        using var process = Process.GetCurrentProcess();
        foreach (var name in new[] { "minimal", "classic_camera", "blur_frame", "card_frame", "impression_frame", "overlay_frame" }) {
            using var proxy = V8PipelineTestFixtures.Proxy(source);
            var snapshot =
 templates.LoadSnapshot(Path.Combine(AppContext.BaseDirectory, "templates", name, "template.json"));
            var initial = V8PipelineTestFixtures.Plan(services, source, snapshot);
            var largerFont = serializer.CreateSnapshot(ChangeFontSize(snapshot.Definition));
            var rounded = serializer.CreateSnapshot(snapshot.Definition with {
                Canvas = snapshot.Definition.Canvas with { PhotoCornerRadius = 24 },
            });
            var edited = source.WithMetadata(new ImageMetadata {
                CameraMake = "NIKON CORPORATION", CameraModel = "NIKON Z fc", Iso = 800,
                FocalLengthMillimeters = 50, Aperture = 8, ShutterSpeedSeconds = 0.008m,
            });
            // Font/JIT warm-up is outside the base-cache measurements.
            using (V8PipelineTestFixtures.Render(services, initial, proxy, layers: false).Bitmap) { }
            foreach (var item in new[] {
                (Name: "initial", Snapshot: snapshot, Image: source),
                (Name: "exif", Snapshot: snapshot, Image: edited),
                (Name: "font", Snapshot: largerFont, Image: edited),
                (Name: "radius", Snapshot: rounded, Image: edited),
            }) {
                foreach (var diagnosticsEnabled in new[] { true, false }) {
                    for (var round = 0; round < 3; round++) {
                        foreach (var useLayers in new[] { false, true }) {
                            using var diagnostics = new PreviewPerformanceDiagnostics(diagnosticsEnabled);
                            using var operation = diagnostics.Start("render-measurement", "builtin." + name);
                            using var context = operation?.Enter("worker");
                            var cpuStarted = process.TotalProcessorTime;
                            var allocatedStarted = GC.GetTotalAllocatedBytes(false);
                            var started = Stopwatch.GetTimestamp();
                            ContainerNativePlan plan;
                            using (PreviewTimingOperation.MeasureCurrent("composition")) {
                                plan = V8PipelineTestFixtures.Plan(services, item.Image, item.Snapshot);
                            }
                            if (diagnosticsEnabled) {
                                var result = V8PipelineTestFixtures.RenderDiagnostic(services, plan, proxy, useLayers);
                                using (result.Bitmap) { }
                                PreviewTimingOperation.RecordCurrentNative(result.Diagnostics.ToTiming());
                                var layers = result.Diagnostics.Preview.Layers;
                                if (useLayers) PreviewTimingOperation.RecordCurrentLayers(new PreviewLayerTiming(layers.BaseReused != 0,
                                    layers.CachedPixelBytes, layers.CachedBases, layers.BaseRenderMicroseconds / 1000d, layers.ContentRenderMicroseconds / 1000d));
                            } else {
                                using (V8PipelineTestFixtures.Render(services, plan, proxy, useLayers).Bitmap) { }
                            }
                            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                            var cpu = (process.TotalProcessorTime - cpuStarted).TotalMilliseconds;
                            var allocated = GC.GetTotalAllocatedBytes(false) - allocatedStarted;
                            operation?.Complete("completed");
                            process.Refresh();
                            results.Add(new {
                                Template = "builtin." + name, Scenario = item.Name, Round = round,
                                LayersEnabled = useLayers, DiagnosticsEnabled = diagnosticsEnabled,
                                Milliseconds = elapsed, CpuMilliseconds = cpu, ManagedAllocatedBytes = allocated,
                                PrivateBytes = process.PrivateMemorySize64, WorkingSetBytes = process.WorkingSet64,
                                Report = diagnostics.RecentReports.LastOrDefault(),
                            });
                        }
                    }
                }
            }
            Console.WriteLine($"Measured full/layered edits: {name}");
        }
        Save("render-edits", new {
            Runtime = Environment.Version.ToString(), Build = "Release",
            MeasurementBoundary =
 "v8 physical-plan construction and full-size Native proxy frame; not the retired UI scheduler",
            ProxyLongEdge = Math.Max(source.PixelSize.Width, source.PixelSize.Height),
            SourceWidth = source.PixelSize.Width, SourceHeight = source.PixelSize.Height,
            AssemblyHash = Hash(Path.Combine(AppContext.BaseDirectory, "Parergon.dll")),
            RendererHash = Hash(Path.Combine(AppContext.BaseDirectory, NativeRendererFileName())),
            Results = results,
        });
#endif
    }

    private static string NativeRendererFileName() =>
        OperatingSystem.IsWindows() ? "watermark_renderer.dll" :
        OperatingSystem.IsMacOS()   ? "libwatermark_renderer.dylib" :
                                      "libwatermark_renderer.so";

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Save(string name, object result)
    {
        var outputDirectory = Environment.GetEnvironmentVariable("PARERGON_PERFORMANCE_OUTPUT")
                              ?? Path.Combine(AppContext.BaseDirectory, "test-artifacts",
                                  $"layered-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        var outputPath = Path.Combine(outputDirectory, $"{name}-{Guid.NewGuid():N}.json");
        File.WriteAllText(outputPath,
            JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(outputPath);
    }

    private static TemplateDefinition ChangeFontSize(TemplateDefinition definition)
    {
        static StyleValue<DesignFontSize>? Size(StyleValue<DesignFontSize>? style) => style?.Value is { } size
            ? style with { Value = size with { Value = size.Value * 1.5 } }
            : style;

        static TextStyle? Style(TextStyle? style) =>
            style is null ? null : style with { FontSize = Size(style.FontSize) };

        static DesignNode Node(DesignNode node)
        {
            var styled = node with { TextStyle = Style(node.TextStyle) };
            return styled is ContainerNode container
                ? container with
                {
                    Children = container.Children.Select(slot => slot with { Node = Node(slot.Node) })
                        .ToImmutableArray(),
                }
                : styled;
        }

        return definition with
        {
            RootTextStyle = Style(definition.RootTextStyle)!,
            TextStyles =
            definition.TextStyles.Select(style => style with { FontSize = Size(style.FontSize) })
                .ToImmutableArray(),
            InfoBars = definition.InfoBars.Select(bar =>
                    bar with { TextStyle = Style(bar.TextStyle), Root = (ContainerNode)Node(bar.Root) })
                .ToImmutableArray(),
        };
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
