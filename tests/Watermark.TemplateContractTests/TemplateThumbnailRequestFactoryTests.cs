using Watermark.App.Models.Templates;
using Watermark.App.Services.Templates;
using Xunit;

namespace Watermark.TemplateContractTests;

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
    public void Unchanged_saved_copy_shares_its_presets_thumbnail_key() {
        var fixture = new Fixture();

        var preset = fixture.Factory.CreateForPreset(fixture.Preset);
        var saved = fixture.Factory.CreateForUser(fixture.CreateDocument());

        Assert.Equal(preset.Key, saved.Key);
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

    private sealed class Fixture {
        public Fixture() {
            Preset = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
                .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json"));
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
