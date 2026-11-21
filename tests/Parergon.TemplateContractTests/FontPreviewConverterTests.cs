using System.Globalization;
using Avalonia.Media;
using Parergon.App.Converters;
using Parergon.App.Services.Fonts;
using SkiaSharp;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class FontPreviewConverterTests
{
    private static readonly IReadOnlyDictionary<string, (string FileName, string Family)> RegularMenuPreviews =
        new Dictionary<string, (string FileName, string Family)>(StringComparer.Ordinal)
        {
            ["Montserrat"] = ("Montserrat-Regular.ttf", "Watermark Menu Montserrat"),
            ["Source Han Sans SC"] = ("SourceHanSansSC-Regular.otf", "Watermark Menu Han Sans SC"),
            ["Source Han Serif SC"] = ("SourceHanSerifSC-Regular.otf", "Watermark Menu Han Serif SC"),
        };

    [Fact]
    public void Every_registered_family_previews_its_menu_label_with_genuine_regular_variable_font_instances()
    {
        AvaloniaTestRuntime.EnsureInitialized();
        var converter = new FontPreviewConverter();
        var resources = new FontRegistry().AvailableResources
            .GroupBy(resource => resource.Family, StringComparer.Ordinal)
            .Select(family => family
                .OrderBy(resource => resource.Style.Contains("italic", StringComparison.OrdinalIgnoreCase))
                .ThenBy(resource => Math.Abs(resource.Weight - 400))
                .First())
            .ToArray();
        Assert.Contains(resources, resource => resource.FaceIndex == 2);

        foreach (var resource in resources)
        {
            var family = Assert.IsType<FontFamily>(converter.Convert(resource, typeof(FontFamily), null,
                CultureInfo.InvariantCulture));
            Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(family), out var glyphTypeface),
                $"Preview did not resolve '{resource.Family}' from '{family}' (source: {family.Key?.Source}).");
            var hasRegularMenuPreview = RegularMenuPreviews.TryGetValue(resource.Family, out var preview);
            var previewPath = hasRegularMenuPreview
                ? Path.Combine(Path.GetDirectoryName(resource.AbsolutePath)!, "previews", preview.FileName)
                : resource.AbsolutePath;
            using var bundledTypeface = SKTypeface.FromFile(previewPath, hasRegularMenuPreview ? 0 : resource.FaceIndex);
            Assert.NotNull(bundledTypeface);
            Assert.Equal(bundledTypeface.FamilyName, glyphTypeface!.PlatformTypeface.FamilyName);
            Assert.Equal(bundledTypeface.GlyphCount, glyphTypeface.GlyphCount);
            foreach (var character in resource.Family)
            {
                Assert.True(glyphTypeface.CharacterToGlyphMap.TryGetGlyph(character, out var glyph) && glyph != 0,
                    $"Preview for '{resource.Family}' is missing menu character '{character}'.");
            }
            if (hasRegularMenuPreview)
            {
                Assert.Equal(preview.Family, glyphTypeface.PlatformTypeface.FamilyName);
                Assert.Equal(400, bundledTypeface.FontWeight);
                Assert.Equal(FontWeight.Normal, glyphTypeface.PlatformTypeface.Weight);
                Assert.Equal(FontSimulations.None, glyphTypeface.FontSimulations);
                Assert.DoesNotContain(0x66766172u, bundledTypeface.GetTableTags()); // fvar
                Assert.True(new FileInfo(previewPath).Length < 65536, "Menu subset must stay small.");
                for (var character = ' '; character <= '~'; character++)
                {
                    Assert.True(glyphTypeface.CharacterToGlyphMap.TryGetGlyph(character, out var glyph) && glyph != 0);
                }
            }
            Assert.NotNull(family.Key);
            Assert.Same(family, converter.Convert(resource, typeof(FontFamily), null,
                CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData("font.source-han-sans-sc.regular")]
    [InlineData("font.source-han-serif-sc.regular")]
    public void Font_without_a_menu_subset_keeps_its_configured_SC_collection_face(string fontId)
    {
        AvaloniaTestRuntime.EnsureInitialized();
        var resource = new FontRegistry().ResolveRequired(fontId) with
        {
            Family = "Collection face fallback"
        };
        Assert.Equal(2, resource.FaceIndex);
        var converter = new FontPreviewConverter();
        var family = Assert.IsType<FontFamily>(converter.Convert(resource, typeof(FontFamily), null,
            CultureInfo.InvariantCulture));
        Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(family), out var glyphTypeface));
        using var bundledTypeface = SKTypeface.FromFile(resource.AbsolutePath, resource.FaceIndex);
        Assert.NotNull(bundledTypeface);
        Assert.EndsWith("SC VF", glyphTypeface!.PlatformTypeface.FamilyName);
        Assert.Equal(bundledTypeface.FamilyName, glyphTypeface.PlatformTypeface.FamilyName);
        Assert.Equal(bundledTypeface.GlyphCount, glyphTypeface.GlyphCount);
        Assert.Same(family, converter.Convert(resource, typeof(FontFamily), null, CultureInfo.InvariantCulture));
    }
}
