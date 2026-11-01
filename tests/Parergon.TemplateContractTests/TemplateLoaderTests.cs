using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateLoaderTests {
    private readonly TemplateLoader _loader = new(
        new TemplateJsonSerializer(),
        new WatermarkTemplateValidator());

    [Fact]
    public void Load_classic_camera_template_returns_a_valid_v5_domain_model() {
        var template = _loader.Load(GetTemplatePath("classic_camera"));

        Assert.Equal("classic-camera", template.Id);
        Assert.Equal("Classic Camera", template.Name);
        Assert.Equal(VisualReference.LongEdge, template.Canvas.VisualReference);
        Assert.Single(template.InfoBars);
    }

    [Fact]
    public void Load_v4_template_reports_a_clear_schema_version_mismatch() {
        var temporaryPath = Path.Combine(Path.GetTempPath(), $"watermark-v4-{Guid.NewGuid():N}.json");
        try {
            var root = JsonNode.Parse(File.ReadAllText(GetTemplatePath("minimal")))!.AsObject();
            root["formatVersion"] = 4;
            File.WriteAllText(temporaryPath, root.ToJsonString());

            var exception = Assert.Throws<TemplateLoadException>(() => _loader.Load(temporaryPath));

            Assert.Equal(Path.GetFullPath(temporaryPath), exception.TemplatePath);
            Assert.Contains("schema/version mismatch", exception.Message, StringComparison.Ordinal);
            Assert.Contains("Only version 5, 6 or 7", exception.Message, StringComparison.Ordinal);
        }
        finally {
            if (File.Exists(temporaryPath)) {
                File.Delete(temporaryPath);
            }
        }
    }

    [Fact]
    public void Load_missing_template_reports_the_resolved_path() {
        var templatePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "missing", "template.json");

        var exception = Assert.Throws<TemplateLoadException>(() => _loader.Load(templatePath));

        Assert.Equal(Path.GetFullPath(templatePath), exception.TemplatePath);
        Assert.Contains("Unable to read template file", exception.Message);
    }

    private static string GetTemplatePath(string templateDirectory) {
        return Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", templateDirectory, "template.json");
    }
}
