using System.Text.Json;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerV8BridgeTests
{
    private static readonly ArgbColor Black = new(255, 0, 0, 0);

    [Fact]
    public void Relative_limits_use_the_assigned_parent_and_photo_axes()
    {
        var slot = new LayoutChildSlot(new LayoutLeaf("leaf"))
        {
            Width = LayoutAxisSize.Content() with
            {
                MinimumLength = new LayoutLength(0.25, LayoutLengthReference.ParentWidth),
                MaximumLength = new LayoutLength(0.2, LayoutLengthReference.PhotoHeight),
            },
        };
        var root     = new LayoutContainer("root") { Children = [slot] };
        var engine   = new ContainerLayoutEngine();
        var measured = engine.Measure(root, Context(200, 100), new FixedMeasurer(new DuSize(10, 10)));
        var arranged = engine.Arrange(measured, new DuRect(0, 0, 200, 100), new DuRect(0, 0, 200, 100));
        Assert.Equal(50, Assert.Single(arranged.Children).Bounds.Width);
        var invalid = root with
        {
            Children =
            [
                slot with
                {
                    Width = slot.Width with
                    {
                        MaximumLength = new LayoutLength(0.2, LayoutLengthReference.ParentWidth),
                    }
                }
            ]
        };
        Assert.Throws<ContainerLayoutException>(() =>
            engine.Measure(invalid, Context(200, 100), new FixedMeasurer(new DuSize(10, 10))));
    }

    [Fact]
    public void Parent_relative_content_minimum_cannot_make_an_intrinsic_parent_definite()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("leaf"))
                {
                    Width = LayoutAxisSize.Content() with
                    {
                        MinimumLength = new LayoutLength(0.5, LayoutLengthReference.ParentWidth)
                    },
                }
            ]
        };
        var error = Assert.Throws<ContainerLayoutException>(() => new ContainerLayoutEngine().Measure(root,
            new LayoutMeasureContext(new DuSize(1000, 600), AxisConstraint.Intrinsic(0, 200),
                AxisConstraint.Definite(100)),
            new FixedMeasurer(new DuSize(10, 10))));
        Assert.Contains("Cyclic", error.Message);
    }

    [Fact]
    public void Fill_limits_are_resolved_before_allocation_and_retained_for_arrangement()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("fixed")) { Width = LayoutAxisSize.Fixed(40) },
                new LayoutChildSlot(new LayoutLeaf("fill"))
                {
                    Width = LayoutAxisSize.Fill() with
                    {
                        MinimumLength = new LayoutLength(0.2, LayoutLengthReference.ParentWidth),
                        MaximumLength = new LayoutLength(0.5, LayoutLengthReference.ParentWidth),
                    }
                },
            ]
        };
        var engine   = new ContainerLayoutEngine();
        var measured = engine.Measure(root, Context(200, 100), new FixedMeasurer(new DuSize(10, 10)));
        var arranged = engine.Arrange(measured, new DuRect(0, 0, 200, 100), new DuRect(0, 0, 200, 100));
        Assert.Equal(100, arranged.Children[1].Bounds.Width);
    }

    [Fact]
    public void A_graphic_content_axis_uses_the_other_design_axis_and_intrinsic_ratio()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("graphic") { IntrinsicAspectRatio = 2 })
                {
                    Width = LayoutAxisSize.Content(), Height = LayoutAxisSize.Fixed(40),
                }
            ]
        };
        var engine   = new ContainerLayoutEngine();
        var measured = engine.Measure(root, Context(200, 100), new FixedMeasurer(DuSize.Zero));
        var arranged = engine.Arrange(measured, new DuRect(0, 0, 200, 100), new DuRect(0, 0, 200, 100));
        Assert.Equal(new DuSize(80, 40),
            new DuSize(arranged.Children[0].Bounds.Width, arranged.Children[0].Bounds.Height));
    }

    [Fact]
    public void Two_graphic_content_axes_report_a_dependency_instead_of_using_source_pixels()
    {
        var root = new LayoutContainer("root")
        {
            Children = [new LayoutChildSlot(new LayoutLeaf("graphic") { IntrinsicAspectRatio = 2 })]
        };
        var error = Assert.Throws<ContainerLayoutException>(() =>
            new ContainerLayoutEngine().Measure(root, Context(200, 100), new FixedMeasurer(DuSize.Zero)));
        Assert.Contains("Cyclic", error.Message);
    }

    [Fact]
    public void Grid_row_and_column_gaps_remain_independent()
    {
        var root = new LayoutContainer("root")
        {
            Kind      = LayoutContainerKind.Grid,
            Rows      = [LayoutAxisSize.Fixed(20), LayoutAxisSize.Fixed(20)],
            Columns   = [LayoutAxisSize.Fixed(30), LayoutAxisSize.Fixed(30)],
            RowGap    = 7,
            ColumnGap = 11,
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("first")),
                new LayoutChildSlot(new LayoutLeaf("last")) { Row = 1, Column = 1 }
            ],
        };
        var engine = new ContainerLayoutEngine();
        var measured = engine.Measure(root,
            new LayoutMeasureContext(new DuSize(1000, 600), AxisConstraint.Intrinsic(), AxisConstraint.Intrinsic()),
            new FixedMeasurer(new DuSize(10, 10)));
        Assert.Equal(new DuSize(71, 47), measured.DesiredSize);
        var arranged = engine.Arrange(measured, new DuRect(0, 0, 71, 47), new DuRect(0, 0, 71, 47));
        Assert.Equal(41, arranged.Children[1].Bounds.X);
        Assert.Equal(32, arranged.Children[1].Bounds.Y);
    }

    [Fact]
    public void Overlay_offsets_preserve_signed_parent_and_photo_references()
    {
        var root = new LayoutContainer("root") { EmptyBehavior = LayoutEmptyBehavior.Keep };
        var doc = new ContainerLayoutDocument
        {
            InfoBars = [new LayoutInfoBar("bar", root)],
            Placements =
            [
                new OverlayContainerPlacement("overlay", "bar")
                {
                    Width         = LayoutAxisSize.Fixed(100),
                    Height        = LayoutAxisSize.Fixed(50),
                    Anchor        = OverlayAnchor.TopLeft,
                    OffsetXLength = new LayoutLength(0.1, LayoutLengthReference.ParentWidth),
                    OffsetYLength = new LayoutLength(-0.2, LayoutLengthReference.PhotoHeight),
                }
            ],
        };
        var result = new ContainerPlacementResolver(new ContainerLayoutEngine()).Resolve(doc,
            new RasterImageSize(1000, 600), new FixedMeasurer(DuSize.Zero));
        Assert.Equal(100, result.Placements[0].Bounds.X);
        Assert.Equal(-120, result.Placements[0].Bounds.Y);
    }

    [Fact]
    public void Frame_content_thickness_resolves_photo_relative_limits()
    {
        var root = new LayoutContainer("root") { Children = [new LayoutChildSlot(new LayoutLeaf("leaf"))] };
        var doc = new ContainerLayoutDocument
        {
            InfoBars = [new LayoutInfoBar("bar", root)],
            Frame    = new ContainerFrame { Bottom = ContainerFrameEdge.InfoBar("bottom") },
            Placements =
            [
                new FrameContainerPlacement("bottom", "bar",
                    LayoutAxisSize.Content() with
                    {
                        MinimumLength = new LayoutLength(0.1, LayoutLengthReference.PhotoHeight),
                        MaximumLength = new LayoutLength(0.2, LayoutLengthReference.PhotoHeight),
                    })
            ],
        };
        var result = new ContainerPlacementResolver(new ContainerLayoutEngine()).Resolve(doc,
            new RasterImageSize(1000, 600), new FixedMeasurer(new DuSize(10, 10)));
        Assert.Equal(60, result.Placements[0].Bounds.Height);
    }

    [Fact]
    public void Explicit_font_faces_fallbacks_line_height_and_glyph_separators_reach_physical_text()
    {
        var fallback =
            new NativeFontFallbacks([], [new NativeFontFace(Path.GetFullPath("fallback.ttf"), 0, false, false)]);
        var text = Text("X\nY") with { FontFallbacks = fallback, LineHeightMultiplier = 2 };
        var root = new LayoutContainer("root")
        {
            Separator = new LayoutSeparator(10, 20),
            Children =
                [new LayoutChildSlot(new LayoutLeaf("first")), new LayoutChildSlot(new LayoutLeaf("second"))],
        };
        var measurer = new FixedTextMeasurer();
        var doc =
            Overlay(root, new Dictionary<string, ContainerLeafPaint> { ["first"] = text, ["second"] = Text("B") }) with
            {
                GlyphSeparators = new Dictionary<string, ContainerTextPaint> { ["root"] = Text("·") },
            };
        var plan = Builder(measurer).Build(doc, Output());
        var items = plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>()
            .ToArray();
        var first  = items.Single(item => item.Text == "X");
        var second = items.Single(item => item.Text == "Y");
        Assert.Equal(40, second.Bounds.Y - first.Bounds.Y);
        Assert.Equal(80, plan.Layout.Placements[0].Root.Children[0].Bounds.Height);
        Assert.Same(fallback, first.FontFallbacks);
        Assert.False(first.SyntheticBold);
        Assert.False(first.SyntheticItalic);
        Assert.Contains(items, item => item.Text == "·");
        Assert.Contains(measurer.Fallbacks, value => ReferenceEquals(value, fallback));
    }

    [Fact]
    public void Relative_separator_cross_length_uses_its_container_content_box()
    {
        var root = new LayoutContainer("root")
        {
            Separator =
                new LayoutSeparator(2) { CrossLength = new LayoutLength(0.5, LayoutLengthReference.ParentHeight) },
            Children = [new LayoutChildSlot(new LayoutLeaf("a")), new LayoutChildSlot(new LayoutLeaf("b"))],
        };
        var doc =
            Overlay(root, new Dictionary<string, ContainerLeafPaint> { ["a"] = Text("A"), ["b"] = Text("B") }) with
            {
                SeparatorColors = new Dictionary<string, ArgbColor> { ["root"] = Black },
            };
        var overlay = Assert.IsType<OverlayContainerPlacement>(doc.Layout.Placements[0]);
        doc = doc with
        {
            Layout = doc.Layout with
            {
                Placements =
                [overlay with { Width = LayoutAxisSize.Fixed(200), Height = LayoutAxisSize.Fixed(100), }]
            }
        };
        var plan = Builder(new FixedTextMeasurer()).Build(doc, Output());
        var separator = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeDividerInfoBarItem>());
        Assert.Equal(2, separator.Bounds.Width);
        Assert.Equal(50, separator.Bounds.Height);
    }

    [Fact]
    public void Registered_icon_resources_tint_and_independent_opacity_bypass_logo_lookup()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("icon"))
                {
                    Width = LayoutAxisSize.Fixed(60), Height = LayoutAxisSize.Fixed(30),
                }
            ]
        };
        var tint = new ArgbColor(180, 12, 34, 56);
        var doc = Overlay(root,
            new Dictionary<string, ContainerLeafPaint>
            {
                ["icon"] = new ContainerGraphicPaint("icon.fixture", DuSize.Zero)
                {
                    ResolvedResource =
                        new ResolvedLogo("icon.fixture", Path.GetFullPath("icon.svg"), LogoFormat.Svg,
                            new LogoIntrinsicSize(2, 1)),
                    TintColor = tint,
                    Opacity   = 0.4,
                }
            });
        var plan = Builder(new FixedTextMeasurer()).Build(doc, Output());
        var graphic = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeLogoInfoBarItem>());
        Assert.Equal("icon.fixture", graphic.Logo.AssetId);
        Assert.Equal(tint, graphic.Logo.TintColor);
        Assert.Equal(0.4, graphic.Logo.Opacity);
        Assert.False(graphic.Logo.PreserveColor);
        using var json =
            JsonDocument.Parse(new NativeRenderContractSerializer().SerializeCompositionUtf8(plan.Composition));
        Assert.Equal(0.4,
            json.RootElement.GetProperty("infoBarPlacements")[0].GetProperty("items")[0].GetProperty("logo")
                .GetProperty("opacity").GetDouble());
    }

    [Fact]
    public void Border_colors_are_part_of_the_background_composition()
    {
        var red  = new ArgbColor(255, 255, 0, 0);
        var blue = new ArgbColor(255, 0, 0, 255);
        var doc = new ContainerPaintDocument
        {
            Layout = new ContainerLayoutDocument
            {
                Frame = new ContainerFrame
                {
                    Top  = ContainerFrameEdge.Border(new LayoutLength(20)),
                    Left = ContainerFrameEdge.Border(new LayoutLength(10)),
                }
            },
            FrameColors =
                new Dictionary<CanvasSide, ArgbColor> { [CanvasSide.Top] = red, [CanvasSide.Left] = blue },
        };
        var plan = Builder(new FixedTextMeasurer()).Build(doc, Output());
        Assert.Equal(red, plan.Composition.Layout.Frame.Top.Color);
        Assert.Equal(blue, plan.Composition.Layout.Frame.Left.Color);
        Assert.Equal(new PixelRect(0, 0, 10, 620), plan.Composition.Layout.Frame.Left.Bounds);
        Assert.Equal(new PixelRect(10, 0, 1000, 20), plan.Composition.Layout.Frame.Top.Bounds);
    }

    [Theory]
    [InlineData(true, 40, 4)]
    [InlineData(false, 4, 20)]
    public void Rules_paint_only_their_centered_stroke_inside_the_design_box(bool horizontal, int width, int height)
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("rule", LayoutLeafKind.Rule))
                {
                    Width = LayoutAxisSize.Fixed(40), Height = LayoutAxisSize.Fixed(20),
                }
            ]
        };
        var doc = Overlay(root,
            new Dictionary<string, ContainerLeafPaint>
            {
                ["rule"] = new ContainerRectanglePaint(DuSize.Zero, Black)
                {
                    StrokeWidthDu = 4, HorizontalRule = horizontal,
                }
            });
        var plan = Builder(new FixedTextMeasurer()).Build(doc, Output());
        var rule = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeDividerInfoBarItem>());
        Assert.Equal(width, rule.Bounds.Width);
        Assert.Equal(height, rule.Bounds.Height);
    }

    private static LayoutMeasureContext Context(double width, double height) => new(new DuSize(1000, 600),
        AxisConstraint.Definite(width), AxisConstraint.Definite(height));

    private static ContainerOutputContext Output() =>
        new(new RasterImageSize(1000, 600), new RasterImageSize(1000, 600));

    private static ContainerNativePlanBuilder Builder(ITextMeasurementService text) => new(
        new ContainerPlacementResolver(new ContainerLayoutEngine()), new FontRegistry(), new LogoRegistry(), text);

    private static ContainerTextPaint Text(string text) =>
        new(text, "fixture", new ContainerFontSize(20, ContainerFontSizeUnit.Du), Black)
        {
            ResolvedFont = new FontResource("fixture", "fixture", "fixture", "normal", 400, "fixture.ttf",
                Path.GetFullPath("fixture.ttf"), true),
        };

    private static ContainerPaintDocument
        Overlay(LayoutContainer root, IReadOnlyDictionary<string, ContainerLeafPaint> leaves) => new()
    {
        Layout = new ContainerLayoutDocument
        {
            InfoBars   = [new LayoutInfoBar("bar", root)],
            Placements = [new OverlayContainerPlacement("overlay", "bar") { Anchor = OverlayAnchor.TopLeft }],
        },
        Leaves = leaves,
    };

    private sealed class FixedMeasurer(DuSize size) : ILayoutLeafMeasurer
    {
        public LayoutLeafMeasurement Measure(LayoutLeaf leaf) => new(size);
    }

    private sealed class FixedTextMeasurer : ITextMeasurementService
    {
        public List<NativeFontFallbacks?> Fallbacks
        {
            get;
        } = [];

        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null)
        {
            Fallbacks.Add(fontFallbacks);
            return new TextMeasurement(10, 15, -5, 20, 1, new TextInkBounds(true, 0, -15, 10, 5));
        }
    }
}
