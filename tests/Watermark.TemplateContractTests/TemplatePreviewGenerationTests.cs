using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Watermark.App.Services;
using Watermark.App.Services.Templates;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class TemplatePreviewGenerationTests {
    [Fact]
    public void Command_parses_explicit_master_template_and_output_paths() {
        var command = TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", "--source", "photo.png", "--templates", "templates", "--output", "previews",
        ]);
        Assert.Equal(new TemplatePreviewGenerationCommand("photo.png", "templates", "previews"), command);
        Assert.False(TemplatePreviewGenerationCommandOptions.IsCommand(["render"]));
    }

    [Theory]
    [InlineData("--source", "photo.png")]
    [InlineData("--unknown", "x")]
    [InlineData("--source", "photo.png", "--source", "second.png")]
    [InlineData("--source", "--templates")]
    public void Command_rejects_incomplete_or_ambiguous_options(params string[] options) {
        Assert.Throws<ArgumentException>(() => TemplatePreviewGenerationCommandOptions.Parse([
            "generate-template-previews", .. options,
        ]));
    }

    [Fact]
    public void Generation_rejects_a_master_path_that_would_be_overwritten_before_any_file_write() {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var output = Path.Combine(Path.GetTempPath(), "watermark-preview-tests", Guid.NewGuid().ToString("N"));
        var command = new TemplatePreviewGenerationCommand(
            Path.Combine(output, "classic_camera.png"), Path.Combine(AppContext.BaseDirectory, "templates"), output);

        var exception = Assert.Throws<ArgumentException>(() =>
            services.GetRequiredService<TemplatePreviewGenerationService>().Generate(command));

        Assert.Contains("must not overwrite", exception.Message);
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void Shipped_manifest_records_master_provenance_and_each_template_once() {
        var path = Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", "previews.json");
        using var manifest = JsonDocument.Parse(File.ReadAllText(path));
        var root = manifest.RootElement;
        var source = root.GetProperty("source");
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal("_DSC6697.png", source.GetProperty("file").GetString());
        Assert.Equal(64, source.GetProperty("sha256").GetString()!.Length);
        Assert.Equal(3135, source.GetProperty("width").GetInt32());
        Assert.Equal(2351, source.GetProperty("height").GetInt32());
        var metadata = source.GetProperty("metadata");
        Assert.Equal("SONY", metadata.GetProperty("cameraMake").GetString());
        Assert.Equal(300, metadata.GetProperty("focalLengthMillimeters").GetDouble());
        Assert.Equal(7.1, metadata.GetProperty("aperture").GetDouble());
        Assert.Equal(0.004m, metadata.GetProperty("shutterSpeedSeconds").GetDecimal());
        Assert.Equal(50, metadata.GetProperty("iso").GetInt32());

        var entries = root.GetProperty("previews").EnumerateArray().ToArray();
        var ids = entries.Select(entry => entry.GetProperty("id").GetString()).ToArray();
        var loader = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator());
        var expected = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "templates"),
            "template.json", SearchOption.AllDirectories).Select(file => loader.Load(file).Id).Order().ToArray();
        Assert.Equal(expected, ids.Order().ToArray());
        foreach (var entry in entries) {
            Assert.Equal(TemplatePreviewGenerationService.PreviewLongEdge,
                Math.Max(entry.GetProperty("width").GetInt32(), entry.GetProperty("height").GetInt32()));
        }
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", "_DSC6697.png")));
    }
}
