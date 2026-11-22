using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryFontHintTests
{
    [Fact]
    public async Task Resolved_plan_font_size_and_explicit_fallbacks_reach_diagnostics_unchanged()
    {
        var fonts       = new FontRegistry();
        var font        = fonts.ResolveForText("font.montserrat.regular", "Photo").Resource;
        var fallbacks   = new NativeFontFallbacks([], []);
        var diagnostics = new RecordingDiagnostics();
        var hints = new FontFallbackHintService(fonts, diagnostics,
            new LocalizationService("en-US", preferencePath: null));

        var result = await hints.GetResolvedHintAsync(new(font, 31.25, fallbacks, "Photo\nCaption", true, true),
            TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.Equal(new[] { "Photo", "Caption" }, diagnostics.Text);
        Assert.All(diagnostics.FontSizes, size => Assert.Equal(31.25, size));
        Assert.All(diagnostics.Queues, queue => Assert.Same(fallbacks, queue));
        Assert.All(diagnostics.Styles, style => Assert.Equal((true, true), style));
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_resolved_font_size_is_rejected_before_starting_diagnostics(double size)
    {
        var fonts       = new FontRegistry();
        var font        = fonts.ResolveForText("font.montserrat.regular", "Photo").Resource;
        var diagnostics = new RecordingDiagnostics();
        var hints = new FontFallbackHintService(fonts, diagnostics,
            new LocalizationService("en-US", preferencePath: null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = hints.GetResolvedHintAsync(new(font, size, new([], []), "Photo"),
                TestContext.Current.CancellationToken);
        });
        Assert.Empty(diagnostics.Text);
    }

    [Fact]
    public void Cancelled_plan_hint_does_not_start_measurement()
    {
        var fonts       = new FontRegistry();
        var font        = fonts.ResolveForText("font.montserrat.regular", "Photo").Resource;
        var diagnostics = new RecordingDiagnostics();
        var hints = new FontFallbackHintService(fonts, diagnostics,
            new LocalizationService("en-US", preferencePath: null));
        Assert.Throws<OperationCanceledException>(() =>
        {
            _ = hints.GetResolvedHintAsync(new(font, 24, new([], []), "Photo"), new CancellationToken(canceled: true));
        });
        Assert.Empty(diagnostics.Text);
    }

    private sealed class RecordingDiagnostics : IFontFallbackDiagnosticsService
    {
        public List<string> Text
        {
            get;
        } = [];

        public List<double> FontSizes
        {
            get;
        } = [];

        public List<NativeFontFallbacks?> Queues
        {
            get;
        } = [];

        public List<(bool, bool)> Styles
        {
            get;
        } = [];

        public TextMeasurementDiagnostics MeasureWithFallbackDiagnostics(string fontPath, string text,
            double fontSizePx,
            int fontFaceIndex = 0, bool syntheticItalic = false, bool syntheticBold = false,
            NativeFontFallbacks? fontFallbacks = null)
        {
            Text.Add(text);
            FontSizes.Add(fontSizePx);
            Queues.Add(fontFallbacks);
            Styles.Add((syntheticItalic, syntheticBold));
            return new(new TextMeasurement(32, 25, -7, 32, 1, new TextInkBounds(true, 0, -25, 30, 7)), []);
        }
    }
}
