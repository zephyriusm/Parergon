using System.Reflection;
using System.Text.Json;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PreviewPerformanceDiagnosticsTests {
    [Fact]
    public async Task Disabled_diagnostics_do_not_create_a_file_or_operation() {
        var path = ArtifactPath();
        using var diagnostics = new PreviewPerformanceDiagnostics(false, path);

        Assert.Null(diagnostics.Start("template-switch", "classic-camera"));
        await diagnostics.FlushAsync();

        Assert.Empty(diagnostics.RecentReports);
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public async Task Timings_follow_async_contexts_and_record_each_completion_only_once() {
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        using var operation = diagnostics.Start("template-switch", "classic-camera", resumedSession: true)!;
        using (operation.Enter("ui")) {
            using (PreviewTimingOperation.MeasureCurrent("text_measurement")) { }
            await Task.Run(() => {
                using var worker = operation.Enter("worker");
                using (PreviewTimingOperation.MeasureCurrent("text_measurement")) { }
            }, TestContext.Current.CancellationToken);
            using (PreviewTimingOperation.MeasureCurrent("text_measurement")) { }
        }

        operation.Complete("committed");
        operation.Complete("failed", new IOException("private-path"));

        var report = Assert.Single(diagnostics.RecentReports);
        Assert.Equal("committed", report.Outcome);
        Assert.True(report.ResumedSession);
        Assert.Null(report.FailureType);
        Assert.Equal(2, Assert.Single(report.Stages, stage => stage.Stage == "ui.text_measurement").Calls);
        Assert.Equal(1, Assert.Single(report.Stages, stage => stage.Stage == "worker.text_measurement").Calls);
        Assert.All(report.Stages, stage => Assert.InRange(stage.Milliseconds, 0, report.TotalMilliseconds));
        using (PreviewTimingOperation.MeasureCurrent("outside_operation")) { }
        Assert.DoesNotContain(report.Stages, stage => stage.Stage == "outside_operation");
    }

    [Fact]
    public void Recent_reports_are_bounded_and_incomplete_selection_is_reported() {
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        for (var index = 0; index < 160; index++) {
            using var operation = diagnostics.Start("template-switch", "minimal")!;
            operation.Checkpoint("ui.build_template");
        }

        Assert.Equal(128, diagnostics.RecentReports.Count);
        Assert.Equal(33, diagnostics.RecentReports[0].OperationId);
        Assert.All(diagnostics.RecentReports, report => Assert.Equal("not-queued", report.Outcome));
    }

    [Fact]
    public async Task Json_lines_are_flushed_without_source_paths_or_metadata_values() {
        var path = ArtifactPath();
        using var diagnostics = new PreviewPerformanceDiagnostics(true, path);
        using var operation = diagnostics.Start("preview", "minimal")!;
        operation.SetRequest(CreateRequest());
        operation.SetProxyReused(true);
        operation.Complete("failed", new IOException("Secret photo path and EXIF"));

        await diagnostics.FlushAsync();

        Assert.Null(diagnostics.LogFailureType);
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var json = Assert.Single((await reader.ReadToEndAsync(TestContext.Current.CancellationToken))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries));
        using var document = JsonDocument.Parse(json);
        Assert.Equal("failed", document.RootElement.GetProperty("Outcome").GetString());
        Assert.True(document.RootElement.GetProperty("ProxyReused").GetBoolean());
        Assert.Equal("IOException", document.RootElement.GetProperty("FailureType").GetString());
        Assert.DoesNotContain("Secret", json);
        Assert.DoesNotContain("SourcePath", json);
        Assert.DoesNotContain("CameraModel", json);
        Assert.DoesNotContain("RawTags", json);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unwritable_or_existing_log_target_cannot_fail_the_operation_or_overwrite_data(bool existingFile) {
        var path = ArtifactPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (existingFile) {
            await File.WriteAllTextAsync(path, "Existing file", TestContext.Current.CancellationToken);
        } else {
            Directory.CreateDirectory(path);
        }
        using var diagnostics = new PreviewPerformanceDiagnostics(true, path);
        diagnostics.Start("preview", "minimal")!.Complete("committed");

        await diagnostics.FlushAsync();

        Assert.Equal("committed", Assert.Single(diagnostics.RecentReports).Outcome);
        Assert.NotNull(diagnostics.LogFailureType);
        if (existingFile) {
            Assert.Equal("Existing file", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        } else {
            Assert.True(Directory.Exists(path));
        }
    }

    [Fact]
    public Task Template_switch_report_includes_ui_and_render_stages_and_proxy_reuse() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var diagnostics = new PreviewPerformanceDiagnostics(true);
            using var services = CreateServices(diagnostics);
            var host = services.GetRequiredService<MainViewModel>();
            var source = CreateRequest().SourceImage;
            typeof(MainViewModel).GetMethod("SetLoadedImage", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(host, [source]);
            host.UpdatePreviewViewport(new PreviewViewportState(), new Size(800, 600), 1d);
            var loader = services.GetRequiredService<TemplateLoader>();
            var minimal = loader.LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory,
                "fixtures", "legacy_templates", "minimal", "template.json"));
            var classic = loader.LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory,
                "fixtures", "legacy_templates", "classic_camera", "template.json"));

            host.SetActiveTemplate(minimal.Template, minimal.Capabilities);
            var first = await WaitForReportAsync(diagnostics, 1);
            host.SetActiveTemplate(classic.Template, classic.Capabilities);
            var second = await WaitForReportAsync(diagnostics, 2);
            host.SetActiveTemplate(minimal.Template, minimal.Capabilities);
            var third = await WaitForReportAsync(diagnostics, 3);

            Assert.All(new[] { first, second, third }, report => {
                Assert.Equal("template-switch", report.Kind);
                Assert.Equal("committed", report.Outcome);
                Assert.Contains(report.Stages, stage => stage.Stage == "ui.refresh_editors");
                Assert.Contains(report.Stages, stage => stage.Stage == "ui.canvas_geometry");
                Assert.Contains(report.Stages, stage => stage.Stage == "worker.composition");
                Assert.Contains(report.Stages, stage => stage.Stage == "worker.native_render");
                Assert.Contains(report.Stages, stage => stage.Stage == "worker.bitmap_copy");
                Assert.Contains(report.Stages, stage => stage.Stage == "ui.commit");
                Assert.True(report.TotalMilliseconds >= 0);
            });
            Assert.False(first.ProxyReused);
            Assert.Contains(second.Stages, stage => stage.Stage == "worker.text_measurement");
            Assert.True(second.ProxyReused);
            Assert.True(third.ProxyReused);
            Assert.False(first.ResumedSession);
            Assert.False(second.ResumedSession);
            Assert.True(third.ResumedSession);
        });

    [Fact]
    public Task Superseded_wait_and_failed_render_have_separate_outcomes() => AvaloniaTestRuntime.RunAsync(async () => {
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        using var services = CreateServices(diagnostics);
        var scheduler = services.GetRequiredService<PreviewRenderScheduler>();
        var request = CreateRequest();
        scheduler.Request(request, TimeSpan.FromSeconds(2), (_, bitmap) => { bitmap.Dispose(); return true; });
        scheduler.Request(request with {
            ImageVersion = 2,
            SourceImage = new LoadedImage(Path.Combine(AppContext.BaseDirectory, "nonexistent-private.png"),
                ImageFileFormat.Png, request.SourceImage.PixelSize, null, new ImageMetadata()),
        }, TimeSpan.Zero, (_, bitmap) => { bitmap.Dispose(); return true; });

        await WaitForReportAsync(diagnostics, 2);

        Assert.Contains(diagnostics.RecentReports, report => report.Outcome == "canceled"
            && report.Stages.Any(stage => stage.Stage == "debounce"));
        Assert.Contains(diagnostics.RecentReports, report => report.Outcome == "failed"
            && report.FailureType is not null);
        Assert.DoesNotContain(diagnostics.RecentReports, report => report.Outcome == "committed");
    });

    private static ServiceProvider CreateServices(PreviewPerformanceDiagnostics diagnostics) =>
        new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton(diagnostics).BuildServiceProvider();

    private static PreviewRenderRequest CreateRequest() {
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
        using var stream = File.OpenRead(sourcePath);
        var source = new LoadedImage(sourcePath, ImageFileFormat.Png,
            ImageDimensionReader.Read(stream, ImageFileFormat.Png), null, new ImageMetadata {
                CameraMake = "NIKON CORPORATION", CameraModel = "NIKON Z50_2", Iso = 100,
            });
        var template = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator()).Load(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json"));
        return new PreviewRenderRequest(sourcePath, 1, 1, 1, source,
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template),
            PreviewProxyLevel.LongEdge1024, NativePreviewColorConfiguration.SourceIccToSrgb);
    }

    private static async Task<PreviewTimingReport> WaitForReportAsync(PreviewPerformanceDiagnostics diagnostics, int count) {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (diagnostics.RecentReports.Count < count) {
            await Task.Delay(10, timeout.Token);
        }
        return diagnostics.RecentReports[count - 1];
    }

    private static string ArtifactPath() => Path.Combine(AppContext.BaseDirectory,
        "test-artifacts", "preview-timings", Guid.NewGuid().ToString("N"), "timings.jsonl");
}
