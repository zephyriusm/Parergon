using Parergon.App.Models.Fonts;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Documents.Compact;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Four weight tiers: how numbers map to them, which face a family gives, and how a file writes them.</summary>
public sealed class FontWeightTiersTests
{
    private static FontResource Face(string key, int weight, bool italic = false) =>
        new("font.family." + key, "Family", "Family " + key, italic ? "Italic" : "Regular", weight, key + ".ttf",
            key + ".ttf", true);

    [Theory]
    [InlineData(1, FontWeightTier.Light)]
    [InlineData(349, FontWeightTier.Light)]
    [InlineData(350, FontWeightTier.Regular)]
    [InlineData(500, FontWeightTier.Regular)]
    [InlineData(550, FontWeightTier.Semibold)]
    [InlineData(649, FontWeightTier.Semibold)]
    [InlineData(650, FontWeightTier.Bold)]
    [InlineData(1000, FontWeightTier.Bold)]
    public void Every_weight_belongs_to_one_tier(int weight, FontWeightTier tier)
    {
        Assert.Equal(tier, FontWeightTiers.Of(weight));
        Assert.Equal(FontWeightTiers.Weight(tier), FontWeightTiers.Snap(weight));
        Assert.True(FontWeightTiers.TryParse(FontWeightTiers.Name(tier), out var parsed));
        Assert.Equal(tier, parsed);
    }

    [Fact]
    public void A_family_offers_the_tiers_it_has_and_a_synthesized_bold_when_it_has_no_heavy_face()
    {
        Assert.Equal([new(FontWeightTier.Regular, false), new(FontWeightTier.Bold, true)],
            FontWeightTiers.Options([Face("regular", 400)]));
        Assert.Equal([new(FontWeightTier.Regular, false), new(FontWeightTier.Semibold, false)],
            FontWeightTiers.Options([Face("regular", 400), Face("semibold", 600)]));
        Assert.Equal(
            [
                new(FontWeightTier.Light, false), new(FontWeightTier.Regular, false),
                new(FontWeightTier.Semibold, false), new(FontWeightTier.Bold, false)
            ],
            FontWeightTiers.Options([
                Face("light", 300), Face("regular", 400), Face("semibold", 600), Face("bold", 700), Face("black", 900)
            ]));
        Assert.Empty(FontWeightTiers.Options([]));
    }

    [Fact]
    public void The_face_nearest_the_tier_is_chosen_and_the_shown_tier_follows_what_is_drawn()
    {
        FontResource[] family =
            [Face("normal", 350), Face("regular", 400), Face("medium", 500), Face("bold", 700), Face("black", 900)];
        Assert.Equal("font.family.regular", FontWeightTiers.Choose(family, 400, false)!.Face.Id);
        Assert.Equal("font.family.bold", FontWeightTiers.Choose(family, 900, false)!.Face.Id);
        // No semibold face: bold stands in, and that is the weight shown.
        var semibold = FontWeightTiers.Choose(family, 600, false)!;
        Assert.Equal("font.family.bold", semibold.Face.Id);
        Assert.Equal(FontWeightTier.Bold, semibold.Tier);
        // No light face: regular stands in.
        Assert.Equal(FontWeightTier.Regular, FontWeightTiers.Choose(family, 300, false)!.Tier);
        // A thickened regular face is shown as bold.
        var synthesized = FontWeightTiers.Choose([Face("regular", 400)], 600, true)!;
        Assert.True(synthesized.SyntheticBold);
        Assert.True(synthesized.SyntheticItalic);
        Assert.Equal(FontWeightTier.Bold, synthesized.Tier);
        // A family with only a bold face is never thinned, and one with only an italic face is never unslanted.
        var only = FontWeightTiers.Choose([Face("bold-italic", 700, italic: true)], 400, false)!;
        Assert.Equal("font.family.bold-italic", only.Face.Id);
        Assert.False(only.SyntheticBold || only.SyntheticItalic);
        Assert.Null(FontWeightTiers.Choose([], 400, false));
    }

    [Theory]
    [InlineData("\"light\"", 300, "\"light\"")]
    [InlineData("\"semibold\"", 600, "\"semibold\"")]
    [InlineData("400", 400, "\"regular\"")]
    [InlineData("500", 400, "\"regular\"")]
    [InlineData("800", 700, "\"bold\"")]
    public void A_template_file_writes_the_tier_name_and_still_reads_a_number(string written, int weight,
        string canonical)
    {
        var serializer = new TemplateDocumentSerializer();
        var text = TemplateFileFormatTests.Base.Replace("\"weight\": 400", "\"weight\": " + written,
            StringComparison.Ordinal);
        var file = serializer.DeserializeTemplateFile(text, "test.json");
        Assert.Equal(weight, file.Definition.RootTextStyle.Font!.Weight!.Value);
        Assert.Contains("\"weight\": " + canonical, serializer.SerializeTemplateFile(file), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"medium\"")]
    [InlineData("0")]
    [InlineData("1001")]
    [InlineData("400.5")]
    public void A_weight_that_is_neither_a_tier_nor_a_whole_number_in_range_is_rejected(string written)
    {
        var serializer = new TemplateDocumentSerializer();
        var text = TemplateFileFormatTests.Base.Replace("\"weight\": 400", "\"weight\": " + written,
            StringComparison.Ordinal);
        var error = Assert.Throws<TemplateFormatException>(() => serializer.DeserializeTemplateFile(text, "test.json"));
        Assert.Contains("\"regular\"", error.Message, StringComparison.Ordinal);
    }
}
