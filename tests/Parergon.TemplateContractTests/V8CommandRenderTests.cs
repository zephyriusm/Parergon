using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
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

public sealed class V8CommandRenderTests {
    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    [InlineData("card_frame")]
    [InlineData("bury_frame")]
    [InlineData("impression_frame")]
    [InlineData("overlay_frame")]
    [InlineData("travel_journal")]
    public Task Native_review_accepts_every_production_v8_template_and_preserves_the_published_design(string directory) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var templatePath = fixture.Template(directory);
            var original = File.ReadAllBytes(templatePath);
            var command = NativeReviewRequestCommandOptions.Parse([
                "native-review-request", "--input", fixture.Sample.FilePath, "--template", templatePath,
                "--output", fixture.Path("review.png"), "--request", fixture.Path("review.json"), "--ppi", "300",
            ]);
            var result = fixture.Services.GetRequiredService<NativeReviewRequestService>().Generate(command);
            var serializer = fixture.Services.GetRequiredService<NativeRenderContractSerializer>();
            using var request = JsonDocument.Parse(File.ReadAllBytes(result.RequestPath));
            var root = request.RootElement;
            var source = fixture.Services.GetRequiredService<ImageService>().Open(fixture.Sample.FilePath);
            var productionPlan = fixture.Services.GetRequiredService<V8TemplateFileRenderService>().BuildPlan(templatePath, source, 300);

            Assert.Equal(NativeRenderContract.Version, root.GetProperty("contractVersion").GetInt32());
            var output = root.GetProperty("output");
            Assert.Equal("png", output.GetProperty("format").GetString());
            Assert.Equal(JsonValueKind.Null, output.GetProperty("jpegQuality").ValueKind);
            var input = root.GetProperty("input");
            Assert.Equal(System.IO.Path.GetFullPath(fixture.Sample.FilePath), input.GetProperty("path").GetString());
            var size = PreviewImageGeometry.GetOrientedPixelSize(source);
            Assert.Equal(size.Width, input.GetProperty("pixelSize").GetProperty("width").GetInt32());
            Assert.Equal(size.Height, input.GetProperty("pixelSize").GetProperty("height").GetInt32());
            using var production = JsonDocument.Parse(serializer.SerializeCompositionUtf8(productionPlan.Composition));
            Assert.True(JsonElement.DeepEquals(production.RootElement, root.GetProperty("composition")));
            Assert.False(File.Exists(result.OutputPath));
            Assert.Equal(original, File.ReadAllBytes(templatePath));
            Assert.Throws<IOException>(() => fixture.Services.GetRequiredService<NativeReviewRequestService>().Generate(command));
        });

    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    public Task Render_command_exports_v8_with_production_geometry_and_keeps_existing_outputs(string directory) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var request = RenderCommandOptions.Parse([
                "render", "--input", fixture.Sample.FilePath, "--template", fixture.Template(directory),
                "--output", fixture.Path("render.jpg"), "--ppi", "300",
            ]);
            var pipeline = fixture.Services.GetRequiredService<MinimalImageRenderPipeline>();
            var result = pipeline.Render(request);
            using var image = new Bitmap(result.OutputPath);
            Assert.Equal(new PixelSize(result.OutputImageSize.Width, result.OutputImageSize.Height), image.PixelSize);
            Assert.Equal(result.SourceImageSize.Width + result.FrameThickness.Horizontal, result.OutputImageSize.Width);
            Assert.Equal(result.SourceImageSize.Height + result.FrameThickness.Vertical, result.OutputImageSize.Height);
            var original = File.ReadAllBytes(result.OutputPath);
            Assert.Throws<IOException>(() => pipeline.Render(request));
            Assert.Equal(original, File.ReadAllBytes(result.OutputPath));
        });

    [Fact]
    public Task Rotated_photos_use_render_instead_of_an_unexecutable_native_review_request() =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture(new ImageMetadata { Orientation = 6 });
            var command = new NativeReviewRequestCommand(fixture.Sample.FilePath, fixture.Template("minimal"),
                fixture.Path("rotated.png"), fixture.Path("rotated.json"));
            var error = Assert.Throws<NotSupportedException>(() => fixture.Services.GetRequiredService<NativeReviewRequestService>().Generate(command));
            Assert.Contains("Use the render command", error.Message);
            Assert.False(File.Exists(command.RequestPath));
            Assert.False(File.Exists(command.OutputPath));

            var render = new MinimalRenderRequest(fixture.Sample.FilePath, fixture.Template("minimal"), fixture.Path("rotated.jpg"));
            var result = fixture.Services.GetRequiredService<MinimalImageRenderPipeline>().Render(render);
            var source = fixture.Services.GetRequiredService<ImageService>().Open(fixture.Sample.FilePath);
            Assert.Equal(new RasterImageSize(source.PixelSize.Height, source.PixelSize.Width), result.SourceImageSize);
            using var image = new Bitmap(result.OutputPath);
            Assert.Equal(new PixelSize(result.OutputImageSize.Width, result.OutputImageSize.Height), image.PixelSize);
            Assert.Equal(result.SourceImageSize.Width + result.FrameThickness.Horizontal, image.PixelSize.Width);
            Assert.Equal(result.SourceImageSize.Height + result.FrameThickness.Vertical, image.PixelSize.Height);
        });

    [Theory]
    [InlineData("{ invalid JSON")]
    [InlineData("[]")]
    [InlineData("null")]
    public Task Loader_probe_preserves_path_aware_diagnostics_for_invalid_template_json(string json) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var template = fixture.Path("invalid.json");
            File.WriteAllText(template, json);
            Assert.False(V8TemplateFileRenderService.IsV8(template));
            var render = new MinimalRenderRequest(fixture.Sample.FilePath, template, fixture.Path("render.jpg"));
            var renderError = Assert.Throws<TemplateLoadException>(() => fixture.Services.GetRequiredService<MinimalImageRenderPipeline>().Render(render));
            var review = new NativeReviewRequestCommand(fixture.Sample.FilePath, template, fixture.Path("review.png"), fixture.Path("review.json"));
            var reviewError = Assert.Throws<TemplateLoadException>(() => fixture.Services.GetRequiredService<NativeReviewRequestService>().Generate(review));
            Assert.Equal(template, renderError.TemplatePath);
            Assert.Equal(template, reviewError.TemplatePath);
            Assert.Contains(template, renderError.Message);
            Assert.Contains(template, reviewError.Message);
            Assert.False(File.Exists(render.OutputPath));
            Assert.False(File.Exists(review.RequestPath));
        });

    [Fact]
    public Task Loader_probe_preserves_the_read_error_wrapper_for_an_unreadable_template() =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var template = fixture.Path("locked.json");
            File.Copy(fixture.Template("minimal"), template);
            using var locked = new FileStream(template, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.False(V8TemplateFileRenderService.IsV8(template));
            var render = new MinimalRenderRequest(fixture.Sample.FilePath, template, fixture.Path("render.jpg"));
            var error = Assert.Throws<TemplateLoadException>(() => fixture.Services.GetRequiredService<MinimalImageRenderPipeline>().Render(render));
            Assert.Equal(template, error.TemplatePath);
            Assert.Contains("Unable to read template file", error.Message);
            Assert.False(File.Exists(render.OutputPath));
        });

    [Fact]
    public Task A_v8_definition_without_its_capability_file_creates_neither_review_request_nor_output() =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var template = fixture.Path("template.json");
            File.Copy(fixture.Template("classic_camera"), template);
            var command = new NativeReviewRequestCommand(fixture.Sample.FilePath, template,
                fixture.Path("review.png"), fixture.Path("review.json"));
            Assert.Throws<FileNotFoundException>(() => fixture.Services.GetRequiredService<NativeReviewRequestService>().Generate(command));
            Assert.False(File.Exists(command.RequestPath));
            Assert.False(File.Exists(command.OutputPath));
        });

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("invalid")]
    public void Commands_reject_invalid_output_ppi(string value) {
        Assert.Throws<ArgumentException>(() => RenderCommandOptions.Parse([
            "render", "--input", "input.png", "--template", "template.json", "--output", "out.jpg", "--ppi", value,
        ]));
        Assert.Throws<ArgumentException>(() => NativeReviewRequestCommandOptions.Parse([
            "native-review-request", "--input", "input.png", "--template", "template.json", "--output", "out.png",
            "--request", "out.json", "--ppi", value,
        ]));
    }

    [Fact]
    public void Commands_accept_explicit_ppi_and_reject_duplicate_ppi_options() {
        var render = RenderCommandOptions.Parse([
            "render", "--input", "input.png", "--template", "template.json", "--output", "out.jpg", "--ppi", "300.5",
        ]);
        var review = NativeReviewRequestCommandOptions.Parse([
            "native-review-request", "--input", "input.png", "--template", "template.json", "--output", "out.png",
            "--request", "out.json", "--ppi", "300.5",
        ]);
        Assert.Equal(300.5, render.OutputPpi);
        Assert.Equal(300.5, review.OutputPpi);
        Assert.Equal(95, render.JpegQuality);
        Assert.Throws<ArgumentException>(() => RenderCommandOptions.Parse([
            "render", "--input", "input.png", "--template", "template.json", "--output", "out.jpg", "--ppi", "300", "--ppi", "72",
        ]));
        Assert.Throws<ArgumentException>(() => NativeReviewRequestCommandOptions.Parse([
            "native-review-request", "--input", "input.png", "--template", "template.json", "--output", "out.png",
            "--request", "out.json", "--ppi", "300", "--ppi", "72",
        ]));
    }

    private sealed class Fixture : IDisposable {
        private readonly string _directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Parergon.V8Commands", Guid.NewGuid().ToString("N"));

        public Fixture(ImageMetadata? metadata = null) {
            Directory.CreateDirectory(_directory);
            Sample = new TemplatePreviewRegistry().TryGetSample("v8.classic-camera")
                ?? throw new InvalidOperationException("The registered v8 sample is missing.");
            Services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<IImageMetadataSource>(new SampleMetadataSource(metadata ?? Sample.Registration.Metadata))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
        }

        public TemplatePreviewSample Sample { get; }
        public ServiceProvider Services { get; }
        public string Path(string name) => System.IO.Path.Combine(_directory, name);
        public string Template(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "templates", name, "template.json");
        public void Dispose() => Services.Dispose();
    }

    private sealed class SampleMetadataSource(ImageMetadata metadata) : IImageMetadataSource {
        public ImageMetadata Read(ImageMetadataReadRequest request) => metadata;
    }
}
