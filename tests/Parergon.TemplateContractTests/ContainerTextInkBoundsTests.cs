using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerTextInkBoundsTests
{
    [Theory]
    [InlineData(-12, 2, 14, 12)]
    [InlineData(-8, 4, 12, 8)]
    [InlineData(-12, 4, 16, 12)]
    public void Single_line_reserves_overhanging_ink_and_places_its_baseline_inside_the_clip(
        double inkTop, double inkBottom, double expectedHeight, double expectedBaseline)
    {
        var metrics = Metrics(inkTop, inkBottom);
        var plan = Build("sample",
            new StubMeasurement(new Dictionary<string, TextMeasurement> { ["sample"] = metrics }));
        var placement = Assert.Single(plan.Layout.Placements);
        var leaf      = Assert.Single(placement.Root.Children);
        var text      = Assert.Single(Texts(plan));

        // Golden dimensions for a 20px advance with ink from x=-3 to x=24.
        Assert.Equal(27, placement.Bounds.Width, 6);
        Assert.Equal(27, leaf.Bounds.Width, 6);
        Assert.Equal(expectedHeight, placement.Bounds.Height, 6);
        Assert.Equal(expectedHeight, leaf.Bounds.Height, 6);
        Assert.Equal(expectedBaseline, text.Bounds.Y + metrics.AscenderPx, 6);
        // Extra ink space belongs to layout; the Native natural line box and
        // declared em stay unchanged instead of stretching the font.
        Assert.Equal(10, text.Bounds.Height, 6);
        Assert.Equal(12, text.FontSizePx, 6);
        var ink = Ink(text, metrics);
        Contains(text.ClipBounds, ink);
        Contains(new ContentPixelRect(leaf.Bounds.X, leaf.Bounds.Y, leaf.Bounds.Width, leaf.Bounds.Height), ink);
        Assert.Equal(0, ink.X, 6);
        Assert.Equal(0, ink.Y, 6);
        Assert.Equal(expectedHeight, ink.Y + ink.Height, 6);
    }

    [Fact]
    public void Multiline_text_uses_each_lines_ink_envelope_without_overlap_or_extra_font_scaling()
    {
        var measurements = new Dictionary<string, TextMeasurement>(StringComparer.Ordinal)
        {
            ["upper"] = Metrics(-12, 2), ["lower"] = Metrics(-8, 4), ["plain"] = Metrics(-8, 2),
        };
        var plan      = Build("upper\nlower\nplain", new StubMeasurement(measurements));
        var placement = Assert.Single(plan.Layout.Placements);
        var leaf      = Assert.Single(placement.Root.Children);
        var texts     = Texts(plan);

        Assert.Equal(["upper", "lower", "plain"], texts.Select(text => text.Text));
        Assert.Equal(36, placement.Bounds.Height, 6);
        Assert.Equal(36, leaf.Bounds.Height, 6);
        double[] expectedBaselines = [12, 22, 34];
        var      previousBottom    = 0d;
        for (var index = 0; index < texts.Length; index++)
        {
            var text    = texts[index];
            var metrics = measurements[text.Text];
            var ink     = Ink(text, metrics);
            Assert.Equal(expectedBaselines[index], text.Bounds.Y + metrics.AscenderPx, 6);
            Assert.Equal(10, text.Bounds.Height, 6);
            Assert.Equal(12, text.FontSizePx, 6);
            Assert.Equal(previousBottom, ink.Y, 6);
            Contains(text.ClipBounds, ink);
            Contains(new ContentPixelRect(leaf.Bounds.X, leaf.Bounds.Y, leaf.Bounds.Width, leaf.Bounds.Height), ink);
            previousBottom = ink.Y + ink.Height;
        }

        Assert.Equal(36, previousBottom, 6);
    }

    private static ContainerNativePlan Build(string text, ITextMeasurementService measurement)
    {
        var document = new ContainerPaintDocument
        {
            Layout = new ContainerLayoutDocument
            {
                InfoBars = [new("bar", new LayoutContainer("root") { Children = [new(new LayoutLeaf("text"))], })],
                Placements =
                [
                    new OverlayContainerPlacement("placement", "bar")
                    {
                        Anchor = OverlayAnchor.TopLeft, Clip = LayoutOverlayClip.Reference,
                    }
                ],
            },
            Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["text"] = new ContainerTextPaint(text, "font.montserrat.regular",
                    new ContainerFontSize(12, ContainerFontSizeUnit.Du), new ArgbColor(255, 0, 0, 0)),
            },
        };
        var builder = new ContainerNativePlanBuilder(new(new()), new FontRegistry(), new LogoRegistry(), measurement);
        return builder.Build(document, new ContainerOutputContext(new(1000, 600), new(1000, 600)));
    }

    private static TextMeasurement Metrics(double inkTop, double inkBottom) =>
        new(20, 8, -2, 10, 1, new TextInkBounds(true, -3, inkTop, 24, inkBottom));

    private static NativeTextInfoBarItem[] Texts(ContainerNativePlan plan) => plan.Composition.InfoBarPlacements
        .SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>().ToArray();

    private static ContentPixelRect Ink(NativeTextInfoBarItem text, TextMeasurement metrics) => new(
        text.Bounds.X + metrics.InkBounds.LeftPx,
        text.Bounds.Y + metrics.AscenderPx + metrics.InkBounds.TopPx,
        metrics.InkBounds.WidthPx, metrics.InkBounds.HeightPx);

    private static void Contains(ContentPixelRect outer, ContentPixelRect ink)
    {
        Assert.True(ink.X >= outer.X && ink.Y >= outer.Y);
        Assert.True(ink.X + ink.Width <= outer.X + outer.Width);
        Assert.True(ink.Y + ink.Height <= outer.Y + outer.Height);
    }

    private sealed class StubMeasurement(IReadOnlyDictionary<string, TextMeasurement> measurements)
        : ITextMeasurementService
    {
        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null) =>
            measurements[text];
    }
}
