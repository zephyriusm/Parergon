using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class SnapshotDefaultsTests {
    [Fact]
    public void Saved_defaults_override_the_current_application_defaults_without_changing_the_builder() {
        var template = LoadTemplateWithoutOptionalDefaults();
        var savedDefaults = CreateSavedDefaults();
        var currentDefaults = new BuiltInTemplateDefaults {
            BorderPercent = 1m,
            BorderColor = new ArgbColor(255, 0, 0, 0),
            Background = new BackgroundSettings {
                Mode = BackgroundMode.Black,
                Blur = NormalizedIntensity.FromPercent(90m),
                Shadow = NormalizedIntensity.FromPercent(80m),
            },
        };
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator(), currentDefaults);

        AssertDefaults(builder.Build(template, defaultsOverride: savedDefaults), savedDefaults);
        AssertDefaults(builder.Build(template), currentDefaults);
        AssertDefaults(
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template),
            BuiltInTemplateDefaults.Standard);
    }

    [Fact]
    public void Defaults_snapshot_has_independent_nested_values() {
        var defaults = CreateSavedDefaults();
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator(), defaults);

        var first = builder.DefaultsSnapshot;
        var second = builder.DefaultsSnapshot;

        Assert.NotSame(defaults, first);
        Assert.NotSame(defaults.Background, first.Background);
        Assert.NotSame(defaults.MetadataDefaults, first.MetadataDefaults);
        Assert.NotSame(first, second);
        Assert.NotSame(first.Background, second.Background);
        Assert.NotSame(first.MetadataDefaults, second.MetadataDefaults);
        Assert.Equal(defaults.BorderPercent, first.BorderPercent);
        Assert.Equal(defaults.BorderColor, first.BorderColor);
        Assert.Equal(defaults.Background, first.Background);
        Assert.Equal(defaults.MetadataDefaults.OnMissing, first.MetadataDefaults.OnMissing);
    }

    [Fact]
    public void Template_values_and_runtime_values_keep_precedence_over_saved_defaults() {
        var templatePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json");
        var template = new TemplateJsonSerializer().Deserialize(File.ReadAllText(templatePath));
        var defaults = CreateSavedDefaults();
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());

        var effective = builder.Build(template, new RuntimeTemplateOverrides {
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(65m),
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Percent = 4m },
            },
        }, defaults);

        Assert.Equal(4m, effective.Frame.Top.Percent);
        Assert.Equal(2m, effective.Frame.Right.Percent);
        Assert.Equal(new ArgbColor(255, 255, 255, 255), effective.Frame.Top.Color);
        Assert.Equal(BackgroundMode.White, effective.Background.Mode);
        Assert.Equal(NormalizedIntensity.FromPercent(65m), effective.Background.Blur);
        Assert.Equal(defaults.Background.Shadow, effective.Background.Shadow);
    }

    [Fact]
    public void Capability_targets_use_saved_defaults_for_omitted_and_matching_explicit_border_values() {
        var defaults = CreateSavedDefaults();
        var template = LoadTemplateWithoutOptionalDefaults(explicitTopPercent: defaults.BorderPercent);
        var capabilities = ResolveCapabilities(template, defaults);

        var width = Assert.Single(capabilities, capability => capability.PropertyKey is SidebarWidthKey);
        var blur = Assert.Single(capabilities, capability => capability.PropertyKey is BackgroundBlurKey);
        var shadow = Assert.Single(capabilities, capability => capability.PropertyKey is BackgroundShadowKey);

        Assert.Equal(CapabilityMode.Editable, width.Mode);
        Assert.Equal(defaults.BorderPercent, width.Target!.DefaultPercent);
        Assert.Equal(defaults.Background.Mode, blur.Target!.DefaultBackgroundMode);
        Assert.Equal(defaults.Background.Blur, blur.Target.DefaultBlurIntensity);
        Assert.Equal(defaults.Background.Shadow, shadow.Target!.DefaultShadowIntensity);
    }

    [Theory]
    [InlineData("sidebar")]
    [InlineData("blur")]
    [InlineData("shadow")]
    public void Editing_back_to_a_saved_default_removes_the_override_and_uses_the_saved_baseline(string property) {
        var template = LoadTemplateWithoutOptionalDefaults();
        var defaults = CreateSavedDefaults();
        var capabilities = ResolveCapabilities(template, defaults);
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            builder,
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
        var current = property switch {
            "sidebar" => new RuntimeTemplateOverrides {
                SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 3m },
            },
            "blur" => new RuntimeTemplateOverrides {
                BackgroundBlurOverride = NormalizedIntensity.FromPercent(90m),
            },
            _ => new RuntimeTemplateOverrides {
                BackgroundShadowOverride = NormalizedIntensity.FromPercent(80m),
            },
        };
        var command = property switch {
            "sidebar" => new PropertyEditCommand(
                new SidebarWidthKey(), new PercentageValue(defaults.BorderPercent)),
            "blur" => new PropertyEditCommand(
                new BackgroundBlurKey(), new NormalizedIntensityValue(defaults.Background.Blur)),
            _ => new PropertyEditCommand(
                new BackgroundShadowKey(), new NormalizedIntensityValue(defaults.Background.Shadow)),
        };

        var result = service.Apply(template, current, capabilities, 4, command, defaults);

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error);
        Assert.Equal(5, result.Revision);
        Assert.False(WatermarkResetService.HasWatermarkOverrides(result.CandidateOverrides!));
        AssertDefaults(result.CandidateEffectiveTemplate!, defaults);
        AssertDefaults(builder.Build(template), BuiltInTemplateDefaults.Standard);
    }

    [Fact]
    public void Applying_and_resetting_content_preserves_saved_background_and_border_defaults() {
        var template = LoadTemplateWithoutOptionalDefaults();
        var defaults = CreateSavedDefaults();
        var capabilities = ResolveCapabilities(template, defaults);
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var current = new RuntimeTemplateOverrides();
        var effective = builder.Build(template, current, defaults);
        var sourceCapabilities = capabilities.Where(capability => capability.PropertyKey is ContentSourceKey
            && capability.Mode != CapabilityMode.Hidden && capability.Target is not null).ToArray();
        var draft = new ContentSectionDraft {
            InfoBars = sourceCapabilities.GroupBy(capability => capability.Target!.InfoBarId).Select(group => {
                var infoBar = template.InfoBars.Single(bar => bar.Id == group.Key);
                return new ContentInfoBarDraft {
                    InfoBarId = group.Key!, DisplayName = group.Key!,
                    DefaultSeparator = new SeparatorOverride(SeparatorOverrideMode.Explicit, " ~ "),
                    Slots = group.Select(capability => {
                        var target = capability.Target!;
                        var resolved = EffectiveTextTargetLookup.Find(effective, target)!.Value;
                        return new ContentSlotDraft {
                            Target = new WatermarkPropertyTarget(target.InfoBarId, target.ItemId, target.CombinationItemId, target.LeafId),
                            Content = TextContentUtilities.Clone(resolved.Content), Mode = ContentMode.Standard,
                            Separator = ContentSeparatorPolicyResolver.ResolveSlotPolicyForInspector(infoBar, target.DefaultContent!, null, null),
                            IsActive = resolved.IsActive,
                        };
                    }).ToList(),
                };
            }).ToList(),
        };
        var service = new ContentSectionEditService(new WatermarkOverrideReducer(), builder);

        var applied = service.ApplyContentSection(template, current, effective, capabilities, 6, draft, defaults);

        Assert.True(applied.Status == ContentSectionEditStatus.Committed, applied.Error);
        AssertDefaults(applied.CandidateEffectiveTemplate!, defaults);
        var reset = service.ResetContentSection(template, applied.CandidateOverrides!, 7, defaults);
        Assert.True(reset.Status == ContentSectionEditStatus.Committed, reset.Error);
        AssertDefaults(reset.CandidateEffectiveTemplate!, defaults);
        Assert.False(ContentSectionEditService.HasContentSectionOverrides(template, reset.CandidateOverrides!));
        AssertDefaults(builder.Build(template), BuiltInTemplateDefaults.Standard);
    }

    [Fact]
    public void Resetting_watermark_restores_saved_defaults_without_changing_application_defaults() {
        var template = LoadTemplateWithoutOptionalDefaults();
        var defaults = CreateSavedDefaults();
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var current = new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Black,
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(90m),
            BackgroundShadowOverride = NormalizedIntensity.FromPercent(80m),
            SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 3m },
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Color = new ArgbColor(255, 0, 0, 0) },
            },
        };

        var result = new WatermarkResetService(builder).ResetWatermark(template, current, 9, defaults);

        Assert.True(result.Status == WatermarkResetStatus.Committed, result.Error);
        Assert.Equal(10, result.Revision);
        AssertDefaults(result.CandidateEffectiveTemplate!, defaults);
        Assert.True(WatermarkResetService.HasWatermarkOverrides(current));
        AssertDefaults(builder.Build(template), BuiltInTemplateDefaults.Standard);
    }

    private static BuiltInTemplateDefaults CreateSavedDefaults() {
        return new BuiltInTemplateDefaults {
            BorderPercent = 7m,
            BorderColor = new ArgbColor(255, 20, 40, 60),
            Background = new BackgroundSettings {
                Mode = BackgroundMode.Blurry,
                Blur = NormalizedIntensity.FromPercent(23m),
                Shadow = NormalizedIntensity.FromPercent(41m),
            },
        };
    }

    private static WatermarkTemplate LoadTemplateWithoutOptionalDefaults(decimal? explicitTopPercent = null) {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json");
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json.Remove("background");
        foreach (var property in json["frame"]!.AsObject()) {
            var side = property.Value!.AsObject();
            if (side["type"]!.GetValue<string>() == "border") {
                side.Remove("percent");
                side.Remove("color");
            }
        }

        if (explicitTopPercent is not null) {
            json["frame"]!["top"]!["percent"] = explicitTopPercent.Value;
        }

        return new TemplateJsonSerializer().Deserialize(json.ToJsonString());
    }

    private static ResolvedCapabilitySet ResolveCapabilities(
        WatermarkTemplate template,
        BuiltInTemplateDefaults defaults) {
        var directory = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera");
        var loaded = new CapabilityLoader().Load(directory);
        Assert.Equal(CapabilityLoadStatus.Success, loaded.Status);
        // This synthetic template omits its background and exercises a saved
        // Blurry default, so its test capabilities must allow that mode.
        var definitions = loaded.Definitions.Select(definition =>
            definition.PropertyKey is BackgroundModeKey
                ? definition with { AllowedBackgroundModes = [BackgroundMode.White, BackgroundMode.Blurry, BackgroundMode.Black] }
                : definition).ToArray();
        return new CapabilityResolver(new WatermarkPropertySupportRegistry(), defaults)
            .Resolve(template, definitions);
    }

    private static void AssertDefaults(EffectiveTemplate effective, BuiltInTemplateDefaults defaults) {
        Assert.Equal(defaults.Background, effective.Background);
        foreach (var side in new[] { CanvasSide.Top, CanvasSide.Right, CanvasSide.Left }) {
            var border = effective.Frame.GetSide(side);
            Assert.Equal(defaults.BorderPercent, border.Percent);
            Assert.Equal(defaults.BorderPercent, border.TemplatePercent);
            Assert.Equal(defaults.BorderColor, border.Color);
        }
    }
}
