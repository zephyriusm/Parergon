using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Images;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageExportFormattingSnapshotTests {
    [Theory]
    [InlineData("NIKON Zf")]
    [InlineData("NIKON Z50_2")]
    public async Task Batch_keeps_the_initial_symbol_setting_when_the_setting_changes_after_the_first_image(string model) {
        var configuration = new ApplicationConfigurationService(null, null);
        configuration.SetCameraModelSymbols(true);
        var images = new ImageService(new CameraMetadataSource(model));
        var fonts = new FontRegistry();
        var logos = new LogoRegistry();
        var builder = new NativeRenderRequestBuilder(
            new InfoBarPlanBuilder(new MetadataTextResolver(), fonts, logos,
                new LogoBrandResolver(logos), new InfoBarGridResolver(), new NativeTextMeasurementService()),
            new TemplateGeometryResolver(), new VisualScaleResolver(), configuration);
        var exporter = new ImageExportService(images, builder,
            new NativeImageExportWriter(new NativeRenderContractSerializer()), new OutputPathPlanner());
        var template = new TemplateJsonSerializer(configuration).Deserialize(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "legacy_templates", "card_frame", "template.json")));
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var source = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
        var directory = Directory.CreateTempSubdirectory("ParergonExportSnapshot-").FullName;
        var enabledDirectory = Directory.CreateDirectory(Path.Combine(directory, "enabled")).FullName;
        var batchDirectory = Directory.CreateDirectory(Path.Combine(directory, "batch")).FullName;
        var disabledDirectory = Directory.CreateDirectory(Path.Combine(directory, "disabled")).FullName;
        var job = new ExportJob([source], effective, enabledDirectory, OutputFormatMode.Png,
            NativeRenderContract.DefaultJpegQuality);

        var enabled = await exporter.ExportAsync(job, null, CancellationToken.None);
        Assert.Empty(enabled.Failures);
        Assert.Equal(1, enabled.Succeeded);
        var reported = new List<int>();
        var progress = new SynchronousProgress(value => {
            reported.Add(value.Completed);
            if (value.Completed == 1) {
                configuration.SetCameraModelSymbols(false);
            }
        });
        var batch = await exporter.ExportAsync(job with {
            SourcePaths = [source, source], DestinationFolder = batchDirectory,
        }, progress, CancellationToken.None);

        Assert.Empty(batch.Failures);
        Assert.Equal(2, batch.Succeeded);
        Assert.False(batch.Cancelled);
        Assert.Equal([1, 2], reported);
        Assert.False(configuration.Configuration.Global.CameraModelSymbols);
        var disabled = await exporter.ExportAsync(job with {
            DestinationFolder = disabledDirectory,
        }, null, CancellationToken.None);
        Assert.Empty(disabled.Failures);
        Assert.Equal(1, disabled.Succeeded);

        var baseline = DecodePixelHash(Path.Combine(enabledDirectory, "nikon_watermarked.png"), images);
        Assert.Equal(baseline, DecodePixelHash(Path.Combine(batchDirectory, "nikon_watermarked.png"), images));
        Assert.Equal(baseline, DecodePixelHash(Path.Combine(batchDirectory, "nikon_watermarked_01.png"), images));
        Assert.NotEqual(baseline, DecodePixelHash(Path.Combine(disabledDirectory, "nikon_watermarked.png"), images));
    }

    private static string DecodePixelHash(string path, ImageService images) {
        var image = images.Open(path);
        var pathBytes = Encoding.UTF8.GetBytes(path);
        var pathPin = GCHandle.Alloc(pathBytes, GCHandleType.Pinned);
        try {
            var request = new NativeThumbnailRequestRaw {
                SourceImageFormat = NativePreviewSourceImageFormat.Png,
                Orientation = NativePreviewImageOrientation.Normal,
                ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
                TargetLongEdge = checked((uint)Math.Max(image.PixelSize.Width, image.PixelSize.Height)),
                SourcePathUtf8 = pathPin.AddrOfPinnedObject(),
                SourcePathSize = checked((ulong)pathBytes.Length),
            };
            using var frame = ManagedNativePreviewFrameFactory.CreateThumbnailFrameFromFile(in request);
            Assert.Equal(checked((uint)image.PixelSize.Width), frame.Width);
            Assert.Equal(checked((uint)image.PixelSize.Height), frame.Height);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(BitConverter.GetBytes(frame.Width));
            hash.AppendData(BitConverter.GetBytes(frame.Height));
            var row = new byte[checked((int)frame.Width * 4)];
            for (uint index = 0; index < frame.Height; index++) {
                Marshal.Copy(IntPtr.Add(frame.Data, checked((int)(index * frame.RowStride))), row, 0, row.Length);
                hash.AppendData(row);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        } finally {
            pathPin.Free();
        }
    }

    private sealed class CameraMetadataSource(string model) : IImageMetadataSource {
        public ImageMetadata Read(ImageMetadataReadRequest request) => new() {
            CameraMake = "NIKON CORPORATION", CameraModel = model, Orientation = 1,
        };
    }

    private sealed class SynchronousProgress(Action<ExportProgress> report) : IProgress<ExportProgress> {
        public void Report(ExportProgress value) => report(value);
    }
}
