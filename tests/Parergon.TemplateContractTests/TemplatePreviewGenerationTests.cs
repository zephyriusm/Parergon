using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Services;
using Parergon.App.Services.Images;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplatePreviewGenerationTests
{
    [Fact]
    public void Command_parses_explicit_master_template_and_output_paths()
    {
        var command = TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", "--source", "photo.png", "--templates", "templates", "--output", "previews",
        ]);
        Assert.Equal(new TemplatePreviewGenerationCommand("photo.png", "templates", "previews"), command);
        Assert.False(TemplatePreviewGenerationCommandOptions.IsCommand(["render"]));
    }

    [Fact]
    public void Command_accepts_an_optional_source_manifest()
    {
        var command = TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", "--source", "photo.png", "--templates", "templates", "--output", "previews",
            "--source-manifest", "source-previews.json",
        ]);

        Assert.Equal(new TemplatePreviewGenerationCommand("photo.png", "templates", "previews", "source-previews.json"),
            command);
    }

    [Fact]
    public void Command_accepts_force_as_an_optional_flag()
    {
        var command = TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", "--source-map", "sources.json", "--templates", "templates",
            "--force", "--output", "previews",
        ]);

        Assert.Equal(new TemplatePreviewGenerationCommand(null, "templates", "previews",
            SourceMapPath: "sources.json", Force: true), command);
    }

    [Theory]
    [InlineData("--source", "photo.png")]
    [InlineData("--unknown", "x")]
    [InlineData("--source", "photo.png", "--source", "second.png")]
    [InlineData("--source", "--templates")]
    [InlineData("--source", "photo.png", "--templates", "templates", "--output", "previews", "--source-manifest")]
    [InlineData("--source", "photo.png", "--templates", "templates", "--output", "previews", "--source-manifest",
        "a.json", "--source-manifest", "b.json")]
    [InlineData("--source", "photo.png", "--templates", "templates", "--output", "previews", "--force", "true")]
    [InlineData("--source", "photo.png", "--templates", "templates", "--output", "previews", "--force", "--force")]
    public void Command_rejects_incomplete_or_ambiguous_options(params string[] options)
    {
        Assert.Throws<ArgumentException>(() => TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", .. options,
        ]));
    }

    [Fact]
    public void Generation_rejects_a_master_path_that_would_be_overwritten_before_any_file_write()
    {
        var metadata = new StubMetadataSource(failIfCalled: true);
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ImageService(metadata)).BuildServiceProvider();
        var output = Path.Combine(Path.GetTempPath(), "watermark-preview-tests", Guid.NewGuid().ToString("N"));
        var nested = Directory.CreateDirectory(Path.Combine(output, "v8")).FullName;
        var source = Path.Combine(nested, "classic_camera.png");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", "sample.png"), source);
        var original     = File.ReadAllBytes(source);
        var originalTime = File.GetLastWriteTimeUtc(source);
        var command =
            new TemplatePreviewGenerationCommand(source, Path.Combine(AppContext.BaseDirectory, "templates"), output);

        var exception = Assert.Throws<ArgumentException>(() =>
            services.GetRequiredService<TemplatePreviewGenerationService>().Generate(command));

        Assert.Contains("must not overwrite", exception.Message);
        Assert.Contains("classic_camera.png", exception.Message);
        Assert.Equal(0, metadata.Calls);
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.Equal(originalTime, File.GetLastWriteTimeUtc(source));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        Assert.False(File.Exists(Path.Combine(output, "library-previews.json")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_or_locked_source_reports_the_input_path_without_creating_outputs(bool lockedSource)
    {
        var fixture  = new SourceFixture();
        var metadata = new StubMetadataSource(failIfCalled: true);
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ImageService(metadata)).BuildServiceProvider();
        var sourcePath = lockedSource ? fixture.SourcePath : Path.Combine(fixture.DirectoryPath, "missing.png");
        using var guard = lockedSource
            ? new FileStream(sourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            : null;
        var command = new TemplatePreviewGenerationCommand(sourcePath,
            Path.Combine(AppContext.BaseDirectory, "templates"), fixture.OutputDirectory);

        var exception = Assert.Throws<ImageLoadException>(() =>
            services.GetRequiredService<TemplatePreviewGenerationService>().Generate(command));

        Assert.Equal(Path.GetFullPath(sourcePath), exception.SourcePath);
        Assert.Contains(Path.GetFullPath(sourcePath), exception.Message);
        Assert.IsAssignableFrom<IOException>(exception.InnerException);
        Assert.Equal(0, metadata.Calls);
        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Manifest_hash_mismatch_does_not_create_or_replace_generated_files(bool existingOutput)
    {
        var fixture = new SourceFixture();
        fixture.SourceRegistration["sha256"] = new string('0', 64);
        fixture.WriteManifest();
        var registryPath     = Path.Combine(fixture.OutputDirectory, "library-previews.json");
        var previewDirectory = Path.Combine(fixture.OutputDirectory, "v8");
        var previewPath      = Path.Combine(previewDirectory, "classic_camera.png");
        if (existingOutput)
        {
            Directory.CreateDirectory(previewDirectory);
            File.WriteAllText(registryPath, "existing registry");
            File.WriteAllBytes(previewPath, [1, 2, 3]);
        }

        var metadataSource = new StubMetadataSource(failIfCalled: true);
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton(new ImageService(metadataSource)).BuildServiceProvider();
        var command = new TemplatePreviewGenerationCommand(fixture.SourcePath,
            Path.Combine(AppContext.BaseDirectory, "templates"), fixture.OutputDirectory, fixture.ManifestPath);

        var exception = Assert.Throws<ArgumentException>(() =>
            services.GetRequiredService<TemplatePreviewGenerationService>().Generate(command));

        Assert.Contains("sha256 does not match", exception.Message);
        Assert.Equal(0, metadataSource.Calls);
        if (existingOutput)
        {
            Assert.Equal("existing registry", File.ReadAllText(registryPath));
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(previewPath));
            Assert.Equal(2,
                Directory.EnumerateFiles(fixture.OutputDirectory, "*", SearchOption.AllDirectories).Count());
        }
        else
        {
            Assert.False(Directory.Exists(fixture.OutputDirectory));
        }
    }

    [Fact]
    public void Valid_source_manifest_supplies_metadata_without_calling_exiftool()
    {
        var fixture  = new SourceFixture();
        var metadata = fixture.SourceRegistration["metadata"]!.AsObject();
        metadata["lensMake"]                 = "SONY";
        metadata["focalLength35Millimeters"] = 450;
        metadata["exposureCompensation"]     = -0.3;
        metadata["gpsLatitude"]              = 31.2;
        metadata["artist"]                   = "Preview artist";
        fixture.WriteManifest();
        var metadataSource = new StubMetadataSource(failIfCalled: true);

        var (source, hash) = TemplatePreviewSourceLoader.Open(
            fixture.SourcePath, fixture.ManifestPath, new ImageService(metadataSource));

        Assert.Equal(0, metadataSource.Calls);
        Assert.Equal(fixture.SourceRegistration["sha256"]!.GetValue<string>(), hash);
        Assert.Equal(1, source.PixelSize.Width);
        Assert.Equal(1, source.PixelSize.Height);
        Assert.Equal("SONY", source.Metadata.CameraMake);
        Assert.Equal("ILCE-7M4", source.Metadata.CameraModel);
        Assert.Equal("E 50-300mm F4.5-6.3 A069", source.Metadata.LensModel);
        Assert.Equal("SONY", source.Metadata.LensMake);
        Assert.Equal(300d, source.Metadata.FocalLengthMillimeters);
        Assert.Equal(450d, source.Metadata.FocalLength35Millimeters);
        Assert.Equal(-0.3d, source.Metadata.ExposureCompensation);
        Assert.Equal(31.2d, source.Metadata.GpsLatitude);
        Assert.Equal("Preview artist", source.Metadata.Artist);
        Assert.Equal(7.1d, source.Metadata.Aperture);
        Assert.Equal(0.004m, source.Metadata.ShutterSpeedSeconds);
        Assert.Equal(50, source.Metadata.Iso);
        Assert.Equal(new DateTime(2026, 3, 31, 15, 40, 17, 126), source.Metadata.DateTimeOriginal);
        Assert.Equal(1, source.Metadata.Orientation);
        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    [Fact]
    public void Source_manifest_validation_is_independent_of_absolute_path_and_file_time()
    {
        var fixture         = new SourceFixture();
        var secondDirectory = Path.Combine(fixture.DirectoryPath, "another location");
        Directory.CreateDirectory(secondDirectory);
        var secondSourcePath = Path.Combine(secondDirectory, Path.GetFileName(fixture.SourcePath));
        File.WriteAllBytes(secondSourcePath, File.ReadAllBytes(fixture.SourcePath));
        File.SetLastWriteTimeUtc(secondSourcePath, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var imageService = new ImageService(new StubMetadataSource(failIfCalled: true));

        var original  = TemplatePreviewSourceLoader.Open(fixture.SourcePath, fixture.ManifestPath, imageService);
        var relocated = TemplatePreviewSourceLoader.Open(secondSourcePath, fixture.ManifestPath, imageService);

        Assert.Equal(original.Sha256, relocated.Sha256);
        Assert.Equal(original.Source.PixelSize, relocated.Source.PixelSize);
        Assert.Equal(original.Source.Metadata.DateTimeOriginal, relocated.Source.Metadata.DateTimeOriginal);
        Assert.Equal(Path.GetFullPath(secondSourcePath), relocated.Source.SourcePath);
    }

    [Fact]
    public void Generation_without_a_source_manifest_keeps_the_existing_metadata_source()
    {
        var fixture        = new SourceFixture();
        var metadataSource = new StubMetadataSource();

        var (source, _) = TemplatePreviewSourceLoader.Open(fixture.SourcePath, null, new ImageService(metadataSource));

        Assert.Equal(1, metadataSource.Calls);
        Assert.Equal("metadata backend", source.Metadata.CameraModel);
    }

    [Theory]
    [InlineData("filename")]
    [InlineData("dimensions")]
    [InlineData("missing-metadata")]
    [InlineData("camera-make")]
    [InlineData("shutter-speed")]
    [InlineData("orientation")]
    [InlineData("iso-type")]
    [InlineData("date-time")]
    public void Invalid_source_registration_is_rejected_without_using_exiftool(string error)
    {
        var fixture  = new SourceFixture();
        var metadata = fixture.SourceRegistration["metadata"]!.AsObject();
        switch (error)
        {
            case "filename":
                fixture.SourceRegistration["file"] = "another.png";
                break;
            case "dimensions":
                fixture.SourceRegistration["width"] = 2;
                break;
            case "missing-metadata":
                fixture.SourceRegistration["metadata"] = null;
                break;
            case "camera-make":
                metadata["cameraMake"] = " ";
                break;
            case "shutter-speed":
                metadata["shutterSpeedSeconds"] = 0;
                break;
            case "orientation":
                metadata["orientation"] = 9;
                break;
            case "iso-type":
                metadata["iso"] = "50";
                break;
            case "date-time":
                metadata["dateTimeOriginal"] = "not a date";
                break;
        }

        fixture.WriteManifest();
        var metadataSource = new StubMetadataSource(failIfCalled: true);

        var exception = Assert.Throws<ArgumentException>(() => TemplatePreviewSourceLoader.Open(
            fixture.SourcePath, fixture.ManifestPath, new ImageService(metadataSource)));

        Assert.Contains("Source manifest", exception.Message);
        Assert.Equal(0, metadataSource.Calls);
        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    [Fact]
    public void Missing_source_manifest_reports_the_failed_manifest_path()
    {
        var fixture = new SourceFixture();
        var path    = Path.Combine(fixture.DirectoryPath, "missing.json");

        var exception = Assert.Throws<ArgumentException>(() => TemplatePreviewSourceLoader.Open(
            fixture.SourcePath, path, new ImageService(new StubMetadataSource(failIfCalled: true))));

        Assert.Contains(path, exception.Message);
        Assert.Contains("could not be read", exception.Message);
        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"version\":2,\"source\":{}}")]
    public void Malformed_source_manifest_is_an_explicit_error(string json)
    {
        var fixture = new SourceFixture();
        File.WriteAllText(fixture.ManifestPath, json);

        var exception = Assert.Throws<ArgumentException>(() => TemplatePreviewSourceLoader.Open(
            fixture.SourcePath, fixture.ManifestPath, new ImageService(new StubMetadataSource(failIfCalled: true))));

        Assert.Contains("Source manifest", exception.Message);
        Assert.False(Directory.Exists(fixture.OutputDirectory));
    }

    [Fact]
    public void Shipped_unified_configuration_uses_one_local_sample_without_an_original_photo_mapping()
    {
        var       path = Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", "library-previews.json");
        using var manifest = JsonDocument.Parse(File.ReadAllText(path));
        var       root = manifest.RootElement;
        Assert.Equal(4, root.GetProperty("version").GetInt32());
        Assert.Equal(new[] { "previews", "samples", "version" },
            root.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal).ToArray());
        var registration = Assert.Single(root.GetProperty("samples").EnumerateObject());
        var sample       = registration.Value;
        Assert.Equal("sample.png", sample.GetProperty("file").GetString());
        Assert.False(sample.TryGetProperty("sha256", out _));
        Assert.Equal(1966, sample.GetProperty("layoutWidth").GetInt32());
        Assert.Equal(1311, sample.GetProperty("layoutHeight").GetInt32());
        Assert.InRange(Math.Max(sample.GetProperty("width").GetInt32(),
            sample.GetProperty("height").GetInt32()), 1, 1536);
        var samplePath = Path.Combine(Path.GetDirectoryName(path)!, sample.GetProperty("file").GetString()!);
        Assert.True(File.Exists(samplePath));
        using (var bitmap = new Avalonia.Media.Imaging.Bitmap(samplePath))
        {
            Assert.Equal(sample.GetProperty("width").GetInt32(), bitmap.PixelSize.Width);
            Assert.Equal(sample.GetProperty("height").GetInt32(), bitmap.PixelSize.Height);
        }

        var metadata = sample.GetProperty("metadata");
        Assert.Equal("SONY", metadata.GetProperty("cameraMake").GetString());
        Assert.Equal("ILCE-7M4", metadata.GetProperty("cameraModel").GetString());
        Assert.Equal("24-70mm F2.8 DG DN | Art 019", metadata.GetProperty("lensModel").GetString());
        Assert.Equal(70, metadata.GetProperty("focalLengthMillimeters").GetDouble());
        Assert.Equal(14, metadata.GetProperty("aperture").GetDouble());
        Assert.Equal(0.004m, metadata.GetProperty("shutterSpeedSeconds").GetDecimal());
        Assert.Equal(100, metadata.GetProperty("iso").GetInt32());
        Assert.Equal(new DateTime(2025, 5, 4), metadata.GetProperty("dateTimeOriginal").GetDateTime().Date);
        Assert.Equal(1, metadata.GetProperty("orientation").GetInt32());
        Assert.False(metadata.TryGetProperty("rawTags", out _));
        Assert.False(metadata.TryGetProperty("warnings", out _));

        var entries = root.GetProperty("previews").EnumerateArray().ToArray();
        var ids     = entries.Select(entry => entry.GetProperty("id").GetString()).ToArray();
        var expected = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "templates"),
                "template.json", SearchOption.AllDirectories).Select(file =>
                JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("thumbnailId").GetString()).Order()
            .ToArray();
        Assert.Equal(expected, ids.Order().ToArray());
        foreach (var entry in entries)
        {
            Assert.Equal(new[] { "file", "id", "sampleId", "size" },
                entry.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray());
            var size = entry.GetProperty("size").EnumerateArray().Select(value => value.GetInt32()).ToArray();
            Assert.Equal(2, size.Length);
            Assert.Equal(TemplatePreviewGenerationService.PreviewLongEdge,
                Math.Max(size[0], size[1]));
            Assert.Equal(registration.Name, entry.GetProperty("sampleId").GetString());
            Assert.False(entry.TryGetProperty("sample", out _));
        }

        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "assets", "template-previews",
            "_DSC0243.jpg")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "assets", "template-previews",
            "_DSC6697.png")));
    }

    private sealed class SourceFixture
    {
        public SourceFixture()
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllBytes(SourcePath, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aGo0AAAAASUVORK5CYII="));
            SourceRegistration = new JsonObject
            {
                ["file"]   = Path.GetFileName(SourcePath),
                ["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(SourcePath))),
                ["width"]  = 1,
                ["height"] = 1,
                ["metadata"] = new JsonObject
                {
                    ["cameraMake"]             = "SONY",
                    ["cameraModel"]            = "ILCE-7M4",
                    ["lensModel"]              = "E 50-300mm F4.5-6.3 A069",
                    ["focalLengthMillimeters"] = 300,
                    ["aperture"]               = 7.1,
                    ["shutterSpeedSeconds"]    = 0.004m,
                    ["iso"]                    = 50,
                    ["dateTimeOriginal"]       = "2026-03-31T15:40:17.126",
                },
            };
            Manifest = new JsonObject { ["version"] = 1, ["source"] = SourceRegistration };
            WriteManifest();
        }

        public string DirectoryPath
        {
            get;
        } = Path.Combine(
            Path.GetTempPath(), "Parergon.PreviewSources", Guid.NewGuid().ToString("N"));

        public string SourcePath      => Path.Combine(DirectoryPath, "master.png");
        public string ManifestPath    => Path.Combine(DirectoryPath, "source-previews.json");
        public string OutputDirectory => Path.Combine(DirectoryPath, "output");

        public JsonObject SourceRegistration
        {
            get;
        }

        public JsonObject Manifest
        {
            get;
        }

        public void WriteManifest() => File.WriteAllText(ManifestPath, Manifest.ToJsonString());
    }

    private sealed class StubMetadataSource(bool failIfCalled = false) : IImageMetadataSource
    {
        public int Calls
        {
            get;
            private set;
        }

        public ImageMetadata Read(ImageMetadataReadRequest request)
        {
            Calls++;
            if (failIfCalled)
            {
                throw new InvalidOperationException(
                    "The default metadata backend must not be used for manifest generation.");
            }

            return new ImageMetadata { CameraModel = "metadata backend" };
        }
    }
}
