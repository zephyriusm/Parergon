using Parergon.App.Models.Fonts;
using Parergon.App.Models.Native;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class FontFallbackDiagnosticsIntegrationTests
{
    [Theory]
    [InlineData("Photo 2026")]
    [InlineData("   ")]
    public void Available_primary_glyphs_do_not_report_a_fallback(string text)
    {
        var registry = new FontRegistry();
        var primary  = registry.ResolveRequired("font.montserrat.regular");
        var service  = new NativeTextMeasurementService();
        var queues   = registry.ResolveGlyphFallbacks(primary);

        var actual = service.MeasureWithFallbackDiagnostics(primary.AbsolutePath, text, 32,
            primary.FreeTypeFaceIndex, fontFallbacks: queues);
        var expected = service.Measure(primary.AbsolutePath, text, 32, primary.FreeTypeFaceIndex,
            fontFallbacks: queues);

        Assert.Empty(actual.Fallbacks);
        Assert.Equal(expected, actual.Measurement);
    }

    [Fact]
    public void Mixed_text_reports_only_Chinese_and_the_actual_SC_collection_face()
    {
        var registry = new FontRegistry();
        var primary  = registry.ResolveRequired("font.montserrat.regular");
        var chinese  = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var service  = new NativeTextMeasurementService();
        var queues   = registry.ResolveGlyphFallbacks(primary);

        var actual = service.MeasureWithFallbackDiagnostics(primary.AbsolutePath, "Photo 照片", 32,
            primary.FreeTypeFaceIndex, fontFallbacks: queues);
        var expected = service.Measure(primary.AbsolutePath, "Photo 照片", 32,
            primary.FreeTypeFaceIndex, fontFallbacks: queues);

        var fallback = Assert.Single(actual.Fallbacks);
        Assert.Equal("照片", fallback.Text);
        Assert.Equal(chinese.AbsolutePath, fallback.FontPath);
        Assert.Equal((4 << 16) | 2, fallback.FontFaceIndex);
        Assert.Equal(chinese.FreeTypeFaceIndex, fallback.FontFaceIndex);
        Assert.Equal(expected, actual.Measurement);
    }

    [Fact]
    public void Missing_file_and_missing_glyph_candidates_are_not_reported_as_the_selected_face()
    {
        var registry    = new FontRegistry();
        var primary     = registry.ResolveRequired("font.montserrat.regular");
        var chinese     = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var missingPath = Path.Combine(AppContext.BaseDirectory, "assets", "fonts", $"missing-{Guid.NewGuid():N}.ttf");
        var queues = new NativeFontFallbacks(
            [new NativeFontFace(missingPath), Face(primary), Face(chinese)], [Face(primary)]);
        var service = new NativeTextMeasurementService();

        var actual = service.MeasureWithFallbackDiagnostics(primary.AbsolutePath, "照片", 32,
            primary.FreeTypeFaceIndex, fontFallbacks: queues);

        var fallback = Assert.Single(actual.Fallbacks);
        Assert.Equal("照片", fallback.Text);
        Assert.Equal(chinese.AbsolutePath, fallback.FontPath);
        Assert.Equal(chinese.FreeTypeFaceIndex, fallback.FontFaceIndex);
        Assert.Equal(service.Measure(chinese.AbsolutePath, "照片", 32, chinese.FreeTypeFaceIndex),
            actual.Measurement);
    }

    [Theory]
    [InlineData("照片Photo")]
    [InlineData("Photo照片")]
    public void Unknown_primary_reports_each_script_queue_face_regardless_of_text_order(string text)
    {
        var registry = new FontRegistry();
        var primary  = registry.ResolveForText("font.unregistered", text).Resource;
        var chinese  = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var latin    = registry.ResolveRequired("font.montserrat.regular");
        var service  = new NativeTextMeasurementService();

        var actual = service.MeasureWithFallbackDiagnostics(primary.AbsolutePath, text, 32,
            primary.FreeTypeFaceIndex, fontFallbacks: registry.ResolveGlyphFallbacks(primary));

        Assert.Equal(2, actual.Fallbacks.Count);
        Assert.Contains(actual.Fallbacks, usage => usage.Text == "照片"
                                                   && usage.FontPath == chinese.AbsolutePath &&
                                                   usage.FontFaceIndex == chinese.FreeTypeFaceIndex);
        Assert.Contains(actual.Fallbacks, usage => usage.Text == "Photo"
                                                   && usage.FontPath == latin.AbsolutePath &&
                                                   usage.FontFaceIndex == latin.FreeTypeFaceIndex);
        Assert.DoesNotContain(actual.Fallbacks, usage => usage.FontPath == primary.AbsolutePath);
    }

    [Fact]
    public void Final_Chinese_candidate_is_reported_when_the_earlier_candidates_are_unavailable()
    {
        var registry = new FontRegistry();
        var primary  = registry.ResolveRequired("font.montserrat.regular");
        var serif    = registry.ResolveRequired("font.source-han-serif-sc.regular");
        var queues   = registry.ResolveGlyphFallbacks(primary)!;
        var chinese = queues.Chinese.Select((face, index) => index == queues.Chinese.Count - 1
            ? face
            : face with
            {
                FontPath = Path.Combine(AppContext.BaseDirectory, "assets", "fonts",
                    $"missing-{Guid.NewGuid():N}.ttf"),
            }).ToArray();
        var service = new NativeTextMeasurementService();

        var actual = service.MeasureWithFallbackDiagnostics(primary.AbsolutePath, "照片", 32,
            primary.FreeTypeFaceIndex, fontFallbacks: new NativeFontFallbacks(chinese, queues.Latin));

        var fallback = Assert.Single(actual.Fallbacks);
        Assert.Equal("照片", fallback.Text);
        Assert.Equal(serif.AbsolutePath, fallback.FontPath);
        Assert.Equal(serif.FreeTypeFaceIndex, fallback.FontFaceIndex);
    }

    [Fact]
    public void Unsupported_emoji_reports_exhaustion_instead_of_a_successful_fallback()
    {
        var registry = new FontRegistry();
        var primary  = registry.ResolveRequired("font.montserrat.regular");
        var service  = new NativeTextMeasurementService();

        var error = Assert.Throws<InvalidOperationException>(() =>
            service.MeasureWithFallbackDiagnostics(primary.AbsolutePath, "🦄", 32,
                primary.FreeTypeFaceIndex, fontFallbacks: registry.ResolveGlyphFallbacks(primary)));

        Assert.Contains("fallback queue exhausted", error.Message);
        Assert.Contains("U+1F984", error.Message);
    }

    private static NativeFontFace Face(FontResource font) => new(font.AbsolutePath, font.FreeTypeFaceIndex);
}
