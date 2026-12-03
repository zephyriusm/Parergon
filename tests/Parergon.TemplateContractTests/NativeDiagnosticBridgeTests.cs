using System.Text;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NativeDiagnosticBridgeTestCollection
{
    public const string Name = "NativeDiagnosticBridgeSerialCollection";
}

[Collection(NativeDiagnosticBridgeTestCollection.Name)]
public sealed class NativeDiagnosticBridgeTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "ParergonNativeDiagTests-" + Guid.NewGuid().ToString("N"));

    static NativeDiagnosticBridgeTests()
    {
        AvaloniaTestRuntime.EnsureInitialized();
    }

    public NativeDiagnosticBridgeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch
            {
                // 忽略临时目录清理竞争。
            }
        }
    }

    [Fact]
    public void Native_bridge_routes_cpp_decode_export_and_text_errors_to_log_and_exceptions()
    {
        var logDir   = Path.Combine(_root, "logs");
        var reporter = new AppDiagnosticReporter(DiagnosticSeverity.Info);

        using var logService = new ApplicationLogService(reporter, new ApplicationLogOptions
        {
            LogDirectory = logDir,
        });
        logService.StartSession();

        using (var bridge = new NativeDiagnosticBridge(reporter))
        {
            bridge.Start();
            Assert.True(bridge.IsRendererBridgeActive);
            Assert.True(bridge.IsTextBridgeActive);

            // 1. 原生缩略图解码缺失文件：透传 C++ JpegDecoder 具体原因并落盘 [Native.Thumbnail]
            var thumbnailRenderer = new NativeThumbnailBitmapRenderer();
            var missingPhoto      = Path.Combine(_root, "missing-source.jpg");
            var thumbEx = Assert.Throws<InvalidOperationException>(() =>
                thumbnailRenderer.Render(missingPhoto, ImageFileFormat.Jpeg, orientation: 1, targetLongEdge: 128));
            Assert.Contains("Could not open JPEG input file for reading.", thumbEx.Message, StringComparison.Ordinal);

            // 2. 原生导出解码损坏文件：NativeImageExportException 携带 C++ NativeDetail 且落盘 [Native.Decode]
            var corruptJpeg = Path.Combine(_root, "corrupt.jpg");
            File.WriteAllBytes(corruptJpeg, "not-a-valid-jpeg-stream"u8.ToArray());
            var outputPath = Path.Combine(_root, "out.jpg");

            var exportWriter  = new NativeImageExportWriter(new NativeRenderContractSerializer());
            var exportRequest = CreateMinimalExportRequest(corruptJpeg, outputPath);
            var exportEx      = Assert.Throws<NativeImageExportException>(() => exportWriter.Write(exportRequest, orientation: 1));
            Assert.Equal(NativeExportFileStatus.InputFailed, exportEx.Status);
            Assert.False(string.IsNullOrWhiteSpace(exportEx.NativeDetail));
            Assert.Contains(exportEx.NativeDetail!, exportEx.Message, StringComparison.Ordinal);

            // 3. 原生文本测量缺失字体：透传 FreeType 错误详情且落盘 [Native.Text]
            var textService = new NativeTextMeasurementService();
            var missingFont = Path.Combine(_root, "missing-font.ttf");
            var textEx      = Assert.Throws<InvalidOperationException>(() =>
                textService.Measure(missingFont, "Parergon", fontSizePx: 24.0));
            Assert.DoesNotContain("failed with status", textEx.Message, StringComparison.OrdinalIgnoreCase);

            // 4. 封装进 DiagnosticEntry 后，一键复制文本包含完整的 C++ 根因详情
            var uiDiagnostic = reporter.ReportError("Gallery.Export", exportEx.Message, exportEx);
            var clipboard    = uiDiagnostic.ToClipboardText();
            Assert.Contains(exportEx.NativeDetail!, clipboard, StringComparison.Ordinal);
        }

        logService.Flush();
        var logText = ReadActiveLogText(logService.ActiveLogFilePath!);

        Assert.Contains("[ERROR] [N#", logText, StringComparison.Ordinal);
        Assert.Contains("[Native.Thumbnail] Could not open JPEG input file for reading.", logText, StringComparison.Ordinal);
        Assert.Contains("[Native.Decode]", logText, StringComparison.Ordinal);
        Assert.Contains("[Native.Text]", logText, StringComparison.Ordinal);
    }

    [Fact]
    public void Toggling_debug_logging_dynamically_switches_cpp_native_debug_emissions_without_restart()
    {
        var logDir     = Path.Combine(_root, "logs");
        var reporter   = new AppDiagnosticReporter(DiagnosticSeverity.Info);
        var sampleJpeg = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
        var renderer   = new NativeThumbnailBitmapRenderer();

        using var logService = new ApplicationLogService(reporter, new ApplicationLogOptions
        {
            LogDirectory = logDir,
        });
        logService.StartSession();

        using (var bridge = new NativeDiagnosticBridge(reporter))
        {
            bridge.Start();

            // 1. 默认 Info 级别：正常渲染不产生任何 C++ Debug 日志噪音
            using (var thumb1 = renderer.Render(sampleJpeg, ImageFileFormat.Jpeg, orientation: 1, targetLongEdge: 128))
            {
                Assert.True(thumb1.PixelSize.Width > 0);
            }

            logService.Flush();
            var infoOnlyText = ReadActiveLogText(logService.ActiveLogFilePath!);
            Assert.DoesNotContain("[Native.Thumbnail] Thumbnail rendered:", infoOnlyText, StringComparison.Ordinal);

            // 2. 动态开启 Debug 详细日志：无需重启，C++ 侧立即上报阶段耗时摘要
            reporter.SetDebugLoggingEnabled(true);
            using (var thumb2 = renderer.Render(sampleJpeg, ImageFileFormat.Jpeg, orientation: 1, targetLongEdge: 128))
            {
                Assert.True(thumb2.PixelSize.Width > 0);
            }

            logService.Flush();
            var debugEnabledText = ReadActiveLogText(logService.ActiveLogFilePath!);
            Assert.Contains("[DEBUG] [N#", debugEnabledText, StringComparison.Ordinal);
            Assert.Contains("[Native.Thumbnail] Thumbnail rendered:", debugEnabledText, StringComparison.Ordinal);

            // 3. 动态关闭 Debug 详细日志：C++ 热路径立即恢复静默短路
            var countBeforeDisable = CountOccurrences(debugEnabledText, "[Native.Thumbnail] Thumbnail rendered:");
            Assert.Equal(1, countBeforeDisable);

            reporter.SetDebugLoggingEnabled(false);
            using (var thumb3 = renderer.Render(sampleJpeg, ImageFileFormat.Jpeg, orientation: 1, targetLongEdge: 128))
            {
                Assert.True(thumb3.PixelSize.Width > 0);
            }

            logService.Flush();
            var afterDisableText = ReadActiveLogText(logService.ActiveLogFilePath!);
            Assert.Equal(1, CountOccurrences(afterDisableText, "[Native.Thumbnail] Thumbnail rendered:"));
        }
    }

    private static NativeRenderRequest CreateMinimalExportRequest(string inputPath, string outputPath)
    {
        var emptyEdge = new NativeResolvedFrameSide(FrameSideType.None, new PixelRect(0, 0, 0, 0), null, null);
        var layout = new NativeResolvedLayout(
            new RasterImageSize(16, 16),
            new PixelRect(0, 0, 16, 16),
            new NativeResolvedFrame(emptyEdge, emptyEdge, emptyEdge, emptyEdge),
            []);
        var composition = new NativeCompositionPlan(layout, []);

        return new NativeRenderRequest(
            NativeRenderContract.Version,
            new NativeInputImage(inputPath, NativeImageFormat.Jpeg, new RasterImageSize(16, 16)),
            new NativeOutputImage(outputPath, NativeImageFormat.Jpeg, JpegQuality: 90),
            composition);
    }

    private static string ReadActiveLogText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
