using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Templates;
using Watermark.App.Services.Templates.Capabilities;
using Watermark.App.Services.WatermarkEditing;
using Watermark.App.ViewModels;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class ColorTests {
    private static readonly ArgbColor Red = new(255, 255, 0, 0);

    [Fact]
    public void Text_color_item_override_is_explicit_and_template_default_resets_it() {
        var template = LoadClassic();
        var target = new WatermarkPropertyTarget("bottom-info", "lens-model");
        var capability = ColorCapability(target, new ArgbColor(255, 32, 33, 36));
        var current = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Items = [
                        new InfoBarItemRuntimeOverride {
                            ItemId = "lens-model",
                            FontId = "font.montserrat.bold",
                            FontSizePt = 18m,
                            ContentOverride = new TextContent {
                                Segments = [new LiteralText { Value = "NIKKOR" }],
                            },
                        },
                    ],
                },
            ],
        };

        var service = CreateService();
        var explicitResult = service.Apply(
            template,
            current,
            new ResolvedCapabilitySet([capability]),
            4,
            new PropertyEditCommand(
                new TextColorKey(),
                new ColorValue(Red),
                target));

        Assert.Equal(PropertyEditStatus.Committed, explicitResult.Status);
        Assert.Equal(PreviewImpact.Composition, explicitResult.PreviewImpact);
        var explicitItem = Assert.Single(Assert.Single(
            explicitResult.CandidateOverrides!.InfoBars).Items);
        Assert.Equal(Red, explicitItem.Color);
        Assert.Equal("font.montserrat.bold", explicitItem.FontId);
        Assert.Equal(18m, explicitItem.FontSizePt);
        Assert.Equal(Red, Assert.IsType<EffectiveTextInfoBarItem>(
            explicitResult.CandidateEffectiveTemplate!.InfoBars
                .Single(infoBar => infoBar.Id == "bottom-info")
                .Items
                .Single(item => item.Id == "lens-model")).Font.Color);

        var resetResult = service.Apply(
            template,
            explicitResult.CandidateOverrides,
            new ResolvedCapabilitySet([capability]),
            explicitResult.Revision!.Value,
            new PropertyEditCommand(
                new TextColorKey(),
                new ColorDefaultValue(),
                target));

        Assert.Equal(PropertyEditStatus.Committed, resetResult.Status);
        var resetOverride = Assert.Single(Assert.Single(
            resetResult.CandidateOverrides!.InfoBars).Items);
        Assert.Null(resetOverride.Color);
        Assert.Equal("font.montserrat.bold", resetOverride.FontId);
        Assert.Equal(18m, resetOverride.FontSizePt);
        var templateItem = Assert.IsType<TextInfoBarItem>(
            template.InfoBars.Single(infoBar => infoBar.Id == "bottom-info")
                .Items.Single(item => item.Id == "lens-model"));
        var resetItem = Assert.IsType<EffectiveTextInfoBarItem>(
            resetResult.CandidateEffectiveTemplate!.InfoBars
                .Single(infoBar => infoBar.Id == "bottom-info")
                .Items.Single(item => item.Id == "lens-model"));
        Assert.Null(templateItem.Font.Color);
        Assert.True(resetItem.Font.AutoForeground);
        Assert.Equal(new ArgbColor(255, 0, 0, 0), resetItem.Font.Color);
    }

    [Fact]
    public void Text_color_leaf_override_uses_combination_leaf_identity() {
        var template = LoadClassic();
        var target = new WatermarkPropertyTarget(
            "bottom-info",
            CombinationItemId: "shooting-metadata",
            LeafId: "shooting-params");
        var capability = ColorCapability(target, new ArgbColor(255, 32, 33, 36));

        var result = CreateService().Apply(
            template,
            new RuntimeTemplateOverrides(),
            new ResolvedCapabilitySet([capability]),
            0,
            new PropertyEditCommand(
                new TextColorKey(),
                new ColorValue(Red),
                target));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        var leafOverride = Assert.Single(Assert.Single(result.CandidateOverrides!.InfoBars).Leaves);
        Assert.Equal("shooting-metadata", leafOverride.CombinationItemId);
        Assert.Equal("shooting-params", leafOverride.LeafId);
        Assert.Equal(Red, leafOverride.Color);

        var leaf = Assert.IsType<EffectiveCombinationTextInfoBarItem>(
            result.CandidateEffectiveTemplate!.InfoBars
                .Single(infoBar => infoBar.Id == "bottom-info")
                .Items
                .OfType<EffectiveCombinationInfoBarItem>()
                .Single(item => item.Id == "shooting-metadata")
                .Items
                .Single(item => item.Id == "shooting-params"));
        Assert.Equal(Red, leaf.Font.Color);
    }

    [Fact]
    public void Color_editor_uses_opaque_rgb_and_black_for_a_null_template_color() {
        PropertyEditCommand? submitted = null;
        var editor = new TextColorEditorViewModel(command => submitted = command);
        var target = new WatermarkPropertyTarget("bottom-info", "lens-model");
        editor.Configure(
            new ArgbColor(255, 10, 20, 30),
            templateDefaultColor: null,
            new ResolvedCapability {
                PropertyKey = new TextColorKey(),
                Mode = CapabilityMode.Editable,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.InfoBarItem,
                    ItemKind = CapabilityItemKind.Text,
                    InfoBarId = "bottom-info",
                    ItemId = "lens-model",
                    DefaultContent = new TextContent {
                        Segments = [new LiteralText { Value = "default" }],
                    },
                },
            },
            target);

        Assert.Equal("#000000", editor.TemplateDefaultHex);
        editor.HexText = "#FF0080";
        editor.ApplyHexCommand.Execute(null);

        var value = Assert.IsType<ColorValue>(submitted!.Value);
        Assert.Equal(new ArgbColor(255, 255, 0, 128), value.Color);
        Assert.Null(editor.Error);
    }

    private static ResolvedCapability ColorCapability(
        WatermarkPropertyTarget target,
        ArgbColor? defaultColor) {
        return new ResolvedCapability {
            PropertyKey = new TextColorKey(),
            Mode = CapabilityMode.Editable,
            Target = new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.InfoBarItem,
                ItemKind = CapabilityItemKind.Text,
                InfoBarId = target.InfoBarId,
                ItemId = target.ItemId,
                CombinationItemId = target.CombinationItemId,
                LeafId = target.LeafId,
                DefaultContent = new TextContent {
                    Segments = [new LiteralText { Value = "default" }],
                },
                DefaultFontId = "font.pingfang-sc.medium",
                DefaultFontSizePt = 12m,
                DefaultTextColor = defaultColor,
            },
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
            "templates",
            "classic_camera",
            "template.json");
        return new TemplateJsonSerializer().Deserialize(File.ReadAllText(path));
    }
}
