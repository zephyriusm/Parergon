using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class FontFallbackIntegrationTests
{
    [Fact]
    public void Measurement_preview_and_export_receive_the_same_ordered_bundled_fallback_faces()
    {
        var registry    = new FontRegistry();
        var measurement = new StubTextMeasurementService();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ITextMeasurementService>(measurement).BuildServiceProvider();
        var snapshot =
            V8PipelineTestFixtures.Snapshot(new DesignTextContent
            {
                Segments = [new LiteralSegment { Value = "Photo 照片" }]
            });
        snapshot = new Parergon.App.Services.Templates.Documents.TemplateDocumentSerializer().CreateSnapshot(
            snapshot.Definition with
            {
                RootTextStyle = snapshot.Definition.RootTextStyle with
                {
                    Font = snapshot.Definition.RootTextStyle.Font! with
                    {
                        FallbackFamilyIds = StyleValue<System.Collections.Immutable.ImmutableArray<string>>.Explicit(
                        [
                            "source-han-sans-sc", "pingfang-sc", "alibaba-puhuiti-3", "source-han-serif-sc",
                            "noto-sans-math"
                        ]),
                    }
                }
            });
        var source = new LoadedImage("source.png", ImageFileFormat.Png,
            new RasterImageSize(1000, 500), null, new ImageMetadata());
        var plan = V8PipelineTestFixtures.Plan(services, source, snapshot);
        var export = services.GetRequiredService<ContainerNativeRenderer>().CreateExportRequest(plan, source,
            new NativeOutputImage("output.png", NativeImageFormat.Png));
        var preview = plan.Composition;
        var exportText = Assert.Single(export.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeTextInfoBarItem>());
        var previewText =
            Assert.Single(preview.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>());
        var fallbacks  = Assert.IsType<NativeFontFallbacks>(exportText.FontFallbacks);
        var sourceHan  = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var montserrat = registry.ResolveRequired("font.montserrat.regular");

        Assert.Equal(montserrat.AbsolutePath, exportText.FontPath);
        Assert.Equal(montserrat.FreeTypeFaceIndex, exportText.FontFaceIndex);
        Assert.Equal(
            ["Source Han Sans SC", "PingFang SC", "Alibaba PuHuiTi 3.0", "Source Han Serif SC", "Noto Sans Math"],
            Families(fallbacks.Chinese));
        Assert.Equal(
            ["Source Han Sans SC", "PingFang SC", "Alibaba PuHuiTi 3.0", "Source Han Serif SC", "Noto Sans Math"],
            Families(fallbacks.Latin));
        Assert.Equal((4 << 16) | 2, fallbacks.Chinese[0].FontFaceIndex);
        Assert.Equal(sourceHan.AbsolutePath, fallbacks.Chinese[0].FontPath);
        Assert.All(measurement.Calls.Where(call => call.Text == exportText.Text), call =>
        {
            Assert.Equal(fallbacks.Chinese, call.FontFallbacks!.Chinese);
            Assert.Equal(fallbacks.Latin, call.FontFallbacks.Latin);
        });
        Assert.Contains(measurement.Calls, call => call.Text == exportText.Text);
        Assert.Equal(fallbacks.Chinese, previewText.FontFallbacks!.Chinese);
        Assert.Equal(fallbacks.Latin, previewText.FontFallbacks.Latin);

        var serializer = new NativeRenderContractSerializer();
        Assert.Equal(serializer.SerializeCompositionUtf8(export.Composition),
            serializer.SerializeCompositionUtf8(preview));
        using var document = JsonDocument.Parse(serializer.SerializeUtf8(export));
        var jsonText = document.RootElement.GetProperty("composition").GetProperty("infoBarPlacements")[0]
            .GetProperty("items").EnumerateArray().Single(item => item.GetProperty("id").GetString() == exportText.Id);
        Assert.Equal(sourceHan.AbsolutePath, jsonText.GetProperty("fontFallbacks").GetProperty("chinese")[0]
            .GetProperty("fontPath").GetString());
        var restored = GetText(serializer.Deserialize(serializer.SerializeUtf8(export)).Composition, exportText.Id);
        Assert.Equal(fallbacks.Chinese, restored.FontFallbacks!.Chinese);
        Assert.Equal(fallbacks.Latin, restored.FontFallbacks.Latin);

        string[] Families(IReadOnlyList<NativeFontFace> faces) => faces.Select(face => registry.Resources
                .First(font => font.AbsolutePath == face.FontPath && font.FreeTypeFaceIndex == face.FontFaceIndex)
                .Family)
            .ToArray();
    }

    [Fact]
    public void Mixed_text_preserves_the_primary_Latin_face_and_measures_Chinese_with_the_SC_fallback()
    {
        var registry  = new FontRegistry();
        var primary   = registry.ResolveRequired("font.montserrat.regular");
        var chinese   = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var service   = new NativeTextMeasurementService();
        var fallbacks = new NativeFontFallbacks([Face(chinese)], [Face(primary), Face(chinese)]);

        var latinMetrics   = service.Measure(primary.AbsolutePath, "Photo ", 32, primary.FreeTypeFaceIndex);
        var chineseMetrics = service.Measure(chinese.AbsolutePath, "照片", 32, chinese.FreeTypeFaceIndex);
        var mixedMetrics = service.Measure(primary.AbsolutePath, "Photo 照片", 32, primary.FreeTypeFaceIndex,
            fontFallbacks: fallbacks);

        Assert.Equal(latinMetrics.AdvanceWidthPx + chineseMetrics.AdvanceWidthPx, mixedMetrics.AdvanceWidthPx, 8);
        Assert.Equal(latinMetrics.GlyphCount + chineseMetrics.GlyphCount, mixedMetrics.GlyphCount);
        Assert.True(mixedMetrics.InkBounds.HasInk);
        Assert.True(mixedMetrics.LineHeightPx >= Math.Max(latinMetrics.LineHeightPx, chineseMetrics.LineHeightPx));
    }

    [Fact]
    public void A_missing_fallback_file_and_a_fallback_without_the_glyph_continue_to_the_next_candidate()
    {
        var registry    = new FontRegistry();
        var primary     = registry.ResolveRequired("font.montserrat.regular");
        var chinese     = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var missingPath = Path.Combine(AppContext.BaseDirectory, "assets", "fonts", $"missing-{Guid.NewGuid():N}.ttf");
        var fallbacks   = new NativeFontFallbacks([new NativeFontFace(missingPath), Face(primary), Face(chinese)], []);
        var service     = new NativeTextMeasurementService();

        var expected = service.Measure(chinese.AbsolutePath, "照片", 32, chinese.FreeTypeFaceIndex);
        var actual = service.Measure(primary.AbsolutePath, "照片", 32, primary.FreeTypeFaceIndex,
            fontFallbacks: fallbacks);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void An_unavailable_selected_font_uses_each_script_queue_in_Chinese_first_mixed_text()
    {
        var registry    = new FontRegistry();
        var chinese     = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var latin       = registry.ResolveRequired("font.montserrat.regular");
        var missingPath = Path.Combine(AppContext.BaseDirectory, "assets", "fonts", $"missing-{Guid.NewGuid():N}.ttf");
        var service     = new NativeTextMeasurementService();
        var fallback    = new NativeFontFallbacks([Face(chinese)], [Face(latin), Face(chinese)]);

        var chineseMetrics = service.Measure(chinese.AbsolutePath, "照片 ", 32, chinese.FreeTypeFaceIndex);
        var latinMetrics   = service.Measure(latin.AbsolutePath, "Photo", 32, latin.FreeTypeFaceIndex);
        var actual         = service.Measure(missingPath, "照片 Photo", 32, fontFallbacks: fallback);

        Assert.Equal(chineseMetrics.AdvanceWidthPx + latinMetrics.AdvanceWidthPx, actual.AdvanceWidthPx, 8);
        Assert.Equal(chineseMetrics.GlyphCount + latinMetrics.GlyphCount, actual.GlyphCount);
        Assert.True(actual.InkBounds.HasInk);
    }

    [Fact]
    public void Latin_fallback_queue_retries_when_the_selected_face_cannot_render_Cyrillic()
    {
        var registry  = new FontRegistry();
        var primary   = registry.ResolveRequired("font.italianno.regular");
        var latin     = registry.ResolveRequired("font.montserrat.regular");
        var chinese   = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var service   = new NativeTextMeasurementService();
        var fallbacks = new NativeFontFallbacks([Face(chinese)], [Face(primary), Face(latin), Face(chinese)]);

        var expected = service.Measure(latin.AbsolutePath, "Ж", 32, latin.FreeTypeFaceIndex);
        var actual = service.Measure(primary.AbsolutePath, "Ж", 32, primary.FreeTypeFaceIndex,
            fontFallbacks: fallbacks);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Chinese_queue_reaches_Source_Han_Serif_when_all_earlier_files_are_unavailable()
    {
        var registry   = new FontRegistry();
        var primary    = registry.ResolveRequired("font.montserrat.regular");
        var serif      = registry.ResolveRequired("font.source-han-serif-sc.regular");
        var configured = registry.ResolveGlyphFallbacks(primary)!;
        var queue = configured.Chinese.Select((face, index) => index == configured.Chinese.Count - 1
            ? face
            : face with
            {
                FontPath = Path.Combine(AppContext.BaseDirectory, "assets", "fonts",
                    $"missing-{Guid.NewGuid():N}.ttf"),
            }).ToArray();
        var service = new NativeTextMeasurementService();

        var expected = service.Measure(serif.AbsolutePath, "照片", 32, serif.FreeTypeFaceIndex);
        var actual = service.Measure(primary.AbsolutePath, "照片", 32, primary.FreeTypeFaceIndex,
            fontFallbacks: new NativeFontFallbacks(queue, configured.Latin));

        Assert.Equal(serif.AbsolutePath, queue[^1].FontPath);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Exhausted_fallback_reports_the_missing_codepoint_instead_of_returning_tofu_metrics()
    {
        var primary   = new FontRegistry().ResolveRequired("font.montserrat.regular");
        var service   = new NativeTextMeasurementService();
        var fallbacks = new NativeFontFallbacks([Face(primary)], [Face(primary)]);

        var error = Assert.Throws<InvalidOperationException>(() => service.Measure(primary.AbsolutePath,
            "照", 32, primary.FreeTypeFaceIndex, fontFallbacks: fallbacks));

        Assert.Contains("U+7167", error.Message);
        Assert.Contains("fallback", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Spaces_with_no_ink_are_valid_and_do_not_trigger_fallback_exhaustion()
    {
        var primary  = new FontRegistry().ResolveRequired("font.montserrat.regular");
        var service  = new NativeTextMeasurementService();
        var fallback = new NativeFontFallbacks([], []);

        var expected = service.Measure(primary.AbsolutePath, "   ", 32, primary.FreeTypeFaceIndex);
        var actual = service.Measure(primary.AbsolutePath, "   ", 32, primary.FreeTypeFaceIndex,
            fontFallbacks: fallback);

        Assert.Equal(expected, actual);
        Assert.False(actual.InkBounds.HasInk);
        Assert.True(actual.AdvanceWidthPx > 0);
        Assert.Equal(3u, actual.GlyphCount);
    }

    private static NativeFontFace Face(FontResource font) => new(font.AbsolutePath, font.FreeTypeFaceIndex);

    private static NativeTextInfoBarItem GetText(NativeCompositionPlan composition, string id) =>
        Assert.IsType<NativeTextInfoBarItem>(composition.InfoBarPlacements.SelectMany(placement => placement.Items)
            .Single(item => item.Id == id));
}
