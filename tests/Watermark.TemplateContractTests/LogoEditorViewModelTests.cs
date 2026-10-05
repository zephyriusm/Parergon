using Watermark.App.Models.Logos;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Logos;
using Watermark.App.Services.Templates;
using Watermark.App.Services.Templates.Capabilities;
using Watermark.App.Services.WatermarkEditing;
using Watermark.App.ViewModels;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class LogoEditorViewModelTests {
    [Fact]
    public void Classic_camera_logo_editor_exposes_registered_logo_options() {
        var templateLoader = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator());
        var loadResult = templateLoader.LoadWithCapabilities(
            Path.Combine(
                AppContext.BaseDirectory,
                "templates",
                "classic_camera",
                "template.json"));
        var effectiveTemplate = new EffectiveTemplateBuilder(
            new WatermarkTemplateValidator()).Build(loadResult.Template);
        var editor = new LogoEditorViewModel(
            new LogoRegistry(),
            (_, _) => { });

        editor.Configure(effectiveTemplate, loadResult.Capabilities);

        Assert.True(editor.IsVisible);
        Assert.Equal(2, editor.Slots.Count);
        Assert.Contains(
            editor.Slots[0].Options,
            option => option.Source is RegisteredLogoSource { AssetId: "brand.nikon" });
        Assert.Contains(
            editor.Slots[1].Options,
            option => option.Source is RegisteredLogoSource { AssetId: "brand.nikon" });
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("impression_frame")]
    [InlineData("bury_frame")]
    [InlineData("card_frame")]
    public void Preset_logo_pickers_start_with_auto_and_none(string templateDirectory) {
        var loaded = Load(templateDirectory);
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var editor = new LogoEditorViewModel(new LogoRegistry(), (_, _) => { });

        editor.Configure(effective, loaded.Capabilities);

        var primary = Assert.Single(editor.Slots, slot => slot.Slot == LogoSlot.Logo1);
        Assert.Equal(LogoSource.Auto, primary.SelectedOption!.Source);
        Assert.True(primary.SelectedOption.IsAvailable);
        Assert.Contains(primary.Options, option => option.Source == LogoSource.Registered("brand.nikon") && option.IsAvailable);
        Assert.DoesNotContain(primary.Options, option => option.Source == LogoSource.Registered("brand.empty"));
        var secondary = editor.Slots.SingleOrDefault(slot => slot.Slot == LogoSlot.Logo2);
        if (secondary is not null) {
            Assert.Equal(LogoSource.None, secondary.SelectedOption!.Source);
        }
    }

    [Theory]
    [InlineData("classic_camera", false)]
    [InlineData("impression_frame", false)]
    [InlineData("impression_frame", true)]
    [InlineData("bury_frame", false)]
    [InlineData("card_frame", false)]
    public void Choosing_nikon_stays_explicit_and_returning_to_auto_restores_the_default(string templateDirectory, bool legacySnapshot) {
        var loaded = Load(templateDirectory);
        if (legacySnapshot) {
            var definitions = new CapabilityLoader().Load(Path.GetDirectoryName(loaded.TemplatePath)!).Definitions
                .Select(definition => definition.PropertyKey == new LogoSourceKey(1)
                    ? definition with { AllowAuto = false }
                    : definition).ToArray();
            loaded = loaded with { Capabilities = new CapabilityResolver().Resolve(loaded.Template, definitions) };
            Assert.False(definitions.Single(definition => definition.PropertyKey == new LogoSourceKey(1)).AllowAuto);
        }
        var registry = new LogoRegistry();
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = new WatermarkPropertyEditService(new WatermarkOverrideReducer(), builder,
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()), registry);
        var current = new RuntimeTemplateOverrides();
        var effective = builder.Build(loaded.Template);
        long revision = 0;
        var editor = new LogoEditorViewModel(registry, (slot, source) => {
            var result = service.Apply(loaded.Template, current, loaded.Capabilities, revision,
                new PropertyEditCommand(new LogoSourceKey(slot), new LogoSourceValue(source)));
            Assert.Equal(PropertyEditStatus.Committed, result.Status);
            current = result.CandidateOverrides!;
            effective = result.CandidateEffectiveTemplate!;
            revision = result.Revision!.Value;
        });
        editor.Configure(effective, loaded.Capabilities);
        var primary = editor.Slots.Single(slot => slot.Slot == LogoSlot.Logo1);
        Assert.Equal(LogoSource.Auto, primary.SelectedOption!.Source);
        Assert.True(primary.SelectedOption.IsAvailable);

        primary.SelectedOption = primary.Options.Single(option => option.Source == LogoSource.Registered("brand.nikon"));

        Assert.Equal(LogoSource.Registered("brand.nikon"), Assert.Single(current.Logos).Source);
        Assert.True(LogoSlotResolver.TryResolve(loaded.Template, LogoSlot.Logo1, out var target));
        var configured = effective.InfoBars.Single(bar => bar.Id == target!.InfoBarId).Items
            .OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == target!.ItemId).ConfiguredSource;
        Assert.True(new LogoSourceResolver(registry).TryResolve(configured!, "SONY", out var logo));
        Assert.Equal("brand.nikon", logo!.AssetId);
        editor.Configure(effective, loaded.Capabilities);
        primary = editor.Slots.Single(slot => slot.Slot == LogoSlot.Logo1);
        Assert.Equal(LogoSource.Registered("brand.nikon"), primary.SelectedOption!.Source);

        primary.SelectedOption = primary.Options.Single(option => option.Source == LogoSource.Auto);

        Assert.Empty(current.Logos);
        editor.Configure(effective, loaded.Capabilities);
        Assert.Equal(LogoSource.Auto, editor.Slots.Single(slot => slot.Slot == LogoSlot.Logo1).SelectedOption!.Source);
    }

    private static TemplateLoadResult Load(string templateDirectory) {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "templates", templateDirectory, "template.json"));
    }
}
