using Watermark.App.Models.Logos;
using Watermark.App.Services.Logos;
using Watermark.App.Services.Templates;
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
}
