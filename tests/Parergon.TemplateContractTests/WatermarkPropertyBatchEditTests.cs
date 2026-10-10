using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class WatermarkPropertyBatchEditTests {
    private static readonly ArgbColor Blue = new(255, 20, 80, 220);
    private static readonly ArgbColor Red = new(255, 220, 40, 20);

    [Fact]
    public void Size_batch_commits_all_four_regions_once_and_preserves_other_styles_content_and_layout() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var before = CreateBuilder().Build(loaded.Template, current);
        var commands = TextTargets(loaded.Capabilities).Select(target => new PropertyEditCommand(
            new TypographyFontSizeKey(), new FontSizePtValue(17m), target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 41, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(42, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        var after = result.CandidateEffectiveTemplate!;
        foreach (var target in TextTargets(loaded.Capabilities)) {
            var oldStyle = GetText(before, target);
            var newStyle = GetText(after, target);
            Assert.Equal(17m, newStyle.Font.FontSizePt);
            Assert.Equal(oldStyle.Font.FontId, newStyle.Font.FontId);
            Assert.Equal(oldStyle.Font.Bold, newStyle.Font.Bold);
            Assert.Equal(oldStyle.Font.Italic, newStyle.Font.Italic);
            Assert.Equal(oldStyle.Font.Color, newStyle.Font.Color);
            Assert.True(TextContentUtilities.AreEqual(oldStyle.Content, newStyle.Content));
        }
        Assert.Equal(before.InfoBars.Single().Items.Select(Layout), after.InfoBars.Single().Items.Select(Layout));
        Assert.Equal(Blue, result.CandidateOverrides!.Frame!.Top!.Color);
        Assert.Equal(" / ", result.CandidateOverrides.InfoBars.Single().DefaultSeparatorOverride!.Value);
        Assert.Equal(15m, current.InfoBars.Single().Items.Single(item => item.ItemId == "lens-model").FontSizePt);
        Assert.Equal(18m, current.InfoBars.Single().Leaves.Single(item => item.LeafId == "shooting-params").FontSizePt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bold_or_italic_batch_preserves_each_regions_font_family_size_color_and_other_emphasis(bool editBold) {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var before = CreateBuilder().Build(loaded.Template, current);
        var targets = TextTargets(loaded.Capabilities);
        var commands = targets.Select(target => new PropertyEditCommand(
            new TypographyFontKey(),
            editBold
                ? new FontIdValue(GetText(before, target).Font.FontId, bold: true)
                : new FontIdValue(GetText(before, target).Font.FontId, italic: false),
            target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 10, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(11, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        foreach (var target in targets) {
            var oldStyle = GetText(before, target);
            var newStyle = GetText(result.CandidateEffectiveTemplate!, target);
            Assert.Equal(oldStyle.Font.FontId, newStyle.Font.FontId);
            Assert.Equal(oldStyle.Font.FontSizePt, newStyle.Font.FontSizePt);
            Assert.Equal(oldStyle.Font.Color, newStyle.Font.Color);
            Assert.Equal(editBold || oldStyle.Font.Bold, newStyle.Font.Bold);
            Assert.Equal(editBold && oldStyle.Font.Italic, newStyle.Font.Italic);
            Assert.True(TextContentUtilities.AreEqual(oldStyle.Content, newStyle.Content));
        }
    }

    [Fact]
    public void Color_batch_applies_only_to_requested_regions() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var before = CreateBuilder().Build(loaded.Template, current);
        var targets = TextTargets(loaded.Capabilities);
        var selected = new[] { targets[0], targets[2] };
        var commands = selected.Select(target => new PropertyEditCommand(
            new TextColorKey(), new ColorValue(Blue), target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 10, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        foreach (var target in targets) {
            var oldStyle = GetText(before, target);
            var newStyle = GetText(result.CandidateEffectiveTemplate!, target);
            Assert.Equal(selected.Contains(target) ? Blue : oldStyle.Font.Color, newStyle.Font.Color);
            Assert.Equal(oldStyle.Font.FontId, newStyle.Font.FontId);
            Assert.Equal(oldStyle.Font.FontSizePt, newStyle.Font.FontSizePt);
            Assert.Equal(oldStyle.Font.Bold, newStyle.Font.Bold);
            Assert.Equal(oldStyle.Font.Italic, newStyle.Font.Italic);
            Assert.True(TextContentUtilities.AreEqual(oldStyle.Content, newStyle.Content));
        }
    }

    [Fact]
    public void Invalid_later_target_rejects_the_entire_batch_without_exposing_partial_changes() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var targets = TextTargets(loaded.Capabilities);
        var capabilities = new ResolvedCapabilitySet(loaded.Capabilities.Select(capability =>
            capability.PropertyKey is TypographyFontSizeKey && capability.Target?.ItemId == targets[1].ItemId
                ? capability with { Maximum = 12m }
                : capability));
        var commands = targets.Take(2).Select(target => new PropertyEditCommand(
            new TypographyFontSizeKey(), new FontSizePtValue(17m), target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, capabilities, 41, commands);

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        Assert.Contains("12pt", result.Error!, StringComparison.Ordinal);
        Assert.Equal(15m, current.InfoBars.Single().Items.Single(item => item.ItemId == targets[0].ItemId).FontSizePt);
        Assert.Equal(16m, current.InfoBars.Single().Items.Single(item => item.ItemId == targets[1].ItemId).FontSizePt);
    }

    [Fact]
    public void Batch_with_changed_and_unchanged_targets_still_commits_once() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var commands = TextTargets(loaded.Capabilities).Take(2).Select(target => new PropertyEditCommand(
            new TypographyFontSizeKey(), new FontSizePtValue(15m), target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 8, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(9, result.Revision);
        Assert.All(result.CandidateOverrides!.InfoBars.Single().Items,
            item => Assert.Equal(15m, item.FontSizePt));
    }

    [Fact]
    public void Unchanged_batch_returns_no_candidate_and_no_revision() {
        var loaded = LoadClassic();
        var commands = TextTargets(loaded.Capabilities).Select(target => {
            var capability = loaded.Capabilities.Single(item => item.PropertyKey is TypographyFontSizeKey
                && ToIdentity(item.Target!) == target);
            return new PropertyEditCommand(new TypographyFontSizeKey(),
                new FontSizePtValue(capability.Target!.DefaultFontSizePt!.Value), target);
        }).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, new RuntimeTemplateOverrides(),
            loaded.Capabilities, 8, commands);

        Assert.Equal(PropertyEditStatus.NoChange, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
    }

    [Fact]
    public void Batch_rejects_multiple_properties_and_non_style_edits() {
        var loaded = LoadClassic();
        var target = TextTargets(loaded.Capabilities)[0];
        var mixed = CreateService().ApplyBatch(loaded.Template, new RuntimeTemplateOverrides(),
            loaded.Capabilities, 8, [
                new PropertyEditCommand(new TypographyFontSizeKey(), new FontSizePtValue(15m), target),
                new PropertyEditCommand(new TextColorKey(), new ColorValue(Blue), target),
            ]);
        var content = CreateService().ApplyBatch(loaded.Template, new RuntimeTemplateOverrides(),
            loaded.Capabilities, 8, [
                new PropertyEditCommand(new ContentSourceKey(), new ContentTextValue(new TextContent {
                    Segments = [new LiteralText { Value = "changed" }],
                }), target),
            ]);

        Assert.Equal(PropertyEditStatus.ValidationFailed, mixed.Status);
        Assert.Equal(PropertyEditStatus.ValidationFailed, content.Status);
        Assert.Null(mixed.CandidateOverrides);
        Assert.Null(content.CandidateOverrides);
    }

    private static RuntimeTemplateOverrides CreateMixedOverrides() {
        return new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Color = Blue },
            },
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " / "),
                Items = [
                    new InfoBarItemRuntimeOverride {
                        ItemId = "lens-model", FontId = "font.montserrat.regular", FontSizePt = 15m,
                        Bold = true, Italic = true, Color = Red,
                        ContentOverride = new TextContent { Segments = [new LiteralText { Value = "Primary content" }] },
                        ContentMode = ContentMode.Custom,
                        SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "),
                    },
                    new InfoBarItemRuntimeOverride {
                        ItemId = "camera-model", FontId = "font.oxanium.bold", FontSizePt = 16m,
                        Bold = false, Italic = false, Color = Blue,
                    },
                ],
                Leaves = [
                    new InfoBarLeafRuntimeOverride {
                        CombinationItemId = "shooting-metadata", LeafId = "shooting-params",
                        FontId = "font.montserrat.bold", FontSizePt = 18m, Bold = false, Italic = true,
                        Color = Red,
                        SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " + "),
                    },
                    new InfoBarLeafRuntimeOverride {
                        CombinationItemId = "shooting-metadata", LeafId = "shoot-time",
                        FontId = "font.oxanium.regular", FontSizePt = 19m, Bold = true, Italic = false,
                        Color = Blue,
                        ContentOverride = new TextContent { Segments = [new LiteralText { Value = "Caption content" }] },
                        ContentMode = ContentMode.Custom,
                    },
                ],
            }],
        };
    }

    private static string Layout(EffectiveInfoBarItem item) =>
        $"{item.Id}:{item.Order}:{item.Row}:{item.RowSpan}:{item.Column}:{item.IsActive}";

    private static (FontSpec Font, TextContent Content) GetText(EffectiveTemplate effective, WatermarkPropertyTarget target) {
        var infoBar = effective.InfoBars.Single(item => item.Id == target.InfoBarId);
        if (target.IsCombinationLeaf) {
            var leaf = infoBar.Items.OfType<EffectiveCombinationInfoBarItem>()
                .Single(item => item.Id == target.CombinationItemId).Items.Single(item => item.Id == target.LeafId);
            return (leaf.Font, leaf.Content);
        }

        var text = infoBar.Items.OfType<EffectiveTextInfoBarItem>().Single(item => item.Id == target.ItemId);
        return (text.Font, text.Content);
    }

    private static WatermarkPropertyTarget[] TextTargets(ResolvedCapabilitySet capabilities) =>
        capabilities.Where(capability => capability.PropertyKey is TypographyFontKey)
            .Select(capability => ToIdentity(capability.Target!)).ToArray();

    private static WatermarkPropertyTarget ToIdentity(WatermarkCapabilityTarget target) =>
        new(target.InfoBarId, target.ItemId, target.CombinationItemId, target.LeafId);

    private static EffectiveTemplateBuilder CreateBuilder() => new(new WatermarkTemplateValidator());

    private static WatermarkPropertyEditService CreateService() => new(
        new WatermarkOverrideReducer(), CreateBuilder(),
        new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));

    private static TemplateLoadResult LoadClassic() => new TemplateLoader(
        new TemplateJsonSerializer(), new WatermarkTemplateValidator()).LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json"));
}
