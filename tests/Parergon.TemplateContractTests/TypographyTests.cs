using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TypographyTests {
    [Fact]
    public void Typography_editor_contains_only_the_selected_real_text_target() {
        var loaded = LoadClassicWithCapabilities();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, new RuntimeTemplateOverrides());
        using var editor = new TypographyEditorViewModel(
            new FontRegistry(),
            static _ => { });

        editor.Configure(effective, loaded.Capabilities);

        var primary = Assert.Single(editor.Targets);
        Assert.Equal(new WatermarkPropertyTarget("bottom-info", "lens-model"), primary.Target);

        var captionTarget = new WatermarkPropertyTarget(
            "bottom-info",
            CombinationItemId: "shooting-metadata",
            LeafId: "shoot-time");
        editor.Configure(effective, loaded.Capabilities, captionTarget);

        var caption = Assert.Single(editor.Targets);
        Assert.Equal(captionTarget, caption.Target);
        Assert.True(caption.IsColorVisible);
        Assert.NotNull(caption.ColorEditor);
    }

    [Fact]
    public void Font_size_editor_rejects_values_that_do_not_match_capability_step() {
        PropertyEditCommand? submitted = null;
        var target = new WatermarkPropertyTarget("bottom-info", "lens-model");
        using var editor = new FontSizeEditorViewModel(command => submitted = command);
        editor.Configure(
            new ResolvedCapability {
                PropertyKey = new TypographyFontSizeKey(),
                Mode = CapabilityMode.Editable,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.InfoBarItem,
                    ItemKind = CapabilityItemKind.Text,
                    InfoBarId = "bottom-info",
                    ItemId = "lens-model",
                    DefaultContent = new TextContent {
                        Segments = [new LiteralText { Value = "default" }],
                    },
                    DefaultFontId = "font.montserrat.bold",
                    DefaultFontSizePt = 12m,
                },
                Minimum = 6m,
                Maximum = 72m,
                Step = 1m,
            },
            12m,
            target);

        editor.Text = "12.5 pt";
        editor.Commit();
        Assert.Null(submitted);
        Assert.Contains("step", editor.Error!, StringComparison.OrdinalIgnoreCase);

        editor.Text = "13 pt";
        editor.Commit();
        Assert.Equal(13m, Assert.IsType<FontSizePtValue>(submitted!.Value).FontSizePt);
    }

    [Fact]
    public void Font_size_option_uses_the_point_label_when_rendered_as_combo_box_text() {
        var option = new FontSizeOptionViewModel(12m);

        Assert.Equal("12 pt", option.ToString());
    }

    [Fact]
    public void Classic_capabilities_resolve_typography_for_each_text_target() {
        var result = LoadClassicWithCapabilities();
        var fontCapabilities = result.Capabilities
            .Where(capability => capability.PropertyKey is TypographyFontKey)
            .ToArray();
        var sizeCapabilities = result.Capabilities
            .Where(capability => capability.PropertyKey is TypographyFontSizeKey)
            .ToArray();
        var colorCapabilities = result.Capabilities
            .Where(capability => capability.PropertyKey is TextColorKey)
            .ToArray();

        Assert.Equal(
            ["Primary", "Secondary", "Details", "Caption"],
            fontCapabilities.Select(capability => capability.DisplayName!).ToArray());
        Assert.Equal(4, sizeCapabilities.Length);
        Assert.Equal(4, colorCapabilities.Length);
        Assert.All(colorCapabilities, capability => {
            Assert.Equal(CapabilityMode.Editable, capability.Mode);
            Assert.NotNull(capability.Target);
        });
        Assert.All(fontCapabilities, capability => {
            Assert.Equal(CapabilityMode.Editable, capability.Mode);
            Assert.NotNull(capability.Target);
            Assert.Null(capability.AllowedFontIds);
        });
        Assert.All(sizeCapabilities, capability => {
            Assert.Equal(6m, capability.Minimum);
            Assert.Equal(72m, capability.Maximum);
            Assert.Equal(1m, capability.Step);
        });

        var primary = Assert.Single(fontCapabilities, capability =>
            capability.Target?.ItemId == "lens-model");
        Assert.Equal("bottom-info", primary.Target!.InfoBarId);
        Assert.Equal("font.montserrat.bold", primary.Target.DefaultFontId);
        Assert.Equal(12m, primary.Target.DefaultFontSizePt);
    }

    [Fact]
    public void Typography_item_edits_preserve_content_and_reset_sparsely() {
        var template = LoadClassic();
        var target = new WatermarkPropertyTarget("bottom-info", "lens-model");
        var capability = ItemCapability(
            new TypographyFontKey(),
            target,
            "font.montserrat.bold",
            12m);
        var service = CreateService();
        var current = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Items = [
                        new InfoBarItemRuntimeOverride {
                            ItemId = "lens-model",
                            ContentOverride = new TextContent {
                                Segments = [new LiteralText { Value = "NIKKOR" }],
                            },
                        },
                    ],
                },
            ],
        };

        var fontResult = service.Apply(
            template,
            current,
            new ResolvedCapabilitySet([capability]),
            5,
            new PropertyEditCommand(
                new TypographyFontKey(),
                new FontIdValue("font.source-han-sans-sc.bold"),
                target));

        Assert.Equal(PropertyEditStatus.Committed, fontResult.Status);
        Assert.Equal(PreviewImpact.Composition, fontResult.PreviewImpact);
        var fontCandidate = Assert.Single(fontResult.CandidateOverrides!.InfoBars);
        var fontItem = Assert.Single(fontCandidate.Items);
        Assert.Equal("font.source-han-sans-sc.bold", fontItem.FontId);
        Assert.Null(fontItem.FontSizePt);
        Assert.Equal("NIKKOR", Assert.IsType<LiteralText>(
            Assert.Single(fontItem.ContentOverride!.Segments)).Value);

        var sizeCapability = ItemCapability(
            new TypographyFontSizeKey(),
            target,
            "font.montserrat.bold",
            12m);
        var sizeResult = service.Apply(
            template,
            fontResult.CandidateOverrides,
            new ResolvedCapabilitySet([sizeCapability]),
            fontResult.Revision!.Value,
            new PropertyEditCommand(
                new TypographyFontSizeKey(),
                new FontSizePtValue(18m),
                target));

        Assert.Equal(PropertyEditStatus.Committed, sizeResult.Status);
        var sizedItem = Assert.Single(Assert.Single(sizeResult.CandidateOverrides!.InfoBars).Items);
        Assert.Equal("font.source-han-sans-sc.bold", sizedItem.FontId);
        Assert.Equal(18m, sizedItem.FontSizePt);

        var effectiveItem = Assert.IsType<EffectiveTextInfoBarItem>(
            sizeResult.CandidateEffectiveTemplate!.InfoBars
                .Single(infoBar => infoBar.Id == "bottom-info")
                .Items
                .Single(item => item.Id == "lens-model"));
        Assert.Equal("font.source-han-sans-sc.bold", effectiveItem.Font.FontId);
        Assert.Equal(18m, effectiveItem.Font.FontSizePt);
        Assert.Equal("NIKKOR", Assert.IsType<LiteralText>(
            Assert.Single(effectiveItem.Content.Segments)).Value);

        var resetFont = service.Apply(
            template,
            sizeResult.CandidateOverrides,
            new ResolvedCapabilitySet([capability]),
            sizeResult.Revision!.Value,
            new PropertyEditCommand(
                new TypographyFontKey(),
                new FontIdValue("font.montserrat.bold"),
                target));

        Assert.Equal(PropertyEditStatus.Committed, resetFont.Status);
        var afterFontReset = Assert.Single(Assert.Single(resetFont.CandidateOverrides!.InfoBars).Items);
        Assert.Null(afterFontReset.FontId);
        Assert.Equal(18m, afterFontReset.FontSizePt);
        Assert.NotNull(afterFontReset.ContentOverride);

        var resetSize = service.Apply(
            template,
            resetFont.CandidateOverrides,
            new ResolvedCapabilitySet([sizeCapability]),
            resetFont.Revision!.Value,
            new PropertyEditCommand(
                new TypographyFontSizeKey(),
                new FontSizePtValue(12m),
                target));

        Assert.Equal(PropertyEditStatus.Committed, resetSize.Status);
        var restoredItem = Assert.Single(Assert.Single(resetSize.CandidateOverrides!.InfoBars).Items);
        Assert.Null(restoredItem.FontId);
        Assert.Null(restoredItem.FontSizePt);
        Assert.NotNull(restoredItem.ContentOverride);
    }

    [Fact]
    public void Typography_leaf_edits_use_the_leaf_runtime_identity() {
        var template = LoadClassic();
        var target = new WatermarkPropertyTarget(
            "bottom-info",
            CombinationItemId: "shooting-metadata",
            LeafId: "shooting-params");
        var capability = new ResolvedCapability {
            PropertyKey = new TypographyFontSizeKey(),
            Mode = CapabilityMode.Editable,
            Target = new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.InfoBarItem,
                ItemKind = CapabilityItemKind.Text,
                InfoBarId = "bottom-info",
                CombinationItemId = "shooting-metadata",
                LeafId = "shooting-params",
                DefaultContent = new TextContent {
                    Segments = [new LiteralText { Value = "default" }],
                },
                DefaultFontId = "font.montserrat.bold",
                DefaultFontSizePt = 12m,
            },
            Minimum = 6m,
            Maximum = 72m,
            Step = 1m,
        };

        var result = CreateService().Apply(
            template,
            new RuntimeTemplateOverrides(),
            new ResolvedCapabilitySet([capability]),
            0,
            new PropertyEditCommand(
                new TypographyFontSizeKey(),
                new FontSizePtValue(20m),
                target));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        var leafOverride = Assert.Single(Assert.Single(result.CandidateOverrides!.InfoBars).Leaves);
        Assert.Equal("shooting-metadata", leafOverride.CombinationItemId);
        Assert.Equal("shooting-params", leafOverride.LeafId);
        Assert.Equal(20m, leafOverride.FontSizePt);

        var leaf = result.CandidateEffectiveTemplate!.InfoBars
            .Single(infoBar => infoBar.Id == "bottom-info")
            .Items
            .OfType<EffectiveCombinationInfoBarItem>()
            .Single(item => item.Id == "shooting-metadata")
            .Items
            .Single(item => item.Id == "shooting-params");
        Assert.Equal(20m, leaf.Font.FontSizePt);
        Assert.Equal("font.montserrat.bold", leaf.Font.FontId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Independent_italic_survives_size_edits_save_reload_and_reset_for_items_and_leaves(bool isLeaf) {
        var loaded = LoadClassicWithCapabilities();
        var fontCapability = loaded.Capabilities.First(capability => capability.PropertyKey is TypographyFontKey
            && (isLeaf ? capability.Target?.LeafId == "shooting-params" : capability.Target?.ItemId == "lens-model"));
        var target = fontCapability.Target!;
        var identity = new WatermarkPropertyTarget(target.InfoBarId, target.ItemId, target.CombinationItemId, target.LeafId);
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = CreateService();
        var italic = service.Apply(loaded.Template, new RuntimeTemplateOverrides(), loaded.Capabilities, 0,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue(target.DefaultFontId!, true), identity));

        Assert.Equal(PropertyEditStatus.Committed, italic.Status);
        var styleOnly = Assert.Single(italic.CandidateOverrides!.InfoBars);
        Assert.True(isLeaf ? Assert.Single(styleOnly.Leaves).Italic : Assert.Single(styleOnly.Items).Italic);
        Assert.Null(isLeaf ? Assert.Single(styleOnly.Leaves).FontId : Assert.Single(styleOnly.Items).FontId);
        Assert.True(WatermarkResetService.HasWatermarkOverrides(italic.CandidateOverrides));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(new RuntimeTemplateOverrides(), italic.CandidateOverrides));

        var sized = service.Apply(loaded.Template, italic.CandidateOverrides, loaded.Capabilities, italic.Revision!.Value,
            new PropertyEditCommand(new TypographyFontSizeKey(), new FontSizePtValue(target.DefaultFontSizePt!.Value + 1m), identity));
        Assert.Equal(PropertyEditStatus.Committed, sized.Status);
        var serializer = new UserTemplateSerializer();
        var timestamp = new DateTimeOffset(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Italic", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, builder.DefaultsSnapshot, sized.CandidateOverrides!, timestamp, timestamp);
        var restored = serializer.Deserialize(serializer.Serialize(document));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(sized.CandidateOverrides, restored.SavedOverrides));
        var effective = builder.Build(restored.BaseTemplateSnapshot, restored.SavedOverrides, restored.DefaultsSnapshot);
        var infoBar = effective.InfoBars.Single(bar => bar.Id == target.InfoBarId);
        var font = isLeaf
            ? infoBar.Items.OfType<EffectiveCombinationInfoBarItem>().Single(item => item.Id == target.CombinationItemId)
                .Items.Single(leaf => leaf.Id == target.LeafId).Font
            : infoBar.Items.OfType<EffectiveTextInfoBarItem>().Single(item => item.Id == target.ItemId).Font;
        Assert.True(font.Italic);
        Assert.Equal(target.DefaultFontSizePt + 1m, font.FontSizePt);

        var upright = service.Apply(loaded.Template, restored.SavedOverrides, loaded.Capabilities, sized.Revision!.Value,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue(target.DefaultFontId!, false), identity));
        Assert.Equal(PropertyEditStatus.Committed, upright.Status);
        var after = Assert.Single(upright.CandidateOverrides!.InfoBars);
        Assert.Null(isLeaf ? Assert.Single(after.Leaves).Italic : Assert.Single(after.Items).Italic);
        Assert.NotNull(isLeaf ? Assert.Single(after.Leaves).FontSizePt : Assert.Single(after.Items).FontSizePt);
        var reset = new WatermarkResetService(builder).ResetWatermark(loaded.Template,
            italic.CandidateOverrides, italic.Revision.Value);
        Assert.False(WatermarkResetService.HasWatermarkOverrides(reset.CandidateOverrides!));
    }

    private static ResolvedCapability ItemCapability(
        WatermarkPropertyKey key,
        WatermarkPropertyTarget target,
        string defaultFontId,
        decimal defaultFontSizePt) {
        return new ResolvedCapability {
            PropertyKey = key,
            Mode = CapabilityMode.Editable,
            Target = new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.InfoBarItem,
                ItemKind = CapabilityItemKind.Text,
                InfoBarId = target.InfoBarId,
                ItemId = target.ItemId,
                DefaultContent = new TextContent {
                    Segments = [new LiteralText { Value = "default" }],
                },
                DefaultFontId = defaultFontId,
                DefaultFontSizePt = defaultFontSizePt,
            },
            Minimum = key is TypographyFontSizeKey ? 6m : null,
            Maximum = key is TypographyFontSizeKey ? 72m : null,
            Step = key is TypographyFontSizeKey ? 1m : null,
        };
    }

    private static WatermarkPropertyEditService CreateService() {
        return new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()),
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
    }

    private static WatermarkTemplate LoadClassic() {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            "classic_camera",
            "template.json");
        return new TemplateJsonSerializer().Deserialize(File.ReadAllText(path));
    }

    private static (WatermarkTemplate Template, ResolvedCapabilitySet Capabilities)
        LoadClassicWithCapabilities() {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            "classic_camera",
            "template.json");
        var result = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator()).LoadWithCapabilities(path);
        return (result.Template, result.Capabilities);
    }
}
