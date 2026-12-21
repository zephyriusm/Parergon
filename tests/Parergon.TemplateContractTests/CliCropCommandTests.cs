using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class CliCropCommandTests
{
    [Fact]
    public void RenderCommandOptions_parses_crop_aspect_orientation_rect_and_pad_flag()
    {
        var withAspect = RenderCommandOptions.Parse([
            "render",
            "--input", "photo.jpg",
            "--template", "template.json",
            "--output", "out.jpg",
            "--crop-aspect", "16:9",
            "--crop-orientation", "portrait",
            "--pad-canvas-to-crop",
        ]);
        Assert.NotNull(withAspect.Crop);
        Assert.Equal(CropAspectPreset.Ratio16x9, withAspect.Crop!.AspectPreset);
        Assert.Equal(CropOrientationMode.Portrait, withAspect.Crop.Orientation);
        Assert.Null(withAspect.Crop.ExplicitRegion);
        Assert.True(withAspect.Crop.PadCanvasToCrop);

        var padOnly = RenderCommandOptions.Parse([
            "render",
            "--input", "photo.jpg",
            "--template", "template.json",
            "--output", "out.jpg",
            "--pad-canvas-to-crop",
        ]);
        Assert.NotNull(padOnly.Crop);
        Assert.Null(padOnly.Crop!.AspectPreset);
        Assert.True(padOnly.Crop.PadCanvasToCrop);

        var withRect = RenderCommandOptions.Parse([
            "render",
            "--input", "photo.jpg",
            "--template", "template.json",
            "--output", "out.jpg",
            "--crop-rect", "0.1,0.2,0.5,0.6",
            "--pad-canvas-to-crop",
        ]);
        Assert.NotNull(withRect.Crop);
        Assert.Equal(new NormalizedCropRect(0.1, 0.2, 0.5, 0.6), withRect.Crop!.ExplicitRegion);
        Assert.True(withRect.Crop.PadCanvasToCrop);

        // --crop-rect 与 --crop-aspect / --crop-orientation 互斥。
        Assert.Throws<ArgumentException>(() => RenderCommandOptions.Parse([
            "render", "--input", "a.jpg", "--template", "t.json", "--output", "o.jpg",
            "--crop-rect", "0,0,0.5,0.5", "--crop-aspect", "16:9",
        ]));
        Assert.Throws<ArgumentException>(() => RenderCommandOptions.Parse([
            "render", "--input", "a.jpg", "--template", "t.json", "--output", "o.jpg",
            "--crop-rect", "0,0,0.5,0.5", "--crop-orientation", "landscape",
        ]));

        // 重复指定 --pad-canvas-to-crop 应明确报错。
        Assert.Throws<ArgumentException>(() => RenderCommandOptions.Parse([
            "render", "--input", "a.jpg", "--template", "t.json", "--output", "o.jpg",
            "--pad-canvas-to-crop", "--pad-canvas-to-crop",
        ]));
    }

    [Fact]
    public void NativeReviewRequestCommandOptions_parses_crop_options_and_enforces_mutual_exclusion()
    {
        var parsed = NativeReviewRequestCommandOptions.Parse([
            "native-review-request",
            "--input", "photo.png",
            "--template", "template.json",
            "--output", "out.png",
            "--request", "req.json",
            "--crop-aspect", "2.39:1",
            "--pad-canvas-to-crop",
        ]);
        Assert.NotNull(parsed.Crop);
        Assert.Equal(CropAspectPreset.Ratio239x100, parsed.Crop!.AspectPreset);
        Assert.True(parsed.Crop.PadCanvasToCrop);

        Assert.Throws<ArgumentException>(() => NativeReviewRequestCommandOptions.Parse([
            "native-review-request",
            "--input", "photo.png", "--template", "template.json", "--output", "out.png", "--request", "req.json",
            "--crop-rect", "0.1,0.1,0.5,0.5", "--crop-aspect", "1:1",
        ]));
    }

    [Fact]
    public void MinimalImageRenderPipeline_exports_cropped_and_padded_jpeg_with_consistent_geometry()
    {
        using var fixture      = new Fixture();
        var       templatePath = fixture.Template("classic_camera");
        var       outputPath   = fixture.Path("cropped-padded.jpg");
        var       pipeline     = fixture.Services.GetRequiredService<MinimalImageRenderPipeline>();

        var result = pipeline.Render(new MinimalRenderRequest(fixture.Sample.FilePath, templatePath, outputPath)
        {
            Crop = new CliCropOptions(
                AspectPreset: CropAspectPreset.Ratio16x9,
                Orientation: CropOrientationMode.Auto,
                PadCanvasToCrop: true),
        });

        Assert.True(File.Exists(outputPath));
        Assert.True(result.SourceImageSize.Width > 0 && result.SourceImageSize.Height > 0);
        Assert.Equal(
            result.CroppedPhotoSize.Width + result.FrameThickness.Left + result.FrameThickness.Right,
            result.OutputImageSize.Width);
        Assert.Equal(
            result.CroppedPhotoSize.Height + result.FrameThickness.Top + result.FrameThickness.Bottom,
            result.OutputImageSize.Height);

        var expectedRatio = PhotoCropGeometry.ResolveEffectiveAspectRatio(
            result.SourceImageSize, CropAspectPreset.Ratio16x9, CropOrientationMode.Auto);
        var outputRatio = (double)result.OutputImageSize.Width / result.OutputImageSize.Height;
        Assert.InRange(Math.Abs(outputRatio - expectedRatio), 0d, 0.01d);
    }

    [Fact]
    public void NativeReviewRequestService_uses_quantized_crop_rect_aspect_ratio_when_padding_canvas()
    {
        using var fixture       = new Fixture();
        var       templatePath  = fixture.Template("classic_camera");
        var       outputPath    = fixture.Path("review-out.png");
        var       requestPath   = fixture.Path("review-req.json");
        var       reviewService = fixture.Services.GetRequiredService<NativeReviewRequestService>();
        var       source        = fixture.Services.GetRequiredService<ImageService>().Open(fixture.Sample.FilePath);
        var       oriented      = PreviewImageGeometry.GetOrientedPixelSize(source);

        var explicitRect = new NormalizedCropRect(0.1, 0.2, 0.8, 0.4);
        var croppedPx    = explicitRect.ToPixelRect(oriented).Size;
        var expectedRatio = (double)croppedPx.Width / croppedPx.Height;

        reviewService.Generate(new NativeReviewRequestCommand(
            fixture.Sample.FilePath, templatePath, outputPath, requestPath)
        {
            // 显式矩形 + --pad-canvas-to-crop 应严格使用量化后裁剪像素矩形的实际宽高比。
            Crop = new CliCropOptions(
                ExplicitRegion: explicitRect,
                PadCanvasToCrop: true),
        });

        using var doc = JsonDocument.Parse(File.ReadAllText(requestPath));
        var root      = doc.RootElement;
        Assert.Equal(12, root.GetProperty("contractVersion").GetInt32());

        var composition = root.GetProperty("composition");
        var canvas      = composition.GetProperty("layout").GetProperty("canvasSize");
        var canvasRatio = (double)canvas.GetProperty("width").GetInt32() / canvas.GetProperty("height").GetInt32();
        Assert.InRange(Math.Abs(canvasRatio - expectedRatio), 0d, 0.02d);

        var sourceCrop = composition.GetProperty("photo").GetProperty("sourceCrop");
        Assert.True(sourceCrop.GetProperty("width").GetDouble() > 0.75);
        Assert.True(sourceCrop.GetProperty("height").GetDouble() < 0.45);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Parergon.CliCrop",
            Guid.NewGuid().ToString("N"));

        public Fixture()
        {
            Directory.CreateDirectory(_directory);
            Sample = new SamplePhotoRegistry().DefaultSample
                     ?? throw new InvalidOperationException("The registered default sample is missing.");
            Services = new ServiceCollection().AddWatermarkCoreServices()
                .AddSingleton<IImageMetadataSource>(new StaticMetadataSource(Sample.Registration.Metadata))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
        }

        public TemplatePreviewSample Sample { get; }

        public ServiceProvider Services { get; }

        public string Path(string name) => System.IO.Path.Combine(_directory, name);

        public string Template(string name) =>
            System.IO.Path.Combine(AppContext.BaseDirectory, "templates", name, "template.json");

        public void Dispose()
        {
            Services.Dispose();
            try
            {
                if (Directory.Exists(_directory))
                {
                    Directory.Delete(_directory, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    private sealed class StaticMetadataSource(ImageMetadata metadata) : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => metadata;
    }
}
