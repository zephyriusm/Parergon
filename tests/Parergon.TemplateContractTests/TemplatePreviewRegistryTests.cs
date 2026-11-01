using System.Text.Json;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplatePreviewRegistryTests {
    static TemplatePreviewRegistryTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    [InlineData("bury_frame")]
    [InlineData("overlay_frame")]
    [InlineData("impression_frame")]
    [InlineData("card_frame")]
    public void Shipped_preview_matches_current_template_and_loads_at_thumbnail_size(string directory) {
        var request = CreateRequest(directory);
        var registry = new TemplatePreviewRegistry();

        using var bitmap = registry.TryLoad(request);

        Assert.NotNull(bitmap);
        Assert.Equal(request.TargetLongEdge, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Default_registry_combines_library_cards_and_explicit_manifests_remain_isolated() {
        var combined = new TemplatePreviewRegistry();
        using var oldCard = combined.TryLoadFixedPreview("classic-camera");
        using var libraryCard = combined.TryLoadFixedPreview("v8.classic-camera");
        Assert.NotNull(oldCard);
        Assert.NotNull(libraryCard);
        Assert.Empty(combined.Warnings);
        var isolated = new TemplatePreviewRegistry(new TemplatePreviewRegistryOptions {
            ManifestFileName = "library-previews.json",
        });
        Assert.Null(isolated.TryLoadFixedPreview("classic-camera"));
        using var isolatedCard = isolated.TryLoadFixedPreview("v8.classic-camera");
        Assert.NotNull(isolatedCard);
        Assert.Empty(isolated.Warnings);
    }

    [Fact]
    public async Task Application_uses_registered_images_and_keeps_shared_cache_leases_without_text_layout() {
        var measurement = new StubTextMeasurementService();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ITextMeasurementService>(measurement).BuildServiceProvider();
        var renderer = services.GetRequiredService<ITemplateThumbnailRenderer>();
        Assert.IsType<RegisteredTemplateThumbnailRenderer>(renderer);
        var cache = services.GetRequiredService<TemplateThumbnailService>();
        var request = CreateRequest();

        using var first = await cache.AcquireAsync(request, TestContext.Current.CancellationToken);
        using var second = await cache.AcquireAsync(request, TestContext.Current.CancellationToken);

        Assert.Same(first.Bitmap, second.Bitmap);
        Assert.Empty(measurement.Calls);
    }

    [Fact]
    public void Saved_visual_changes_fall_back_to_the_renderer_instead_of_using_the_preset_image() {
        var measurement = new StubTextMeasurementService();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ITextMeasurementService>(measurement).BuildServiceProvider();
        var preset = services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(TemplatePath("classic_camera"));
        var defaults = services.GetRequiredService<EffectiveTemplateBuilder>().DefaultsSnapshot;
        var document = services.GetRequiredService<UserTemplateSerializer>().Create(
            Guid.NewGuid().ToString("N"), "Changed", preset.Template.Id, preset.Template, preset.Capabilities,
            defaults, new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black },
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var factory = services.GetRequiredService<TemplateThumbnailRequestFactory>();
        var request = factory.CreateForUser(document);

        Assert.NotEqual(factory.CreateForPreset(preset).Key, request.Key);
        Assert.Null(services.GetRequiredService<TemplatePreviewRegistry>().TryLoad(request));
        using var bitmap = services.GetRequiredService<ITemplateThumbnailRenderer>().Render(request);

        Assert.NotEmpty(measurement.Calls);
        Assert.Equal(384, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
    }

    [Fact]
    public void Missing_stale_and_unknown_registrations_return_a_cache_miss() {
        var request = CreateRequest();
        var directory = CreateDirectory();
        Assert.Null(CreateRegistry(directory).TryLoad(request));
        WriteManifest(directory, new GeneratedTemplatePreview(request.Template.Definition.Id,
            "missing.png", request.Key, 768, 600));
        var missing = CreateRegistry(directory);
        Assert.Null(missing.TryLoad(request));
        Assert.NotEmpty(missing.Warnings);

        var registry = new TemplatePreviewRegistry();
        using var fixedPreview = registry.TryLoad(request with { Key = "changed-configuration" });
        Assert.NotNull(fixedPreview);
        Assert.Null(registry.TryLoad(request with { TargetLongEdge = 1024 }));
        WriteManifest(directory, new GeneratedTemplatePreview("unknown-template",
            "missing.png", request.Key, 768, 600));
        Assert.Null(CreateRegistry(directory).TryLoad(request));
    }

    [Theory]
    [InlineData("../outside.png")]
    [InlineData("..\\outside.png")]
    [InlineData("nested/../../outside.png")]
    [InlineData("not-a-png.jpg")]
    public void Unsafe_or_unsupported_asset_paths_are_ignored(string file) {
        var request = CreateRequest();
        var directory = CreateDirectory();
        WriteManifest(directory, new GeneratedTemplatePreview(request.Template.Definition.Id, file,
            request.Key, 768, 600));

        var registry = CreateRegistry(directory);

        Assert.Null(registry.TryLoad(request));
        Assert.NotEmpty(registry.Warnings);
    }

    [Theory]
    [InlineData("not a PNG")]
    [InlineData("signed but corrupt")]
    public void Corrupt_files_are_reported_once_and_do_not_break_fallback(string kind) {
        var request = CreateRequest();
        var directory = CreateDirectory();
        File.WriteAllBytes(Path.Combine(directory, "bad.png"), kind == "not a PNG"
            ? [1, 2, 3] : [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0]);
        WriteManifest(directory, new GeneratedTemplatePreview(request.Template.Definition.Id, "bad.png",
            request.Key, 768, 600));
        var registry = CreateRegistry(directory);

        Assert.Null(registry.TryLoad(request));
        Assert.Null(registry.TryLoad(request));
        Assert.Single(registry.Warnings);
    }

    [Fact]
    public void Dimensions_are_validated_and_duplicate_ids_keep_the_first_registration() {
        var request = CreateRequest();
        var directory = CreateDirectory();
        var file = "classic_camera.png";
        File.Copy(Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", file), Path.Combine(directory, file));
        using var original = new Bitmap(Path.Combine(directory, file));
        var entry = new GeneratedTemplatePreview(request.Template.Definition.Id, file,
            request.Key, original.PixelSize.Width, original.PixelSize.Height);
        WriteManifest(directory, entry, entry with { File = "missing.png" });
        var registry = CreateRegistry(directory);
        using var loaded = registry.TryLoad(request);
        Assert.NotNull(loaded);
        Assert.Single(registry.Warnings);

        WriteManifest(directory, entry with { Height = entry.Height + 1 });
        Assert.Null(CreateRegistry(directory).TryLoad(request));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"version\":99,\"previews\":[]}")]
    [InlineData("{\"version\":1,\"previews\":[null,{}]}")]
    public void Invalid_registry_content_is_a_recoverable_miss(string json) {
        var directory = CreateDirectory();
        File.WriteAllText(Path.Combine(directory, "previews.json"), json);
        var registry = CreateRegistry(directory);
        Assert.Null(registry.TryLoad(CreateRequest()));
        Assert.NotEmpty(registry.Warnings);
    }

    private static TemplateThumbnailRequest CreateRequest(string directory = "classic_camera") {
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(
                Path.Combine(AppContext.BaseDirectory, "config", "defaults.json"), settingsPath: null))
            .BuildServiceProvider();
        var preset = services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(TemplatePath(directory));
        return services.GetRequiredService<TemplateThumbnailRequestFactory>().CreateForPreset(preset);
    }

    private static string TemplatePath(string directory) => Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", directory, "template.json");

    private static TemplatePreviewRegistry CreateRegistry(string directory) => new(new TemplatePreviewRegistryOptions { DirectoryPath = directory });

    private static string CreateDirectory() {
        var directory = Path.Combine(Path.GetTempPath(), "watermark-preview-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void WriteManifest(string directory, params GeneratedTemplatePreview[] previews) =>
        File.WriteAllText(Path.Combine(directory, "previews.json"), JsonSerializer.Serialize(new { Version = 1, Previews = previews },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
}
