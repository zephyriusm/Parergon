using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LabelValueTemplateContractTests {
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly WatermarkTemplateValidator _validator = new();

    [Fact]
    public void V6_label_value_layout_icons_and_tinted_logo_round_trip_into_effective_content() {
        var template = CreateTemplate();
        var json = _serializer.Serialize(template);
        var restored = _serializer.Deserialize(json);
        var effective = new EffectiveTemplateBuilder(_validator).Build(restored);

        Assert.Equal(6, restored.FormatVersion);
        Assert.Empty(_validator.Validate(restored));
        Assert.Equal(VisualReference.LongEdge, restored.Canvas.VisualReference);
        Assert.Equal(18m, restored.Canvas.PhotoCornerRadiusLogical);
        Assert.Equal(1.05m, restored.Canvas.MinimumAspectRatio);
        Assert.Equal(FrameSizing.Content, effective.Frame.Left.Sizing);
        Assert.Equal(InfoBarLayoutKind.LabelValue, effective.InfoBars[0].Layout!.Type);
        Assert.Equal("primary-logo", effective.InfoBars[0].Layout!.HeaderItemId);
        Assert.Equal(3, effective.InfoBars[0].Items.Count);
        var icon = Assert.IsType<EffectiveIconInfoBarItem>(effective.InfoBars[0].Items[0]);
        Assert.Equal("icon.aperture", icon.AssetId);
        Assert.Equal(24m, icon.HeightLogical);
        var logo = Assert.IsType<EffectiveLogoInfoBarItem>(effective.InfoBars[0].Items[1]);
        Assert.Equal(ArgbColor.Parse("#FFFFFFFF"), logo.TintColor);
        Assert.IsType<EffectiveTextInfoBarItem>(effective.InfoBars[0].Items[2]);
        Assert.Contains("\"type\": \"icon\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Icons_never_take_an_editable_logo_slot() {
        var template = CreateTemplate();

        Assert.True(LogoSlotResolver.TryResolve(template, LogoSlot.Logo1, out var target));
        Assert.Equal("primary-logo", target!.ItemId);
        Assert.False(LogoSlotResolver.TryResolve(template, LogoSlot.Logo2, out _));
        var overrides = new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "details",
                ItemId = "aperture-icon",
                Source = LogoSource.Registered("brand.sony"),
            }],
        };
        Assert.Throws<ArgumentException>(() => new EffectiveTemplateBuilder(_validator).Build(template, overrides));
    }

    [Fact]
    public void Icons_and_tinted_logos_require_v6() {
        var root = JsonNode.Parse(_serializer.Serialize(CreateTemplate()))!;
        root["formatVersion"] = 5;

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == "$.infoBars[0].items[0]"
            && error.Message.Contains("version 6", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Path == "$.infoBars[0].items[1].tintColor"
            && error.Message.Contains("version 6", StringComparison.Ordinal));
    }

    [Fact]
    public void Optional_icon_accepts_activity_but_rejects_asset_or_logo_size_overrides() {
        var template = CreateTemplate();
        var builder = new EffectiveTemplateBuilder(_validator);
        var disabled = builder.Build(template, IconOverride(new InfoBarItemRuntimeOverride {
            ItemId = "aperture-icon", Active = false,
        }));

        Assert.False(Assert.IsType<EffectiveIconInfoBarItem>(disabled.InfoBars[0].Items[0]).IsActive);
        Assert.Throws<ArgumentException>(() => builder.Build(template,
            IconOverride(new InfoBarItemRuntimeOverride { ItemId = "aperture-icon", AssetId = "brand.sony" })));
        Assert.Throws<ArgumentException>(() => builder.Build(template,
            IconOverride(new InfoBarItemRuntimeOverride { ItemId = "aperture-icon", LogoHeightLogical = 40 })));
    }

    [Theory]
    [InlineData("fixedLayout", "{}")]
    [InlineData("visualReference", "\"canvasLongEdge\"")]
    public void Removed_fixed_canvas_contract_is_rejected_on_load(string property, string value) {
        var root = JsonNode.Parse(_serializer.Serialize(CreateTemplate()))!;
        root["canvas"]![property] = JsonNode.Parse(value);

        Assert.Throws<JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void New_v6_configuration_round_trips_as_a_user_snapshot() {
        var template = CreateTemplate();
        var storage = new UserTemplateSerializer();
        var document = storage.Create(Guid.NewGuid().ToString("N"), "Impression", template.Id,
            template, ResolvedCapabilitySet.Empty, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        var restored = storage.Deserialize(storage.Serialize(document));

        Assert.Equal(6, restored.BaseTemplateSnapshot.FormatVersion);
        Assert.Equal(document.PresetRevision, restored.PresetRevision);
        Assert.Equal(18m, restored.BaseTemplateSnapshot.Canvas.PhotoCornerRadiusLogical);
        Assert.Equal("icon.aperture", Assert.IsType<IconInfoBarItem>(restored.BaseTemplateSnapshot.InfoBars[0].Items[0]).AssetId);
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    public void Old_v5_user_documents_keep_their_original_baseline_hash_and_version(string directory) {
        var loaded = new TemplateLoader(_serializer, _validator).LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", directory, "template.json"));
        // Keep this a v5 fixture even when the bundled preset adopts newer defaults.
        var legacyRoot = JsonNode.Parse(_serializer.Serialize(loaded.Template))!;
        legacyRoot["formatVersion"] = 5;
        foreach (var bar in legacyRoot["infoBars"]!.AsArray()) {
            bar!.AsObject().Remove("autoForeground");
            bar.AsObject().Remove("logoScalePercent");
            foreach (var logo in bar["items"]!.AsArray().Where(item => item!["type"]!.GetValue<string>() == "logo")) {
                logo!["logoHeightLogical"] = 50;
            }
            foreach (var item in bar["items"]!.AsArray().Where(item => item!["type"]!.GetValue<string>() == "connector")) {
                item!["color"] = "#FF6E6E73";
            }
        }
        var legacyTemplate = _serializer.Deserialize(legacyRoot.ToJsonString());
        var storage = new UserTemplateSerializer();
        var document = storage.Create(Guid.NewGuid().ToString("N"), "Existing preset", loaded.Template.Id,
            legacyTemplate, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var legacyOptions = LegacySnapshotOptions();
        var legacyBaseline = JsonSerializer.Serialize(new {
            document.BaseTemplateSnapshot, document.CapabilitiesSnapshot, document.DefaultsSnapshot,
        }, legacyOptions);
        var oldHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacyBaseline)));
        var oldDocument = JsonSerializer.Serialize(document with { PresetRevision = oldHash }, legacyOptions);

        var restored = storage.Deserialize(oldDocument);
        var serialized = storage.Serialize(restored);

        Assert.Equal(oldHash, document.PresetRevision);
        Assert.Equal(oldHash, restored.PresetRevision);
        Assert.Equal(5, restored.BaseTemplateSnapshot.FormatVersion);
        Assert.DoesNotContain("fixedLayout", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("tintColor", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("valueFormat", serialized, StringComparison.Ordinal);
        Assert.Equal(5, _serializer.Deserialize(_serializer.Serialize(legacyTemplate)).FormatVersion);
    }

    private static JsonSerializerOptions LegacySnapshotOptions() {
        // Freeze the pre-v6 serialized shape independently from new optional
        // model properties. A missing JsonIgnore would change the production
        // digest while this legacy document remains readable only by its old hash.
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(typeInfo => {
            var excluded = typeInfo.Type == typeof(CanvasDefinition) ? "fixedLayout"
                : typeInfo.Type == typeof(LogoInfoBarItem) ? "tintColor"
                : typeInfo.Type == typeof(MetadataField) ? "valueFormat" : null;
            if (excluded is not null) {
                var property = typeInfo.Properties.SingleOrDefault(property => property.Name == excluded);
                if (property is not null) {
                    typeInfo.Properties.Remove(property);
                }
            }
        });
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
            WriteIndented = true, TypeInfoResolver = resolver,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new UserTemplateIntensityConverter());
        options.Converters.Add(new UserTemplateLogoSourceConverter());
        options.Converters.Add(new UserTemplateLogoSlotConverter());
        return options;
    }

    private static RuntimeTemplateOverrides IconOverride(InfoBarItemRuntimeOverride item) => new() {
        InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "details", Items = [item] }],
    };

    private static WatermarkTemplate CreateTemplate() => new() {
        FormatVersion = 6,
        Id = "impression-test",
        Name = "Impression test",
        Canvas = new CanvasDefinition {
            CoordinateSystem = CoordinateSystem.Percent,
            VisualReference = VisualReference.LongEdge,
            PhotoCornerRadiusLogical = 18,
            MinimumAspectRatio = 1.05m,
        },
        Frame = new FrameDefinition {
            Top = new FrameSideSpec { Type = FrameSideType.None },
            Right = new FrameSideSpec { Type = FrameSideType.None },
            Bottom = new FrameSideSpec { Type = FrameSideType.None },
            Left = new FrameSideSpec { Type = FrameSideType.InfoBar, Percent = 28, Sizing = FrameSizing.Content, InfoBarId = "details" },
        },
        InfoBars = [new InfoBar {
            Id = "details",
            Layout = new InfoBarLayout { Type = InfoBarLayoutKind.LabelValue, HeaderItemId = "primary-logo" },
            Items = [
                new IconInfoBarItem {
                    Id = "aperture-icon", Order = 0, Row = 1, Column = InfoBarColumn.Left,
                    AssetId = "icon.aperture", HeightLogical = 24, Optional = true,
                },
                new LogoInfoBarItem {
                    Id = "primary-logo", Order = 1, Row = 0, Column = InfoBarColumn.Right,
                    AssetId = "brand.sony", LogoHeightLogical = 45, TintColor = ArgbColor.Parse("#FFFFFFFF"),
                },
                new TextInfoBarItem {
                    Id = "aperture", Order = 0, Row = 1, Column = InfoBarColumn.Right,
                    Content = new TextContent { Segments = [new MetadataField { Source = "exposure.aperture", ValueFormat = "valueOnly" }] },
                    Font = new FontSpec { FontId = "font.pingfang-sc.regular", FontSizePt = 14 },
                },
            ],
        }],
    };
}
