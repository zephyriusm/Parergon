using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplatePreviewSampleTests {
    private static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    static TemplatePreviewSampleTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Fact]
    public void Command_accepts_a_source_map_without_changing_the_default_source_contract() {
        var command = TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", "--source", "default.png", "--templates", "templates",
            "--output", "output", "--source-manifest", "default.json", "--source-map", "sources.json",
        ]);

        Assert.Equal(new TemplatePreviewGenerationCommand(
            "default.png", "templates", "output", "default.json", "sources.json"), command);
    }

    [Fact]
    public void Command_accepts_only_a_source_map_and_an_optional_exiftool_path() {
        var command = TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", "--source-map", "sources.json", "--templates", "templates",
            "--output", "output", "--exiftool", "tools/exiftool.exe",
        ]);

        Assert.Equal(new TemplatePreviewGenerationCommand(null, "templates", "output",
            SourceMapPath: "sources.json", ExifToolPath: "tools/exiftool.exe"), command);
    }

    [Fact]
    public void Named_images_read_metadata_once_and_apply_defaults_and_per_template_overrides() {
        using var fixture = new Fixture(readMetadata: true);
        var red = fixture.AddSource("red", 0xffff0000, writeManifest: false);
        fixture.WriteNamedMap(new JsonObject {
            ["green"] = ImageSelection(fixture.DefaultSource),
            ["red"] = ImageSelection(red),
        }, new JsonObject { ["classic-camera"] = "red" });

        var generated = fixture.GenerateMapOnly();
        var registry = fixture.Registry();
        var greenSample = Assert.IsType<TemplatePreviewSample>(registry.TryGetSample("minimal"));
        var redSample = Assert.IsType<TemplatePreviewSample>(registry.TryGetSample("classic-camera"));

        Assert.False(File.Exists(fixture.DefaultSource.ManifestPath));
        Assert.False(File.Exists(red.ManifestPath));
        Assert.Equal(2, fixture.MetadataBackend.Calls.Count);
        Assert.Equal(2, fixture.MetadataBackend.Calls.Distinct().Count());
        Assert.Equal(6, generated.Previews.Count);
        Assert.Equal(greenSample.FilePath, registry.TryGetSample("bury-frame")!.FilePath);
        Assert.Equal("ILCE-7M4", redSample.Registration.Metadata.CameraModel);
        Assert.Equal(red.Metadata.DateTimeOriginal, redSample.Registration.Metadata.DateTimeOriginal);
        AssertDominantColor(greenSample.FilePath, channel: 1);
        AssertDominantColor(redSample.FilePath, channel: 2);

        var factory = fixture.Factory(registry);
        var preset = fixture.Preset("classic_camera");
        var builtIn = factory.CreateForPreset(preset);
        var saved = factory.CreateForUser(fixture.Document(preset,
            new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black }));
        Assert.Equal(builtIn.Sample, saved.Sample);
        Assert.Equal(JsonSerializer.Serialize(red.Metadata),
            JsonSerializer.Serialize(TemplatePreviewSourceLoader.OpenSample(saved.Sample!).Metadata));
        using var staticBitmap = registry.TryLoad(builtIn);
        Assert.NotNull(staticBitmap);
        AssertDominantColor(staticBitmap, channel: 2);
        using var dynamicBitmap = fixture.Services.GetRequiredService<TemplateThumbnailRenderer>().Render(saved);
        AssertDominantColor(dynamicBitmap, channel: 2);
        Assert.Equal(2, fixture.MetadataBackend.Calls.Count);
    }

    [Fact]
    public void Generated_registry_stores_shared_metadata_once_and_omits_null_and_diagnostic_fields() {
        using var fixture = new Fixture(readMetadata: true);
        fixture.WriteNamedMap(new JsonObject { ["green"] = ImageSelection(fixture.DefaultSource) });

        var generated = fixture.GenerateMapOnly();
        using var manifest = JsonDocument.Parse(File.ReadAllText(generated.ManifestPath));
        var root = manifest.RootElement;
        var sample = Assert.Single(root.GetProperty("samples").EnumerateObject());

        Assert.Equal(4, root.GetProperty("version").GetInt32());
        Assert.Equal("template-previews.json", Path.GetFileName(generated.ManifestPath));
        Assert.False(root.TryGetProperty("source", out _));
        Assert.Equal(8, Directory.GetFiles(fixture.OutputDirectory).Length);
        Assert.Single(fixture.MetadataBackend.Calls);
        var metadata = sample.Value.GetProperty("metadata");
        Assert.False(sample.Value.TryGetProperty("sha256", out _));
        Assert.False(metadata.TryGetProperty("lensMake", out _));
        Assert.False(metadata.TryGetProperty("rawTags", out _));
        Assert.False(metadata.TryGetProperty("warnings", out _));
        Assert.All(metadata.EnumerateObject(), field => Assert.NotEqual(JsonValueKind.Null, field.Value.ValueKind));
        Assert.All(root.GetProperty("previews").EnumerateArray(), entry => {
            Assert.Equal(new[] { "file", "id", "sampleId", "size" },
                entry.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(2, entry.GetProperty("size").GetArrayLength());
            Assert.Equal(sample.Name, entry.GetProperty("sampleId").GetString());
            Assert.False(entry.TryGetProperty("sample", out _));
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Unified_generation_preserves_all_authored_fields_and_replaces_generated_sections(int version) {
        using var fixture = new Fixture(readMetadata: true);
        fixture.WriteNamedMap(new JsonObject { ["green"] = ImageSelection(fixture.DefaultSource) });
        var authored = JsonNode.Parse(File.ReadAllText(fixture.MapPath))!.AsObject();
        authored["version"] = version;
        authored["description"] = "Built-in template examples";
        authored["custom"] = new JsonObject { ["notes"] = new JsonArray("Keep this setting", 42) };
        authored["images"]!["green"]!["caption"] = "My sample image";
        authored["samples"] = new JsonObject { ["outdated"] = new JsonObject() };
        authored["previews"] = new JsonArray(new JsonObject { ["id"] = "outdated" });
        File.WriteAllText(fixture.MapPath, authored.ToJsonString());

        var generated = fixture.GenerateMapOnly();
        var actual = JsonNode.Parse(File.ReadAllText(generated.ManifestPath))!.AsObject();

        Assert.Equal(4, actual["version"]!.GetValue<int>());
        foreach (var field in authored.Where(field => field.Key is not ("version" or "samples" or "previews"))) {
            Assert.True(JsonNode.DeepEquals(field.Value, actual[field.Key]), $"Authored field '{field.Key}' must be preserved.");
        }
        Assert.False(actual["samples"]!.AsObject().ContainsKey("outdated"));
        Assert.Equal(6, actual["previews"]!.AsArray().Count);
        Assert.Empty(fixture.Registry().Warnings);
    }

    [Fact]
    public void Unified_configuration_can_regenerate_at_its_original_path_without_touching_inputs() {
        using var fixture = new Fixture();
        var path = Path.Combine(fixture.DirectoryPath, "template-previews.json");
        var authored = new JsonObject {
            ["version"] = 3,
            ["defaultImage"] = "green",
            ["images"] = new JsonObject { ["green"] = Selection(fixture.DefaultSource) },
            ["templates"] = new JsonObject { ["minimal"] = "green" },
            ["description"] = "Keep original paths and authored configuration",
            ["samples"] = new JsonObject(),
            ["previews"] = new JsonArray(),
        };
        File.WriteAllText(path, authored.ToJsonString());
        var sourceBytes = File.ReadAllBytes(fixture.DefaultSource.Path);
        var sidecarBytes = File.ReadAllBytes(fixture.DefaultSource.ManifestPath);

        var first = fixture.GenerateMapOnly(path, fixture.DirectoryPath);
        var firstContents = File.ReadAllText(path);
        var second = fixture.GenerateMapOnly(path, fixture.DirectoryPath);
        var actual = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var registry = fixture.Registry(fixture.DirectoryPath);

        Assert.Equal(path, first.ManifestPath);
        Assert.Equal(path, second.ManifestPath);
        Assert.Equal(firstContents, File.ReadAllText(path));
        Assert.Equal(sourceBytes, File.ReadAllBytes(fixture.DefaultSource.Path));
        Assert.Equal(sidecarBytes, File.ReadAllBytes(fixture.DefaultSource.ManifestPath));
        Assert.True(JsonNode.DeepEquals(authored["images"], actual["images"]));
        Assert.True(JsonNode.DeepEquals(authored["templates"], actual["templates"]));
        Assert.Equal(authored["description"]!.GetValue<string>(), actual["description"]!.GetValue<string>());
        Assert.Equal(6, actual["previews"]!.AsArray().Count);
        Assert.NotNull(registry.TryGetSample("minimal"));
        Assert.Empty(registry.Warnings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Existing_previews_can_be_reused_without_reading_metadata_or_requiring_the_master_photo(bool fromConfigurationDirectory) {
        using var fixture = new Fixture(readMetadata: true);
        fixture.WriteNamedMap(new JsonObject { ["green"] = ImageSelection(fixture.DefaultSource) });
        var generated = fixture.GenerateMapOnly(outputDirectory: fromConfigurationDirectory ? fixture.DirectoryPath : null);
        var existingDirectory = Path.GetDirectoryName(generated.ManifestPath)!;
        var before = generated.Previews.ToDictionary(entry => entry.File,
            entry => File.ReadAllBytes(Path.Combine(existingDirectory, entry.File)));
        var configurationPath = fromConfigurationDirectory ? generated.ManifestPath : fixture.MapPath;
        var authored = JsonNode.Parse(File.ReadAllText(configurationPath))!;
        authored["images"]!["green"]!["file"] = "master-is-not-installed.png";
        File.WriteAllText(configurationPath, authored.ToJsonString());
        fixture.MetadataBackend.Calls.Clear();
        fixture.MetadataBackend.OnRead = () => throw new InvalidOperationException("Existing previews must not read the master.");

        var reused = fixture.GenerateMapOnly(configurationPath);

        Assert.Empty(fixture.MetadataBackend.Calls);
        Assert.Equal(6, reused.Previews.Count);
        foreach (var entry in reused.Previews) {
            Assert.Equal(before[entry.File], File.ReadAllBytes(Path.Combine(fixture.OutputDirectory, entry.File)));
        }
        Assert.Empty(fixture.Registry().Warnings);
        Assert.NotNull(fixture.Registry().TryGetSample("minimal"));
    }

    [Fact]
    public void A_missing_preview_is_regenerated_while_other_previews_keep_their_bytes_and_file_times() {
        using var fixture = new Fixture(readMetadata: true);
        fixture.WriteNamedMap(new JsonObject { ["green"] = ImageSelection(fixture.DefaultSource) });
        var generated = fixture.GenerateMapOnly();
        var missing = generated.Previews.Single(entry => entry.Id == "minimal");
        var missingPath = Path.Combine(fixture.OutputDirectory, missing.File);
        File.Move(missingPath, Path.Combine(fixture.DirectoryPath, "previous-minimal.png"));
        var unchanged = generated.Previews.Where(entry => entry.Id != missing.Id).ToDictionary(entry => entry.File,
            entry => File.ReadAllBytes(Path.Combine(fixture.OutputDirectory, entry.File)));
        var savedFileTime = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        foreach (var entry in unchanged) {
            File.SetLastWriteTimeUtc(Path.Combine(fixture.OutputDirectory, entry.Key), savedFileTime);
        }
        fixture.MetadataBackend.Calls.Clear();

        var regenerated = fixture.GenerateMapOnly();

        Assert.Equal(6, regenerated.Previews.Count);
        Assert.Empty(fixture.MetadataBackend.Calls);
        Assert.True(File.Exists(missingPath));
        using (var bitmap = new Bitmap(missingPath)) {
            Assert.Equal(TemplatePreviewGenerationService.PreviewLongEdge,
                Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        }
        foreach (var entry in unchanged) {
            var path = Path.Combine(fixture.OutputDirectory, entry.Key);
            Assert.Equal(entry.Value, File.ReadAllBytes(path));
            Assert.Equal(savedFileTime, File.GetLastWriteTimeUtc(path));
        }
    }

    [Fact]
    public void Force_rebuild_reloads_the_master_and_replaces_all_existing_previews() {
        using var fixture = new Fixture(readMetadata: true);
        fixture.WriteNamedMap(new JsonObject { ["green"] = ImageSelection(fixture.DefaultSource) });
        var generated = fixture.GenerateMapOnly();
        var before = generated.Previews.ToDictionary(entry => entry.File,
            entry => File.ReadAllBytes(Path.Combine(fixture.OutputDirectory, entry.File)));
        fixture.AddSource("green", 0xffff0000, writeManifest: false);
        fixture.MetadataBackend.Calls.Clear();

        var rebuilt = fixture.GenerateMapOnly(force: true);

        Assert.Single(fixture.MetadataBackend.Calls);
        Assert.Equal(6, rebuilt.Previews.Count);
        foreach (var entry in rebuilt.Previews) {
            Assert.False(before[entry.File].SequenceEqual(File.ReadAllBytes(Path.Combine(fixture.OutputDirectory, entry.File))));
        }
        AssertDominantColor(fixture.Registry().TryGetSample("minimal")!.FilePath, channel: 2);
        using var rendered = fixture.Registry().TryLoad(fixture.Factory(fixture.Registry()).CreateForPreset(fixture.Preset("minimal")));
        Assert.NotNull(rendered);
        AssertDominantColor(rendered, channel: 2);
    }

    [Fact]
    public void Prepared_samples_force_regenerates_previews_using_only_registered_metadata_without_rewriting_the_sample() {
        using var fixture = new Fixture(readMetadata: true);
        var registration = PreparedRegistration(fixture.DefaultSource);
        var path = fixture.WritePreparedMap(new JsonObject { ["riverside"] = registration });
        fixture.GenerateMapOnly(path, fixture.DirectoryPath);
        var configuration = JsonNode.Parse(File.ReadAllText(path))!;
        configuration["samples"]!["riverside"]!["metadata"]!["lensModel"] = "Registered sample lens";
        configuration["samples"]!["riverside"]!["metadata"]!["iso"] = 640;
        File.WriteAllText(path, configuration.ToJsonString());
        var sampleBytes = File.ReadAllBytes(fixture.DefaultSource.Path);
        var sampleTime = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(fixture.DefaultSource.Path, sampleTime);
        fixture.MetadataBackend.OnRead = () => throw new InvalidOperationException("Prepared samples need no original photo or ExifTool.");

        var generated = fixture.GenerateMapOnly(path, fixture.DirectoryPath, force: true);
        var registry = fixture.Registry(fixture.DirectoryPath);

        Assert.Empty(fixture.MetadataBackend.Calls);
        Assert.Equal(6, generated.Previews.Count);
        Assert.Equal(sampleBytes, File.ReadAllBytes(fixture.DefaultSource.Path));
        Assert.Equal(sampleTime, File.GetLastWriteTimeUtc(fixture.DefaultSource.Path));
        Assert.Equal(7, Directory.GetFiles(fixture.DirectoryPath, "*.png").Length);
        Assert.All(generated.Previews, entry => {
            var sample = Assert.IsType<TemplatePreviewSample>(registry.TryGetSample(entry.Id));
            Assert.Equal(fixture.DefaultSource.Path, sample.FilePath);
            Assert.Equal("Registered sample lens", sample.Registration.Metadata.LensModel);
            Assert.Equal(640, sample.Registration.Metadata.Iso);
        });
        using var manifest = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(new[] { "previews", "samples", "version" },
            manifest.RootElement.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("riverside", Assert.Single(manifest.RootElement.GetProperty("samples").EnumerateObject()).Name);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void A_missing_prepared_preview_is_generated_without_rewriting_the_sample_or_other_previews() {
        using var fixture = new Fixture(readMetadata: true);
        var path = fixture.WritePreparedMap(new JsonObject { ["riverside"] = PreparedRegistration(fixture.DefaultSource) });
        var generated = fixture.GenerateMapOnly(path, fixture.DirectoryPath);
        var missing = generated.Previews.Single(entry => entry.Id == "minimal");
        var missingPath = Path.Combine(fixture.DirectoryPath, missing.File);
        File.Move(missingPath, Path.Combine(fixture.DirectoryPath, "previous-minimal.backup"));
        var preservedFiles = generated.Previews.Where(entry => entry.Id != missing.Id)
            .Select(entry => Path.Combine(fixture.DirectoryPath, entry.File))
            .Append(fixture.DefaultSource.Path).ToDictionary(file => file, File.ReadAllBytes);
        var savedFileTime = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        foreach (var file in preservedFiles.Keys) {
            File.SetLastWriteTimeUtc(file, savedFileTime);
        }
        fixture.MetadataBackend.OnRead = () => throw new InvalidOperationException("Prepared samples must avoid the metadata backend.");

        var regenerated = fixture.GenerateMapOnly(path, fixture.DirectoryPath);

        Assert.Empty(fixture.MetadataBackend.Calls);
        Assert.Equal(6, regenerated.Previews.Count);
        Assert.True(File.Exists(missingPath));
        AssertDominantColor(missingPath, channel: 1);
        foreach (var (file, bytes) in preservedFiles) {
            Assert.Equal(bytes, File.ReadAllBytes(file));
            Assert.Equal(savedFileTime, File.GetLastWriteTimeUtc(file));
        }
        Assert.Equal(7, Directory.GetFiles(fixture.DirectoryPath, "*.png").Length);
    }

    [Fact]
    public void Prepared_generation_copies_the_registered_png_unchanged_and_keeps_its_original_layout_dimensions() {
        using var fixture = new Fixture(readMetadata: true);
        var registration = PreparedRegistration(fixture.DefaultSource);
        registration["layoutWidth"] = 1966;
        registration["layoutHeight"] = 1311;
        var path = fixture.WritePreparedMap(new JsonObject { ["riverside"] = registration });
        var original = File.ReadAllBytes(fixture.DefaultSource.Path);
        fixture.MetadataBackend.OnRead = () => throw new InvalidOperationException("Prepared generation must not inspect original metadata.");

        fixture.GenerateMapOnly(path, force: true);
        var sample = Assert.IsType<TemplatePreviewSample>(fixture.Registry().TryGetSample("minimal"));

        Assert.Empty(fixture.MetadataBackend.Calls);
        Assert.Equal(Path.Combine(fixture.OutputDirectory, Path.GetFileName(fixture.DefaultSource.Path)), sample.FilePath);
        Assert.Equal(original, File.ReadAllBytes(sample.FilePath));
        Assert.Equal(800, sample.Registration.Width);
        Assert.Equal(600, sample.Registration.Height);
        Assert.Equal(1966, sample.Registration.LayoutWidth);
        Assert.Equal(1311, sample.Registration.LayoutHeight);
        Assert.Equal(7, Directory.GetFiles(fixture.OutputDirectory, "*.png").Length);
        Assert.Single(Directory.GetFiles(fixture.OutputDirectory, "*.json"));
    }

    [Fact]
    public void A_template_without_a_preview_entry_uses_the_first_prepared_sample() {
        using var fixture = new Fixture(readMetadata: true);
        var red = fixture.AddSource("red", 0xffff0000, writeManifest: false);
        var path = fixture.WritePreparedMap(new JsonObject {
            ["first"] = PreparedRegistration(fixture.DefaultSource),
            ["second"] = PreparedRegistration(red),
        }, new JsonArray(new JsonObject {
            ["id"] = "minimal", ["file"] = "minimal.png", ["size"] = new JsonArray(768, 576), ["sampleId"] = "second",
        }));

        var generated = fixture.GenerateMapOnly(path, fixture.DirectoryPath, force: true);
        var registry = fixture.Registry(fixture.DirectoryPath);

        Assert.Empty(fixture.MetadataBackend.Calls);
        Assert.Equal(6, generated.Previews.Count);
        Assert.Equal(fixture.DefaultSource.Path, registry.TryGetSample("classic-camera")!.FilePath);
        Assert.Equal(red.Path, registry.TryGetSample("minimal")!.FilePath);
        AssertDominantColor(Path.Combine(fixture.DirectoryPath,
            generated.Previews.Single(entry => entry.Id == "classic-camera").File), channel: 1);
        AssertDominantColor(Path.Combine(fixture.DirectoryPath,
            generated.Previews.Single(entry => entry.Id == "minimal").File), channel: 2);
        using var manifest = JsonDocument.Parse(File.ReadAllText(path));
        Assert.All(manifest.RootElement.GetProperty("previews").EnumerateArray(), entry =>
            Assert.Equal(entry.GetProperty("id").GetString() == "minimal" ? "second" : "first",
                entry.GetProperty("sampleId").GetString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Prepared_sample_images_cannot_be_overwritten_by_preview_filenames(bool explicitPreviewFile) {
        using var fixture = new Fixture(readMetadata: true);
        var source = explicitPreviewFile ? fixture.DefaultSource
            : fixture.AddSource("minimal", 0xff00ff00, writeManifest: false);
        var previews = explicitPreviewFile ? new JsonArray(new JsonObject {
            ["id"] = "minimal", ["file"] = Path.GetFileName(source.Path),
            ["size"] = new JsonArray(768, 576), ["sampleId"] = "riverside",
        }) : new JsonArray();
        var path = fixture.WritePreparedMap(new JsonObject { ["riverside"] = PreparedRegistration(source) }, previews);
        var original = File.ReadAllBytes(source.Path);
        var originalConfiguration = File.ReadAllText(path);

        var exception = Assert.Throws<ArgumentException>(() => fixture.GenerateMapOnly(path, fixture.DirectoryPath, force: true));

        Assert.Contains(Path.GetFileName(source.Path), exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original, File.ReadAllBytes(source.Path));
        Assert.Equal(originalConfiguration, File.ReadAllText(path));
        Assert.Empty(fixture.MetadataBackend.Calls);
    }

    [Fact]
    public void An_authored_edit_during_in_place_generation_is_preserved_before_any_output_is_written() {
        using var fixture = new Fixture(readMetadata: true);
        var path = Path.Combine(fixture.DirectoryPath, "template-previews.json");
        var authored = new JsonObject {
            ["version"] = 3, ["defaultImage"] = "green",
            ["images"] = new JsonObject { ["green"] = ImageSelection(fixture.DefaultSource) },
            ["templates"] = new JsonObject(),
            ["description"] = "Before generation",
        };
        File.WriteAllText(path, authored.ToJsonString());
        var fileCount = Directory.GetFiles(fixture.DirectoryPath).Length;
        fixture.MetadataBackend.OnRead = () => {
            authored["description"] = "Edited during generation";
            File.WriteAllText(path, authored.ToJsonString());
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            fixture.GenerateMapOnly(path, fixture.DirectoryPath));

        Assert.Contains("configuration changed", exception.Message);
        Assert.Equal(authored.ToJsonString(), File.ReadAllText(path));
        Assert.Equal(fileCount, Directory.GetFiles(fixture.DirectoryPath).Length);
        Assert.False(File.Exists(Path.Combine(fixture.DirectoryPath, "minimal.png")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Legacy_source_maps_cannot_be_overwritten_by_the_generated_registry(int version) {
        using var fixture = new Fixture();
        var path = Path.Combine(fixture.DirectoryPath, "template-previews.json");
        var sourceMap = version == 1
            ? new JsonObject { ["version"] = 1, ["templates"] = new JsonObject() }
            : new JsonObject {
                ["version"] = 2, ["defaultImage"] = "green",
                ["images"] = new JsonObject { ["green"] = Selection(fixture.DefaultSource) },
                ["templates"] = new JsonObject(),
            };
        var original = sourceMap.ToJsonString();
        File.WriteAllText(path, original);
        var command = new TemplatePreviewGenerationCommand(fixture.DefaultSource.Path,
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates"), fixture.DirectoryPath,
            fixture.DefaultSource.ManifestPath, path);

        var exception = Assert.Throws<ArgumentException>(() =>
            fixture.Services.GetRequiredService<TemplatePreviewGenerationService>().Generate(command));

        Assert.Contains("must not overwrite", exception.Message);
        Assert.Equal(original, File.ReadAllText(path));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Registry_loads_shared_samples_from_legacy_and_unified_formats(int version) {
        using var fixture = new Fixture();
        var sample = fixture.DefaultSample();
        var fileName = version == 2 ? "previews.json" : "template-previews.json";
        var registration = JsonSerializer.SerializeToNode(sample.Registration, JsonOptions)!.AsObject();
        var preview = new JsonObject {
            ["id"] = "minimal", ["file"] = "preview.png", ["sampleId"] = "shared",
        };
        if (version == 4) {
            registration.Remove("sha256");
            preview["size"] = new JsonArray(768, 576);
        }
        else {
            preview["thumbnailKey"] = "unused";
            preview["width"] = 768;
            preview["height"] = 576;
        }
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, fileName), new JsonObject {
            ["version"] = version,
            ["defaultImage"] = "authored image is irrelevant to runtime sample loading",
            ["images"] = new JsonObject(),
            ["templates"] = new JsonObject(),
            ["samples"] = new JsonObject { ["shared"] = registration },
            ["previews"] = new JsonArray(preview),
        }.ToJsonString());

        var registry = fixture.Registry(fixture.DirectoryPath);

        Assert.Equal(sample.Identity, registry.TryGetSample("minimal")!.Identity);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Saved_versions_with_unchanged_settings_render_dynamically_instead_of_using_the_builtin_image() {
        using var fixture = new Fixture();
        fixture.Generate();
        var registry = fixture.Registry();
        var factory = fixture.Factory(registry);
        var preset = fixture.Preset("classic_camera");
        var builtIn = factory.CreateForPreset(preset);
        var saved = factory.CreateForUser(fixture.Document(preset));
        var measurement = new StubTextMeasurementService();
        using var renderServices = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(fixture.Configuration)
            .AddSingleton<ITextMeasurementService>(measurement).BuildServiceProvider();
        var renderer = new RegisteredTemplateThumbnailRenderer(registry,
            renderServices.GetRequiredService<TemplateThumbnailRenderer>());

        using var fixedBitmap = renderer.Render(builtIn);
        Assert.Empty(measurement.Calls);
        Assert.Null(registry.TryLoad(saved));
        using var savedBitmap = renderer.Render(saved);

        Assert.NotEqual(builtIn.Key, saved.Key);
        Assert.NotEmpty(measurement.Calls);
        Assert.Equal(builtIn.Sample, saved.Sample);
        AssertDominantColor(savedBitmap, channel: 1);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("one-dimension")]
    [InlineData("three-dimensions")]
    [InlineData("zero")]
    [InlineData("mismatch")]
    public void Invalid_v4_preview_sizes_are_recoverable_misses(string error) {
        using var fixture = new Fixture();
        var sample = fixture.DefaultSample();
        var registration = JsonSerializer.SerializeToNode(sample.Registration, JsonOptions)!.AsObject();
        registration.Remove("sha256");
        var entry = new JsonObject {
            ["id"] = "minimal", ["file"] = Path.GetFileName(sample.FilePath), ["sampleId"] = "shared",
        };
        if (error != "missing") {
            entry["size"] = error switch {
                "one-dimension" => new JsonArray(800),
                "three-dimensions" => new JsonArray(800, 600, 1),
                "zero" => new JsonArray(800, 0),
                _ => new JsonArray(800, 601),
            };
        }
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "template-previews.json"), new JsonObject {
            ["version"] = 4,
            ["samples"] = new JsonObject { ["shared"] = registration },
            ["previews"] = new JsonArray(entry),
        }.ToJsonString());
        var registry = fixture.Registry(fixture.DirectoryPath);
        var request = fixture.Factory(registry).CreateForPreset(fixture.Preset("minimal"));

        Assert.Null(registry.TryLoad(request));
        Assert.NotEmpty(registry.Warnings);
    }

    [Fact]
    public void Unified_registry_takes_precedence_over_the_legacy_file() {
        using var fixture = new Fixture();
        var sample = fixture.DefaultSample();
        fixture.WriteRegistry(JsonSerializer.SerializeToNode(sample.Registration, JsonOptions)!);
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "template-previews.json"), new JsonObject {
            ["version"] = 3,
            ["samples"] = new JsonObject(),
            ["previews"] = new JsonArray(),
        }.ToJsonString());

        var registry = fixture.Registry(fixture.DirectoryPath);

        Assert.Null(registry.TryGetSample("minimal"));
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Identical_pixels_with_different_metadata_share_the_png_but_keep_separate_sample_records() {
        using var fixture = new Fixture(readMetadata: true);
        var second = fixture.AddSource("second", 0xff00ff00, writeManifest: false);
        fixture.MetadataBackend.Metadata[second.Path] = new ImageMetadata {
            CameraMake = "NIKON CORPORATION", CameraModel = "Nikon Z 8", Orientation = 1,
        };
        fixture.WriteNamedMap(new JsonObject {
            ["green"] = ImageSelection(fixture.DefaultSource),
            ["second"] = ImageSelection(second),
        }, new JsonObject { ["classic-camera"] = "second" });

        var generated = fixture.GenerateMapOnly();
        using var manifest = JsonDocument.Parse(File.ReadAllText(generated.ManifestPath));
        var samples = manifest.RootElement.GetProperty("samples").EnumerateObject().ToArray();
        var registry = fixture.Registry();
        var originalSample = registry.TryGetSample("minimal")!;
        var secondSample = registry.TryGetSample("classic-camera")!;

        Assert.Equal(2, samples.Length);
        Assert.Single(samples.Select(sample => sample.Value.GetProperty("file").GetString()).Distinct());
        Assert.Equal(8, Directory.GetFiles(fixture.OutputDirectory).Length);
        Assert.Equal(originalSample.FilePath, secondSample.FilePath);
        Assert.NotEqual(originalSample.Identity, secondSample.Identity);
        Assert.Equal("ILCE-7M4", originalSample.Registration.Metadata.CameraModel);
        Assert.Equal("Nikon Z 8", secondSample.Registration.Metadata.CameraModel);
    }

    [Theory]
    [InlineData("{\"version\":2,\"images\":{\"green\":{\"file\":\"green.png\"}},\"templates\":{}}")]
    [InlineData("{\"version\":2,\"defaultImage\":\"unknown\",\"images\":{\"green\":{\"file\":\"green.png\"}},\"templates\":{}}")]
    [InlineData("{\"version\":2,\"defaultImage\":\"green\",\"images\":{\"green\":{\"file\":\"green.png\"}},\"templates\":{\"minimal\":\"unknown\"}}")]
    [InlineData("{\"version\":2,\"defaultImage\":\"green\",\"images\":{\"green\":{\"file\":\"green.png\"},\"green\":{\"file\":\"green.png\"}},\"templates\":{}}")]
    [InlineData("{\"version\":2,\"defaultImage\":\"green\",\"images\":{\"green\":{\"file\":\"green.png\"}},\"templates\":{\"minimal\":\"green\",\"minimal\":\"green\"}}")]
    public void Invalid_named_image_references_fail_before_reading_photos_or_writing_output(string json) {
        using var fixture = new Fixture(readMetadata: true);
        File.WriteAllText(fixture.MapPath, json);

        Assert.Throws<ArgumentException>(() => fixture.GenerateMapOnly());

        Assert.Empty(fixture.MetadataBackend.Calls);
        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    [Theory]
    [InlineData(2, "missing")]
    [InlineData(2, "null")]
    [InlineData(2, "unknown")]
    [InlineData(3, "missing")]
    [InlineData(3, "null")]
    [InlineData(3, "unknown")]
    [InlineData(4, "missing")]
    [InlineData(4, "null")]
    [InlineData(4, "unknown")]
    public void Shared_sample_previews_with_invalid_sample_references_are_recoverable_misses(int version, string error) {
        using var fixture = new Fixture();
        var sample = fixture.DefaultSample();
        var entry = new JsonObject {
            ["id"] = "minimal", ["file"] = "preview.png", ["thumbnailKey"] = "unused",
            ["width"] = 768, ["height"] = 576,
        };
        if (version == 4) {
            entry.Remove("thumbnailKey");
            entry.Remove("width");
            entry.Remove("height");
            entry["size"] = new JsonArray(768, 576);
        }
        if (error != "missing") {
            entry["sampleId"] = error == "null" ? null : "unknown";
        }
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, version == 2 ? "previews.json" : "template-previews.json"), new JsonObject {
            ["version"] = version,
            ["samples"] = new JsonObject {
                ["registered"] = JsonSerializer.SerializeToNode(sample.Registration, JsonOptions),
            },
            ["previews"] = new JsonArray(entry),
        }.ToJsonString());

        var registry = fixture.Registry(fixture.DirectoryPath);

        Assert.Null(registry.TryGetSample("minimal"));
        Assert.NotEmpty(registry.Warnings);
    }

    [Fact]
    public void Mapped_templates_use_their_own_photos_and_unmapped_templates_share_the_default_sample() {
        using var fixture = new Fixture();
        var red = fixture.AddSource("red", 0xffff0000);
        var blue = fixture.AddSource("blue", 0xff0000ff);
        fixture.WriteMap(new JsonObject {
            ["classic-camera"] = Selection(red),
            ["minimal"] = Selection(blue),
            ["bury-frame"] = null,
        });

        var generated = fixture.Generate();
        var registry = fixture.Registry();
        var redSample = Assert.IsType<TemplatePreviewSample>(registry.TryGetSample("classic-camera"));
        var blueSample = Assert.IsType<TemplatePreviewSample>(registry.TryGetSample("minimal"));
        var defaultSample = Assert.IsType<TemplatePreviewSample>(registry.TryGetSample("bury-frame"));
        Assert.Equal(6, generated.Previews.Count);
        Assert.Empty(registry.Warnings);
        Assert.NotEqual(redSample.Identity, blueSample.Identity);
        Assert.NotEqual(redSample.Identity, defaultSample.Identity);
        Assert.Equal(defaultSample.FilePath, registry.TryGetSample("overlay-frame")!.FilePath);
        Assert.Equal(defaultSample.FilePath, registry.TryGetSample("card-frame")!.FilePath);
        Assert.Equal(defaultSample.FilePath, registry.TryGetSample("impression-frame")!.FilePath);
        Assert.Equal(3, generated.Previews.Select(entry => entry.Sample!.File).Distinct().Count());
        foreach (var sample in new[] { redSample, blueSample, defaultSample }) {
            Assert.Equal(1, sample.Registration.Metadata.Orientation);
            Assert.InRange(Math.Max(sample.Registration.Width, sample.Registration.Height), 1, 1536);
            var generatedRegistration = generated.Previews.First(entry => entry.Sample!.File == sample.Registration.File).Sample!;
            Assert.Equal(new TemplatePreviewSample(sample.FilePath, generatedRegistration).Identity, sample.Identity);
        }
        AssertDominantColor(redSample.FilePath, channel: 2);
        AssertDominantColor(blueSample.FilePath, channel: 0);
        AssertDominantColor(defaultSample.FilePath, channel: 1);
        var request = fixture.Factory(registry).CreateForPreset(fixture.Preset("minimal"));
        using var staticPreview = registry.TryLoad(request);
        Assert.NotNull(staticPreview);
        AssertDominantColor(staticPreview, channel: 0);
    }

    [Fact]
    public void Reusing_the_same_source_does_not_bundle_duplicate_sample_images() {
        using var fixture = new Fixture();
        fixture.WriteMap(new JsonObject {
            ["classic-camera"] = Selection(fixture.DefaultSource),
            ["minimal"] = Selection(fixture.DefaultSource),
        });

        var generated = fixture.Generate();

        Assert.Single(generated.Previews.Select(entry => entry.Sample!.File).Distinct());
        Assert.Equal(8, Directory.GetFiles(fixture.OutputDirectory).Length);
    }

    [Fact]
    public void Built_in_previews_remain_static_when_camera_symbol_settings_change() {
        using var fixture = new Fixture();
        fixture.Generate();
        var registry = fixture.Registry();
        var factory = fixture.Factory(registry);
        var preset = fixture.Preset("classic_camera");
        var original = factory.CreateForPreset(preset);
        var measurement = new StubTextMeasurementService();
        using var renderServices = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(fixture.Configuration)
            .AddSingleton<ITextMeasurementService>(measurement).BuildServiceProvider();
        var renderer = new RegisteredTemplateThumbnailRenderer(registry,
            renderServices.GetRequiredService<TemplateThumbnailRenderer>());

        Assert.True(original.FormattingOptions.CameraModelSymbols);
        using var staticBitmap = renderer.Render(original);
        Assert.Empty(measurement.Calls);
        AssertDominantColor(staticBitmap, channel: 1);

        fixture.Configuration.SetCameraModelSymbols(false);
        var changed = factory.CreateForPreset(preset);
        Assert.False(changed.FormattingOptions.CameraModelSymbols);
        Assert.NotEqual(original.Key, changed.Key);
        Assert.Equal(original.Sample, changed.Sample);
        using var registeredBitmap = registry.TryLoad(changed);
        Assert.NotNull(registeredBitmap);
        using var changedBitmap = renderer.Render(changed);
        Assert.Empty(measurement.Calls);
        AssertDominantColor(changedBitmap, channel: 1);
    }

    [Theory]
    [InlineData("{\"version\":2,\"templates\":{}}")]
    [InlineData("{\"version\":1,\"templates\":[]}")]
    [InlineData("{\"version\":1,\"templates\":{\"unknown-template\":null}}")]
    [InlineData("{\"version\":1,\"templates\":{\"minimal\":null,\"minimal\":null}}")]
    [InlineData("{\"version\":1,\"templates\":{\"minimal\":{\"file\":\"photo.png\"}}}")]
    [InlineData("{\"version\":1,\"templates\":{\"minimal\":{\"file\":\"\",\"manifest\":\"photo.json\"}}}")]
    public void Invalid_source_maps_fail_before_creating_output(string json) {
        using var fixture = new Fixture();
        File.WriteAllText(fixture.MapPath, json);

        Assert.Throws<ArgumentException>(() => fixture.Generate());

        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    [Fact]
    public void A_bad_selected_source_preserves_existing_outputs() {
        using var fixture = new Fixture();
        var selected = fixture.AddSource("selected", 0xffff0000);
        var manifest = JsonNode.Parse(File.ReadAllText(selected.ManifestPath))!;
        manifest["source"]!["sha256"] = new string('0', 64);
        File.WriteAllText(selected.ManifestPath, manifest.ToJsonString());
        fixture.WriteMap(new JsonObject { ["minimal"] = Selection(selected) });
        Directory.CreateDirectory(fixture.OutputDirectory);
        var existing = Path.Combine(fixture.OutputDirectory, "template-previews.json");
        File.WriteAllText(existing, "existing registry");

        var exception = Assert.Throws<ArgumentException>(() => fixture.Generate());

        Assert.Contains("sha256", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("existing registry", File.ReadAllText(existing));
        Assert.Single(Directory.GetFiles(fixture.OutputDirectory));
    }

    [Fact]
    public void Rotated_sources_are_normalized_once_and_keep_original_oriented_layout_dimensions() {
        using var fixture = new Fixture();
        var rotated = fixture.AddSource("rotated", 0xff00ff00, width: 800, height: 1600, orientation: 6);
        fixture.WriteMap(new JsonObject { ["minimal"] = Selection(rotated) });

        fixture.Generate();
        var sample = Assert.IsType<TemplatePreviewSample>(fixture.Registry().TryGetSample("minimal"));
        var image = TemplatePreviewSourceLoader.OpenSample(sample);

        Assert.Equal(1536, image.PixelSize.Width);
        Assert.Equal(768, image.PixelSize.Height);
        Assert.Equal(1600, image.LayoutReferenceSize!.Value.Width);
        Assert.Equal(800, image.LayoutReferenceSize.Value.Height);
        Assert.Equal(1, image.Metadata.Orientation);
        Assert.Empty(image.Metadata.RawTags);
        Assert.Empty(image.Metadata.Warnings);
        AssertDominantColor(sample.FilePath, channel: 1);
    }

    [Theory]
    [InlineData("parent-path")]
    [InlineData("absolute-path")]
    [InlineData("hash")]
    [InlineData("missing-hash")]
    [InlineData("dimensions")]
    [InlineData("oversized")]
    [InlineData("layout")]
    [InlineData("orientation")]
    [InlineData("metadata")]
    public void Invalid_bundled_samples_are_ignored_with_a_recoverable_registry_warning(string error) {
        using var fixture = new Fixture();
        var sample = fixture.DefaultSample();
        var registration = JsonSerializer.SerializeToNode(sample.Registration, JsonOptions)!;
        switch (error) {
            case "parent-path": registration["file"] = "../green.png"; break;
            case "absolute-path": registration["file"] = sample.FilePath; break;
            case "hash": registration["sha256"] = new string('0', 64); break;
            case "missing-hash": registration["sha256"] = null; break;
            case "dimensions": registration["width"] = 319; break;
            case "oversized": registration["height"] = 1537; break;
            case "layout": registration["layoutWidth"] = 0; break;
            case "orientation": registration["metadata"]!["orientation"] = 6; break;
            case "metadata": registration["metadata"] = null; break;
        }
        fixture.WriteRegistry(registration);

        var registry = fixture.Registry(fixture.DirectoryPath);

        Assert.Null(registry.TryGetSample("minimal"));
        Assert.NotEmpty(registry.Warnings);
    }

    [Fact]
    public void Saved_and_copied_versions_inherit_the_parent_sample_and_share_unchanged_content_keys() {
        using var fixture = new Fixture();
        var sample = fixture.DefaultSample();
        fixture.WriteRegistry(JsonSerializer.SerializeToNode(sample.Registration, JsonOptions)!);
        var registry = fixture.Registry(fixture.DirectoryPath);
        var factory = fixture.Factory(registry);
        var preset = fixture.Preset("minimal");
        var saved = fixture.Document(preset);
        var copy = saved with { Id = Guid.NewGuid().ToString("N"), Name = "Another copy" };

        var presetRequest = factory.CreateForPreset(preset);
        var savedRequest = factory.CreateForUser(saved);
        var copyRequest = factory.CreateForUser(copy);
        var edited = factory.CreateForUser(fixture.Document(preset,
            new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black }));

        Assert.Equal(sample.Identity, presetRequest.Sample!.Identity);
        Assert.NotEqual(presetRequest.Key, savedRequest.Key);
        Assert.True(presetRequest.UseRegisteredPreview);
        Assert.False(savedRequest.UseRegisteredPreview);
        Assert.Equal(savedRequest.Key, copyRequest.Key);
        Assert.Equal(savedRequest.Sample, copyRequest.Sample);
        Assert.Equal(savedRequest.Sample, edited.Sample);
        Assert.NotEqual(savedRequest.Key, edited.Key);
        Assert.Null(factory.CreateForPreset(preset, useRegisteredSample: false).Sample);
    }

    [Theory]
    [InlineData("pixels")]
    [InlineData("metadata")]
    [InlineData("layout")]
    public void Sample_visual_changes_invalidate_keys_but_installation_paths_do_not(string change) {
        using var fixture = new Fixture();
        var sample = fixture.DefaultSample();
        var request = fixture.Factory().CreateForPreset(fixture.Preset("minimal"));
        var original = TemplateThumbnailRequestFactory.AttachSample(request, sample);
        var relocated = sample with {
            FilePath = Path.Combine(fixture.DirectoryPath, "other-installation", "renamed.png"),
            Registration = sample.Registration with { File = "renamed.png" },
        };
        var changedRegistration = change switch {
            "pixels" => sample.Registration with { Sha256 = new string('A', 64) },
            "metadata" => sample.Registration with { Metadata = new ImageMetadata { CameraModel = "different model" } },
            _ => sample.Registration with { LayoutWidth = sample.Registration.LayoutWidth * 2 },
        };
        var changed = sample with { Registration = changedRegistration };

        Assert.Equal(sample.Identity, relocated.Identity);
        Assert.Equal(original.Key, TemplateThumbnailRequestFactory.AttachSample(request, relocated).Key);
        Assert.NotEqual(original.Key, TemplateThumbnailRequestFactory.AttachSample(request, changed).Key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Saved_version_rendering_uses_the_registered_photo_even_when_camera_symbols_change(bool cameraSymbols) {
        using var fixture = new Fixture();
        var sample = fixture.DefaultSample();
        fixture.WriteRegistry(JsonSerializer.SerializeToNode(sample.Registration, JsonOptions)!);
        var factory = fixture.Factory(fixture.Registry(fixture.DirectoryPath));
        var request = factory.CreateForUser(fixture.Document(fixture.Preset("minimal"),
            new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black }),
            new MetadataFormattingOptions(cameraSymbols));

        using var rendered = fixture.Services.GetRequiredService<TemplateThumbnailRenderer>().Render(request);

        Assert.Equal(384, Math.Max(rendered.PixelSize.Width, rendered.PixelSize.Height));
        AssertDominantColor(rendered, channel: 1);
    }

    private static JsonObject Selection(Source source) => new() {
        ["file"] = Path.GetFileName(source.Path),
        ["manifest"] = Path.GetFileName(source.ManifestPath),
    };

    private static JsonObject ImageSelection(Source source) => new() {
        ["file"] = Path.GetFileName(source.Path),
    };

    private static JsonObject PreparedRegistration(Source source) {
        var registration = JsonSerializer.SerializeToNode(new TemplatePreviewSampleRegistration(
            Path.GetFileName(source.Path), null, source.Width, source.Height,
            source.Width, source.Height, source.Metadata), JsonOptions)!.AsObject();
        registration.Remove("sha256");
        return registration;
    }

    private static void AssertDominantColor(string path, int channel) {
        using var bitmap = new Bitmap(path);
        AssertDominantColor(bitmap, channel);
    }

    private static void AssertDominantColor(Bitmap bitmap, int channel) {
        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var pixels = new byte[stride * size.Height];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try {
            bitmap.CopyPixels(new Avalonia.PixelRect(0, 0, size.Width, size.Height),
                pin.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally {
            pin.Free();
        }
        var dominant = 0;
        for (var offset = 0; offset < pixels.Length; offset += 4) {
            if (pixels[offset + channel] > 200
                && pixels[offset + (channel + 1) % 3] < 40
                && pixels[offset + (channel + 2) % 3] < 40) {
                dominant++;
            }
        }
        Assert.True(dominant > size.Width * size.Height * 0.6,
            "The selected solid-color sample should occupy most of the rendered photo.");
    }

    private sealed record Source(string Path, string ManifestPath, int Width, int Height, ImageMetadata Metadata);

    private sealed class Fixture : IDisposable {
        public Fixture(bool readMetadata = false) {
            Directory.CreateDirectory(DirectoryPath);
            DefaultSource = AddSource("green", 0xff00ff00, writeManifest: !readMetadata);
            WriteMap(new JsonObject());
            Configuration.SetCameraModelSymbols(true);
            Services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton(Configuration)
                .AddSingleton(new ImageService(readMetadata ? MetadataBackend : new RejectMetadataBackend()))
                .BuildServiceProvider();
        }

        public string DirectoryPath { get; } = Path.Combine(
            Path.GetTempPath(), "Parergon.PreviewSampleTests", Guid.NewGuid().ToString("N"));
        public string OutputDirectory => Path.Combine(DirectoryPath, "output");
        public string MapPath => Path.Combine(DirectoryPath, "sources.json");
        public Source DefaultSource { get; }
        public RecordingMetadataBackend MetadataBackend { get; } = new();
        public ApplicationConfigurationService Configuration { get; } = new(null, null);
        public ServiceProvider Services { get; }

        public Source AddSource(string name, uint color, int width = 800, int height = 600,
            int orientation = 1, bool writeManifest = true) {
            var path = Path.Combine(DirectoryPath, name + ".png");
            using (var bitmap = new WriteableBitmap(new PixelSize(width, height),
                new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul)) {
                using (var buffer = bitmap.Lock()) {
                    for (var y = 0; y < height; y++) {
                        for (var x = 0; x < width; x++) {
                            Marshal.WriteInt32(buffer.Address, y * buffer.RowBytes + x * 4, unchecked((int)color));
                        }
                    }
                }
                bitmap.Save(path, PngBitmapEncoderOptions.Default);
            }
            var metadata = new ImageMetadata {
                CameraMake = "SONY", CameraModel = "ILCE-7M4", LensModel = "Sample lens",
                FocalLengthMillimeters = 50, Aperture = 2.8, ShutterSpeedSeconds = 0.004m,
                Iso = 100, DateTimeOriginal = new DateTime(2026, 10, 1, 12, 0, 0), Orientation = orientation,
            };
            var manifestPath = Path.Combine(DirectoryPath, name + ".json");
            if (writeManifest) {
                File.WriteAllText(manifestPath, JsonSerializer.Serialize(new {
                    Version = 1,
                    Source = new {
                        File = Path.GetFileName(path),
                        Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),
                        Width = width, Height = height, Metadata = metadata,
                    },
                }, JsonOptions));
            }
            MetadataBackend.Metadata[path] = metadata;
            return new Source(path, manifestPath, width, height, metadata);
        }

        public void WriteMap(JsonObject templates) =>
            File.WriteAllText(MapPath, new JsonObject { ["version"] = 1, ["templates"] = templates }.ToJsonString());

        public void WriteNamedMap(JsonObject images, JsonObject? templates = null) =>
            File.WriteAllText(MapPath, new JsonObject {
                ["version"] = 2, ["defaultImage"] = "green", ["images"] = images,
                ["templates"] = templates ?? new JsonObject(),
            }.ToJsonString());

        public string WritePreparedMap(JsonObject samples, JsonArray? previews = null) {
            var path = Path.Combine(DirectoryPath, "template-previews.json");
            File.WriteAllText(path, new JsonObject {
                ["version"] = 4, ["samples"] = samples, ["previews"] = previews ?? new JsonArray(),
            }.ToJsonString());
            return path;
        }

        public TemplatePreviewGenerationResult Generate() =>
            Services.GetRequiredService<TemplatePreviewGenerationService>().Generate(
                new TemplatePreviewGenerationCommand(DefaultSource.Path,
                    Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates"), OutputDirectory,
                    DefaultSource.ManifestPath, MapPath));

        public TemplatePreviewGenerationResult GenerateMapOnly(string? sourceMapPath = null, string? outputDirectory = null,
            bool force = false) =>
            Services.GetRequiredService<TemplatePreviewGenerationService>().Generate(
                new TemplatePreviewGenerationCommand(null,
                    Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates"), outputDirectory ?? OutputDirectory,
                    SourceMapPath: sourceMapPath ?? MapPath, Force: force));

        public TemplateLoadResult Preset(string directory) =>
            Services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", directory, "template.json"));

        public TemplatePreviewRegistry Registry(string? directory = null) =>
            new(new TemplatePreviewRegistryOptions { DirectoryPath = directory ?? OutputDirectory });

        public TemplateThumbnailRequestFactory Factory(TemplatePreviewRegistry? registry = null) =>
            new(Services.GetRequiredService<UserTemplateSerializer>(),
                Services.GetRequiredService<EffectiveTemplateBuilder>(), new TemplateThumbnailSettings(),
                Configuration, registry);

        public UserTemplateDocument Document(TemplateLoadResult preset, RuntimeTemplateOverrides? overrides = null) =>
            Services.GetRequiredService<UserTemplateSerializer>().Create(
                Guid.NewGuid().ToString("N"), "Saved sample", preset.Template.Id,
                preset.Template, preset.Capabilities,
                Services.GetRequiredService<EffectiveTemplateBuilder>().DefaultsSnapshot,
                overrides ?? new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        public TemplatePreviewSample DefaultSample() =>
            new(DefaultSource.Path, new TemplatePreviewSampleRegistration(
                Path.GetFileName(DefaultSource.Path),
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(DefaultSource.Path))),
                DefaultSource.Width, DefaultSource.Height, DefaultSource.Width, DefaultSource.Height,
                DefaultSource.Metadata));

        public void WriteRegistry(JsonNode sample) =>
            File.WriteAllText(Path.Combine(DirectoryPath, "previews.json"), new JsonObject {
                ["version"] = 1,
                ["previews"] = new JsonArray(new JsonObject {
                    ["id"] = "minimal", ["file"] = "preview.png", ["thumbnailKey"] = "unused",
                    ["width"] = 768, ["height"] = 576, ["sample"] = sample,
                }),
            }.ToJsonString());

        public void Dispose() => Services.Dispose();
    }

    private sealed class RejectMetadataBackend : IImageMetadataSource {
        public ImageMetadata Read(ImageMetadataReadRequest request) =>
            throw new InvalidOperationException("A source manifest must avoid the external metadata backend.");
    }

    private sealed class RecordingMetadataBackend : IImageMetadataSource {
        public Dictionary<string, ImageMetadata> Metadata { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Calls { get; } = [];
        public Action? OnRead { get; set; }

        public ImageMetadata Read(ImageMetadataReadRequest request) {
            Assert.NotNull(request.SourcePath);
            Calls.Add(request.SourcePath);
            OnRead?.Invoke();
            return Metadata[request.SourcePath];
        }
    }
}
