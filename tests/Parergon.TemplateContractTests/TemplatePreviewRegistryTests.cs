using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplatePreviewRegistryTests
{
    static TemplatePreviewRegistryTests() => AvaloniaTestRuntime.EnsureInitialized();

    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    [InlineData("blur_frame")]
    [InlineData("overlay_frame")]
    [InlineData("impression_frame")]
    [InlineData("card_frame")]
    [InlineData("travel_journal")]
    public void Shipped_preview_loads_from_template_directory_at_card_resolution(string name)
    {
        using var entry = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "templates", name, "template.json")));
        var       id         = entry.RootElement.GetProperty("id").GetString()!;
        var       thumbnails = new LibraryThumbnailService();
        using var bitmap     = thumbnails.TryLoadBundled(id, 384);
        Assert.NotNull(bitmap);
        Assert.Equal(384, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        Assert.Empty(thumbnails.Warnings);
    }

    [Fact]
    public void Fixed_cards_never_layout_text_and_each_bitmap_has_independent_ownership()
    {
        var measurement = new StubTextMeasurementService();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ITextMeasurementService>(measurement).BuildServiceProvider();
        var       thumbnails = services.GetRequiredService<LibraryThumbnailService>();
        var       first      = thumbnails.TryLoadBundled("builtin.classic-camera");
        using var second     = thumbnails.TryLoadBundled("builtin.classic-camera");
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotSame(first, second);
        Assert.Equal(first.PixelSize, second.PixelSize);
        first.Dispose();
        using var readable = new MemoryStream();
        second.Save(readable, PngBitmapEncoderOptions.Default);
        Assert.True(readable.Length > 8);
        Assert.Empty(measurement.Calls);
    }

    [Fact]
    public void Missing_and_corrupt_bundled_previews_return_null_without_throwing()
    {
        var directory = Directory.CreateTempSubdirectory("ParergonThumbService-").FullName;
        try
        {
            var missingDir = Path.Combine(directory, "missing");
            Directory.CreateDirectory(missingDir);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "templates", "minimal", "template.json"),
                Path.Combine(missingDir, "template.json"));

            var corruptDir = Path.Combine(directory, "corrupt");
            Directory.CreateDirectory(corruptDir);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json"),
                Path.Combine(corruptDir, "template.json"));
            File.WriteAllBytes(Path.Combine(corruptDir, "preview.png"), [1, 2, 3]);

            var service = new LibraryThumbnailService(new BundledTemplateLibraryOptions { DirectoryPath = directory });
            Assert.Null(service.TryLoadBundled("builtin.minimal"));
            Assert.Empty(service.Warnings);

            Assert.Null(service.TryLoadBundled("builtin.classic-camera"));
            Assert.Single(service.Warnings);
            Assert.Null(service.TryLoadBundled("builtin.unknown"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Sample_registry_loads_shipped_default_and_resolves_named_samples()
    {
        var registry = new SamplePhotoRegistry();
        Assert.Empty(registry.Warnings);
        Assert.Equal("default", registry.DefaultSampleId);
        Assert.NotNull(registry.DefaultSample);
        Assert.Same(registry.DefaultSample, registry.ResolveSample(null));
        Assert.Same(registry.DefaultSample, registry.ResolveSample(""));
        Assert.Null(registry.ResolveSample("unknown-sample"));

        var loaded = TemplatePreviewSourceLoader.OpenSample(registry.DefaultSample!);
        Assert.Equal(1966, loaded.LayoutReferenceSize!.Value.Width);
        Assert.Equal(1106, loaded.LayoutReferenceSize!.Value.Height);
        Assert.Equal("SONY", loaded.Metadata.CameraMake);
        Assert.Equal("ILCE-7M4", loaded.Metadata.CameraModel);
        Assert.Equal(105, loaded.Metadata.FocalLength35Millimeters);
    }

    [Theory]
    [InlineData("../outside.png")]
    [InlineData("..\\outside.png")]
    [InlineData("not-a-png.jpg")]
    public void Sample_registry_rejects_unsafe_or_unsupported_sample_paths(string file)
    {
        var directory = Directory.CreateTempSubdirectory("ParergonSampleRegistry-").FullName;
        try
        {
            WriteSampleManifest(directory, file, 1536, 1024, "default");
            var registry = new SamplePhotoRegistry(new SamplePhotoRegistryOptions { DirectoryPath = directory });
            Assert.Null(registry.DefaultSample);
            Assert.NotEmpty(registry.Warnings);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("{\"version\":2,\"defaultSample\":\"default\",\"samples\":{}}")]
    [InlineData("{\"version\":1,\"defaultSample\":\"missing\",\"samples\":{}}")]
    [InlineData("{invalid")]
    public void Invalid_sample_manifest_is_reported_as_warnings(string json)
    {
        var directory = Directory.CreateTempSubdirectory("ParergonSampleRegistry-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "samples.json"), json);
            var registry = new SamplePhotoRegistry(new SamplePhotoRegistryOptions { DirectoryPath = directory });
            Assert.Null(registry.DefaultSample);
            Assert.NotEmpty(registry.Warnings);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Sample_registry_validates_dimensions_and_orientation()
    {
        var directory = Directory.CreateTempSubdirectory("ParergonSampleRegistry-").FullName;
        try
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "assets", "samples", "default.png"),
                Path.Combine(directory, "default.png"));
            using var bitmap = new Bitmap(Path.Combine(directory, "default.png"));
            WriteSampleManifest(directory, "default.png", bitmap.PixelSize.Width + 1, bitmap.PixelSize.Height, "default");
            var wrongDimensions =
                new SamplePhotoRegistry(new SamplePhotoRegistryOptions { DirectoryPath = directory });
            Assert.Null(wrongDimensions.DefaultSample);
            Assert.NotEmpty(wrongDimensions.Warnings);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void WriteSampleManifest(string directory, string file, int width, int height, string defaultSample)
    {
        var registration = new TemplatePreviewSampleRegistration(file, null, width, height, width, height,
            new ImageMetadata { Orientation = 1 });
        File.WriteAllText(Path.Combine(directory, "samples.json"), JsonSerializer.Serialize(
            new
            {
                version = 1,
                defaultSample,
                samples = new Dictionary<string, TemplatePreviewSampleRegistration> { ["default"] = registration },
            },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
}
