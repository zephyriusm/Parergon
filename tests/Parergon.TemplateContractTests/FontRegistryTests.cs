using System.Text.Json;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Native;
using Parergon.App.Services.Fonts;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class FontRegistryTests
{
    [Fact]
    public void Registry_uses_fonts_json_as_the_only_identity_source()
    {
        using var directory   = new TemporaryFontDirectory();
        var       regularPath = directory.Add("PingFangSC-Regular.ttf");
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
    public void Registry_accepts_block_and_line_comments_without_registering_example_variants()
    {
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
    public void Resolve_returns_the_exact_registered_font_id_and_final_path()
    {
        using var directory  = new TemporaryFontDirectory();
        var       mediumPath = directory.Add("PingFangSC-Medium.ttf");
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
    public void Resolve_unknown_font_uses_configured_manifest_default_with_warning()
    {
        using var directory   = new TemporaryFontDirectory();
        var       regularPath = directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", PingFangRegularFamily);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resolution = registry.Resolve("font.missing");

        Assert.Equal(Path.GetFullPath(regularPath), resolution.Resource.AbsolutePath);
        var warning = Assert.Single(resolution.Warnings);
        Assert.Equal(FontRegistryWarningCode.RequestedFontUnavailable, warning.Code);
    }

    [Fact]
    public void Resolve_required_never_uses_the_registry_fallback_chain()
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", PingFangRegularFamily);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var exception = Assert.Throws<FontResolutionException>(() => registry.ResolveRequired("font.missing"));

        Assert.Equal(FontResolutionErrorCode.RequiredFontUnavailable, exception.Code);
        Assert.Contains("cannot use a fallback", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_unavailable_default_uses_first_available_manifest_entry_in_order()
    {
        using var directory    = new TemporaryFontDirectory();
        var       fallbackPath = directory.Add("SourceHanSansSC-Regular.otf");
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
    public void Resolve_throws_only_when_no_registered_font_file_is_usable()
    {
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
    public void Registry_reports_duplicate_id_and_keeps_the_first_manifest_entry()
    {
        using var directory = new TemporaryFontDirectory();
        var       firstPath = directory.Add("First.ttf");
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

        var registry   = new FontRegistry(new FontRegistryOptions(directory.Path));
        var resolution = registry.Resolve("font.one.regular");

        Assert.Single(registry.Resources);
        Assert.Equal(Path.GetFullPath(firstPath), resolution.Resource.AbsolutePath);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.DuplicateFontId);
    }

    [Fact]
    public void Registry_does_not_scan_when_manifest_is_missing_or_invalid()
    {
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
    public void Registry_resolves_a_nested_collection_and_its_named_instance_without_scanning()
    {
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
        var font     = registry.ResolveRequired("font.family.bold");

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
    public void Registry_rejects_indices_that_cannot_select_a_font_face(int faceIndex, int instanceIndex)
    {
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
    public void Registry_expands_native_italic_with_shared_weights_and_named_instances()
    {
        using var directory   = new TemporaryFontDirectory();
        var       uprightPath = directory.Add("Variable.ttf");
        var       italicPath  = directory.Add("Variable-Italic.ttf");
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
            [
                "font.family.regular", "font.family.semibold", "font.family.extra-bold",
                "font.family.italic", "font.family.semibold-italic", "font.family.extra-bold-italic"
            ],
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
    public void Variant_overrides_shared_files_indices_and_descriptive_metadata()
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("Family.ttc");
        directory.Add("Family-Italic.ttc");
        var boldPath       = directory.Add("Bold.otf");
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

        var registry      = new FontRegistry(new FontRegistryOptions(directory.Path));
        var bold          = registry.ResolveRequired("font.family.bold");
        var boldItalic    = registry.ResolveRequired("font.family.bold-italic");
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
    public void Registry_does_not_expand_a_second_italic_from_an_explicit_italic_variant()
    {
        using var directory = new TemporaryFontDirectory();
        var       path      = directory.Add("Italic.otf");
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
    public void Registry_reports_duplicate_family_keys_and_keeps_the_first_family()
    {
        using var directory = new TemporaryFontDirectory();
        var       firstPath = directory.Add("First.ttf");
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
    public void Invalid_variant_does_not_discard_other_variants(string invalidVariant)
    {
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
    public void Invalid_family_does_not_discard_other_families(string invalidFamily)
    {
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
    public void Registry_rejects_keys_that_cannot_form_stable_ids(string familyKey, string variantKey)
    {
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
    public void Registry_rejects_font_paths_outside_the_supported_asset_contract(string file)
    {
        using var directory    = new TemporaryFontDirectory();
        var       path         = directory.Add("font.ttf");
        var       relativePath = file == "absolute" ? path : file;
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
    public void Registry_requires_version_two_and_a_families_object(string json)
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("font.ttf");
        directory.WriteRawManifest(json);

        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        Assert.Empty(registry.Resources);
        Assert.Equal(FontRegistryWarningCode.ManifestInvalid, Assert.Single(registry.Warnings).Code);
        Assert.Throws<FontResolutionException>(() => registry.ResolveDefault());
    }

    [Fact]
    public void Glyph_fallback_queues_preserve_script_order_and_unavailable_registered_files()
    {
        using var directory      = new TemporaryFontDirectory();
        var       sourceHanPath  = directory.Add("SourceHan.otf");
        var       montserratPath = directory.Add("Montserrat.ttf");
        directory.WriteManifest("font.montserrat.regular", FallbackFamilies, """
                                                                             {
                                                                               "chinese": ["source-han-sans-sc", "absent-family", "pingfang-sc", "source-han-serif-sc"],
                                                                               "latin": ["montserrat", "source-han-sans-sc", "pingfang-sc", "source-han-serif-sc"]
                                                                             }
                                                                             """);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var queues = Assert.IsType<NativeFontFallbacks>(registry.ResolveGlyphFallbacks(
            registry.ResolveRequired("font.montserrat.regular")));

        Assert.Equal(
            [
                sourceHanPath, System.IO.Path.Combine(directory.Path, "PingFang.ttf"),
                System.IO.Path.Combine(directory.Path, "Serif.otf")
            ],
            queues.Chinese.Select(face => face.FontPath).ToArray());
        Assert.Equal(montserratPath, queues.Latin[0].FontPath);
        Assert.Equal(queues.Chinese, queues.Latin.Skip(1).ToArray());
        Assert.Contains(registry.Warnings,
            warning => warning.Message.Contains("absent-family", StringComparison.Ordinal));
    }

    [Fact]
    public void Glyph_fallback_uses_nearest_native_style_and_synthesizes_missing_styles()
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("Primary.ttf");
        var nativeItalic = directory.Add("NativeItalic.ttf");
        var chineseBold  = directory.Add("ChineseBold.ttc");
        directory.WriteManifest("font.primary.semibold", """
                                                         {
                                                           "primary": {
                                                             "name": "Primary", "file": "Primary.ttf",
                                                             "variants": { "semibold": { "weight": 600 } }
                                                           },
                                                           "native": {
                                                             "name": "Native", "file": "Primary.ttf", "italicFile": "NativeItalic.ttf",
                                                             "variants": {
                                                               "regular": { "weight": 400 },
                                                               "semibold": { "weight": 600, "namedInstanceIndex": 6 },
                                                               "bold": { "weight": 700, "namedInstanceIndex": 7 }
                                                             }
                                                           },
                                                           "chinese": {
                                                             "name": "Chinese",
                                                             "variants": { "bold": { "weight": 700, "file": "ChineseBold.ttc", "faceIndex": 2, "namedInstanceIndex": 6 } }
                                                           },
                                                           "regular-only": {
                                                             "name": "Regular Only", "file": "Primary.ttf",
                                                             "variants": { "regular": { "weight": 400 } }
                                                           }
                                                         }
                                                         """, """
                                                              { "chinese": ["chinese", "regular-only"], "latin": ["native"] }
                                                              """);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var queues = Assert.IsType<NativeFontFallbacks>(registry.ResolveGlyphFallbacks(
            registry.ResolveRequired("font.primary.semibold"), italic: true));

        Assert.Equal(new NativeFontFace(nativeItalic, 6 << 16), Assert.Single(queues.Latin));
        Assert.Equal(new NativeFontFace(chineseBold, (6 << 16) | 2, SyntheticItalic: true), queues.Chinese[0]);
        Assert.True(queues.Chinese[1].SyntheticBold);
        Assert.True(queues.Chinese[1].SyntheticItalic);
    }

    [Fact]
    public void Text_resolution_keeps_missing_primary_for_per_glyph_native_fallback()
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("SourceHan.otf");
        directory.WriteManifest("font.source-han-sans-sc.regular", FallbackFamilies, FallbackQueueJson);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resolution = registry.ResolveForText("font.montserrat.regular", "Hello 世界");

        Assert.Equal("font.montserrat.regular", resolution.Resource.Id);
        Assert.False(resolution.Resource.IsAvailable);
        Assert.Equal(FontRegistryWarningCode.RequestedFontUnavailable, Assert.Single(resolution.Warnings).Code);
    }

    [Fact]
    public void Glyph_fallback_prefers_real_bold_with_synthetic_italic_over_regular_native_italic()
    {
        using var directory = new TemporaryFontDirectory();
        var       boldPath  = directory.Add("Bold.ttf");
        directory.Add("Italic.ttf");
        directory.WriteManifest("font.family.bold", """
                                                    {
                                                      "family": {
                                                        "name": "Family",
                                                        "variants": {
                                                          "bold": { "weight": 700, "file": "Bold.ttf" },
                                                          "italic": { "weight": 400, "file": "Italic.ttf" }
                                                        }
                                                      }
                                                    }
                                                    """, "{\"chinese\":[\"family\"],\"latin\":[\"family\"]}");
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var queues = Assert.IsType<NativeFontFallbacks>(registry.ResolveGlyphFallbacks(
            registry.ResolveRequired("font.family.bold"), italic: true));

        Assert.Equal(new NativeFontFace(boldPath, SyntheticItalic: true), Assert.Single(queues.Latin));
        Assert.Equal(queues.Latin, queues.Chinese);
    }

    [Theory]
    [InlineData(" \u0301世界", "Source Han Sans SC")]
    [InlineData("（测试）", "Source Han Sans SC")]
    [InlineData("𠀀", "Source Han Sans SC")]
    [InlineData("Hello 世界", "Montserrat")]
    [InlineData("123", "Montserrat")]
    [InlineData("!", "Montserrat")]
    public void Unknown_text_font_preserves_script_queues_with_an_unavailable_primary(string text,
        string expectedFamily)
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("PingFang.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", FallbackFamilies, FallbackQueueJson);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resolution = registry.ResolveForText("font.unknown.regular", text);

        Assert.Equal("font.unknown.regular", resolution.Resource.Id);
        Assert.Equal(expectedFamily, resolution.Resource.Family);
        Assert.False(resolution.Resource.IsAvailable);
        Assert.StartsWith(System.IO.Path.Combine(directory.Path, ".unregistered"), resolution.Resource.AbsolutePath,
            StringComparison.Ordinal);
        Assert.Single(resolution.Warnings);
    }

    [Fact]
    public void Unknown_mixed_text_never_uses_available_queue_head_as_its_primary()
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("SourceHan.otf");
        directory.Add("Montserrat.ttf");
        directory.WriteManifest("font.source-han-sans-sc.regular", FallbackFamilies, FallbackQueueJson);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var primary = registry.ResolveForText("font.unknown.regular", "世界 Hello").Resource;
        var queues  = Assert.IsType<NativeFontFallbacks>(registry.ResolveGlyphFallbacks(primary));

        Assert.False(primary.IsAvailable);
        Assert.False(File.Exists(primary.AbsolutePath));
        Assert.Equal(System.IO.Path.Combine(directory.Path, "SourceHan.otf"), queues.Chinese[0].FontPath);
        Assert.Equal(System.IO.Path.Combine(directory.Path, "Montserrat.ttf"), queues.Latin[0].FontPath);
        Assert.DoesNotContain(queues.Chinese.Concat(queues.Latin), face => face.FontPath == primary.AbsolutePath);
    }

    [Fact]
    public void Unknown_text_font_leaves_an_empty_script_queue_for_native_to_report()
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("Montserrat.ttf");
        directory.WriteManifest("font.montserrat.regular", FallbackFamilies,
            "{\"chinese\":[],\"latin\":[\"montserrat\"]}");
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var primary = registry.ResolveForText("font.unknown.regular", "世界").Resource;
        var queues  = Assert.IsType<NativeFontFallbacks>(registry.ResolveGlyphFallbacks(primary));

        Assert.False(primary.IsAvailable);
        Assert.Empty(queues.Chinese);
        Assert.Equal(System.IO.Path.Combine(directory.Path, "Montserrat.ttf"), Assert.Single(queues.Latin).FontPath);
    }

    [Fact]
    public void Absent_glyph_fallback_queues_use_the_declared_font_resolution_contract()
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", PingFangRegularFamily);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var resolution = registry.ResolveForText("font.unknown", "Hello 世界");

        Assert.Equal("font.pingfang-sc.regular", resolution.Resource.Id);
        Assert.Null(registry.ResolveGlyphFallbacks(resolution.Resource));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"chinese\":\"pingfang-sc\",\"latin\":[]}")]
    [InlineData("{\"chinese\":[],\"latin\":[42,\"font.pingfang-sc.regular\",\"missing-family\"]}")]
    public void Malformed_glyph_fallback_configuration_warns_without_discarding_fonts(string queuesJson)
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", PingFangRegularFamily, queuesJson);
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var primary = Assert.Single(registry.Resources);
        var queues  = Assert.IsType<NativeFontFallbacks>(registry.ResolveGlyphFallbacks(primary));

        Assert.Empty(queues.Chinese);
        Assert.Empty(queues.Latin);
        Assert.Contains(registry.Warnings, warning => warning.Code == FontRegistryWarningCode.ManifestInvalid);
        Assert.Throws<FontResolutionException>(() => registry.ResolveForText("font.unknown", "Hello"));
    }

    [Fact]
    public void Duplicate_glyph_fallback_families_keep_the_first_queue_entry()
    {
        using var directory = new TemporaryFontDirectory();
        directory.Add("PingFangSC-Regular.ttf");
        directory.WriteManifest("font.pingfang-sc.regular", PingFangRegularFamily,
            "{\"chinese\":[\"pingfang-sc\",\"pingfang-sc\"],\"latin\":[\"pingfang-sc\"]}");
        var registry = new FontRegistry(new FontRegistryOptions(directory.Path));

        var queues =
            Assert.IsType<NativeFontFallbacks>(registry.ResolveGlyphFallbacks(Assert.Single(registry.Resources)));

        Assert.Single(queues.Chinese);
        Assert.Single(queues.Latin);
        Assert.Contains(registry.Warnings,
            warning => warning.Message.Contains("duplicate family key", StringComparison.Ordinal));
    }

    private const string FallbackQueueJson = """
                                             {
                                               "chinese": ["source-han-sans-sc", "pingfang-sc", "source-han-serif-sc"],
                                               "latin": ["montserrat", "source-han-sans-sc", "pingfang-sc", "source-han-serif-sc"]
                                             }
                                             """;

    private const string FallbackFamilies = """
                                            {
                                              "pingfang-sc": {
                                                "name": "PingFang SC", "file": "PingFang.ttf",
                                                "variants": { "regular": { "weight": 400 } }
                                              },
                                              "source-han-serif-sc": {
                                                "name": "Source Han Serif SC", "file": "Serif.otf",
                                                "variants": { "regular": { "weight": 400 } }
                                              },
                                              "source-han-sans-sc": {
                                                "name": "Source Han Sans SC", "file": "SourceHan.otf",
                                                "variants": { "regular": { "weight": 400 } }
                                              },
                                              "montserrat": {
                                                "name": "Montserrat", "file": "Montserrat.ttf",
                                                "variants": { "regular": { "weight": 400 } }
                                              }
                                            }
                                            """;

    private const string PingFangRegularFamily = """
                                                 {
                                                   "pingfang-sc": {
                                                     "name": "PingFang SC",
                                                     "variants": { "regular": { "weight": 400, "file": "PingFangSC-Regular.ttf" } }
                                                   }
                                                 }
                                                 """;

    private sealed class TemporaryFontDirectory : IDisposable
    {
        public TemporaryFontDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "Parergon-FontRegistry-v2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path
        {
            get;
        }

        public string Add(string fileName)
        {
            var path = System.IO.Path.Combine(Path, fileName);
            File.WriteAllText(path, "font-registry-test-resource");
            return path;
        }

        public void WriteManifest(string defaultFontId, string familiesJson, string? fallbackQueuesJson = null)
        {
            WriteRawManifest(
                "{\n"
                + "  \"version\": 2,\n"
                + "  \"defaultFontId\": \"" + defaultFontId + "\",\n"
                + "  \"families\": " + familiesJson
                + (fallbackQueuesJson is null ? "\n" : ",\n  \"fallbackQueues\": " + fallbackQueuesJson + "\n")
                + "}");
        }

        public void WriteRawManifest(string json)
        {
            File.WriteAllText(System.IO.Path.Combine(Path, "fonts.json"), json);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
