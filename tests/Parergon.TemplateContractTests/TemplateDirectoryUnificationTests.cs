using System.Text.Json;
using System.Xml.Linq;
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
            Assert.Equal(1, entry.RootElement.GetProperty("contentRevision").GetInt64());
            var definition = serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json")));
            var capabilities = serializer.DeserializeCapabilities(File.ReadAllText(Path.Combine(directory, "capabilities.json")));
            Assert.Equal(8, definition.FormatVersion);
            Assert.Equal(2, capabilities.FormatVersion);
            Assert.False(string.IsNullOrEmpty(serializer.CreateSnapshot(definition, capabilities).ContentHash));
        }
    }

    [Fact]
    public void Legacy_definitions_are_isolated_as_test_fixtures_and_not_published_application_items() {
        Assert.False(Directory.Exists(Path.Combine(AppContext.BaseDirectory, "templates-v8")));
        Assert.Equal(21, Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "templates"), "*.json", SearchOption.AllDirectories).Length);
        var fixtureRoot = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates");
        Assert.Equal(BundledTemplates.Where(template => template.Directory != "travel_journal").Select(template => template.Directory),
            Directory.GetDirectories(fixtureRoot).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal));
        foreach (var directory in Directory.GetDirectories(fixtureRoot)) {
            Assert.False(File.Exists(Path.Combine(directory, "entry.json")));
            using var definition = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "template.json")));
            Assert.InRange(definition.RootElement.GetProperty("formatVersion").GetInt32(), 5, 7);
        }

        var application = XDocument.Load(Path.Combine(RepositoryRoot(), "app", "Parergon.App.csproj"));
        var copiedItems = application.Descendants().Where(item => item.Attribute("Include") is not null
            && (item.Attribute("CopyToOutputDirectory")?.Value is "Always" or "PreserveNewest"
                || item.Attribute("CopyToPublishDirectory")?.Value is "Always" or "PreserveNewest"))
            .Select(item => item.Attribute("Include")!.Value.Replace('\\', '/')).ToArray();
        Assert.Contains("../templates/**/*.json", copiedItems);
        Assert.DoesNotContain(copiedItems, path => path.Contains("templates-v8", StringComparison.Ordinal)
            || path.Contains("legacy_templates", StringComparison.Ordinal) || path.Contains("Fixtures/", StringComparison.Ordinal));
    }

    private static string RepositoryRoot() {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent) {
            if (File.Exists(Path.Combine(directory.FullName, "Parergon.slnx"))) return directory.FullName;
        }
        throw new InvalidOperationException("The template directory contract requires a repository checkout.");
    }
}
