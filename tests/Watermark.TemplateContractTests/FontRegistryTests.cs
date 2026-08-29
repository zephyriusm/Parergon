using Watermark.App.Models.Fonts;
using Watermark.App.Services.Fonts;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class FontRegistryTests {
    [Fact]
    public void Registry_uses_fonts_json_as_the_only_identity_source() {
        using var directory = new TemporaryFontDirectory();
        var regularPath = directory.Add("PingFangSC-Regular.ttf");
        directory.Add("unregistered-font.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", """
            [
              { "id": "font.pingfang-sc.regular", "family": "PingFang SC", "displayName": "PingFang SC Regular", "style": "Regular", "weight": 400, "file": "PingFangSC-Regular.ttf" }
            ]
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resource = Assert.Single(registry.Resources);
        Assert.Equal("font.pingfang-sc.regular", resource.Id);
        Assert.Equal("PingFang SC", resource.Family);
        Assert.Equal("Regular", resource.Style);
        Assert.Equal(400, resource.Weight);
        Assert.Equal(Path.GetFullPath(regularPath), resource.AbsolutePath);
        Assert.True(resource.IsAvailable);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Resolve_returns_the_exact_registered_font_id_and_final_path() {
        using var directory = new TemporaryFontDirectory();
        var mediumPath = directory.Add("PingFangSC-Medium.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", """
            [
              { "id": "font.pingfang-sc.regular", "family": "PingFang SC", "displayName": "PingFang SC Regular", "style": "Regular", "weight": 400, "file": "missing.ttf" },
              { "id": "font.pingfang-sc.medium", "family": "PingFang SC", "displayName": "PingFang SC Medium", "style": "Medium", "weight": 500, "file": "PingFangSC-Medium.ttf" }
            ]
            """);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resolution = registry.Resolve("font.pingfang-sc.medium");

        Assert.Equal("font.pingfang-sc.medium", resolution.Resource.Id);
        Assert.Equal(Path.GetFullPath(mediumPath), resolution.Resource.AbsolutePath);
        Assert.Empty(resolution.Warnings);
    }

    [Fact]
    public void Resolve_unknown_font_uses_configured_manifest_default_with_warning() {
        using var directory = new TemporaryFontDirectory();
        var regularPath = directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", """
            [
              { "id": "font.pingfang-sc.regular", "family": "PingFang SC", "displayName": "PingFang SC Regular", "style": "Regular", "weight": 400, "file": "PingFangSC-Regular.ttf" }
            ]
            """);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resolution = registry.Resolve("font.missing");

        Assert.Equal(Path.GetFullPath(regularPath), resolution.Resource.AbsolutePath);
        var warning = Assert.Single(resolution.Warnings);
        Assert.Equal(FontRegistryWarningCode.RequestedFontUnavailable, warning.Code);
    }

    [Fact]
    public void Resolve_required_never_uses_the_registry_fallback_chain() {
        using var directory = new TemporaryFontDirectory();
        directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", """
            [
              { "id": "font.pingfang-sc.regular", "family": "PingFang SC", "displayName": "PingFang SC Regular", "style": "Regular", "weight": 400, "file": "PingFangSC-Regular.ttf" }
            ]
            """);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var exception = Assert.Throws<FontResolutionException>(() => registry.ResolveRequired("font.missing"));

        Assert.Equal(FontResolutionErrorCode.RequiredFontUnavailable, exception.Code);
        Assert.Contains("cannot use a fallback", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_unavailable_default_uses_first_available_manifest_entry_in_order() {
        using var directory = new TemporaryFontDirectory();
        var fallbackPath = directory.Add("SourceHanSansSC-Regular.otf");
        directory.WriteManifest("font.pingfang-sc.regular", """
            [
              { "id": "font.pingfang-sc.regular", "family": "PingFang SC", "displayName": "PingFang SC Regular", "style": "Regular", "weight": 400, "file": "missing.ttf" },
              { "id": "font.source-han-sans-sc.regular", "family": "Source Han Sans SC", "displayName": "Source Han Sans SC Regular", "style": "Regular", "weight": 400, "file": "SourceHanSansSC-Regular.otf" }
            ]
            """);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resolution = registry.Resolve("font.missing");

        Assert.Equal("font.source-han-sans-sc.regular", resolution.Resource.Id);
        Assert.Equal(Path.GetFullPath(fallbackPath), resolution.Resource.AbsolutePath);
        Assert.Collection(
            resolution.Warnings,
            warning => Assert.Equal(FontRegistryWarningCode.RequestedFontUnavailable, warning.Code),
            warning => Assert.Equal(FontRegistryWarningCode.DefaultFontUnavailable, warning.Code));
    }

    [Fact]
    public void Resolve_throws_only_when_no_registered_font_file_is_usable() {
        using var directory = new TemporaryFontDirectory();
        directory.WriteManifest("font.pingfang-sc.regular", """
            [
              { "id": "font.pingfang-sc.regular", "family": "PingFang SC", "displayName": "PingFang SC Regular", "style": "Regular", "weight": 400, "file": "missing.ttf" }
            ]
            """);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var exception = Assert.Throws<FontResolutionException>(() => registry.Resolve("font.pingfang-sc.regular"));

        Assert.Equal(FontResolutionErrorCode.NoUsableFonts, exception.Code);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.FontFileUnavailable);
    }

    [Fact]
    public void Registry_reports_duplicate_id_and_keeps_the_first_manifest_entry() {
        using var directory = new TemporaryFontDirectory();
        var firstPath = directory.Add("First.ttf");
        directory.Add("Second.ttf");
        directory.WriteManifest("font.one", """
            [
              { "id": "font.one", "family": "One", "displayName": "One", "style": "Regular", "weight": 400, "file": "First.ttf" },
              { "id": "font.one", "family": "Two", "displayName": "Two", "style": "Regular", "weight": 400, "file": "Second.ttf" }
            ]
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));
        var resolution = registry.Resolve("font.one");

        Assert.Single(registry.Resources);
        Assert.Equal(Path.GetFullPath(firstPath), resolution.Resource.AbsolutePath);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.DuplicateFontId);
    }

    [Fact]
    public void Registry_does_not_scan_when_manifest_is_missing_or_invalid() {
        using var directory = new TemporaryFontDirectory();
        directory.Add("PingFangSC-Regular.ttf");

        var missingManifestRegistry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Empty(missingManifestRegistry.Resources);
        Assert.Contains(
            missingManifestRegistry.Warnings,
            warning => warning.Code == FontRegistryWarningCode.ManifestUnavailable);

        directory.WriteRawManifest("{ invalid json");
        var invalidManifestRegistry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Empty(invalidManifestRegistry.Resources);
        Assert.Contains(
            invalidManifestRegistry.Warnings,
            warning => warning.Code == FontRegistryWarningCode.ManifestInvalid);
    }

    private sealed class TemporaryFontDirectory : IDisposable {
        public TemporaryFontDirectory() {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "WatermarkTools-Phase866-v4-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string Add(string fileName) {
            var path = System.IO.Path.Combine(Path, fileName);
            File.WriteAllText(path, "font-registry-test-resource");
            return path;
        }

        public void WriteManifest(string defaultFontId, string entriesJson) {
            WriteRawManifest(
                "{\n"
                + "  \"version\": 1,\n"
                + "  \"defaultFontId\": \"" + defaultFontId + "\",\n"
                + "  \"fonts\": " + entriesJson + "\n"
                + "}");
        }

        public void WriteRawManifest(string json) {
            File.WriteAllText(System.IO.Path.Combine(Path, "fonts.json"), json);
        }

        public void Dispose() {
            if (Directory.Exists(Path)) {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
