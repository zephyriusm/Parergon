using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class SyntheticBoldEditingTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Additional_bold_survives_independent_edits_save_reload_and_reset(bool isLeaf) {
        var loaded = LoadClassic();
        var target = loaded.Capabilities.First(capability => capability.PropertyKey is TypographyFontKey
            && (isLeaf ? capability.Target?.LeafId == "shooting-params" : capability.Target?.ItemId == "lens-model")).Target!;
        var identity = new WatermarkPropertyTarget(target.InfoBarId, target.ItemId, target.CombinationItemId, target.LeafId);
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = CreateService(builder);
        var bold = service.Apply(loaded.Template, new RuntimeTemplateOverrides(), loaded.Capabilities, 0,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue(target.DefaultFontId!, bold: true), identity));

        Assert.Equal(PropertyEditStatus.Committed, bold.Status);
        Assert.True(FindBold(bold.CandidateOverrides!, isLeaf));
        Assert.True(WatermarkResetService.HasWatermarkOverrides(bold.CandidateOverrides!));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(new RuntimeTemplateOverrides(), bold.CandidateOverrides));
        var clone = RuntimeTemplateOverridesCloner.Clone(bold.CandidateOverrides);
        Assert.True(FindBold(clone, isLeaf));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(bold.CandidateOverrides, clone));

        var italic = service.Apply(loaded.Template, clone, loaded.Capabilities, bold.Revision!.Value,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue(target.DefaultFontId!, italic: true), identity));
        Assert.Equal(PropertyEditStatus.Committed, italic.Status);
        Assert.True(FindBold(italic.CandidateOverrides!, isLeaf));
        var sized = service.Apply(loaded.Template, italic.CandidateOverrides!, loaded.Capabilities, italic.Revision!.Value,
            new PropertyEditCommand(new TypographyFontSizeKey(), new FontSizePtValue(target.DefaultFontSizePt!.Value + 1m), identity));
        Assert.Equal(PropertyEditStatus.Committed, sized.Status);
        var colored = service.Apply(loaded.Template, sized.CandidateOverrides!, loaded.Capabilities, sized.Revision!.Value,
            new PropertyEditCommand(new TextColorKey(), new ColorValue(ArgbColor.Parse("#FF123456")), identity));
        Assert.Equal(PropertyEditStatus.Committed, colored.Status);
        var content = service.Apply(loaded.Template, colored.CandidateOverrides!, loaded.Capabilities, colored.Revision!.Value,
            new PropertyEditCommand(new ContentSourceKey(), new ContentTextValue(new TextContent {
                Segments = [new LiteralText { Value = "Caption" }],
            }), identity));
        Assert.Equal(PropertyEditStatus.Committed, content.Status);
        Assert.True(FindBold(content.CandidateOverrides!, isLeaf));

        var serializer = new UserTemplateSerializer();
        var timestamp = DateTimeOffset.UnixEpoch;
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Bold", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, builder.DefaultsSnapshot, content.CandidateOverrides!, timestamp, timestamp);
        var restored = serializer.Deserialize(serializer.Serialize(document));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(content.CandidateOverrides, restored.SavedOverrides));
        var effective = builder.Build(restored.BaseTemplateSnapshot, restored.SavedOverrides, restored.DefaultsSnapshot);
        Assert.True(FindFont(effective, target).Bold);
        Assert.True(FindFont(effective, target).Italic);
        Assert.Equal(target.DefaultFontSizePt + 1m, FindFont(effective, target).FontSizePt);

        var cleared = service.Apply(loaded.Template, restored.SavedOverrides, loaded.Capabilities, content.Revision!.Value,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue(target.DefaultFontId!, bold: false), identity));
        Assert.Equal(PropertyEditStatus.Committed, cleared.Status);
        Assert.Null(FindBold(cleared.CandidateOverrides!, isLeaf));
        Assert.False(FindFont(cleared.CandidateEffectiveTemplate!, target).Bold);
        Assert.True(FindFont(cleared.CandidateEffectiveTemplate!, target).Italic);
        Assert.Equal(target.DefaultFontSizePt + 1m, FindFont(cleared.CandidateEffectiveTemplate!, target).FontSizePt);
        var reset = new WatermarkResetService(builder).ResetWatermark(loaded.Template,
            bold.CandidateOverrides!, bold.Revision.Value);
        Assert.Equal(WatermarkResetStatus.Committed, reset.Status);
        Assert.False(WatermarkResetService.HasWatermarkOverrides(reset.CandidateOverrides!));
        Assert.False(FindFont(reset.CandidateEffectiveTemplate!, target).Bold);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_false_is_saved_when_the_template_requests_bold(bool isLeaf) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(LoadClassic().Template))!;
        var infoBar = root["infoBars"]!.AsArray().Single()!;
        var item = infoBar["items"]!.AsArray().Single(item =>
            item!["id"]!.GetValue<string>() == (isLeaf ? "shooting-metadata" : "lens-model"))!;
        var text = isLeaf ? item["items"]!.AsArray().Single(item => item!["id"]!.GetValue<string>() == "shooting-params")! : item;
        text["font"]!["bold"] = true;
        var template = serializer.Deserialize(root.ToJsonString());
        var capabilities = new CapabilityResolver().Resolve(template, [new CapabilityDefinition {
            PropertyKey = new TypographyFontKey(),
            Mode = CapabilityMode.Editable,
            TargetInfoBarId = "bottom-info",
            TargetItemId = isLeaf ? null : "lens-model",
            TargetCombinationItemId = isLeaf ? "shooting-metadata" : null,
            TargetLeafId = isLeaf ? "shooting-params" : null,
        }]);
        var target = Assert.Single(capabilities).Target!;
        Assert.True(target.DefaultBold);
        var identity = new WatermarkPropertyTarget(target.InfoBarId, target.ItemId, target.CombinationItemId, target.LeafId);
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = CreateService(builder);
        var disabled = service.Apply(template, new RuntimeTemplateOverrides(), capabilities, 0,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue(target.DefaultFontId!, bold: false), identity));
        Assert.Equal(PropertyEditStatus.Committed, disabled.Status);
        Assert.False(FindBold(disabled.CandidateOverrides!, isLeaf));
        Assert.False(FindFont(disabled.CandidateEffectiveTemplate!, target).Bold);
        var savedSerializer = new UserTemplateSerializer();
        var document = savedSerializer.Create(Guid.NewGuid().ToString("N"), "Disable bold", template.Id,
            template, capabilities, builder.DefaultsSnapshot, disabled.CandidateOverrides!, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var saved = savedSerializer.Serialize(document);
        Assert.Contains("\"bold\": false", saved);
        var restored = savedSerializer.Deserialize(saved);
        Assert.False(FindBold(restored.SavedOverrides, isLeaf));
        var restoredDefault = service.Apply(template, restored.SavedOverrides, capabilities, disabled.Revision!.Value,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue(target.DefaultFontId!, bold: true), identity));
        Assert.Equal(PropertyEditStatus.Committed, restoredDefault.Status);
        Assert.Empty(restoredDefault.CandidateOverrides!.InfoBars);
        Assert.True(FindFont(restoredDefault.CandidateEffectiveTemplate!, target).Bold);
    }

    [Fact]
    public void Unset_bold_does_not_add_json_fields_to_existing_templates_or_overrides() {
        var templateSerializer = new TemplateJsonSerializer();
        Assert.DoesNotContain("\"bold\":", templateSerializer.Serialize(LoadClassic().Template));
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "lens-model", FontSizePt = 16m }],
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata", LeafId = "shooting-params", FontSizePt = 16m,
                }],
            }],
        };
        Assert.DoesNotContain("\"bold\":", JsonSerializer.Serialize(overrides, TemplateJsonSerializer.Options));
    }

    private static bool? FindBold(RuntimeTemplateOverrides overrides, bool isLeaf) {
        var infoBar = Assert.Single(overrides.InfoBars);
        return isLeaf ? Assert.Single(infoBar.Leaves).Bold : Assert.Single(infoBar.Items).Bold;
    }

    private static FontSpec FindFont(EffectiveTemplate effective, WatermarkCapabilityTarget target) {
        var infoBar = effective.InfoBars.Single(bar => bar.Id == target.InfoBarId);
        return target.LeafId is not null
            ? infoBar.Items.OfType<EffectiveCombinationInfoBarItem>().Single(item => item.Id == target.CombinationItemId)
                .Items.Single(leaf => leaf.Id == target.LeafId).Font
            : infoBar.Items.OfType<EffectiveTextInfoBarItem>().Single(item => item.Id == target.ItemId).Font;
    }

    private static WatermarkPropertyEditService CreateService(EffectiveTemplateBuilder builder) {
        return new WatermarkPropertyEditService(new WatermarkOverrideReducer(), builder,
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
    }

    private static TemplateLoadResult LoadClassic() {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator()).LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
    }
}
