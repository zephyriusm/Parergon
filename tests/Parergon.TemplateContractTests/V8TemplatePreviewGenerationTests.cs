using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Services;
using Parergon.App.Services.Images;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class V8TemplatePreviewGenerationTests
{
    [Fact]
    public Task Force_renders_all_seven_v8_designs_and_preserves_registered_thumbnail_and_sample_identities() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture    = new Fixture();
            var       sourceHash = SHA256.HashData(File.ReadAllBytes(fixture.SamplePath));
            var originalTemplates = Directory
                .GetFiles(fixture.TemplatesDirectory, "*.json", SearchOption.AllDirectories)
                .ToDictionary(path => path, File.ReadAllBytes);
            var reused = fixture.Service.Generate(fixture.Command());
            Assert.Equal("library-previews.json", Path.GetFileName(reused.ManifestPath));
            Assert.Equal(7, reused.Previews.Count);
            Assert.All(reused.Previews, preview => Assert.Equal(1, preview.Width));

            var forced = fixture.Service.Generate(fixture.Command(force: true));
            Assert.Equal(reused.Previews.Select(preview => preview.Id), forced.Previews.Select(preview => preview.Id));
            Assert.All(forced.Previews, preview =>
            {
                Assert.StartsWith("v8.", preview.Id);
                Assert.StartsWith("v8/", preview.File);
                Assert.Equal(768, Math.Max(preview.Width, preview.Height));
                Assert.Equal("sample-1", preview.SampleId);
                using var bitmap = new Bitmap(Path.Combine(fixture.OutputDirectory, preview.File));
                Assert.Equal(new PixelSize(preview.Width, preview.Height), bitmap.PixelSize);
            });
            var manifest = JsonNode.Parse(File.ReadAllText(forced.ManifestPath))!.AsObject();
            Assert.Equal(4, manifest["version"]!.GetValue<int>());
            Assert.Single(manifest["samples"]!.AsObject());
            Assert.Equal(7, manifest["previews"]!.AsArray().Count);
            Assert.Equal(sourceHash, SHA256.HashData(File.ReadAllBytes(fixture.SamplePath)));
            Assert.Equal(sourceHash,
                SHA256.HashData(File.ReadAllBytes(Path.Combine(fixture.OutputDirectory, "sample.png"))));
            Assert.Equal(0, fixture.Metadata.Reads);
            foreach (var (path, bytes) in originalTemplates)
            {
                Assert.Equal(bytes, File.ReadAllBytes(path));
            }
        });

    [Theory]
    [InlineData("../outside.png")]
    [InlineData("v8/../../outside.png")]
    [InlineData("v8/../sample.png")]
    [InlineData("C:/outside.png")]
    [InlineData("v8/asset:stream.png")]
    public void Escaping_library_preview_names_are_rejected_before_any_destination_file_is_written(string file)
    {
        using var fixture = new Fixture();
        fixture.Catalog["previews"]![0]!["file"] = file;
        fixture.WriteCatalog();
        Assert.Throws<ArgumentException>(() => fixture.Service.Generate(fixture.Command(force: true)));
        Assert.False(Directory.Exists(fixture.OutputDirectory));
        Assert.Equal(0, fixture.Metadata.Reads);
    }

    [Fact]
    public void A_preview_cannot_replace_its_registered_sample_even_when_the_catalog_itself_is_updated_in_place()
    {
        using var fixture = new Fixture();
        var       source  = File.ReadAllBytes(fixture.SamplePath);
        fixture.Catalog["previews"]![0]!["file"] = "sample.png";
        fixture.WriteCatalog();
        var catalog = File.ReadAllText(fixture.CatalogPath);
        Assert.Throws<ArgumentException>(() => fixture.Service.Generate(fixture.Command(force: true) with
        {
            OutputDirectory = Path.GetDirectoryName(fixture.CatalogPath)!,
        }));
        Assert.Equal(source, File.ReadAllBytes(fixture.SamplePath));
        Assert.Equal(catalog, File.ReadAllText(fixture.CatalogPath));
    }

    [Fact]
    public void Mixed_legacy_and_v8_batches_are_rejected_without_replacing_an_existing_registry()
    {
        using var fixture = new Fixture();
        var       legacy  = Path.Combine(fixture.TemplatesDirectory, "legacy");
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "template.json"), "{\"formatVersion\":7}");
        Directory.CreateDirectory(fixture.OutputDirectory);
        var registry = Path.Combine(fixture.OutputDirectory, "library-previews.json");
        File.WriteAllText(registry, "previous registry");
        var exception =
            Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
                fixture.Service.Generate(fixture.Command(force: true)));
        Assert.Contains("only understands 9", exception.Message);
        Assert.Equal("previous registry", File.ReadAllText(registry));
        Assert.Single(Directory.GetFiles(fixture.OutputDirectory));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public Task Retired_output_catalogs_are_rebuilt_instead_of_reusing_their_real_cached_images(int version) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture      = new Fixture("minimal");
            var       legacySample = fixture.Catalog["samples"]!["sample-1"]!.DeepClone();
            legacySample["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fixture.SamplePath)));
            var preview = new JsonObject
            {
                ["id"]           = "v8.minimal",
                ["file"]         = "v8/minimal.png",
                ["thumbnailKey"] = new string('a', 64),
                ["width"]        = 1,
                ["height"]       = 1,
            };
            var old = new JsonObject { ["version"] = version, ["previews"] = new JsonArray(preview) };
            if (version == 1)
            {
                preview["sample"] = legacySample;
            }
            else
            {
                preview["sampleId"] = "sample-1";
                old["samples"]      = new JsonObject { ["sample-1"] = legacySample };
            }

            Directory.CreateDirectory(Path.Combine(fixture.OutputDirectory, "v8"));
            File.Copy(Path.Combine(Path.GetDirectoryName(fixture.CatalogPath)!, "v8", "minimal.png"),
                Path.Combine(fixture.OutputDirectory, "v8", "minimal.png"));
            File.Copy(fixture.SamplePath, Path.Combine(fixture.OutputDirectory, "sample.png"));
            File.WriteAllText(Path.Combine(fixture.OutputDirectory, "library-previews.json"), old.ToJsonString());
            // A valid v4 source configuration supplies the photo, without a reusable card.
            fixture.Catalog["previews"] = new JsonArray();
            fixture.WriteCatalog();
            var original = File.ReadAllBytes(fixture.SamplePath);

            var generated = fixture.Service.Generate(fixture.Command());

            var rebuilt = Assert.Single(generated.Previews);
            Assert.Equal("v8.minimal", rebuilt.Id);
            Assert.Equal("v8/minimal.png", rebuilt.File);
            Assert.Equal(768, Math.Max(rebuilt.Width, rebuilt.Height));
            using var bitmap = new Bitmap(Path.Combine(fixture.OutputDirectory, rebuilt.File));
            Assert.Equal(new PixelSize(rebuilt.Width, rebuilt.Height), bitmap.PixelSize);
            var current = JsonNode.Parse(File.ReadAllText(generated.ManifestPath))!;
            Assert.Equal(4, current["version"]!.GetValue<int>());
            var row = Assert.Single(current["previews"]!.AsArray())!;
            Assert.NotNull(row["size"]);
            Assert.Null(row["width"]);
            Assert.Null(row["thumbnailKey"]);
            Assert.Null(row["sample"]);
            Assert.Equal(original, File.ReadAllBytes(fixture.SamplePath));
            Assert.Equal(0, fixture.Metadata.Reads);
        });

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider _services;

        public Fixture(string? onlyTemplate = null)
        {
            Root               = Directory.CreateTempSubdirectory("Parergon.V8Previews-").FullName;
            TemplatesDirectory = Path.Combine(Root, "templates");
            OutputDirectory    = Path.Combine(Root, "output");
            var sourceDirectory = Path.Combine(Root, "source");
            Directory.CreateDirectory(sourceDirectory);
            var catalogDirectory = Path.Combine(AppContext.BaseDirectory, "assets", "template-previews");
            Catalog = JsonNode.Parse(File.ReadAllText(Path.Combine(catalogDirectory, "library-previews.json")))!
                .AsObject();
            SamplePath = Path.Combine(sourceDirectory, "sample.png");
            File.Copy(Path.Combine(catalogDirectory, "sample.png"), SamplePath);
            CatalogPath = Path.Combine(sourceDirectory, "library-previews.json");
            foreach (var preview in Catalog["previews"]!.AsArray())
            {
                preview!["size"] = new JsonArray(1, 1);
                var path = Path.Combine(sourceDirectory, preview["file"]!.GetValue<string>());
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var pixel = new WriteableBitmap(new PixelSize(1, 1), new Vector(96, 96), PixelFormat.Bgra8888,
                    AlphaFormat.Premul);
                pixel.Save(path, PngBitmapEncoderOptions.Default);
            }

            WriteCatalog();
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "templates"), "*.json",
                         SearchOption.AllDirectories))
            {
                if (onlyTemplate is not null && Path.GetFileName(Path.GetDirectoryName(file)) != onlyTemplate)
                {
                    continue;
                }

                var destination = Path.Combine(TemplatesDirectory,
                    Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "templates"), file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }

            Metadata = new UnusedMetadataSource();
            _services = new ServiceCollection().AddWatermarkApplication().AddSingleton<IImageMetadataSource>(Metadata)
                .BuildServiceProvider();
            Service = _services.GetRequiredService<TemplatePreviewGenerationService>();
        }

        public string Root
        {
            get;
        }

        public string TemplatesDirectory
        {
            get;
        }

        public string OutputDirectory
        {
            get;
        }

        public string SamplePath
        {
            get;
        }

        public string CatalogPath
        {
            get;
        }

        public JsonObject Catalog
        {
            get;
        }

        public UnusedMetadataSource Metadata
        {
            get;
        }

        public TemplatePreviewGenerationService Service
        {
            get;
        }

        public TemplatePreviewGenerationCommand Command(bool force = false) =>
            new(null, TemplatesDirectory, OutputDirectory, SourceMapPath: CatalogPath, Force: force);

        public void WriteCatalog() => File.WriteAllText(CatalogPath, Catalog.ToJsonString());
        public void Dispose() => _services.Dispose();
    }

    private sealed class UnusedMetadataSource : IImageMetadataSource
    {
        public int Reads
        {
            get;
            private set;
        }

        public ImageMetadata Read(ImageMetadataReadRequest request)
        {
            Reads++;
            throw new InvalidOperationException(
                "Registered preview samples must not invoke the external metadata backend.");
        }
    }
}
