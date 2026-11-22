using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using SkiaSharp;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryV8RenderServiceTests
{
    [Theory]
    [InlineData("DSC_0411-3.jpg", "NIKON Z 30")]
    [InlineData("_DSC9219-2.png", "ILCE-7M4")]
    public Task Real_photos_keep_native_geometry_and_read_photo_metadata_overrides_without_freezing_the_binding(
        string name, string expectedModel) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture  = new Fixture();
            var       snapshot = StudioTestFixtures.Document().CurrentRevision.Snapshot;
            var input = new GalleryPhotoRenderInput(Guid.NewGuid().ToString("N"),
                Path.Combine(AppContext.BaseDirectory, "photos", name), snapshot,
                OutputPpi: 300);
            var original = await fixture.Renderer.ValidateAsync(input, TestContext.Current.CancellationToken);
            Assert.Equal(expectedModel, Assert.Single(Texts(original.Plan)).Text);
            var overridden = input with
            {
                MetadataOverride = new ImageMetadataOverride
                {
                    HasCamera = true, CameraMake = "NIKON", CameraModel = "Photo-local camera",
                }
            };
            var preview = await fixture.Renderer.PreviewAsync(overridden, 300, TestContext.Current.CancellationToken);
            using var bitmap = preview.Bitmap;
            Assert.Equal("Photo-local camera", Assert.Single(Texts(preview.Plan)).Text);
            Assert.Equal(original.Plan.OutputContext.TargetPhotoSize, preview.Plan.OutputContext.TargetPhotoSize);
            Assert.Equal(300, preview.Plan.OutputContext.OutputPpi);
            Assert.Equal(300, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
            Assert.IsType<MetadataBinding>(Assert.Single(Assert.IsType<TextNode>(
                    Assert.Single(Assert.IsType<ContainerNode>(snapshot.Definition.InfoBars[0].Root).Children).Node)
                .Content
                .Segments));
            Assert.Equal(expectedModel, original.Source.Metadata.CameraModel);
        });

    [Fact]
    public Task Batch_captures_each_photo_snapshot_and_metadata_and_preserves_existing_files() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture  = new Fixture();
            var       jpeg     = fixture.Source("first/photo.jpg", SKEncodedImageFormat.Jpeg);
            var       png      = fixture.Source("second/photo.png", SKEncodedImageFormat.Png);
            var       snapshot = StudioTestFixtures.Document().CurrentRevision.Snapshot;
            var first = new GalleryPhotoRenderInput("photo-one", jpeg, snapshot,
                new ImageMetadataOverride { HasCamera = true, CameraModel = "FIRST PHOTO" });
            var second   = new GalleryPhotoRenderInput("photo-two", png, fixture.LiteralSnapshot("SECOND PHOTO"));
            var inputs   = new List<GalleryPhotoRenderInput> { first, second };
            var existing = Path.Combine(fixture.Output, "photo_watermarked.jpg");
            var sentinel = new byte[] { 4, 8, 15, 16, 23, 42 };
            await File.WriteAllBytesAsync(existing, sentinel, TestContext.Current.CancellationToken);
            var progress = new ImmediateProgress();
            var pending = fixture.Renderer.ExportAsync(inputs, fixture.Output, OutputFormatMode.Auto, 90, progress,
                TestContext.Current.CancellationToken);
            inputs.Clear();
            var result = await pending;
            Assert.False(result.Cancelled);
            Assert.Equal(2, result.Total);
            Assert.Equal(2, result.Succeeded);
            Assert.Empty(result.Failures);
            Assert.Equal(sentinel, await File.ReadAllBytesAsync(existing, TestContext.Current.CancellationToken));
            Assert.True(File.Exists(Path.Combine(fixture.Output, "photo_watermarked_01.jpg")));
            var pngPath = Path.Combine(fixture.Output, "photo_watermarked.png");
            Assert.True(File.Exists(pngPath));
            Assert.Equal(2, progress.Values.Count);
            Assert.Equal(2, progress.Values[^1].Completed);
            Assert.Equal("FIRST PHOTO",
                Assert.Single(Texts((await fixture.Renderer.ValidateAsync(first, TestContext.Current.CancellationToken))
                    .Plan)).Text);
            var validated = await fixture.Renderer.ValidateAsync(second, TestContext.Current.CancellationToken);
            var preview = await fixture.Renderer.PreviewAsync(second, 1280, TestContext.Current.CancellationToken);
            using var bitmap = preview.Bitmap;
            using var exported = new Bitmap(pngPath);
            Assert.Equal("SECOND PHOTO", Assert.Single(Texts(preview.Plan)).Text);
            var contracts = fixture.Services.GetRequiredService<NativeRenderContractSerializer>();
            Assert.Equal(contracts.SerializeCompositionUtf8(validated.Plan.Composition),
                contracts.SerializeCompositionUtf8(preview.Plan.Composition));
            Assert.Equal(bitmap.PixelSize, exported.PixelSize);
            Assert.Equal(Pixels(bitmap), Pixels(exported));
        });

    [Fact]
    public Task Export_reports_a_missing_photo_and_invalid_output_context_individually_and_keeps_the_valid_photo() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture  = new Fixture();
            var       png      = fixture.Source("valid.png", SKEncodedImageFormat.Png);
            var       snapshot = fixture.LiteralSnapshot("VALID PHOTO");
            var inputs = new[]
            {
                new GalleryPhotoRenderInput("missing", Path.Combine(fixture.Root, "missing.png"), snapshot),
                new GalleryPhotoRenderInput("invalid-context", png, snapshot, OutputPpi: -1),
                new GalleryPhotoRenderInput("valid", png, snapshot),
            };
            var result = await fixture.Renderer.ExportAsync(inputs, fixture.Output, OutputFormatMode.Png, 90,
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(3, result.Total);
            Assert.Equal(1, result.Succeeded);
            Assert.Equal(2, result.Failed);
            Assert.False(result.Cancelled);
            Assert.Equal(inputs[0].SourcePath, result.Failures[0].SourcePath);
            Assert.Equal(inputs[1].SourcePath, result.Failures[1].SourcePath);
            Assert.Single(Directory.GetFiles(fixture.Output));
        });

    [Fact]
    public Task Cancelling_between_photos_keeps_the_completed_file_and_does_not_start_the_next_photo() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var       first   = fixture.Source("first.png", SKEncodedImageFormat.Png);
            var       second  = fixture.Source("second.png", SKEncodedImageFormat.Png);
            using var cancellation =
                CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var progress = new ImmediateProgress(_ => cancellation.Cancel());
            var result = await fixture.Renderer.ExportAsync([
                new GalleryPhotoRenderInput("first", first, fixture.LiteralSnapshot("FIRST")),
                new GalleryPhotoRenderInput("second", second, fixture.LiteralSnapshot("SECOND")),
            ], fixture.Output, OutputFormatMode.Png, 90, progress, cancellation.Token);
            Assert.True(result.Cancelled);
            Assert.Equal(2, result.Total);
            Assert.Equal(1, result.Succeeded);
            Assert.Equal(0, result.Failed);
            Assert.True(File.Exists(Path.Combine(fixture.Output, "first_watermarked.png")));
            Assert.False(File.Exists(Path.Combine(fixture.Output, "second_watermarked.png")));
            Assert.Single(progress.Values);
        });

    private static NativeTextInfoBarItem[] Texts(Parergon.App.Models.Rendering.Containers.ContainerNativePlan plan) =>
        plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>().ToArray();

    private static byte[] Pixels(Bitmap bitmap)
    {
        var stride = bitmap.PixelSize.Width * 4;
        var pixels = new byte[stride * bitmap.PixelSize.Height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new Avalonia.PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                handle.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        return pixels;
    }

    private sealed class ImmediateProgress(Action<ExportProgress>? action = null) : IProgress<ExportProgress>
    {
        public List<ExportProgress> Values
        {
            get;
        } = [];

        public void Report(ExportProgress value)
        {
            Values.Add(value);
            action?.Invoke(value);
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _parent =
            Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.GalleryV8Render"));

        public Fixture()
        {
            Root   = Path.Combine(_parent, Guid.NewGuid().ToString("N"));
            Output = Path.Combine(Root, "output");
            Directory.CreateDirectory(Output);
            Services   = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
            Serializer = Services.GetRequiredService<TemplateDocumentSerializer>();
            Renderer = new GalleryTemplateRenderService(Services.GetRequiredService<ImageService>(),
                Services.GetRequiredService<TemplatePreviewService>(),
                Services.GetRequiredService<ContainerNativeRenderer>(),
                Serializer, Services.GetRequiredService<OutputPathPlanner>());
        }

        public string Root
        {
            get;
        }

        public string Output
        {
            get;
        }

        public ServiceProvider Services
        {
            get;
        }

        public TemplateDocumentSerializer Serializer
        {
            get;
        }

        public GalleryTemplateRenderService Renderer
        {
            get;
        }

        public TemplateSnapshot LiteralSnapshot(string text)
        {
            var snapshot = StudioTestFixtures.Document().CurrentRevision.Snapshot;
            var bar      = snapshot.Definition.InfoBars[0];
            var root     = (ContainerNode)bar.Root;
            var slot     = root.Children[0];
            var node     = (TextNode)slot.Node;
            return Serializer.CreateSnapshot(snapshot.Definition with
            {
                InfoBars =
                [
                    bar with
                    {
                        Root = root with
                        {
                            Children =
                            [
                                slot with
                                {
                                    Node = node with
                                    {
                                        Content = new DesignTextContent
                                        {
                                            Segments = [new LiteralSegment { Value = text }]
                                        }
                                    }
                                }
                            ],
                        }
                    }
                ]
            });
        }

        public string Source(string name, SKEncodedImageFormat format)
        {
            var path = Path.Combine(Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var bitmap = new SKBitmap(300, 200);
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(new SKColor(40, 80, 120));
                using var paint = new SKPaint { Color = new SKColor(160, 70, 50) };
                canvas.DrawRect(new SKRect(90, 30, 210, 170), paint);
            }

            using var encoded = bitmap.Encode(format, 95);
            using var stream  = File.Create(path);
            encoded.SaveTo(stream);
            return path;
        }

        public void Dispose()
        {
            Services.Dispose();
            var resolved = Path.GetFullPath(Root);
            if (!resolved.StartsWith(_parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "The Gallery render test directory escaped its temporary boundary.");
            }

            if (Directory.Exists(resolved))
            {
                Directory.Delete(resolved, recursive: true);
            }
        }
    }
}
