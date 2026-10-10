using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateFontInheritanceTests {
    [Fact]
    public void Changing_default_family_updates_text_and_combination_variants_but_preserves_explicit_faces() {
        var root = LoadClassicRoot();
        var bar = root["infoBars"]![0]!;
        bar["defaultFontId"] = "font.montserrat.regular";
        var items = bar["items"]!.AsArray();
        items.Single(item => item!["id"]!.GetValue<string>() == "lens-model")!["font"]!["fontId"] = "bold";
        items.Single(item => item!["id"]!.GetValue<string>() == "camera-model")!["font"]!["fontId"] = "font.eb-garamond.italic";
        var combination = items.Single(item => item!["type"]!.GetValue<string>() == "combination")!;
        combination["items"]![0]!["font"]!["fontId"] = "medium";
        var template = new TemplateJsonSerializer().Deserialize(root.ToJsonString());

        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var resolvedBar = Assert.Single(effective.InfoBars);
        var text = Assert.IsType<EffectiveTextInfoBarItem>(resolvedBar.Items.Single(item => item.Id == "lens-model"));
        var explicitText = Assert.IsType<EffectiveTextInfoBarItem>(resolvedBar.Items.Single(item => item.Id == "camera-model"));
        var leaves = Assert.IsType<EffectiveCombinationInfoBarItem>(resolvedBar.Items.Single(item => item.Id == "shooting-metadata"));

        Assert.Equal("font.montserrat.bold", text.Font.FontId);
        Assert.Equal("font.eb-garamond.italic", explicitText.Font.FontId);
        Assert.Equal("font.montserrat.medium", leaves.Items[0].Font.FontId);
        Assert.Equal("bold", Assert.IsType<TextInfoBarItem>(template.InfoBars[0].Items.Single(item => item.Id == "lens-model")).Font.FontId);
    }

    [Fact]
    public void Variant_without_an_infobar_default_reports_the_text_font_path() {
        var root = LoadClassicRoot();
        root["infoBars"]![0]!.AsObject().Remove("defaultFontId");
        var template = new TemplateJsonSerializer().Deserialize(root.ToJsonString());

        var errors = new WatermarkTemplateValidator().Validate(template);

        Assert.Contains(errors, error => error.Path.EndsWith(".font.fontId", StringComparison.Ordinal)
            && error.Message.Contains("InfoBar defaultFontId", StringComparison.Ordinal));
    }

    [Fact]
    public void Typography_capability_defaults_are_complete_ids_and_selecting_the_default_removes_the_override() {
        var loaded = LoadClassic();
        var capability = loaded.Capabilities.Single(item => item.PropertyKey is TypographyFontKey
            && item.Target?.ItemId == "lens-model");
        Assert.Equal("font.source-han-sans-sc.bold", capability.Target!.DefaultFontId);
        var leafCapability = loaded.Capabilities.First(item => item.PropertyKey is TypographyFontKey
            && item.Target?.LeafId is not null);
        Assert.StartsWith("font.source-han-sans-sc.", leafCapability.Target!.DefaultFontId!);
        var service = new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()),
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
        var target = new WatermarkPropertyTarget("bottom-info", "lens-model");
        var changed = service.Apply(loaded.Template, new RuntimeTemplateOverrides(), loaded.Capabilities, 0,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue("font.montserrat.bold"), target));
        Assert.Equal(PropertyEditStatus.Committed, changed.Status);

        var reset = service.Apply(loaded.Template, changed.CandidateOverrides!, loaded.Capabilities, changed.Revision!.Value,
            new PropertyEditCommand(new TypographyFontKey(), new FontIdValue("font.source-han-sans-sc.bold"), target));

        Assert.Equal(PropertyEditStatus.Committed, reset.Status);
        Assert.False(WatermarkResetService.HasWatermarkOverrides(reset.CandidateOverrides!));
        var resolved = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template, reset.CandidateOverrides);
        Assert.Equal("font.source-han-sans-sc.bold", Assert.IsType<EffectiveTextInfoBarItem>(
            resolved.InfoBars[0].Items.Single(item => item.Id == "lens-model")).Font.FontId);
    }

    [Fact]
    public void Saved_templates_retain_variant_declarations_and_complete_runtime_overrides() {
        var loaded = LoadClassic();
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "lens-model", FontId = "font.montserrat.bold" }],
            }],
        };
        var serializer = new UserTemplateSerializer();
        var savedAt = new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero);
        var document = serializer.Create("4e030e18e6d74f19b778c580d72d6aa1", "Mixed Fonts", loaded.Template.Id, loaded.Template,
            loaded.Capabilities, BuiltInTemplateDefaults.Standard, overrides, savedAt, savedAt);

        var reloaded = serializer.Deserialize(serializer.Serialize(document));
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(
            reloaded.BaseTemplateSnapshot, reloaded.SavedOverrides);

        Assert.Equal("bold", Assert.IsType<TextInfoBarItem>(reloaded.BaseTemplateSnapshot.InfoBars[0].Items
            .Single(item => item.Id == "lens-model")).Font.FontId);
        Assert.Equal("font.montserrat.bold", Assert.Single(Assert.Single(reloaded.SavedOverrides.InfoBars).Items).FontId);
        Assert.Equal("font.montserrat.bold", Assert.IsType<EffectiveTextInfoBarItem>(effective.InfoBars[0].Items
            .Single(item => item.Id == "lens-model")).Font.FontId);
        Assert.Equal("font.source-han-sans-sc.regular", Assert.IsType<EffectiveTextInfoBarItem>(effective.InfoBars[0].Items
            .Single(item => item.Id == "camera-model")).Font.FontId);
    }

    [Theory]
    [InlineData("classic_camera", "font.source-han-sans-sc.")]
    [InlineData("card_frame", "font.source-han-sans-sc.")]
    [InlineData("bury_frame", "font.source-han-sans-sc.")]
    [InlineData("impression_frame", "font.source-han-sans-sc.")]
    [InlineData("overlay_frame", "font.oxanium.")]
    public void Built_in_templates_expand_to_available_registered_faces_before_rendering(string directory, string expectedFamily) {
        var loaded = CreateLoader().LoadWithCapabilities(TemplatePath(directory));
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var registry = new FontRegistry();
        var fonts = effective.InfoBars.SelectMany(bar => bar.Items).SelectMany(item => item switch {
            EffectiveTextInfoBarItem text => new[] { text.Font },
            EffectiveCombinationInfoBarItem combination => combination.Items.Select(leaf => leaf.Font),
            _ => Enumerable.Empty<FontSpec>(),
        }).ToArray();

        Assert.NotEmpty(fonts);
        Assert.All(fonts, font => {
            Assert.StartsWith(expectedFamily, font.FontId);
            Assert.Equal(font.FontId, registry.ResolveRequired(font.FontId).Id);
        });
    }

    private static JsonNode LoadClassicRoot() => JsonNode.Parse(File.ReadAllText(TemplatePath("classic_camera")))!;

    private static TemplateLoadResult LoadClassic() => CreateLoader().LoadWithCapabilities(TemplatePath("classic_camera"));

    private static TemplateLoader CreateLoader() => new(new TemplateJsonSerializer(), new WatermarkTemplateValidator());

    private static string TemplatePath(string directory) => Path.Combine(AppContext.BaseDirectory, "templates", directory, "template.json");
}
