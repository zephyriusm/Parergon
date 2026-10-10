using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateFontIdResolverTests {
    [Theory]
    [InlineData("regular", "font.source-han-sans-sc.regular", "font.source-han-sans-sc.regular")]
    [InlineData("bold", "font.source-han-sans-sc.regular", "font.source-han-sans-sc.bold")]
    [InlineData("medium", "font.source-han-sans-sc.bold", "font.source-han-sans-sc.medium")]
    [InlineData("regular", "font.montserrat.bold-italic", "font.montserrat.regular")]
    [InlineData("extra-bold", "font.montserrat.regular", "font.montserrat.extra-bold")]
    [InlineData("bold-italic", "font.montserrat.regular", "font.montserrat.bold-italic")]
    [InlineData("weight-500", "font.custom-family-2.regular", "font.custom-family-2.weight-500")]
    public void Variant_inherits_only_the_default_family(string variant, string defaultFontId, string expected) {
        Assert.Equal(expected, TemplateFontIdResolver.Resolve(variant, defaultFontId));
    }

    [Theory]
    [InlineData("font.italianno.regular", "font.source-han-sans-sc.bold")]
    [InlineData("font.montserrat.bold-italic", "font.source-han-sans-sc.regular")]
    [InlineData("font.unknown-family.unavailable", "font.source-han-sans-sc.regular")]
    [InlineData("legacy.custom-id", "font.source-han-sans-sc.regular")]
    [InlineData("font.italianno.regular", null)]
    [InlineData("font.italianno.regular", "")]
    [InlineData("font.italianno.regular", "invalid-default")]
    public void Explicit_font_id_overrides_the_default_and_preserves_registry_resolution(string fontId, string? defaultFontId) {
        Assert.Equal(fontId, TemplateFontIdResolver.Resolve(fontId, defaultFontId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("font.source-han-sans-sc")]
    [InlineData("source-han-sans-sc.regular")]
    [InlineData("font..regular")]
    [InlineData("font.source-han-sans-sc.")]
    [InlineData("font.Source-Han-Sans-SC.regular")]
    [InlineData("font.source--han.regular")]
    [InlineData("font.source-han-sans-sc.Bold")]
    [InlineData("font.source-han-sans-sc.bold--italic")]
    public void Variant_requires_a_complete_valid_default_font_id(string? defaultFontId) {
        var exception = Assert.Throws<ArgumentException>(() => TemplateFontIdResolver.Resolve("bold", defaultFontId));

        Assert.Equal("defaultFontId", exception.ParamName);
        Assert.Contains("InfoBar defaultFontId", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Bold")]
    [InlineData("bold_italic")]
    [InlineData("bold italic")]
    [InlineData("-bold")]
    [InlineData("bold-")]
    [InlineData("bold--italic")]
    [InlineData("bold/italic")]
    [InlineData("bold:italic")]
    public void Variant_rejects_blank_values_and_invalid_registry_keys(string variant) {
        var exception = Assert.Throws<ArgumentException>(() =>
            TemplateFontIdResolver.Resolve(variant, "font.source-han-sans-sc.regular"));

        Assert.Equal("fontId", exception.ParamName);
    }
}
