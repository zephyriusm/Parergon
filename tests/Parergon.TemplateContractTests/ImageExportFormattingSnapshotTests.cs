using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageExportFormattingSnapshotTests
{
    [Theory]
    [InlineData("NIKON Zf")]
    [InlineData("NIKON Z50_2")]
    public Task
        Batch_keeps_the_captured_formatting_policy_when_preferences_change_after_the_first_image(string model) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var configuration = new ApplicationConfigurationService(null, null);
            configuration.SetCameraModelSymbols(true);
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton(configuration).AddSingleton<IImageMetadataSource>(new CameraMetadataSource(model))
                .BuildServiceProvider();
            var images     = services.GetRequiredService<ImageService>();
            var exporter   = services.GetRequiredService<IGalleryTemplateRenderService>();
            var serializer = services.GetRequiredService<TemplateDocumentSerializer>();
            var snapshot = V8PipelineTestFixtures.Snapshot(new DesignTextContent
            {
                Segments = [new MetadataBinding { Field = "camera.model" }],
            });
            var enabledSnapshot = serializer.CreateSnapshot(snapshot.Definition with
            {
                Formatting = snapshot.Definition.Formatting with
                {
                    CameraModelSymbols = configuration.Configuration.Global.CameraModelSymbols
                },
            });
            var source            = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
            var directory         = Directory.CreateTempSubdirectory("ParergonExportSnapshot-").FullName;
            var enabledDirectory  = Directory.CreateDirectory(Path.Combine(directory, "enabled")).FullName;
            var batchDirectory    = Directory.CreateDirectory(Path.Combine(directory, "batch")).FullName;
            var disabledDirectory = Directory.CreateDirectory(Path.Combine(directory, "disabled")).FullName;
            var input             = new GalleryPhotoRenderInput("photo", source, enabledSnapshot);
            var enabledPlan       = await exporter.ValidateAsync(input);
            var expectedSymbol    = model == "NIKON Zf" ? "NIKON ℤ ƒ" : "NIKON ℤ 50Ⅱ";
            Assert.Equal(expectedSymbol, Assert.Single(enabledPlan.Plan.Composition.InfoBarPlacements
                .SelectMany(bar => bar.Items)
                .OfType<NativeTextInfoBarItem>()).Text);
            var enabled = await exporter.ExportAsync([input], enabledDirectory, OutputFormatMode.Png,
                NativeRenderContract.DefaultJpegQuality, null, CancellationToken.None);
            Assert.Empty(enabled.Failures);
            Assert.Equal(1, enabled.Succeeded);
            var reported = new List<int>();
            var inputs   = new List<GalleryPhotoRenderInput> { input, input with { PhotoId = "second" } };
            var progress = new SynchronousProgress(value =>
            {
                reported.Add(value.Completed);
                if (value.Completed == 1)
                {
                    configuration.SetCameraModelSymbols(false);
                    // Only a separately captured design adopts new preferences. An in-flight
                    // batch has already captured both its inputs and their published formatting.
                    var changed = serializer.CreateSnapshot(snapshot.Definition with
                    {
                        Formatting = snapshot.Definition.Formatting with { CameraModelSymbols = false },
                    });
                    inputs[1] = inputs[1] with { Snapshot = changed };
                }
            });
            var batch = await exporter.ExportAsync(inputs, batchDirectory, OutputFormatMode.Png,
                NativeRenderContract.DefaultJpegQuality, progress, CancellationToken.None);

            Assert.Empty(batch.Failures);
            Assert.Equal(2, batch.Succeeded);
            Assert.False(batch.Cancelled);
            Assert.Equal([1, 2], reported);
            Assert.False(configuration.Configuration.Global.CameraModelSymbols);
            Assert.True(enabledSnapshot.Definition.Formatting.CameraModelSymbols);
            Assert.False(inputs[1].Snapshot.Definition.Formatting.CameraModelSymbols);
            var disabledPlan = await exporter.ValidateAsync(inputs[1]);
            Assert.Equal(model, Assert.Single(disabledPlan.Plan.Composition.InfoBarPlacements
                .SelectMany(bar => bar.Items)
                .OfType<NativeTextInfoBarItem>()).Text);
            var disabled = await exporter.ExportAsync([inputs[1]], disabledDirectory, OutputFormatMode.Png,
                NativeRenderContract.DefaultJpegQuality, null, CancellationToken.None);
            Assert.Empty(disabled.Failures);
            Assert.Equal(1, disabled.Succeeded);

            var baseline = DecodePixelHash(Path.Combine(enabledDirectory, "nikon_watermarked.png"), images);
            Assert.Equal(baseline, DecodePixelHash(Path.Combine(batchDirectory, "nikon_watermarked.png"), images));
            Assert.Equal(baseline, DecodePixelHash(Path.Combine(batchDirectory, "nikon_watermarked_01.png"), images));
            Assert.NotEqual(baseline,
                DecodePixelHash(Path.Combine(disabledDirectory, "nikon_watermarked.png"), images));
        });

    private static string DecodePixelHash(string path, ImageService images)
    {
        var image     = images.Open(path);
        var pathBytes = Encoding.UTF8.GetBytes(path);
        var pathPin   = GCHandle.Alloc(pathBytes, GCHandleType.Pinned);
        try
        {
            var request = new NativeThumbnailRequestRaw
            {
                SourceImageFormat  = NativePreviewSourceImageFormat.Png,
                Orientation        = NativePreviewImageOrientation.Normal,
                ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
                TargetLongEdge     = checked((uint)Math.Max(image.PixelSize.Width, image.PixelSize.Height)),
                SourcePathUtf8     = pathPin.AddrOfPinnedObject(),
                SourcePathSize     = checked((ulong)pathBytes.Length),
            };
            using var frame = ManagedNativePreviewFrameFactory.CreateThumbnailFrameFromFile(in request);
            Assert.Equal(checked((uint)image.PixelSize.Width), frame.Width);
            Assert.Equal(checked((uint)image.PixelSize.Height), frame.Height);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(BitConverter.GetBytes(frame.Width));
            hash.AppendData(BitConverter.GetBytes(frame.Height));
            var row = new byte[checked((int)frame.Width * 4)];
            for (uint index = 0; index < frame.Height; index++)
            {
                Marshal.Copy(IntPtr.Add(frame.Data, checked((int)(index * frame.RowStride))), row, 0, row.Length);
                hash.AppendData(row);
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally
        {
            pathPin.Free();
        }
    }

    private sealed class CameraMetadataSource(string model) : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => new()
        {
            CameraMake = "NIKON CORPORATION", CameraModel = model, Orientation = 1,
        };
    }

    private sealed class SynchronousProgress(Action<ExportProgress> report) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value) => report(value);
    }
}
