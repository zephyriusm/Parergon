using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class FontFallbackHintServiceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t")]
    public async Task Empty_or_blank_text_has_no_hint_and_does_not_measure(string text)
    {
        var diagnostics = new FakeDiagnosticsService(_ => throw new InvalidOperationException());
        var service     = CreateService(diagnostics);

        var hint = await service.GetResolvedHintAsync(Request(text), TestContext.Current.CancellationToken);

        Assert.Null(hint);
        Assert.Empty(diagnostics.Calls);
    }

    [Fact]
    public void Null_arguments_are_rejected_without_starting_diagnostics()
    {
        var diagnostics = new FakeDiagnosticsService(_ => new TextMeasurementDiagnostics(Metrics, []));
        var service     = CreateService(diagnostics);

        Assert.Throws<ArgumentNullException>(() =>
        {
            _ = service.GetResolvedHintAsync(null!, TestContext.Current.CancellationToken);
        });
        Assert.Throws<ArgumentNullException>(() =>
        {
            _ = service.GetResolvedHintAsync(Request(null!), TestContext.Current.CancellationToken);
        });
        Assert.Empty(diagnostics.Calls);
    }

    [Fact]
    public async Task Text_that_uses_only_the_selected_font_has_no_hint()
    {
        var diagnostics = new FakeDiagnosticsService(_ => new TextMeasurementDiagnostics(Metrics, []));
        var service     = CreateService(diagnostics);

        var hint = await service.GetResolvedHintAsync(Request("Photo"), TestContext.Current.CancellationToken);

        Assert.Null(hint);
        Assert.Equal("Photo", Assert.Single(diagnostics.Calls).Text);
    }

    [Theory]
    [InlineData(LocalizationService.ChineseCultureName, "部分字符已使用回退字体：", "（“照片”）")]
    [InlineData(LocalizationService.EnglishCultureName, "Font fallback used: ", "(\"照片\")")]
    public async Task Mixed_text_hint_names_only_the_actual_fallback_characters(
        string culture, string prefix, string quotedCharacters)
    {
        var registry = new FontRegistry();
        var selected = registry.ResolveRequired("font.montserrat.regular");
        var fallback = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var diagnostics = new FakeDiagnosticsService(_ => new TextMeasurementDiagnostics(Metrics,
            [new FontFallbackUsage("照片", fallback.AbsolutePath, fallback.FreeTypeFaceIndex)]));
        var service = new FontFallbackHintService(registry, diagnostics, Localization(culture));

        var hint = await service.GetResolvedHintAsync(Request("Photo 照片"), TestContext.Current.CancellationToken);

        Assert.NotNull(hint);
        Assert.StartsWith(prefix, hint);
        Assert.Contains($"{selected.DisplayName} → {fallback.DisplayName}", hint);
        Assert.Contains(quotedCharacters, hint);
        Assert.DoesNotContain("Photo", hint);
        var call = Assert.Single(diagnostics.Calls);
        Assert.Equal(selected.AbsolutePath, call.FontPath);
        Assert.Equal(selected.FreeTypeFaceIndex, call.FontFaceIndex);
        Assert.Equal(32, call.FontSizePx);
        Assert.NotNull(call.FontFallbacks);
        Assert.Equal(fallback.FreeTypeFaceIndex, call.FontFallbacks.Chinese[0].FontFaceIndex);
    }

    [Fact]
    public async Task Multiline_diagnostics_skip_blank_lines_and_group_characters_by_actual_face()
    {
        var registry = new FontRegistry();
        var sans     = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var serif    = registry.ResolveRequired("font.source-han-serif-sc.regular");
        var diagnostics = new FakeDiagnosticsService(call => new TextMeasurementDiagnostics(Metrics,
            call.Text == "照"
                ? [new FontFallbackUsage("照", sans.AbsolutePath, sans.FreeTypeFaceIndex)]
                :
                [
                    new FontFallbackUsage("片", sans.AbsolutePath, sans.FreeTypeFaceIndex),
                    new FontFallbackUsage("字", serif.AbsolutePath, serif.FreeTypeFaceIndex)
                ]));
        var service = new FontFallbackHintService(registry, diagnostics, Localization());

        var hint = await service.GetResolvedHintAsync(Request("照\r\n \r片字"), TestContext.Current.CancellationToken);

        Assert.NotNull(hint);
        Assert.Equal(["照", "片字"], diagnostics.Calls.Select(call => call.Text));
        Assert.Contains($"{sans.DisplayName}（“照片”）", hint);
        Assert.Contains($"{serif.DisplayName}（“字”）", hint);
        Assert.Equal(2, hint.Split("→", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task Hint_preserves_full_unicode_characters_when_shortening_long_text()
    {
        var registry = new FontRegistry();
        var fallback = registry.ResolveRequired("font.source-han-sans-sc.regular");
        var text     = string.Concat(Enumerable.Repeat("𠀀", 40));
        var diagnostics = new FakeDiagnosticsService(_ => new TextMeasurementDiagnostics(Metrics,
            [new FontFallbackUsage(text, fallback.AbsolutePath, fallback.FreeTypeFaceIndex)]));
        var service = new FontFallbackHintService(registry, diagnostics, Localization());

        var hint = await service.GetResolvedHintAsync(Request(text), TestContext.Current.CancellationToken);

        Assert.NotNull(hint);
        Assert.Contains(string.Concat(Enumerable.Repeat("𠀀", 32)) + "…", hint);
        Assert.DoesNotContain("�", hint);
        Assert.DoesNotContain(text, hint);
    }

    [Fact]
    public async Task Requested_styles_are_passed_to_both_primary_and_fallback_diagnostics()
    {
        var registry    = new FontRegistry();
        var diagnostics = new FakeDiagnosticsService(_ => new TextMeasurementDiagnostics(Metrics, []));
        var service     = new FontFallbackHintService(registry, diagnostics, Localization());
        var selected    = registry.ResolveRequired("font.montserrat.regular");
        var request = new FontFallbackHintRequest(selected, 32,
            registry.ResolveGlyphFallbacks(selected, bold: true, italic: true), "照片", SyntheticBold: true,
            SyntheticItalic: true);

        await service.GetResolvedHintAsync(request, TestContext.Current.CancellationToken);

        var call = Assert.Single(diagnostics.Calls);
        Assert.True(call.SyntheticBold);
        Assert.True(call.SyntheticItalic);
        Assert.NotNull(call.FontFallbacks);
        Assert.True(call.FontFallbacks.Chinese[0].SyntheticItalic);
        var expectedBold = registry.ResolveRequired("font.source-han-sans-sc.bold");
        Assert.Equal(expectedBold.FreeTypeFaceIndex, call.FontFallbacks.Chinese[0].FontFaceIndex);
    }

    [Theory]
    [InlineData("fallback queue exhausted", "部分字符无法显示")]
    [InlineData("The bundled Native text measurement component is unavailable.", "字体回退信息暂不可用")]
    public async Task Diagnostic_failures_return_a_lightweight_hint_without_throwing(
        string failure, string expectedHint)
    {
        var diagnostics = new FakeDiagnosticsService(_ => throw new InvalidOperationException(failure));
        var service     = CreateService(diagnostics);

        var hint = await service.GetResolvedHintAsync(Request("照片"), TestContext.Current.CancellationToken);

        Assert.NotNull(hint);
        Assert.StartsWith(expectedHint, hint);
        Assert.DoesNotContain(failure, hint);
    }

    [Fact]
    public void Cancellation_before_measurement_prevents_diagnostics()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var diagnostics = new FakeDiagnosticsService(_ => new TextMeasurementDiagnostics(Metrics, []));
        var service     = CreateService(diagnostics);

        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            _ = service.GetResolvedHintAsync(Request("照片"), cancellation.Token);
        });
        Assert.Empty(diagnostics.Calls);
    }

    [Fact]
    public async Task Cancellation_during_multiline_measurement_does_not_publish_a_partial_hint()
    {
        using var cancellation = new CancellationTokenSource();
        var diagnostics = new FakeDiagnosticsService(_ =>
        {
            cancellation.Cancel();
            return new TextMeasurementDiagnostics(Metrics, []);
        });
        var service = CreateService(diagnostics);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetResolvedHintAsync(Request("照片\nPhoto"), cancellation.Token));

        Assert.Single(diagnostics.Calls);
    }

    private static FontFallbackHintRequest Request(string text)
    {
        var registry = new FontRegistry();
        var selected = registry.ResolveRequired("font.montserrat.regular");
        return new(selected, 32, registry.ResolveGlyphFallbacks(selected), text);
    }

    private static LocalizationService Localization(string culture = LocalizationService.ChineseCultureName)
        => new(culture, preferencePath: null);

    private static FontFallbackHintService CreateService(FakeDiagnosticsService diagnostics)
        => new(new FontRegistry(), diagnostics, Localization());

    private static readonly TextMeasurement Metrics = new(32, 25, -7, 32, 1,
        new TextInkBounds(true, 0, -25, 30, 7));

    private sealed class FakeDiagnosticsService(
        Func<DiagnosticCall, TextMeasurementDiagnostics> measure) : IFontFallbackDiagnosticsService
    {
        public List<DiagnosticCall> Calls
        {
            get;
        } = [];

        public TextMeasurementDiagnostics MeasureWithFallbackDiagnostics(
            string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null)
        {
            var call = new DiagnosticCall(fontPath, text, fontSizePx, fontFaceIndex,
                syntheticItalic, syntheticBold, fontFallbacks);
            Calls.Add(call);
            return measure(call);
        }
    }

    private sealed record DiagnosticCall(
        string FontPath,
        string Text,
        double FontSizePx,
        int FontFaceIndex,
        bool SyntheticItalic,
        bool SyntheticBold,
        NativeFontFallbacks? FontFallbacks);
}
