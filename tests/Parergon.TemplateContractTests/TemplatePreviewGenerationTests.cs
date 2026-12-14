using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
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

public sealed class TemplatePreviewGenerationTests
{
    static TemplatePreviewGenerationTests() => AvaloniaTestRuntime.EnsureInitialized();

    [Fact]
    public void Command_parses_samples_templates_and_optional_force_flag()
    {
        var command = TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", "--samples", "assets/samples/samples.json", "--templates", "templates",
        ]);
        Assert.Equal(new TemplatePreviewGenerationCommand("assets/samples/samples.json", "templates"), command);
        Assert.False(TemplatePreviewGenerationCommandOptions.IsCommand(["render"]));

        var forced = TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", "--templates", "templates", "--force", "--samples", "samples.json",
        ]);
        Assert.Equal(new TemplatePreviewGenerationCommand("samples.json", "templates", Force: true), forced);
    }

    [Theory]
    [InlineData("--samples", "samples.json")]
    [InlineData("--templates", "templates")]
    [InlineData("--unknown", "x")]
    [InlineData("--samples", "a.json", "--samples", "b.json", "--templates", "templates")]
    [InlineData("--samples", "--templates")]
    [InlineData("--samples", "samples.json", "--templates", "templates", "--force", "true")]
    [InlineData("--samples", "samples.json", "--templates", "templates", "--force", "--force")]
    public void Command_rejects_incomplete_or_ambiguous_options(params string[] options)
    {
        Assert.Throws<ArgumentException>(() => TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", .. options,
        ]));
    }

    [Fact]
    public Task Generation_fills_missing_previews_reuses_valid_ones_and_forces_rebuild() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture    = new Fixture();
            var       sampleHash = SHA256.HashData(File.ReadAllBytes(fixture.DefaultSamplePath));
            var originalTemplates = Directory
                .GetFiles(fixture.TemplatesDirectory, "template.json", SearchOption.AllDirectories)
                .ToDictionary(path => path, File.ReadAllBytes);

            // Seed one valid preview and verify it is reused while the other six are generated.
            var firstPass = fixture.Service.Generate(fixture.Command());
            Assert.Equal(7, firstPass.Previews.Count);
            Assert.All(firstPass.Previews, preview =>
            {
                Assert.False(preview.Reused);
                Assert.Equal(768, Math.Max(preview.Width, preview.Height));
                using var bitmap = new Bitmap(preview.PreviewPath);
                Assert.Equal(new PixelSize(preview.Width, preview.Height), bitmap.PixelSize);
            });

            var minimalPreview = Path.Combine(fixture.TemplatesDirectory, "minimal", "preview.png");
            var sentinelTime   = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(minimalPreview, sentinelTime);
            var classicPreview = Path.Combine(fixture.TemplatesDirectory, "classic_camera", "preview.png");
            File.Delete(classicPreview);

            var secondPass = fixture.Service.Generate(fixture.Command());
            Assert.Equal(6, secondPass.Previews.Count(preview => preview.Reused));
            Assert.Equal(1, secondPass.Previews.Count(preview => !preview.Reused));
            Assert.True(secondPass.Previews.Single(p => p.TemplateId == "builtin.minimal").Reused);
            Assert.False(secondPass.Previews.Single(p => p.TemplateId == "builtin.classic-camera").Reused);
            Assert.Equal(sentinelTime, File.GetLastWriteTimeUtc(minimalPreview));
            Assert.True(File.Exists(classicPreview));

            var forcedPass = fixture.Service.Generate(fixture.Command(force: true));
            Assert.Equal(7, forcedPass.Previews.Count);
            Assert.All(forcedPass.Previews, preview => Assert.False(preview.Reused));
            Assert.Equal(sampleHash, SHA256.HashData(File.ReadAllBytes(fixture.DefaultSamplePath)));
            Assert.Equal(0, fixture.Metadata.Reads);
            foreach (var (path, bytes) in originalTemplates)
            {
                Assert.Equal(bytes, File.ReadAllBytes(path));
            }
        });

    [Fact]
    public Task Generation_uses_template_declared_previewSample_when_present() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture("minimal");
            fixture.AddSample("red", 0xffff0000);
            var templatePath = Path.Combine(fixture.TemplatesDirectory, "minimal", "template.json");
            var templateJson = JsonNode.Parse(File.ReadAllText(templatePath))!.AsObject();
            templateJson["previewSample"] = "red";
            File.WriteAllText(templatePath, templateJson.ToJsonString());

            var result = fixture.Service.Generate(fixture.Command(force: true));
            var entry  = Assert.Single(result.Previews);
            using var bitmap = new Bitmap(entry.PreviewPath);
            using var copy = new WriteableBitmap(bitmap.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888,
                AlphaFormat.Premul);
            using (var frame = copy.Lock())
            {
                bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), frame.Address, frame.RowBytes * frame.Size.Height,
                    frame.RowBytes);
                var bgra  = (uint)Marshal.ReadInt32(frame.Address,
                    (frame.Size.Height / 2) * frame.RowBytes + (frame.Size.Width / 2) * 4);
                var blue  = bgra & 0xff;
                var green = (bgra >> 8) & 0xff;
                var red   = (bgra >> 16) & 0xff;
                Assert.True(red > green + 100 && red > blue + 100,
                    $"Expected red sample center pixel, got R={red}, G={green}, B={blue}.");
            }
        });

    [Fact]
    public void Generation_rejects_unknown_previewSample_and_invalid_templates_before_writing()
    {
        using var fixture      = new Fixture("minimal");
        var       templatePath = Path.Combine(fixture.TemplatesDirectory, "minimal", "template.json");
        var       templateJson = JsonNode.Parse(File.ReadAllText(templatePath))!.AsObject();
        templateJson["previewSample"] = "missing-sample";
        File.WriteAllText(templatePath, templateJson.ToJsonString());

        Assert.Throws<ArgumentException>(() => fixture.Service.Generate(fixture.Command(force: true)));
        Assert.False(File.Exists(Path.Combine(fixture.TemplatesDirectory, "minimal", "preview.png")));

        File.WriteAllText(templatePath, "{\"formatVersion\":8}");
        Assert.ThrowsAny<JsonException>(() => fixture.Service.Generate(fixture.Command(force: true)));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string          _root;
        private readonly ServiceProvider _services;

        public Fixture(string? onlyTemplate = null)
        {
            _root              = Directory.CreateTempSubdirectory("Parergon.Previews-").FullName;
            TemplatesDirectory = Path.Combine(_root, "templates");
            SamplesDirectory   = Path.Combine(_root, "samples");
            Directory.CreateDirectory(TemplatesDirectory);
            Directory.CreateDirectory(SamplesDirectory);

            var shippedSamples = Path.Combine(AppContext.BaseDirectory, "assets", "samples");
            SamplesPath       = Path.Combine(SamplesDirectory, "samples.json");
            DefaultSamplePath = Path.Combine(SamplesDirectory, "default.png");
            File.Copy(Path.Combine(shippedSamples, "samples.json"), SamplesPath);
            File.Copy(Path.Combine(shippedSamples, "default.png"), DefaultSamplePath);

            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "templates"), "template.json",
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
            _services = new ServiceCollection().AddWatermarkCoreServices().AddSingleton<IImageMetadataSource>(Metadata)
                .BuildServiceProvider();
            Service = _services.GetRequiredService<TemplatePreviewGenerationService>();
        }

        public string TemplatesDirectory
        {
            get;
        }

        public string SamplesDirectory
        {
            get;
        }

        public string SamplesPath
        {
            get;
        }

        public string DefaultSamplePath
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
            new(SamplesPath, TemplatesDirectory, force);

        public void AddSample(string id, uint argb)
        {
            var fileName = id + ".png";
            var path     = Path.Combine(SamplesDirectory, fileName);
            using (var bitmap = new WriteableBitmap(new PixelSize(300, 200), new Vector(96, 96), PixelFormat.Bgra8888,
                       AlphaFormat.Premul))
            {
                using var frame = bitmap.Lock();
                var row = Enumerable.Repeat(unchecked((int)argb), 300).ToArray();
                for (var y = 0; y < 200; y++)
                {
                    Marshal.Copy(row, 0, frame.Address + y * frame.RowBytes, 300);
                }

                bitmap.Save(path, PngBitmapEncoderOptions.Default);
            }

            var manifest = JsonNode.Parse(File.ReadAllText(SamplesPath))!.AsObject();
            manifest["samples"]![id] = new JsonObject
            {
                ["file"]         = fileName,
                ["width"]        = 300,
                ["height"]       = 200,
                ["layoutWidth"]  = 300,
                ["layoutHeight"] = 200,
                ["metadata"]     = new JsonObject { ["orientation"] = 1 },
            };
            File.WriteAllText(SamplesPath, manifest.ToJsonString());
        }

        public void Dispose()
        {
            _services.Dispose();
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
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
