using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Watermark.App.Models.Logos;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Services.Templates;
using Watermark.App.Services.Templates.Capabilities;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class FixedCanvasTemplateContractTests {
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly WatermarkTemplateValidator _validator = new();

    [Fact]
    public void V6_fixed_layout_icons_and_tinted_logo_round_trip_into_effective_content() {
        var template = CreateTemplate();
        var json = _serializer.Serialize(template);
        var restored = _serializer.Deserialize(json);
        var effective = new EffectiveTemplateBuilder(_validator).Build(restored);

        Assert.Equal(6, restored.FormatVersion);
        Assert.Empty(_validator.Validate(restored));
        Assert.Equal(VisualReference.CanvasLongEdge, restored.Canvas.VisualReference);
        Assert.Equal(new TemplatePercentRect(50, 10, 45, 80), restored.Canvas.FixedLayout!.PhotoBounds);
        Assert.Equal(18m, restored.Canvas.FixedLayout.PhotoCornerRadiusLogical);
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
    public void Icon_can_establish_its_own_logical_rows_natural_height() {
        var template = CreateTemplate();
        template.InfoBars[0].Items.RemoveAt(1);

        Assert.Empty(_validator.Validate(template));
        Assert.IsType<EffectiveIconInfoBarItem>(new EffectiveTemplateBuilder(_validator)
            .Build(template).InfoBars[0].Items[0]);
    }

    [Fact]
    public void Icon_is_a_v6_extension_even_without_a_fixed_layout() {
        var root = JsonNode.Parse(_serializer.Serialize(CreateTemplate()))!;
        root["formatVersion"] = 5;
        root["canvas"]!["visualReference"] = "longEdge";
        root["canvas"]!.AsObject().Remove("fixedLayout");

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
    [InlineData("version", "$.canvas.fixedLayout")]
    [InlineData("reference", "$.canvas.visualReference")]
    [InlineData("design-zero", "$.canvas.fixedLayout.designWidth")]
    [InlineData("design-large", "$.canvas.fixedLayout.designHeight")]
    [InlineData("outside", "$.canvas.fixedLayout.photoBounds")]
    [InlineData("negative", "$.canvas.fixedLayout.infoBounds")]
    [InlineData("empty", "$.canvas.fixedLayout.photoBounds")]
    [InlineData("overlap", "$.canvas.fixedLayout")]
    [InlineData("missing-info", "$.canvas.fixedLayout.infoBarId")]
    [InlineData("negative-radius", "$.canvas.fixedLayout.photoCornerRadiusLogical")]
    [InlineData("large-radius", "$.canvas.fixedLayout.photoCornerRadiusLogical")]
    [InlineData("frame", "$.frame.top.type")]
    [InlineData("overlay", "$.overlays")]
    [InlineData("icon-path", "$.infoBars[0].items[0].assetId")]
    [InlineData("icon-size", "$.infoBars[0].items[0].heightLogical")]
    public void Validator_rejects_incoherent_fixed_layouts_and_icons(string change, string expectedPath) {
        var root = JsonNode.Parse(_serializer.Serialize(CreateTemplate()))!.AsObject();
        var layout = root["canvas"]!["fixedLayout"]!;
        switch (change) {
            case "version": root["formatVersion"] = 5; break;
            case "reference": root["canvas"]!["visualReference"] = "longEdge"; break;
            case "design-zero": layout["designWidth"] = 0; break;
            case "design-large": layout["designHeight"] = 10001; break;
            case "outside": layout["photoBounds"]!["x"] = 80; break;
            case "negative": layout["infoBounds"]!["y"] = -1; break;
            case "empty": layout["photoBounds"]!["height"] = 0; break;
            case "overlap": layout["infoBounds"]!["width"] = 60; break;
            case "missing-info": layout["infoBarId"] = "missing"; break;
            case "negative-radius": layout["photoCornerRadiusLogical"] = -1; break;
            case "large-radius": layout["photoCornerRadiusLogical"] = 500; break;
            case "frame": root["frame"]!["top"]!["type"] = "border"; break;
            case "overlay": root["overlays"]!.AsArray().Add(JsonSerializer.SerializeToNode(new TemplateOverlay {
                Id = "extra", Anchor = OverlayAnchor.Center, Width = 10, Height = 10, InfoBarId = "details",
            }, TemplateJsonSerializer.Options)); break;
            case "icon-path": root["infoBars"]![0]!["items"]![0]!["assetId"] = "icons/aperture.svg"; break;
            case "icon-size": root["infoBars"]![0]!["items"]![0]!["heightLogical"] = 0; break;
        }

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == expectedPath);
    }

    [Theory]
    [InlineData("photoBounds", "width")]
    [InlineData("infoBounds", "x")]
    public void Rectangle_constructor_parameters_cannot_be_omitted(string rectangle, string property) {
        var root = JsonNode.Parse(_serializer.Serialize(CreateTemplate()))!;
        root["canvas"]!["fixedLayout"]![rectangle]!.AsObject().Remove(property);

        Assert.Throws<JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void Oversized_decimal_rectangle_is_reported_without_arithmetic_overflow() {
        var root = JsonNode.Parse(_serializer.Serialize(CreateTemplate()))!;
        root["canvas"]!["fixedLayout"]!["photoBounds"]!["width"] = decimal.MaxValue;

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == "$.canvas.fixedLayout.photoBounds");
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
        Assert.Equal(18m, restored.BaseTemplateSnapshot.Canvas.FixedLayout!.PhotoCornerRadiusLogical);
        Assert.Equal("icon.aperture", Assert.IsType<IconInfoBarItem>(restored.BaseTemplateSnapshot.InfoBars[0].Items[0]).AssetId);
    }

    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    public void Old_v5_user_documents_keep_their_original_baseline_hash_and_version(string directory) {
        var loaded = new TemplateLoader(_serializer, _validator).LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "templates", directory, "template.json"));
        var storage = new UserTemplateSerializer();
        var document = storage.Create(Guid.NewGuid().ToString("N"), "Existing preset", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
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
        Assert.Equal(5, _serializer.Deserialize(_serializer.Serialize(loaded.Template)).FormatVersion);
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
            VisualReference = VisualReference.CanvasLongEdge,
            FixedLayout = new FixedCanvasLayout {
                DesignWidth = 1500, DesignHeight = 1000,
                PhotoBounds = new TemplatePercentRect(50, 10, 45, 80),
                InfoBounds = new TemplatePercentRect(5, 20, 40, 60),
                InfoBarId = "details", PhotoCornerRadiusLogical = 18,
            },
        },
        Frame = new FrameDefinition {
            Top = new FrameSideSpec { Type = FrameSideType.None },
            Right = new FrameSideSpec { Type = FrameSideType.None },
            Bottom = new FrameSideSpec { Type = FrameSideType.None },
            Left = new FrameSideSpec { Type = FrameSideType.None },
        },
        InfoBars = [new InfoBar {
            Id = "details",
            Items = [
                new IconInfoBarItem {
                    Id = "aperture-icon", Order = 0, Row = 0, Column = InfoBarColumn.Left,
                    AssetId = "icon.aperture", HeightLogical = 24, Optional = true,
                },
                new LogoInfoBarItem {
                    Id = "primary-logo", Order = 1, Row = 0, Column = InfoBarColumn.Right,
                    AssetId = "brand.sony", LogoHeightLogical = 45, TintColor = ArgbColor.Parse("#FFFFFFFF"),
                },
                new TextInfoBarItem {
                    Id = "aperture", Order = 0, Row = 1, Column = InfoBarColumn.Left,
                    Content = new TextContent { Segments = [new MetadataField { Source = "exposure.aperture", ValueFormat = "valueOnly" }] },
                    Font = new FontSpec { FontId = "font.pingfang-sc.regular", FontSizePt = 14 },
                },
            ],
        }],
    };
}
