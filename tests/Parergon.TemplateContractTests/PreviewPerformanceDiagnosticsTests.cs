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

public sealed class PreviewPerformanceDiagnosticsTests
{
    [Fact]
    public async Task Disabled_diagnostics_do_not_create_a_file_or_operation()
    {
        var       path        = ArtifactPath();
        using var diagnostics = new PreviewPerformanceDiagnostics(false, path);

        Assert.Null(diagnostics.Start("template-switch", "classic-camera"));
        await diagnostics.FlushAsync();

        Assert.Empty(diagnostics.RecentReports);
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public async Task Timings_follow_async_contexts_and_record_each_completion_only_once()
    {
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        using var operation   = diagnostics.Start("template-switch", "classic-camera", resumedSession: true)!;
        using (operation.Enter("ui"))
        {
            using (PreviewTimingOperation.MeasureCurrent("text_measurement"))
            {
            }

            await Task.Run(() =>
            {
                using var worker = operation.Enter("worker");
                using (PreviewTimingOperation.MeasureCurrent("text_measurement"))
                {
                }
            }, TestContext.Current.CancellationToken);
            using (PreviewTimingOperation.MeasureCurrent("text_measurement"))
            {
            }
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
        using (PreviewTimingOperation.MeasureCurrent("outside_operation"))
        {
        }

        Assert.DoesNotContain(report.Stages, stage => stage.Stage == "outside_operation");
    }

    [Fact]
    public void Recent_reports_are_bounded_and_incomplete_selection_is_reported()
    {
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        for (var index = 0; index < 160; index++)
        {
            using var operation = diagnostics.Start("template-switch", "minimal")!;
            operation.Checkpoint("ui.build_template");
        }

        Assert.Equal(128, diagnostics.RecentReports.Count);
        Assert.Equal(33, diagnostics.RecentReports[0].OperationId);
        Assert.All(diagnostics.RecentReports, report => Assert.Equal("not-queued", report.Outcome));
    }

    [Fact]
    public async Task Json_lines_are_flushed_without_source_paths_or_metadata_values()
    {
        var       path        = ArtifactPath();
        using var diagnostics = new PreviewPerformanceDiagnostics(true, path);
        using var operation   = diagnostics.Start("preview", "minimal")!;
        operation.SetSource(new RasterImageSize(1920, 1080), PreviewProxyLevel.LongEdge1024);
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
    public async Task Unwritable_or_existing_log_target_cannot_fail_the_operation_or_overwrite_data(bool existingFile)
    {
        var path = ArtifactPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (existingFile)
        {
            await File.WriteAllTextAsync(path, "Existing file", TestContext.Current.CancellationToken);
        }
        else
        {
            Directory.CreateDirectory(path);
        }

        using var diagnostics = new PreviewPerformanceDiagnostics(true, path);
        diagnostics.Start("preview", "minimal")!.Complete("committed");

        await diagnostics.FlushAsync();

        Assert.Equal("committed", Assert.Single(diagnostics.RecentReports).Outcome);
        Assert.NotNull(diagnostics.LogFailureType);
        if (existingFile)
        {
            Assert.Equal("Existing file", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        }
        else
        {
            Assert.True(Directory.Exists(path));
        }
    }

    [Fact]
    public void Canceled_and_failed_operations_keep_separate_outcomes_without_recording_private_values()
    {
        using var diagnostics = new PreviewPerformanceDiagnostics(true);
        using (var canceled = diagnostics.Start("source-load", "captured")!)
        {
            canceled.Checkpoint("source_load");
            canceled.Complete("canceled");
        }

        using (var failed = diagnostics.Start("source-load", "captured")!)
        {
            failed.Complete("failed", new IOException("private-source-path"));
        }

        Assert.Equal(2, diagnostics.RecentReports.Count);
        var first = diagnostics.RecentReports[0];
        Assert.Equal("canceled", first.Outcome);
        Assert.Null(first.FailureType);
        Assert.Single(first.Stages, stage => stage.Stage == "source_load");
        var second = diagnostics.RecentReports[1];
        Assert.Equal("failed", second.Outcome);
        Assert.Equal("IOException", second.FailureType);
        Assert.DoesNotContain(diagnostics.RecentReports, report => report.Outcome == "committed");
    }

    private static ServiceProvider CreateServices(PreviewPerformanceDiagnostics diagnostics) =>
        new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton(diagnostics).BuildServiceProvider();

    private static async Task<PreviewTimingReport> WaitForReportAsync(PreviewPerformanceDiagnostics diagnostics,
        int count)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (diagnostics.RecentReports.Count < count)
        {
            await Task.Delay(10, timeout.Token);
        }

        return diagnostics.RecentReports[count - 1];
    }

    private static string ArtifactPath() => Path.Combine(AppContext.BaseDirectory,
        "test-artifacts", "preview-timings", Guid.NewGuid().ToString("N"), "timings.jsonl");
}
