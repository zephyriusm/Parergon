using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateThumbnailRequestFactoryTests {
    [Fact]
    public void Catalog_identity_name_and_timestamps_do_not_change_a_thumbnail_key() {
        var fixture = new Fixture();
        var document = fixture.CreateDocument();
        var renamedSibling = document with {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Renamed copy",
            CreatedAt = document.CreatedAt.AddDays(1),
            UpdatedAt = document.UpdatedAt.AddDays(2),
        };

        var original = fixture.Factory.CreateForUser(document);
        var renamed = fixture.Factory.CreateForUser(renamedSibling);

        Assert.Equal(original.Key, renamed.Key);
        Assert.Equal(original.TargetLongEdge, renamed.TargetLongEdge);
    }

    [Fact]
    public void Unchanged_saved_copy_has_a_distinct_key_and_cannot_reuse_its_presets_static_preview() {
        var fixture = new Fixture();

        var preset = fixture.Factory.CreateForPreset(fixture.Preset);
        var saved = fixture.Factory.CreateForUser(fixture.CreateDocument());

        Assert.NotEqual(preset.Key, saved.Key);
        Assert.True(preset.UseRegisteredPreview);
        Assert.False(saved.UseRegisteredPreview);
    }

    [Fact]
    public void Saved_visual_configuration_changes_the_key_and_effective_render_input() {
        var fixture = new Fixture();
        var original = fixture.Factory.CreateForUser(fixture.CreateDocument());
        var changed = fixture.Factory.CreateForUser(fixture.CreateDocument(new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Black,
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = CanvasSide.Top,
            },
        }));

        Assert.NotEqual(original.Key, changed.Key);
        Assert.Equal(BackgroundMode.Black, changed.Template.Background.Mode);
        Assert.Equal(FrameSideType.InfoBar, changed.Template.Frame.Top.Type);
        Assert.Equal(FrameSideType.Border, changed.Template.Frame.Bottom.Type);
    }

    [Fact]
    public void Saved_defaults_and_output_size_participate_in_the_key() {
        var fixture = new Fixture();
        var document = fixture.CreateDocument();
        var changedDefaults = fixture.CreateDocument(defaults: new BuiltInTemplateDefaults {
            BorderPercent = 4m,
        });
        var smallerFactory = new TemplateThumbnailRequestFactory(
            fixture.Serializer, fixture.Builder, new TemplateThumbnailSettings { TargetLongEdge = 192 });

        var original = fixture.Factory.CreateForUser(document);
        var changed = fixture.Factory.CreateForUser(changedDefaults);
        var smaller = smallerFactory.CreateForUser(document);

        Assert.NotEqual(original.Key, changed.Key);
        Assert.NotEqual(original.Key, smaller.Key);
        Assert.Equal(384, original.TargetLongEdge);
        Assert.Equal(192, smaller.TargetLongEdge);
    }

    [Fact]
    public void Saved_defaults_are_used_even_when_current_application_defaults_change() {
        var fixture = new Fixture();
        var template = fixture.Preset.Template;
        var withoutBackground = new WatermarkTemplate {
            FormatVersion = template.FormatVersion,
            Id = template.Id,
            Name = template.Name,
            Canvas = template.Canvas,
            Frame = template.Frame,
            MetadataDefaults = template.MetadataDefaults,
            InfoBars = template.InfoBars,
        };
        var document = fixture.Serializer.Create(
            Guid.NewGuid().ToString("N"), "Saved template", template.Id,
            withoutBackground, fixture.Preset.Capabilities, fixture.Builder.DefaultsSnapshot,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var changedBuilder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator(),
            new BuiltInTemplateDefaults {
                BorderPercent = 8m,
                Background = new BackgroundSettings { Mode = BackgroundMode.Black },
            });
        var changedFactory = new TemplateThumbnailRequestFactory(
            fixture.Serializer, changedBuilder, new TemplateThumbnailSettings());

        var original = fixture.Factory.CreateForUser(document);
        var current = changedFactory.CreateForUser(document);

        Assert.Equal(original.Key, current.Key);
        Assert.Equal(BackgroundMode.White, current.Template.Background.Mode);
        Assert.Equal(original.Template.Background, current.Template.Background);
        Assert.Equal(original.Template.Frame.Left.Percent, current.Template.Frame.Left.Percent);
    }

    [Fact]
    public void Request_owns_detached_definition_and_saved_content_collections() {
        var fixture = new Fixture();
        var document = fixture.CreateDocument(new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "camera-model",
                    ContentMode = ContentMode.Custom,
                    ContentOverride = new TextContent {
                        Segments = [new LiteralText { Value = "Saved signature", Priority = 1 }],
                    },
                }],
            }],
        });
        var request = fixture.Factory.CreateForUser(document);
        var key = request.Key;

        document.BaseTemplateSnapshot.Tags.Add("mutated after request");
        document.BaseTemplateSnapshot.InfoBars.Clear();
        document.SavedOverrides.InfoBars[0].Items[0].ContentOverride!.Segments.Clear();
        document.SavedOverrides.InfoBars.Clear();

        Assert.NotSame(document.BaseTemplateSnapshot, request.Template.Definition);
        Assert.DoesNotContain("mutated after request", request.Template.Definition.Tags);
        Assert.NotEmpty(request.Template.Definition.InfoBars);
        var camera = Assert.Single(request.Template.InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveTextInfoBarItem>(), item => item.Id == "camera-model");
        Assert.Equal("Saved signature", Assert.IsType<LiteralText>(Assert.Single(camera.Content.Segments)).Value);
        Assert.Equal(key, request.Key);
    }

    [Fact]
    public void Thumbnail_key_and_render_input_match_the_protocol_round_trip() {
        var fixture = new Fixture();
        var document = fixture.CreateDocument(new RuntimeTemplateOverrides {
            PhotoCorners = new PhotoCornersRuntimeOverride(true, 7m),
            BackgroundModeOverride = BackgroundMode.Black,
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = CanvasSide.Top,
            },
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "camera-model",
                    ContentMode = ContentMode.Custom,
                    ContentOverride = new TextContent {
                        Segments = [new LiteralText { Value = "Signature / 旅行", Priority = 1 }],
                    },
                }],
            }],
        });
        var json = fixture.Serializer.Serialize(document);
        var snapshot = fixture.Serializer.Deserialize(json);
        var expectedTemplate = fixture.Builder.Build(
            snapshot.BaseTemplateSnapshot, snapshot.SavedOverrides, snapshot.DefaultsSnapshot);
        var request = fixture.Factory.CreateForUser(document);
        using var parsed = JsonDocument.Parse(json);
        var fingerprint = string.Join("|", "template-thumbnail-v3", TemplateThumbnailSample.Version,
            request.TargetLongEdge.ToString(System.Globalization.CultureInfo.InvariantCulture),
            snapshot.PresetRevision.ToUpperInvariant(),
            parsed.RootElement.GetProperty("savedOverrides").GetRawText(), "saved-preview");

        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint))), request.Key);
        Assert.Equal(JsonSerializer.Serialize(expectedTemplate), JsonSerializer.Serialize(request.Template));
    }

    [Fact]
    public void Legacy_v6_preset_key_matches_the_preparation_baseline_and_saved_preview_has_an_independent_key() {
        var fixture = new Fixture(legacyLogoHeights: true);

        var request = fixture.Factory.CreateForPreset(fixture.Preset);
        var saved = fixture.Factory.CreateForUser(fixture.CreateDocument());

        Assert.Equal("13FBFD693DEC55273B0C596C03AFE195880669043C729BAC2C0AF332E4503C76", request.Key);
        Assert.NotEqual(request.Key, saved.Key);
    }

    [Theory]
    [InlineData("schema-before-name")]
    [InlineData("name-before-corners")]
    [InlineData("corners-before-revision")]
    public void Thumbnail_creation_preserves_protocol_validation_failures(string error) {
        var fixture = new Fixture();
        var document = fixture.CreateDocument();
        var fractionalCorners = new RuntimeTemplateOverrides {
            PhotoCorners = new PhotoCornersRuntimeOverride(true, 7.1m),
        };
        var invalid = error switch {
            "schema-before-name" => document with { SchemaVersion = 2, Name = " untrimmed " },
            "name-before-corners" => document with { Name = " untrimmed ", SavedOverrides = fractionalCorners },
            _ => document with { SavedOverrides = fractionalCorners, PresetRevision = "invalid" },
        };
        var expected = Assert.Throws<JsonException>(() => fixture.Serializer.Deserialize(fixture.Serializer.Serialize(invalid)));

        var actual = Assert.Throws<JsonException>(() => fixture.Factory.CreateForUser(invalid));

        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(expected.InnerException?.GetType(), actual.InnerException?.GetType());
    }

    [Fact]
    public void Thumbnail_creation_still_requires_its_injected_builder() {
        var fixture = new Fixture();
        var factory = new TemplateThumbnailRequestFactory(
            fixture.Serializer, null!, new TemplateThumbnailSettings());

        Assert.Throws<NullReferenceException>(() => factory.CreateForUser(fixture.CreateDocument()));
    }

    private sealed class Fixture {
        public Fixture(bool legacyLogoHeights = false) {
            Preset = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
                .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
            if (legacyLogoHeights) {
                Preset = Preset with {
                    Template = new TemplateJsonSerializer().Deserialize(File.ReadAllText(
                        Path.Combine(AppContext.BaseDirectory, "fixtures", "classic_camera_v6.json"))),
                };
            }
            Factory = new TemplateThumbnailRequestFactory(Serializer, Builder, new TemplateThumbnailSettings());
        }

        public TemplateLoadResult Preset { get; }
        public UserTemplateSerializer Serializer { get; } = new();
        public EffectiveTemplateBuilder Builder { get; } = new(new WatermarkTemplateValidator());
        public TemplateThumbnailRequestFactory Factory { get; }

        public UserTemplateDocument CreateDocument(
            RuntimeTemplateOverrides? overrides = null,
            BuiltInTemplateDefaults? defaults = null) => Serializer.Create(
                Guid.NewGuid().ToString("N"), "Saved template", Preset.Template.Id,
                Preset.Template, Preset.Capabilities, defaults ?? Builder.DefaultsSnapshot,
                overrides ?? new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
    }
}
