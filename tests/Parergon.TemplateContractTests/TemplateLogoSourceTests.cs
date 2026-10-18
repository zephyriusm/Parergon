using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateLogoActivityTests {
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Inactive_optional_items_default_both_slots_to_none_in_every_supported_version(int version) {
        var template = CreateTemplate(version: version);
        Assert.Empty(new WatermarkTemplateValidator().Validate(template));

        var effective = CreateBuilder().Build(template);
        var logos = Assert.Single(effective.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>().ToArray();

        Assert.Equal(2, logos.Length);
        Assert.All(logos, logo => {
            Assert.IsType<NoneLogoSource>(logo.ConfiguredSource);
            Assert.False(logo.IsActive);
        });
        Assert.All(Assert.Single(template.InfoBars).Items.OfType<LogoInfoBarItem>(), logo => {
            Assert.True(logo.Optional);
            Assert.False(logo.Active);
        });
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    public void Active_items_default_primary_to_auto_and_secondary_to_its_asset(int version, bool optional) {
        var template = CreateTemplate(primaryActive: true, secondaryActive: true,
            primaryOptional: optional, secondaryOptional: optional, secondaryAssetId: "brand.nikon", version: version);
        Assert.Empty(new WatermarkTemplateValidator().Validate(template));

        var logos = Assert.Single(CreateBuilder().Build(template).InfoBars).Items.OfType<EffectiveLogoInfoBarItem>().ToArray();
        var primary = logos.Single(item => item.Id == "primary-logo");
        var secondary = logos.Single(item => item.Id == "secondary-logo");

        Assert.True(primary.IsActive);
        Assert.IsType<AutoLogoSource>(primary.ConfiguredSource);
        Assert.True(secondary.IsActive);
        Assert.Equal(LogoSource.Registered("brand.nikon"), secondary.ConfiguredSource);
        Assert.Equal("brand.nikon", secondary.AssetId);
    }

    [Fact]
    public void Template_round_trip_preserves_activity_and_contains_no_source_field() {
        var serializer = new TemplateJsonSerializer();
        var json = serializer.Serialize(CreateTemplate(primaryAssetId: "brand.lumix", secondaryAssetId: "brand.nikon"));
        var template = serializer.Deserialize(json);
        var effective = CreateBuilder().Build(template);
        var logos = Assert.Single(effective.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>().ToArray();

        Assert.All(logos, logo => {
            Assert.IsType<NoneLogoSource>(logo.ConfiguredSource);
            Assert.False(logo.IsActive);
        });
        Assert.Equal("brand.lumix", logos.Single(item => item.Id == "primary-logo").AssetId);
        Assert.Equal("brand.nikon", logos.Single(item => item.Id == "secondary-logo").AssetId);
        Assert.All(Assert.Single(template.InfoBars).Items.OfType<LogoInfoBarItem>(), logo => {
            Assert.True(logo.Optional);
            Assert.False(logo.Active);
        });
        Assert.DoesNotContain("\"source\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(5, "{\"type\":\"none\"}")]
    [InlineData(6, "{\"type\":\"auto\"}")]
    [InlineData(7, "{\"type\":\"registered\",\"assetId\":\"brand.nikon\"}")]
    [InlineData(7, "null")]
    public void Template_source_field_is_rejected_as_an_unknown_property(int version, string sourceJson) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(CreateTemplate(version: version)))!;
        root["infoBars"]![0]!["items"]![0]!["source"] = JsonNode.Parse(sourceJson);

        Assert.Throws<JsonException>(() => serializer.Deserialize(root.ToJsonString()));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Active_secondary_slot_requires_a_registered_asset(int version) {
        var template = CreateTemplate(secondaryActive: true, version: version);

        Assert.Contains(new WatermarkTemplateValidator().Validate(template),
            error => error.Path == "$.infoBars[0].items[1].assetId");
        Assert.Throws<ArgumentException>(() => CreateBuilder().Build(template));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Required_logo_items_cannot_be_inactive(int slotValue) {
        var template = slotValue == 1
            ? CreateTemplate(primaryOptional: false)
            : CreateTemplate(secondaryOptional: false);

        Assert.Contains(new WatermarkTemplateValidator().Validate(template),
            error => error.Path == $"$.infoBars[0].items[{slotValue - 1}].active");
        Assert.Throws<ArgumentException>(() => CreateBuilder().Build(template));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Legacy_activity_override_can_enable_an_assetless_primary_as_auto(int version) {
        var template = CreateTemplate(version: version);
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "logos",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "primary-logo", Active = true }],
            }],
        };
        var primary = Assert.Single(CreateBuilder().Build(template).InfoBars).Items
            .OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == "primary-logo");

        Assert.False(primary.IsActive);
        primary = Assert.Single(CreateBuilder().Build(template, overrides).InfoBars).Items
            .OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == "primary-logo");
        Assert.True(primary.IsActive);
        Assert.IsType<AutoLogoSource>(primary.ConfiguredSource);
        Assert.Null(primary.AssetId);
        Assert.Null(primary.RuntimeAssetId);
    }

    [Fact]
    public void Legacy_activity_override_can_enable_secondary_with_its_template_asset() {
        var template = CreateTemplate(secondaryAssetId: "brand.nikon");
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "logos",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "secondary-logo", Active = true }],
            }],
        };
        var secondary = Assert.Single(CreateBuilder().Build(template, overrides).InfoBars).Items
            .OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == "secondary-logo");

        Assert.True(secondary.IsActive);
        Assert.Equal(LogoSource.Registered("brand.nikon"), secondary.ConfiguredSource);
        Assert.Null(secondary.RuntimeAssetId);
    }

    [Fact]
    public void Legacy_activity_override_rejects_enabling_an_assetless_secondary() {
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "logos",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "secondary-logo", Active = true }],
            }],
        };

        Assert.Throws<ArgumentException>(() => CreateBuilder().Build(CreateTemplate(), overrides));
    }

    [Fact]
    public void Legacy_activity_override_hides_the_primary_auto_default() {
        var template = CreateTemplate(primaryActive: true);
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "logos",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "primary-logo", Active = false }],
            }],
        };
        var primary = Assert.Single(CreateBuilder().Build(template, overrides).InfoBars).Items
            .OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == "primary-logo");

        Assert.False(primary.IsActive);
        Assert.IsType<NoneLogoSource>(primary.ConfiguredSource);
    }

    [Theory]
    [InlineData(1, "none")]
    [InlineData(2, "none")]
    [InlineData(1, "registered")]
    [InlineData(2, "registered")]
    [InlineData(1, "enabled")]
    [InlineData(2, "enabled")]
    public void Source_edits_replace_legacy_activity_without_changing_other_slot_or_size(int slotValue, string selection) {
        var template = CreateTemplate(secondaryAssetId: "brand.nikon");
        var capabilities = ResolveCapabilities(template);
        var slot = slotValue == 1 ? LogoSlot.Logo1 : LogoSlot.Logo2;
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "logos", LogoScalePercent = 25m,
                Items = [
                    new InfoBarItemRuntimeOverride { ItemId = "primary-logo", Active = true },
                    new InfoBarItemRuntimeOverride { ItemId = "secondary-logo", Active = true },
                ],
            }],
        };
        var before = Assert.Single(CreateBuilder().Build(template, current).InfoBars).Items.OfType<EffectiveLogoInfoBarItem>().ToArray();
        Assert.All(before, logo => Assert.True(logo.IsActive));
        Assert.Equal(LogoSource.Auto, before.Single(item => item.Id == "primary-logo").ConfiguredSource);
        Assert.Equal(LogoSource.Registered("brand.nikon"), before.Single(item => item.Id == "secondary-logo").ConfiguredSource);
        var source = selection switch {
            "none" => LogoSource.None,
            "enabled" => slotValue == 1 ? LogoSource.Auto : LogoSource.Registered("brand.nikon"),
            _ => LogoSource.Registered("brand.lumix"),
        };

        var result = CreateEdits().Apply(template, current, capabilities, 3,
            new PropertyEditCommand(new LogoSourceKey(slot), new LogoSourceValue(source)));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        var infoBar = Assert.Single(result.CandidateOverrides!.InfoBars);
        Assert.Equal(25m, infoBar.LogoScalePercent);
        var remainingLegacy = Assert.Single(infoBar.Items);
        Assert.NotEqual(LogoSlotResolver.GetCanonicalItemId(slot), remainingLegacy.ItemId);
        Assert.True(remainingLegacy.Active);
        if (selection == "none") {
            Assert.Empty(result.CandidateOverrides.Logos);
        }
        else {
            var selected = Assert.Single(result.CandidateOverrides.Logos);
            Assert.Equal(slot, selected.Slot);
            Assert.Equal(source, selected.Source);
        }
        var after = Assert.Single(result.CandidateEffectiveTemplate!.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>().ToArray();
        var changed = after.Single(item => item.Id == LogoSlotResolver.GetCanonicalItemId(slot));
        Assert.Equal(source, changed.ConfiguredSource);
        Assert.Equal(selection != "none", changed.IsActive);
        Assert.True(after.Single(item => item.Id != changed.Id).IsActive);
        Assert.Equal(2, Assert.Single(current.InfoBars).Items.Count);
        Assert.Empty(current.Logos);
    }

    [Fact]
    public void An_editable_none_default_requires_the_none_option_to_be_allowed() {
        Assert.Throws<CapabilityResolutionException>(() => new CapabilityResolver().Resolve(CreateTemplate(), [
            new CapabilityDefinition {
                PropertyKey = new LogoSourceKey(LogoSlot.Logo1), Mode = CapabilityMode.Editable,
                AllowAuto = true, AllowNone = false,
            },
        ]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task None_defaults_keep_both_source_editors_and_the_size_slider_usable(int slotValue) =>
        AvaloniaTestRuntime.RunAsync(() => {
            var template = CreateTemplate();
            var capabilities = ResolveCapabilities(template);
            var current = new RuntimeTemplateOverrides();
            var effective = CreateBuilder().Build(template, current);
            var edits = CreateEdits();
            var slot = slotValue == 1 ? LogoSlot.Logo1 : LogoSlot.Logo2;
            LogoEditorViewModel? editor = null;
            editor = new LogoEditorViewModel(new LogoRegistry(), (selectedSlot, selectedSource) => {
                var result = edits.Apply(template, current, capabilities, 0,
                    new PropertyEditCommand(new LogoSourceKey(selectedSlot), new LogoSourceValue(selectedSource)));
                Assert.Equal(PropertyEditStatus.Committed, result.Status);
                current = result.CandidateOverrides!;
                effective = result.CandidateEffectiveTemplate!;
                editor!.Configure(effective, capabilities);
            });
            using (editor) {
                editor.Configure(effective, capabilities);
                Assert.True(editor.IsVisible);
                Assert.Equal(2, editor.Slots.Count);
                Assert.True(editor.HasLogo1);
                Assert.True(editor.HasLogo2);
                Assert.Contains(editor.Logo1!.Options, option => option.Source is AutoLogoSource);
                Assert.DoesNotContain(editor.Logo2!.Options, option => option.Source is AutoLogoSource);
                Assert.True(editor.SizeEditor.IsEditable);
                Assert.IsType<LogoSizeKey>(editor.SizeEditor.PropertyKey);
                Assert.Equal(0d, editor.SizeEditor.Value);
                Assert.All(editor.Slots, item => {
                    Assert.True(item.IsEditable);
                    Assert.IsType<NoneLogoSource>(item.SelectedOption!.Source);
                });

                var selected = editor.Slots.Single(item => item.Slot == slot);
                selected.SelectedOption = selected.Options.Single(option => option.Source == LogoSource.Registered("brand.nikon"));

                var logo = Assert.Single(effective.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>()
                    .Single(item => item.Id == LogoSlotResolver.GetCanonicalItemId(slot));
                Assert.True(logo.IsActive);
                Assert.Equal(LogoSource.Registered("brand.nikon"), logo.ConfiguredSource);
                Assert.True(editor.SizeEditor.IsEditable);
            }
        });

    [Theory]
    [InlineData(CapabilityMode.Fixed, true)]
    [InlineData(CapabilityMode.Hidden, false)]
    public Task Inactive_defaults_preserve_the_declared_source_editor_mode(CapabilityMode mode, bool visible) =>
        AvaloniaTestRuntime.RunAsync(() => {
            var template = CreateTemplate();
            var capabilities = new CapabilityResolver().Resolve(template, [
                new CapabilityDefinition { PropertyKey = new LogoSourceKey(LogoSlot.Logo1), Mode = mode, AllowNone = true },
                new CapabilityDefinition { PropertyKey = new LogoSourceKey(LogoSlot.Logo2), Mode = mode, AllowNone = true },
            ]);
            using var editor = new LogoEditorViewModel(new LogoRegistry(), (_, _) => Assert.Fail("Fixed slots must not submit edits."));

            editor.Configure(CreateBuilder().Build(template), capabilities);

            Assert.Equal(visible, editor.IsVisible);
            Assert.Equal(visible ? 2 : 0, editor.Slots.Count);
            Assert.All(editor.Slots, item => {
                Assert.False(item.IsEditable);
                Assert.IsType<NoneLogoSource>(item.SelectedOption!.Source);
            });
        });

    [Fact]
    public void Primary_can_switch_from_none_to_auto_and_back_without_retaining_a_source_override() {
        var template = CreateTemplate();
        var capabilities = ResolveCapabilities(template);
        var edits = CreateEdits();
        var selected = edits.Apply(template, new RuntimeTemplateOverrides(), capabilities, 0,
            new PropertyEditCommand(new LogoSourceKey(LogoSlot.Logo1), new LogoSourceValue(LogoSource.Auto)));

        Assert.Equal(PropertyEditStatus.Committed, selected.Status);
        Assert.IsType<AutoLogoSource>(Assert.Single(selected.CandidateOverrides!.Logos).Source);
        var primary = Assert.Single(selected.CandidateEffectiveTemplate!.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>()
            .Single(item => item.Id == "primary-logo");
        Assert.True(primary.IsActive);
        Assert.IsType<AutoLogoSource>(primary.ConfiguredSource);

        var reset = edits.Apply(template, selected.CandidateOverrides, capabilities, selected.Revision!.Value,
            new PropertyEditCommand(new LogoSourceKey(LogoSlot.Logo1), new LogoSourceValue(LogoSource.None)));

        Assert.Equal(PropertyEditStatus.Committed, reset.Status);
        Assert.Empty(reset.CandidateOverrides!.Logos);
        Assert.All(Assert.Single(reset.CandidateEffectiveTemplate!.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>(),
            logo => Assert.False(logo.IsActive));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Selecting_the_template_none_default_removes_only_that_slots_source_override(int slotValue) {
        var template = CreateTemplate();
        var capabilities = ResolveCapabilities(template);
        var slot = slotValue == 1 ? LogoSlot.Logo1 : LogoSlot.Logo2;
        var current = SelectedOverrides();
        var result = CreateEdits().Apply(template, current, capabilities, 11,
            new PropertyEditCommand(new LogoSourceKey(slot), new LogoSourceValue(LogoSource.None)));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(12L, result.Revision);
        var remaining = Assert.Single(result.CandidateOverrides!.Logos);
        Assert.NotEqual(slot, remaining.Slot);
        Assert.Equal(25m, Assert.Single(result.CandidateOverrides.InfoBars).LogoScalePercent);
        Assert.Equal(2, current.Logos.Count);
        var reset = Assert.Single(result.CandidateEffectiveTemplate!.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>()
            .Single(item => item.Id == LogoSlotResolver.GetCanonicalItemId(slot));
        Assert.IsType<NoneLogoSource>(reset.ConfiguredSource);
        Assert.False(reset.IsActive);
        Assert.Equal(LogoSource.None, capabilities.Single(item => item.PropertyKey == new LogoSourceKey(slot)).Target!.DefaultLogoSource);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Restoring_a_registered_template_default_clears_only_its_override_and_renders_the_default_asset(bool hideFirst) {
        var template = CreateTemplate(secondaryActive: true, secondaryAssetId: "brand.nikon");
        var capabilities = ResolveCapabilities(template);
        var edits = CreateEdits();
        var current = new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1, InfoBarId = "logos", ItemId = "primary-logo", Source = LogoSource.Registered("brand.nikon"),
            }],
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "logos", LogoScalePercent = 25m }],
        };
        var selected = edits.Apply(template, current, capabilities, 0,
            new PropertyEditCommand(new LogoSourceKey(LogoSlot.Logo2),
                new LogoSourceValue(hideFirst ? LogoSource.None : LogoSource.Registered("brand.lumix"))));

        Assert.Equal(PropertyEditStatus.Committed, selected.Status);
        var changed = Assert.Single(selected.CandidateEffectiveTemplate!.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>()
            .Single(item => item.Id == "secondary-logo");
        Assert.Equal(!hideFirst, changed.IsActive);
        var changedPlan = BuildPlan(selected.CandidateEffectiveTemplate);
        if (hideFirst) {
            Assert.DoesNotContain(changedPlan.Items, item => item.Id == "secondary-logo");
        }
        else {
            Assert.Equal("brand.lumix", changedPlan.Items.OfType<ResolvedLogoInfoBarItem>()
                .Single(item => item.Id == "secondary-logo").Logo.AssetId);
        }

        var restored = edits.Apply(template, selected.CandidateOverrides!, capabilities, selected.Revision!.Value,
            new PropertyEditCommand(new LogoSourceKey(LogoSlot.Logo2), new LogoSourceValue(LogoSource.Registered("brand.nikon"))));

        Assert.Equal(PropertyEditStatus.Committed, restored.Status);
        Assert.Equal(LogoSlot.Logo1, Assert.Single(restored.CandidateOverrides!.Logos).Slot);
        Assert.Equal(25m, Assert.Single(restored.CandidateOverrides.InfoBars).LogoScalePercent);
        var secondary = Assert.Single(restored.CandidateEffectiveTemplate!.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>()
            .Single(item => item.Id == "secondary-logo");
        Assert.True(secondary.IsActive);
        Assert.Equal(LogoSource.Registered("brand.nikon"), secondary.ConfiguredSource);
        Assert.Equal("brand.nikon", secondary.AssetId);
        Assert.Equal("brand.nikon", BuildPlan(restored.CandidateEffectiveTemplate).Items.OfType<ResolvedLogoInfoBarItem>()
            .Single(item => item.Id == "secondary-logo").Logo.AssetId);
    }

    [Fact]
    public void User_template_round_trip_keeps_none_defaults_separate_from_user_sources_and_size() {
        var template = CreateTemplate();
        var overrides = SelectedOverrides();
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Default hidden logos", template.Id,
            template, ResolveCapabilities(template), BuiltInTemplateDefaults.Standard, overrides,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        var restored = serializer.Deserialize(serializer.Serialize(document));
        Assert.All(Assert.Single(restored.BaseTemplateSnapshot.InfoBars).Items.OfType<LogoInfoBarItem>(), logo => {
            Assert.True(logo.Optional);
            Assert.False(logo.Active);
        });
        Assert.DoesNotContain("\"source\"", new TemplateJsonSerializer().Serialize(restored.BaseTemplateSnapshot), StringComparison.Ordinal);
        Assert.Equal(2, restored.SavedOverrides.Logos.Count);
        Assert.All(restored.SavedOverrides.Logos, logo => Assert.Equal(LogoSource.Registered("brand.nikon"), logo.Source));
        Assert.Equal(25m, Assert.Single(restored.SavedOverrides.InfoBars).LogoScalePercent);
        Assert.Equal(0m, Assert.Single(restored.BaseTemplateSnapshot.InfoBars).LogoScalePercent);
        var effective = CreateBuilder().Build(restored.BaseTemplateSnapshot, restored.SavedOverrides);
        Assert.All(Assert.Single(effective.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>(), logo => Assert.True(logo.IsActive));
        var defaults = CreateBuilder().Build(restored.BaseTemplateSnapshot);
        Assert.All(Assert.Single(defaults.InfoBars).Items.OfType<EffectiveLogoInfoBarItem>(), logo => Assert.False(logo.IsActive));
        Assert.All(serializer.ResolveCapabilities(restored).Where(item => item.PropertyKey is LogoSourceKey),
            capability => Assert.IsType<NoneLogoSource>(capability.Target!.DefaultLogoSource));
    }

    private static WatermarkTemplate CreateTemplate(
        bool primaryActive = false,
        bool secondaryActive = false,
        bool primaryOptional = true,
        bool secondaryOptional = true,
        string? primaryAssetId = null,
        string? secondaryAssetId = null,
        int version = 7) => new() {
        FormatVersion = version, Id = "default-hidden-logos", Name = "Default hidden logos",
        Canvas = new CanvasDefinition { CoordinateSystem = CoordinateSystem.Percent, VisualReference = VisualReference.LongEdge },
        Frame = new FrameDefinition {
            Top = new FrameSideSpec { Type = FrameSideType.None },
            Right = new FrameSideSpec { Type = FrameSideType.None },
            Bottom = new FrameSideSpec { Type = FrameSideType.InfoBar, Percent = 20m, InfoBarId = "logos" },
            Left = new FrameSideSpec { Type = FrameSideType.None },
        },
        InfoBars = [new InfoBar {
            Id = "logos", AutoForeground = version >= 6, DefaultFontId = "font.source-han-sans-sc.regular",
            LogoScalePercent = version >= 7 ? 0m : null,
            Items = [
                new LogoInfoBarItem {
                    Id = "primary-logo", Order = 100, Row = 0, Column = InfoBarColumn.Left,
                    Optional = primaryOptional, Active = primaryActive, AssetId = primaryAssetId,
                    LogoHeightLogical = version < 7 ? 20m : null,
                },
                new LogoInfoBarItem {
                    Id = "secondary-logo", Order = 200, Row = 0, Column = InfoBarColumn.Left,
                    Optional = secondaryOptional, Active = secondaryActive, AssetId = secondaryAssetId,
                    LogoHeightLogical = version < 7 ? 20m : null,
                },
                new TextInfoBarItem {
                    Id = "caption", Order = 100, Row = 0, Column = InfoBarColumn.Right,
                    Content = new TextContent { Segments = [new LiteralText { Value = "Camera metadata" }] },
                    Font = new FontSpec { FontId = "font.source-han-sans-sc.regular", FontSizePt = 12m },
                },
            ],
        }],
    };

    private static RuntimeTemplateOverrides SelectedOverrides() => new() {
        Logos = [
            new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1, InfoBarId = "logos", ItemId = "primary-logo", Source = LogoSource.Registered("brand.nikon"),
            },
            new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo2, InfoBarId = "logos", ItemId = "secondary-logo", Source = LogoSource.Registered("brand.nikon"),
            },
        ],
        InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "logos", LogoScalePercent = 25m }],
    };

    private static ResolvedCapabilitySet ResolveCapabilities(WatermarkTemplate template) => new CapabilityResolver().Resolve(template, [
        new CapabilityDefinition { PropertyKey = new LogoSourceKey(LogoSlot.Logo1), Mode = CapabilityMode.Editable, AllowAuto = true, AllowNone = true },
        new CapabilityDefinition { PropertyKey = new LogoSourceKey(LogoSlot.Logo2), Mode = CapabilityMode.Editable, AllowAuto = false, AllowNone = true },
    ]);

    private static EffectiveTemplateBuilder CreateBuilder() => new(new WatermarkTemplateValidator());

    private static WatermarkPropertyEditService CreateEdits() => new(new WatermarkOverrideReducer(), CreateBuilder(),
        new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));

    private static ResolvedInfoBarRenderPlan BuildPlan(EffectiveTemplate effective) {
        var registry = new LogoRegistry();
        var infoBar = Assert.Single(effective.InfoBars);
        var placement = new ResolvedInfoBarPlacement("test", infoBar.Id, infoBar,
            new PixelRect(0, 0, 4000, 1000), 1000, 1000, 1d);
        var builder = new InfoBarPlanBuilder(new MetadataTextResolver(), new FontRegistry(), registry,
            new LogoBrandResolver(registry), new InfoBarGridResolver(), new StubTextMeasurementService());
        return Assert.Single(builder.CreateContentPlans(effective, [placement], new ImageMetadata(), new VisualScale(1000)).Plans);
    }
}
