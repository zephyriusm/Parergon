using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Xunit;
using TextAlignment = Parergon.App.Models.Templates.Documents.TextAlignment;

namespace Parergon.TemplateContractTests;

public sealed class ContainerTextAlignmentTests
{
    [Theory]
    [InlineData(TextAlignment.Left, false, 0, 0)]
    [InlineData(TextAlignment.Center, false, 20, 40)]
    [InlineData(TextAlignment.Right, false, 40, 80)]
    [InlineData(TextAlignment.Left, true, 0, 0)]
    [InlineData(TextAlignment.Center, true, 20, 40)]
    [InlineData(TextAlignment.Right, true, 40, 80)]
    public void Each_line_aligns_inside_its_assigned_fixed_or_fill_box_without_moving_the_box(
        TextAlignment alignment, bool fill, double firstX, double secondX)
    {
        var plan  = Build(alignment, fill);
        var box   = Assert.Single(Assert.Single(plan.Layout.Placements).Root.Children);
        var texts = Texts(plan);

        Assert.Equal(100, box.Bounds.Width, 6);
        Assert.Equal(0, box.Bounds.X, 6);
        Assert.Equal(2, texts.Length);
        Assert.Equal(firstX, texts[0].Bounds.X, 6);
        Assert.Equal(secondX, texts[1].Bounds.X, 6);
        Assert.Equal(60, texts[0].Bounds.Width, 6);
        Assert.Equal(20, texts[1].Bounds.Width, 6);
        Assert.Equal(12, texts[1].Bounds.Y - texts[0].Bounds.Y, 6);
    }

    [Theory]
    [InlineData(TextAlignment.Left, 0)]
    [InlineData(TextAlignment.Center, 1.5)]
    [InlineData(TextAlignment.Right, 3)]
    public void Alignment_reserves_negative_bearings_and_right_overhang(TextAlignment alignment, double inkLeft)
    {
        var metrics = new TextMeasurement(20, 8, -2, 10, 1, new TextInkBounds(true, -3, -8, 24, 2));
        var plan    = Build(alignment, false, "overhang", 30, new Measurement(metrics));
        var text    = Assert.Single(Texts(plan));

        Assert.Equal(inkLeft, text.Bounds.X + metrics.InkBounds.LeftPx, 6);
        Assert.Equal(inkLeft + 27, text.Bounds.X + metrics.InkBounds.RightPx, 6);
        Assert.Equal(30, Assert.Single(Assert.Single(plan.Layout.Placements).Root.Children).Bounds.Width);
    }

    [Fact]
    public void Oversized_right_aligned_lines_keep_the_right_edge_and_retain_parent_clipping()
    {
        var plan = Build(TextAlignment.Right, false, "longer", 30);
        var text = Assert.Single(Texts(plan));

        Assert.Equal(-30, text.Bounds.X, 6);
        Assert.Equal(30, text.Bounds.X + text.Bounds.Width, 6);
        Assert.Equal(0, text.ClipBounds.X, 6);
        Assert.Equal(30, text.ClipBounds.Width, 6);
    }

    [Fact]
    public void Unsupported_alignment_is_rejected_before_building_a_plan()
    {
        Assert.Throws<ContainerLayoutException>(() => Build((TextAlignment)99, false));
    }

    private static ContainerNativePlan Build(TextAlignment alignment, bool fill, string content = "longer\nhi",
        double width = 100, ITextMeasurementService? measurement = null)
    {
        var document = new ContainerPaintDocument
        {
            Layout = new ContainerLayoutDocument
            {
                InfoBars =
                [
                    new("bar",
                        new LayoutContainer("root")
                        {
                            CrossAlignment = LayoutAlignment.Start,
                            Children =
                            [
                                new(new LayoutLeaf("text"))
                                {
                                    Width = fill ? LayoutAxisSize.Fill() : LayoutAxisSize.Fixed(width),
                                }
                            ],
                        })
                ],
                Placements =
                [
                    new OverlayContainerPlacement("placement", "bar")
                    {
                        Anchor = OverlayAnchor.TopLeft,
                        Width  = LayoutAxisSize.Fixed(width),
                        Height = LayoutAxisSize.Fixed(80),
                        Clip   = LayoutOverlayClip.Reference,
                    }
                ],
            },
            Leaves = new Dictionary<string, ContainerLeafPaint>
            {
                ["text"] = new ContainerTextPaint(content, "font.montserrat.regular",
                    new ContainerFontSize(12, ContainerFontSizeUnit.Du), new ArgbColor(255, 0, 0, 0))
                {
                    Alignment = alignment,
                },
            },
        };
        return new ContainerNativePlanBuilder(new(new()), new FontRegistry(), new LogoRegistry(),
                measurement ?? new Measurement())
            .Build(document, new(new(1000, 600), new(1000, 600)));
    }

    private static NativeTextInfoBarItem[] Texts(ContainerNativePlan plan) => plan.Composition.InfoBarPlacements
        .SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>().ToArray();

    private sealed class Measurement(TextMeasurement? fixedMetrics = null) : ITextMeasurementService
    {
        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null) =>
            fixedMetrics ?? new(text.Length * 10, 9, -3, 12, (uint)text.Length,
                new TextInkBounds(true, 0, -9, text.Length * 10, 3));
    }
}
