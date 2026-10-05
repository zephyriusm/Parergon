using System.Text.Json;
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
        directory.WriteManifest("font.pingfang-sc.regular", PingFangRegularFamily);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resource = Assert.Single(registry.Resources);
        Assert.Equal("font.pingfang-sc.regular", resource.Id);
        Assert.Equal("PingFang SC", resource.Family);
        Assert.Equal("PingFang SC Regular", resource.DisplayName);
        Assert.Equal("Regular", resource.Style);
        Assert.Equal(400, resource.Weight);
        Assert.Equal(Path.GetFullPath(regularPath), resource.AbsolutePath);
        Assert.True(resource.IsAvailable);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Registry_accepts_block_and_line_comments_without_registering_example_variants() {
        using var directory = new TemporaryFontDirectory();
        directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", """
            {
              /* variants guide:
               * "black": {"weight": 900, "file": "Example-Black.otf"}
               */
              "pingfang-sc": {
                "name": "PingFang SC", // Family display name
                "variants": {
                  // This is the only registered face.
                  "regular": { "weight": 400, "file": "PingFangSC-Regular.ttf" }
                }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Equal("font.pingfang-sc.regular", Assert.Single(registry.Resources).Id);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Resolve_returns_the_exact_registered_font_id_and_final_path() {
        using var directory = new TemporaryFontDirectory();
        var mediumPath = directory.Add("PingFangSC-Medium.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", """
            {
              "pingfang-sc": {
                "name": "PingFang SC",
                "variants": {
                  "regular": { "weight": 400, "file": "missing.ttf" },
                  "medium": { "weight": 500, "file": "PingFangSC-Medium.ttf" }
                }
              }
            }
            """);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resolution = registry.Resolve("font.pingfang-sc.medium");

        Assert.Equal("font.pingfang-sc.medium", resolution.Resource.Id);
        Assert.Equal(500, resolution.Resource.Weight);
        Assert.Equal(0, resolution.Resource.FaceIndex);
        Assert.Equal(0, resolution.Resource.NamedInstanceIndex);
        Assert.Equal(Path.GetFullPath(mediumPath), resolution.Resource.AbsolutePath);
        Assert.Empty(resolution.Warnings);
    }

    [Fact]
    public void Resolve_unknown_font_uses_configured_manifest_default_with_warning() {
        using var directory = new TemporaryFontDirectory();
        var regularPath = directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", PingFangRegularFamily);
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
        directory.WriteManifest("font.pingfang-sc.regular", PingFangRegularFamily);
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
            {
              "pingfang-sc": {
                "name": "PingFang SC",
                "variants": { "regular": { "weight": 400, "file": "missing.ttf" } }
              },
              "source-han-sans-sc": {
                "name": "Source Han Sans SC",
                "variants": { "regular": { "weight": 400, "file": "SourceHanSansSC-Regular.otf" } }
              }
            }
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
            {
              "pingfang-sc": {
                "name": "PingFang SC",
                "variants": { "regular": { "weight": 400, "file": "missing.ttf" } }
              }
            }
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
        directory.WriteManifest("font.one.regular", """
            {
              "one": {
                "name": "One",
                "variants": {
                  "regular": { "weight": 400, "file": "First.ttf" },
                  "regular": { "weight": 400, "file": "Second.ttf" }
                }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));
        var resolution = registry.Resolve("font.one.regular");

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

    [Fact]
    public void Registry_resolves_a_nested_collection_and_its_named_instance_without_scanning() {
        using var directory = new TemporaryFontDirectory();
        Directory.CreateDirectory(System.IO.Path.Combine(directory.Path, "Family"));
        var path = directory.Add("Family/font.otf.ttc");
        directory.WriteManifest("font.family.bold", """
            {
              "family": {
                "name": "Family", "file": "Family/font.otf.ttc", "faceIndex": 2,
                "variants": {
                  "regular": { "weight": 400, "namedInstanceIndex": 4 },
                  "bold": { "weight": 700, "namedInstanceIndex": 6 }
                }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));
        var font = registry.ResolveRequired("font.family.bold");

        Assert.Equal(System.IO.Path.GetFullPath(path), font.AbsolutePath);
        Assert.Equal(2, font.FaceIndex);
        Assert.Equal(6, font.NamedInstanceIndex);
        Assert.Equal(393218, font.FreeTypeFaceIndex);
        var regular = registry.ResolveRequired("font.family.regular");
        Assert.Equal(font.AbsolutePath, regular.AbsolutePath);
        Assert.Equal(2, regular.FaceIndex);
        Assert.Equal(4, regular.NamedInstanceIndex);
        Assert.Empty(registry.Warnings);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(65536, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 32768)]
    public void Registry_rejects_indices_that_cannot_select_a_font_face(int faceIndex, int instanceIndex) {
        using var directory = new TemporaryFontDirectory();
        directory.Add("font.ttf");
        directory.WriteManifest("font.family.regular", $$"""
            {
              "family": {
                "name": "Family", "file": "font.ttf", "faceIndex": {{faceIndex}},
                "variants": { "regular": { "weight": 400, "namedInstanceIndex": {{instanceIndex}} } }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Empty(registry.Resources);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.InvalidFontEntry);
    }

    [Fact]
    public void Registry_expands_native_italic_with_shared_weights_and_named_instances() {
        using var directory = new TemporaryFontDirectory();
        var uprightPath = directory.Add("Variable.ttf");
        var italicPath = directory.Add("Variable-Italic.ttf");
        directory.WriteManifest("font.family.regular", """
            {
              "family": {
                "name": "Family", "file": "Variable.ttf", "italicFile": "Variable-Italic.ttf",
                "variants": {
                  "regular": { "weight": 400, "namedInstanceIndex": 4 },
                  "semibold": { "weight": 600, "namedInstanceIndex": 6 },
                  "extra-bold": { "weight": 800, "namedInstanceIndex": 8 }
                }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Equal(
            ["font.family.regular", "font.family.semibold", "font.family.extra-bold",
                "font.family.italic", "font.family.semibold-italic", "font.family.extra-bold-italic"],
            registry.Resources.Select(font => font.Id).ToArray());
        var italic = registry.ResolveRequired("font.family.italic");
        Assert.Equal(italicPath, italic.AbsolutePath);
        Assert.Equal(400, italic.Weight);
        Assert.Equal(4, italic.NamedInstanceIndex);
        Assert.Equal("Italic", italic.Style);
        Assert.Equal("Family Italic", italic.DisplayName);
        var semiboldItalic = registry.ResolveRequired("font.family.semibold-italic");
        Assert.Equal("SemiBold Italic", semiboldItalic.Style);
        Assert.Equal(600, semiboldItalic.Weight);
        Assert.Equal(6, semiboldItalic.NamedInstanceIndex);
        Assert.Equal(uprightPath, registry.ResolveRequired("font.family.extra-bold").AbsolutePath);
        Assert.Equal("ExtraBold Italic", registry.ResolveRequired("font.family.extra-bold-italic").Style);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Variant_overrides_shared_files_indices_and_descriptive_metadata() {
        using var directory = new TemporaryFontDirectory();
        directory.Add("Family.ttc");
        directory.Add("Family-Italic.ttc");
        var boldPath = directory.Add("Bold.otf");
        var boldItalicPath = directory.Add("Bold-Italic.ttc");
        directory.WriteManifest("font.family.regular", """
            {
              "family": {
                "name": "Family", "file": "Family.ttc", "faceIndex": 2,
                "italicFile": "Family-Italic.ttc", "italicFaceIndex": 3,
                "variants": {
                  "regular": { "weight": 400, "namedInstanceIndex": 4 },
                  "bold": {
                    "weight": 700, "file": "Bold.otf", "faceIndex": 0,
                    "style": "Strong", "displayName": "Custom bold label",
                    "italicFile": "Bold-Italic.ttc", "italicFaceIndex": 1, "italicNamedInstanceIndex": 9
                  }
                }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));
        var bold = registry.ResolveRequired("font.family.bold");
        var boldItalic = registry.ResolveRequired("font.family.bold-italic");
        var regularItalic = registry.ResolveRequired("font.family.italic");

        Assert.Equal(boldPath, bold.AbsolutePath);
        Assert.Equal(0, bold.FaceIndex);
        Assert.Equal(0, bold.NamedInstanceIndex);
        Assert.Equal("Strong", bold.Style);
        Assert.Equal("Custom bold label", bold.DisplayName);
        Assert.Equal(boldItalicPath, boldItalic.AbsolutePath);
        Assert.Equal(1, boldItalic.FaceIndex);
        Assert.Equal(9, boldItalic.NamedInstanceIndex);
        Assert.Equal("Strong Italic", boldItalic.Style);
        Assert.Equal(3, regularItalic.FaceIndex);
        Assert.Equal(4, regularItalic.NamedInstanceIndex);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Registry_does_not_expand_a_second_italic_from_an_explicit_italic_variant() {
        using var directory = new TemporaryFontDirectory();
        var path = directory.Add("Italic.otf");
        directory.WriteManifest("font.family.italic", """
            {
              "family": {
                "name": "Family", "italicFile": "Italic.otf",
                "variants": { "italic": { "weight": 400, "file": "Italic.otf" } }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var font = Assert.Single(registry.Resources);
        Assert.Equal("font.family.italic", font.Id);
        Assert.Equal(path, font.AbsolutePath);
        Assert.True(FontStyleSelector.IsItalic(font));
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Registry_reports_duplicate_family_keys_and_keeps_the_first_family() {
        using var directory = new TemporaryFontDirectory();
        var firstPath = directory.Add("First.ttf");
        directory.Add("Second.ttf");
        directory.WriteManifest("font.family.regular", """
            {
              "family": {
                "name": "First", "file": "First.ttf",
                "variants": { "regular": { "weight": 400 } }
              },
              "family": {
                "name": "Second", "file": "Second.ttf",
                "variants": { "regular": { "weight": 400 } }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Single(registry.Resources);
        Assert.Equal(firstPath, registry.ResolveRequired("font.family.regular").AbsolutePath);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.DuplicateFontId);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"weight\": \"bold\"}")]
    [InlineData("{\"weight\": 0}")]
    [InlineData("{\"weight\": 400, \"faceIndex\": 65536}")]
    [InlineData("{\"weight\": 400, \"file\": \"bad.woff\"}")]
    public void Invalid_variant_does_not_discard_other_variants(string invalidVariant) {
        using var directory = new TemporaryFontDirectory();
        directory.Add("font.ttf");
        directory.WriteManifest("font.family.regular", $$"""
            {
              "family": {
                "name": "Family", "file": "font.ttf",
                "variants": {
                  "bad": {{invalidVariant}},
                  "regular": { "weight": 400 }
                }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Equal("font.family.regular", Assert.Single(registry.Resources).Id);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.InvalidFontEntry);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"name\": \"Bad\", \"variants\": []}")]
    [InlineData("{\"name\": \"Bad\", \"variants\": {}}")]
    [InlineData("{\"variants\": {\"regular\": {\"weight\": 400}}}")]
    public void Invalid_family_does_not_discard_other_families(string invalidFamily) {
        using var directory = new TemporaryFontDirectory();
        directory.Add("font.ttf");
        directory.WriteManifest("font.family.regular", $$"""
            {
              "bad": {{invalidFamily}},
              "family": {
                "name": "Family", "file": "font.ttf",
                "variants": { "regular": { "weight": 400 } }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Equal("font.family.regular", Assert.Single(registry.Resources).Id);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.InvalidFontEntry);
    }

    [Theory]
    [InlineData("Family", "regular")]
    [InlineData("family.name", "regular")]
    [InlineData("family", "regular-italic-")]
    [InlineData("family", "extra--bold")]
    [InlineData("family", "")]
    public void Registry_rejects_keys_that_cannot_form_stable_ids(string familyKey, string variantKey) {
        using var directory = new TemporaryFontDirectory();
        directory.Add("font.ttf");
        directory.WriteManifest("font.family.regular", $$"""
            {
              "{{familyKey}}": {
                "name": "Family", "file": "font.ttf",
                "variants": { "{{variantKey}}": { "weight": 400 } }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Empty(registry.Resources);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.InvalidFontEntry);
    }

    [Theory]
    [InlineData("../outside.ttf")]
    [InlineData("absolute")]
    [InlineData("bad.woff")]
    [InlineData("bad\0.ttf")]
    public void Registry_rejects_font_paths_outside_the_supported_asset_contract(string file) {
        using var directory = new TemporaryFontDirectory();
        var path = directory.Add("font.ttf");
        var relativePath = file == "absolute" ? path : file;
        directory.WriteManifest("font.family.regular", $$"""
            {
              "family": {
                "name": "Family", "file": {{JsonSerializer.Serialize(relativePath)}},
                "variants": { "regular": { "weight": 400 } }
              }
            }
            """);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Empty(registry.Resources);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.InvalidFontEntry);
    }

    [Theory]
    [InlineData("{\"version\":1,\"fonts\":[]}")]
    [InlineData("{\"version\":2,\"fonts\":[]}")]
    [InlineData("{\"version\":2,\"families\":[]}")]
    [InlineData("{\"version\":2,\"families\":null}")]
    [InlineData("{\"families\":{}}")]
    [InlineData("[]")]
    public void Registry_requires_version_two_and_a_families_object(string json) {
        using var directory = new TemporaryFontDirectory();
        directory.Add("font.ttf");
        directory.WriteRawManifest(json);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Empty(registry.Resources);
        Assert.Equal(FontRegistryWarningCode.ManifestInvalid, Assert.Single(registry.Warnings).Code);
        Assert.Throws<FontResolutionException>(() => registry.ResolveDefault());
    }

    private const string PingFangRegularFamily = """
        {
          "pingfang-sc": {
            "name": "PingFang SC",
            "variants": { "regular": { "weight": 400, "file": "PingFangSC-Regular.ttf" } }
          }
        }
        """;

    private sealed class TemporaryFontDirectory : IDisposable {
        public TemporaryFontDirectory() {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "WatermarkTools-FontRegistry-v2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string Add(string fileName) {
            var path = System.IO.Path.Combine(Path, fileName);
            File.WriteAllText(path, "font-registry-test-resource");
            return path;
        }

        public void WriteManifest(string defaultFontId, string familiesJson) {
            WriteRawManifest(
                "{\n"
                + "  \"version\": 2,\n"
                + "  \"defaultFontId\": \"" + defaultFontId + "\",\n"
                + "  \"families\": " + familiesJson + "\n"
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
