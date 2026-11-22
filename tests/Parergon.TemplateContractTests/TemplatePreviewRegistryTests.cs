using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplatePreviewRegistryTests
{
    static TemplatePreviewRegistryTests() => AvaloniaTestRuntime.EnsureInitialized();

    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    [InlineData("bury_frame")]
    [InlineData("overlay_frame")]
    [InlineData("impression_frame")]
    [InlineData("card_frame")]
    [InlineData("travel_journal")]
    public void Shipped_preview_loads_by_the_published_thumbnail_identity_at_card_resolution(string name)
    {
        using var entry =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "templates", name,
                "template.json")));
        var       id       = entry.RootElement.GetProperty("thumbnailId").GetString()!;
        var       registry = new TemplatePreviewRegistry();
        using var bitmap   = registry.TryLoadFixedPreview(id, 384);
        Assert.NotNull(bitmap);
        Assert.Equal(384, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        Assert.NotNull(registry.TryGetSample(id));
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Default_registry_reads_only_the_official_catalog_and_does_not_merge_a_legacy_catalog()
    {
        var registry = new TemplatePreviewRegistry();
        Assert.Null(registry.TryLoadFixedPreview("classic-camera"));
        using var card = registry.TryLoadFixedPreview("v8.classic-camera");
        Assert.NotNull(card);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Fixed_cards_never_layout_text_and_each_bitmap_has_independent_ownership()
    {
        var measurement = new StubTextMeasurementService();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ITextMeasurementService>(measurement).BuildServiceProvider();
        var       registry = services.GetRequiredService<TemplatePreviewRegistry>();
        var       first    = registry.TryLoadFixedPreview("v8.classic-camera");
        using var second   = registry.TryLoadFixedPreview("v8.classic-camera");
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
    public void Missing_and_unknown_registrations_return_a_miss_without_dynamic_rendering()
    {
        var directory = CreateDirectory();
        WriteManifest(directory, Entry("missing.png", 768, 600));
        var registry = CreateRegistry(directory);
        Assert.Null(registry.TryLoadFixedPreview("fixture.preview"));
        Assert.Null(registry.TryLoadFixedPreview("unknown"));
        Assert.Single(registry.Warnings);
    }

    [Theory]
    [InlineData("../outside.png")]
    [InlineData("..\\outside.png")]
    [InlineData("nested/../../outside.png")]
    [InlineData("not-a-png.jpg")]
    public void Unsafe_or_unsupported_asset_paths_are_ignored(string file)
    {
        var directory = CreateDirectory();
        WriteManifest(directory, Entry(file, 768, 600));
        var registry = CreateRegistry(directory);
        Assert.Null(registry.TryLoadFixedPreview("fixture.preview"));
        Assert.NotEmpty(registry.Warnings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Corrupt_files_are_reported_once_without_triggering_a_fallback_renderer(bool signature)
    {
        var directory = CreateDirectory();
        File.WriteAllBytes(Path.Combine(directory, "bad.png"),
            signature ? [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0] : [1, 2, 3]);
        WriteManifest(directory, Entry("bad.png", 768, 600));
        var registry = CreateRegistry(directory);
        Assert.Null(registry.TryLoadFixedPreview("fixture.preview"));
        Assert.Null(registry.TryLoadFixedPreview("fixture.preview"));
        Assert.Single(registry.Warnings);
    }

    [Fact]
    public void Dimensions_are_validated_and_duplicate_ids_keep_the_first_registration()
    {
        var directory = CreateDirectory();
        File.Copy(Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", "v8", "classic_camera.png"),
            Path.Combine(directory, "card.png"));
        using var original = new Bitmap(Path.Combine(directory, "card.png"));
        WriteManifest(directory, Entry("card.png", original.PixelSize.Width, original.PixelSize.Height),
            Entry("missing.png", 768, 600));
        var       registry = CreateRegistry(directory);
        using var loaded   = registry.TryLoadFixedPreview("fixture.preview");
        Assert.NotNull(loaded);
        Assert.Single(registry.Warnings);
        WriteManifest(directory, Entry("card.png", original.PixelSize.Width + 1, original.PixelSize.Height));
        var wrongSize = CreateRegistry(directory);
        Assert.Null(wrongSize.TryLoadFixedPreview("fixture.preview"));
        Assert.Single(wrongSize.Warnings);
    }

    [Theory]
    [InlineData("{\"version\":99,\"previews\":[]}")]
    [InlineData("{\"version\":1,\"previews\":[null,{}]}")]
    [InlineData("{\"version\":2,\"samples\":{},\"previews\":[]}")]
    [InlineData("{\"version\":3,\"samples\":{},\"previews\":[]}")]
    [InlineData("{invalid")]
    public void Invalid_or_legacy_registry_content_is_a_recoverable_miss(string json)
    {
        var directory = CreateDirectory();
        File.WriteAllText(Path.Combine(directory, "library-previews.json"), json);
        var registry = CreateRegistry(directory);
        Assert.Null(registry.TryLoadFixedPreview("fixture.preview"));
        Assert.NotEmpty(registry.Warnings);
    }

    private static object Entry(string file, int width, int height) => new
    {
        id = "fixture.preview", file, size = new[] { width, height }, sampleId = "sample"
    };

    private static TemplatePreviewRegistry CreateRegistry(string directory) =>
        new(new TemplatePreviewRegistryOptions { DirectoryPath = directory });

    private static string CreateDirectory()
    {
        var directory = Directory.CreateTempSubdirectory("ParergonPreviewRegistry-").FullName;
        File.Copy(Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", "sample.png"),
            Path.Combine(directory, "sample.png"));
        return directory;
    }

    private static void WriteManifest(string directory, params object[] previews)
    {
        using var sample = new Bitmap(Path.Combine(directory, "sample.png"));
        var registration = new TemplatePreviewSampleRegistration("sample.png", null, sample.PixelSize.Width,
            sample.PixelSize.Height,
            sample.PixelSize.Width, sample.PixelSize.Height, new ImageMetadata { Orientation = 1 });
        File.WriteAllText(Path.Combine(directory, "library-previews.json"), JsonSerializer.Serialize(
            new
            {
                version = 4,
                samples = new Dictionary<string, TemplatePreviewSampleRegistration> { ["sample"] = registration },
                previews
            },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
}
