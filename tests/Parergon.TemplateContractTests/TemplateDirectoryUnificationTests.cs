using System.Text.Json;
using System.Xml.Linq;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateDirectoryUnificationTests {
    private static readonly (string Directory, string TemplateId, string ThumbnailId)[] BundledTemplates = [
        ("bury_frame", "builtin.bury-frame-v8", "v8.bury-frame"),
        ("card_frame", "builtin.card-frame-v8", "v8.card-frame"),
        ("classic_camera", "builtin.classic-camera-v8", "v8.classic-camera"),
        ("impression_frame", "builtin.impression-frame-v8", "v8.impression-frame"),
        ("minimal", "builtin.minimal-v8", "v8.minimal"),
        ("overlay_frame", "builtin.overlay-frame-v8", "v8.overlay-frame"),
        ("travel_journal", "builtin.travel-journal-v8", "v8.travel-journal"),
    ];

    [Fact]
    public void The_only_production_directory_contains_complete_v8_templates_with_stable_identities() {
        var root = RepositoryRoot();
        var templates = Path.Combine(root, "templates");
        Assert.False(Directory.Exists(Path.Combine(root, "templates-v8")));
        Assert.Equal(BundledTemplates.Select(template => template.Directory),
            Directory.GetDirectories(templates).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal));
        var serializer = new TemplateDocumentSerializer();
        foreach (var template in BundledTemplates) {
            var directory = Path.Combine(templates, template.Directory);
            Assert.Equal(new[] { "capabilities.json", "entry.json", "template.json" },
                Directory.GetFiles(directory, "*.json").Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal));
            using var entry = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "entry.json")));
            Assert.Equal(template.TemplateId, entry.RootElement.GetProperty("templateId").GetString());
            Assert.Equal(template.ThumbnailId, entry.RootElement.GetProperty("thumbnailId").GetString());
            Assert.Equal(template.Directory switch { "minimal" => 1, "classic_camera" => 6, "overlay_frame" => 4, _ => 3 }, entry.RootElement.GetProperty("contentRevision").GetInt64());
            var definition = serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json")));
            var capabilities = serializer.DeserializeCapabilities(File.ReadAllText(Path.Combine(directory, "capabilities.json")));
            Assert.Equal(8, definition.FormatVersion);
            Assert.Equal(2, capabilities.FormatVersion);
            var fontSizes = capabilities.Rules.Where(rule => rule.Property == "text.fontSize").ToArray();
            if (template.Directory == "minimal") Assert.Empty(fontSizes);
            else Assert.NotEmpty(fontSizes);
            Assert.All(fontSizes, rule => {
                Assert.Null(rule.Ranges?.Du);
                var points = Assert.IsType<NumericRange>(rule.Ranges?.Pt);
                Assert.Equal(5d, points.Min);
                Assert.Equal(48d, points.Max);
                Assert.Contains(FontSizeUnit.Du, rule.AllowedUnits);
                Assert.Contains(FontSizeUnit.Pt, rule.AllowedUnits);
            });
            Assert.False(string.IsNullOrEmpty(serializer.CreateSnapshot(definition, capabilities).ContentHash));
        }
    }

    [Fact]
    public void Retired_template_data_is_absent_from_sources_and_copy_items() {
        Assert.False(Directory.Exists(Path.Combine(AppContext.BaseDirectory, "templates-v8")));
        Assert.Equal(21, Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "templates"), "*.json", SearchOption.AllDirectories).Length);
        var root = RepositoryRoot();
        var retired = Path.Combine(root, "tests", "Parergon.TemplateContractTests", "Fixtures", "legacy_templates");
        if (Directory.Exists(retired)) Assert.Empty(Directory.GetFiles(retired, "*", SearchOption.AllDirectories));
        var application = XDocument.Load(Path.Combine(root, "app", "Parergon.App.csproj"));
        var copiedItems = application.Descendants().Where(item => item.Attribute("Include") is not null
            && (item.Attribute("CopyToOutputDirectory")?.Value is "Always" or "PreserveNewest"
                || item.Attribute("CopyToPublishDirectory")?.Value is "Always" or "PreserveNewest"))
            .Select(item => item.Attribute("Include")!.Value.Replace('\\', '/')).ToArray();
        Assert.Contains("../templates/**/*.json", copiedItems);
        Assert.DoesNotContain(copiedItems, path => path.Contains("templates-v8", StringComparison.Ordinal)
            || path.Contains("legacy_templates", StringComparison.Ordinal) || path.Contains("Fixtures/", StringComparison.Ordinal));
        var tests = XDocument.Load(Path.Combine(root, "tests", "Parergon.TemplateContractTests", "Parergon.TemplateContractTests.csproj"));
        var fixtureCopy = Assert.Single(tests.Descendants("None"), item => item.Attribute("Include")?.Value == "Fixtures\\**\\*");
        Assert.Equal("Fixtures\\legacy_templates\\**\\*", fixtureCopy.Attribute("Exclude")?.Value);
    }

    [Fact]
    public void The_single_historical_document_is_a_rejected_input_not_an_executable_template() {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "classic_camera_v6.json");
        var json = File.ReadAllText(path);
        using var historical = JsonDocument.Parse(json);
        Assert.Equal(6, historical.RootElement.GetProperty("formatVersion").GetInt32());
        Assert.Equal("classic-camera", historical.RootElement.GetProperty("id").GetString());
        Assert.Throws<JsonException>(() => new TemplateDocumentSerializer().DeserializeDefinition(json));
    }

    private static string RepositoryRoot() {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent) {
            if (File.Exists(Path.Combine(directory.FullName, "Parergon.slnx"))) return directory.FullName;
        }
        throw new InvalidOperationException("The template directory contract requires a repository checkout.");
    }
}
