using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerCanvasCompositionTests
{
    [Fact]
    public void Portrait_ratio_adds_sidebar_whitespace_while_preserving_photo_and_content_sizes()
    {
        var document = SideDocument() with
        {
            Canvas = Policy(),
            Frame = new ContainerFrame
            {
                Top = Border(58), Bottom = Border(58), Right = Border(70), Left = ContainerFrameEdge.InfoBar("side"),
            },
        };
        var baseline = Resolve(document with { Canvas = new() }, new(600, 900));
        var measured = new RecordingMeasurer();
        var layout   = Resolve(document, new(600, 900), measured);
        var sidebar  = Placement(layout, "side");
        var leaf     = Assert.Single(sidebar.Root.Children);

        Assert.Equal(new RasterImageSize(1056, 1005), layout.CanvasPixelSize);
        Assert.True(layout.CanvasPixelSize.Width >= 1.05 * layout.CanvasPixelSize.Height);
        Assert.True(sidebar.Bounds.Width > Placement(baseline, "side").Bounds.Width);
        Assert.Equal(baseline.Photo.Width, layout.Photo.Width);
        Assert.Equal(baseline.Photo.Height, layout.Photo.Height);
        Assert.Equal(baseline.Photo.Y, layout.Photo.Y);
        Assert.Equal(baseline.Canvas.Height, layout.Canvas.Height);
        Assert.Equal(100, leaf.Bounds.Width, 8);
        Assert.Equal(20, leaf.Bounds.Height, 8);
        Assert.Equal(new[] { "value" }, measured.Calls);
    }

    [Fact]
    public void An_already_satisfied_ratio_keeps_the_natural_sidebar_and_canvas()
    {
        var document    = SideDocument();
        var baseline    = Resolve(document);
        var constrained = Resolve(document with { Canvas = Policy() });

        Assert.Equal(baseline.Canvas, constrained.Canvas);
        Assert.Equal(baseline.Photo, constrained.Photo);
        Assert.Equal(baseline.CanvasPixelSize, constrained.CanvasPixelSize);
        Assert.Equal(Placement(baseline, "side").Bounds, Placement(constrained, "side").Bounds);
    }

    [Fact]
    public void Extra_width_can_be_assigned_to_the_right_without_moving_the_photo()
    {
        var document = SideDocument(CanvasSide.Right) with { Canvas = Policy(CanvasSide.Right) };
        var baseline = Resolve(document with { Canvas = new() }, new(600, 900));
        var layout   = Resolve(document, new(600, 900));

        Assert.Equal(baseline.Photo, layout.Photo);
        Assert.Equal(baseline.Canvas.Height, layout.Canvas.Height);
        Assert.True(layout.CanvasPixelSize.Width >= 1.05 * layout.CanvasPixelSize.Height);
        Assert.True(Placement(layout, "side").Bounds.Width > Placement(baseline, "side").Bounds.Width);
        Assert.Equal(layout.Photo.Right, Placement(layout, "side").Bounds.X);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_minimum_ratios_report_a_canvas_path(double ratio)
    {
        AssertCanvasFailure(SideDocument() with { Canvas = new() { MinimumAspectRatio = ratio } });
    }

    [Fact]
    public void A_finite_ratio_that_overflows_supported_canvas_dimensions_reports_a_canvas_path()
    {
        AssertCanvasFailure(SideDocument() with { Canvas = new() { MinimumAspectRatio = double.MaxValue } });
    }

    [Theory]
    [InlineData(CanvasSide.Top)]
    [InlineData(CanvasSide.Bottom)]
    [InlineData((CanvasSide)99)]
    public void Width_growth_requires_a_horizontal_direction(CanvasSide side)
    {
        AssertCanvasFailure(SideDocument() with { Canvas = Policy(side) });
    }

    [Theory]
    [InlineData("none")]
    [InlineData("border")]
    [InlineData("fixed")]
    public void Ratio_growth_requires_an_explicit_content_sidebar_even_if_the_current_photo_is_wide(string kind)
    {
        var document = SideDocument() with { Canvas = Policy() };
        if (kind == "fixed")
        {
            document = document with
            {
                Placements = [new FrameContainerPlacement("side", "bar", LayoutAxisSize.Fixed(100))]
            };
        }
        else
        {
            document = document with
            {
                InfoBars = [],
                Placements = [],
                Frame = new ContainerFrame { Left = kind == "border" ? Border(100) : ContainerFrameEdge.None },
            };
        }

        AssertCanvasFailure(document);
    }

    [Fact]
    public void The_sidebar_maximum_is_not_silently_exceeded_to_satisfy_the_canvas_ratio()
    {
        var document = SideDocument() with
        {
            Canvas = Policy(),
            Placements = [new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content(max: 200))],
        };

        var error = Assert.Throws<ContainerLayoutException>(() => Resolve(document, new(600, 900)));
        Assert.Equal("placements[side].thickness.maximum", error.Path);
        Assert.Contains("minimum canvas aspect ratio", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fractional_sidebar_maximum_can_satisfy_the_ratio_by_final_pixel_rounding_without_being_exceeded()
    {
        var document = SideDocument() with
        {
            Canvas = new() { MinimumAspectRatio = 3 },
            Placements = [new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content(max: 579.5))],
        };
        var layout = Resolve(document);

        // The 540px canvas needs 1620px width. With the 1000px photo and
        // 40px opposite border, a continuous 580px sidebar reaches that
        // exact edge. A 579.5px maximum already rounds the canvas to 1620px.
        Assert.Equal(new RasterImageSize(1620, 540), layout.CanvasPixelSize);
        Assert.Equal(579.5, Placement(layout, "side").Bounds.Width, 8);
        Assert.Equal(1619.5, layout.Canvas.Width, 8);
        Assert.True(layout.CanvasPixelSize.Width >= 3 * layout.CanvasPixelSize.Height);
    }

    [Theory]
    [InlineData(CanvasSide.Left)]
    [InlineData(CanvasSide.Right)]
    public void A_full_height_sidebar_owns_its_two_corners_and_uses_canvas_center_with_asymmetric_borders(
        CanvasSide side)
    {
        var document = SideDocument(side) with
        {
            Placements =
            [
                new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content())
                {
                    Span = LayoutFrameSpan.Canvas
                }
            ],
        };
        var layout  = Resolve(document);
        var sidebar = Placement(layout, "side");
        var leaf    = Assert.Single(sidebar.Root.Children);

        Assert.Equal(0, sidebar.Bounds.Y);
        Assert.Equal(540, sidebar.Bounds.Height);
        Assert.Equal(sidebar.Bounds, sidebar.Clip);
        Assert.Equal(270, leaf.Bounds.Y + leaf.Bounds.Height / 2, 8);
        Assert.Equal(260, layout.Photo.Y + layout.Photo.Height / 2, 8);
        Assert.Equal(sidebar.Bounds, sidebar.Root.Bounds);
        Assert.Equal(sidebar.Clip, sidebar.Root.Clip);
    }

    [Fact]
    public void Both_vertical_sidebars_can_span_the_canvas_without_overlapping_the_photo_or_each_other()
    {
        var document = new ContainerLayoutDocument
        {
            InfoBars =
            [
                new("left-bar", Root("left-root", "left-value")), new("right-bar", Root("right-root", "right-value"))
            ],
            Placements =
            [
                new FrameContainerPlacement("left", "left-bar", LayoutAxisSize.Fixed(40))
                {
                    Span = LayoutFrameSpan.Canvas
                },
                new FrameContainerPlacement("right", "right-bar", LayoutAxisSize.Fixed(60))
                {
                    Span = LayoutFrameSpan.Canvas
                },
            ],
            Frame = new()
            {
                Top    = Border(10),
                Bottom = Border(30),
                Left   = ContainerFrameEdge.InfoBar("left"),
                Right  = ContainerFrameEdge.InfoBar("right")
            },
        };
        var measurer = new RecordingMeasurer();
        var layout   = Resolve(document, measurer: measurer);
        var left     = Placement(layout, "left");
        var right    = Placement(layout, "right");

        Assert.Equal(new DuRect(0, 0, 40, 540), left.Bounds);
        Assert.Equal(new DuRect(1040, 0, 60, 540), right.Bounds);
        Assert.False(left.Bounds.Intersect(layout.Photo).HasArea);
        Assert.False(right.Bounds.Intersect(layout.Photo).HasArea);
        Assert.False(left.Bounds.Intersect(right.Bounds).HasArea);
        Assert.Equal(new[] { "left-value", "right-value" }, measurer.Calls.OrderBy(id => id));
    }

    [Theory]
    [InlineData(CanvasSide.Top)]
    [InlineData(CanvasSide.Bottom)]
    public void Horizontal_canvas_spanning_is_explicitly_rejected_in_this_initial_policy(CanvasSide side)
    {
        var document = SideDocument(side) with
        {
            Placements =
            [
                new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content())
                {
                    Span = LayoutFrameSpan.Canvas
                }
            ],
        };
        var error = Assert.Throws<ContainerLayoutException>(() => Resolve(document));
        Assert.False(string.IsNullOrWhiteSpace(error.Path));
    }

    [Fact]
    public void An_unknown_span_is_not_treated_as_photo_or_canvas()
    {
        var document = SideDocument() with
        {
            Placements =
            [new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content()) { Span = (LayoutFrameSpan)99 }],
        };

        var error = Assert.Throws<ContainerLayoutException>(() => Resolve(document));
        Assert.False(string.IsNullOrWhiteSpace(error.Path));
    }

    [Fact]
    public void Along_axis_fill_is_measured_against_full_canvas_height_after_inset()
    {
        var root = new LayoutContainer("root")
        {
            Direction = LayoutStackDirection.Vertical,
            Gap       = 10,
            Children =
            [
                new(new LayoutLeaf("header")) { Width = LayoutAxisSize.Fixed(40), Height = LayoutAxisSize.Fixed(40) },
                new(new LayoutLeaf("fill")) { Width   = LayoutAxisSize.Fixed(40), Height = LayoutAxisSize.Fill() },
            ],
        };
        var document = SideDocument(root: root) with
        {
            Placements =
            [
                new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content())
                {
                    Span = LayoutFrameSpan.Canvas, Inset = new DuInsets(3, 5, 7, 15),
                }
            ],
        };
        var measurer = new RecordingMeasurer();
        var layout   = Resolve(document, measurer: measurer);
        var sidebar  = Placement(layout, "side");

        Assert.Equal(new DuRect(3, 5, 40, 520), sidebar.Root.Bounds);
        Assert.Equal(470, sidebar.Root.Children[1].Bounds.Height, 8);
        Assert.Equal(55, sidebar.Root.Children[1].Bounds.Y, 8);
        Assert.Equal(525, sidebar.Root.Children[1].Bounds.Bottom, 8);
        Assert.Equal(2, measurer.Calls.Count);
        Assert.Equal(2, measurer.Calls.Distinct().Count());
    }

    [Fact]
    public void Parent_height_ratios_use_the_final_full_height_content_box_during_measure()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new(new LayoutLeaf("half"))
                {
                    Width  = LayoutAxisSize.Fixed(40),
                    Height = LayoutAxisSize.Fixed(new LayoutLength(0.5, LayoutLengthReference.ParentHeight)),
                }
            ],
        };
        var document = SideDocument(root: root) with
        {
            Placements =
            [
                new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content())
                {
                    Span = LayoutFrameSpan.Canvas, Inset = new DuInsets(3, 5, 7, 15),
                }
            ],
        };
        var sidebar = Placement(Resolve(document), "side");
        var child   = Assert.Single(sidebar.Root.Children);

        Assert.Equal(260, child.Bounds.Height, 8);
        Assert.Equal(135, child.Bounds.Y, 8);
    }

    [Fact]
    public void Canvas_ratio_and_spanning_still_leave_the_content_normal_axis_intrinsic()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new(new LayoutLeaf("normal-fill"))
                {
                    Width = LayoutAxisSize.Fill(), Height = LayoutAxisSize.Fixed(20)
                }
            ],
        };
        var document = SideDocument(root: root) with
        {
            Canvas = Policy(),
            Placements =
            [
                new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content())
                {
                    Span = LayoutFrameSpan.Canvas
                }
            ],
        };

        var error = Assert.Throws<ContainerLayoutException>(() => Resolve(document, new(600, 900)));
        Assert.Contains("normal-fill", error.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void A_frame_relative_overlay_receives_the_final_expanded_full_height_sidebar()
    {
        var document = SideDocument() with
        {
            Canvas = Policy(),
            InfoBars = [new("bar", Root()), new("overlay-bar", Root("overlay-root", "overlay-value"))],
            Placements =
            [
                new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content()) { Span = LayoutFrameSpan.Canvas },
                new OverlayContainerPlacement("overlay", "overlay-bar")
                {
                    Reference = LayoutOverlayReference.FramePlacement("side"),
                    Clip      = LayoutOverlayClip.Reference,
                    Width     = LayoutAxisSize.Fill(),
                    Height    = LayoutAxisSize.Fill(),
                    Anchor    = OverlayAnchor.TopLeft,
                },
            ],
        };
        var layout  = Resolve(document, new(600, 900));
        var side    = Placement(layout, "side");
        var overlay = Placement(layout, "overlay");

        Assert.Equal(side.Bounds, overlay.Bounds);
        Assert.Equal(side.Clip, overlay.Clip);
        Assert.Equal(layout.Canvas.Height, overlay.Bounds.Height);
        Assert.True(side.Bounds.Width > 100);
        Assert.Equal(layout.CanvasPixelSize,
            Resolve(document with { Placements = [document.Placements[0]] }, new(600, 900)).CanvasPixelSize);
    }

    [Fact]
    public void Full_height_sidebar_and_top_information_bar_have_disjoint_corner_ownership()
    {
        var document = SideDocument() with
        {
            InfoBars = [new("bar", Root()), new("top-bar", Root("top-root", "top-value"))],
            Placements =
            [
                new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content()) { Span = LayoutFrameSpan.Canvas },
                new FrameContainerPlacement("top", "top-bar", LayoutAxisSize.Fixed(10)),
            ],
            Frame = new()
            {
                Top    = ContainerFrameEdge.InfoBar("top"),
                Bottom = Border(30),
                Right  = Border(40),
                Left   = ContainerFrameEdge.InfoBar("side")
            },
        };
        var layout = Resolve(document);
        var side   = Placement(layout, "side");
        var top    = Placement(layout, "top");

        Assert.Equal(0, side.Bounds.Y);
        Assert.Equal(layout.Canvas.Height, side.Bounds.Height);
        Assert.Equal(layout.Photo.X, top.Bounds.X);
        Assert.Equal(layout.Photo.Width, top.Bounds.Width);
        Assert.False(side.Bounds.Intersect(top.Bounds).HasArea);
    }

    [Fact]
    public void Oversized_vertical_content_is_clipped_instead_of_growing_the_canvas_height()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new(new LayoutLeaf("tall"))
                {
                    Width = LayoutAxisSize.Fixed(100), Height = LayoutAxisSize.Fixed(2000)
                }
            ],
        };
        var document = SideDocument(root: root) with
        {
            Placements =
            [
                new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content())
                {
                    Span = LayoutFrameSpan.Canvas
                }
            ],
        };
        var layout  = Resolve(document);
        var sidebar = Placement(layout, "side");
        var child   = Assert.Single(sidebar.Root.Children);

        Assert.Equal(540, layout.Canvas.Height);
        Assert.Equal(2000, child.Bounds.Height);
        Assert.Equal(540, child.VisibleBounds.Height);
        Assert.Equal(sidebar.Bounds, child.Clip);
    }

    [Fact]
    public void Default_canvas_and_span_policies_preserve_the_original_photo_edge_geometry()
    {
        var document         = SideDocument();
        var implicitDefaults = Resolve(document);
        var explicitDefaults = Resolve(document with
        {
            Canvas = new ContainerCanvasPolicy(),
            Placements =
            [new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content()) { Span = LayoutFrameSpan.Photo }],
        });

        Assert.Equal(implicitDefaults.Canvas, explicitDefaults.Canvas);
        Assert.Equal(implicitDefaults.Photo, explicitDefaults.Photo);
        Assert.Equal(new DuRect(0, 10, 100, 500), Placement(explicitDefaults, "side").Bounds);
    }

    [Fact]
    public void An_empty_collapsed_sidebar_is_not_revived_when_the_ratio_is_already_satisfied()
    {
        var document = CollapsedSidebar();
        var sidebar  = Placement(Resolve(document), "side");

        Assert.Equal(0, sidebar.Bounds.Width);
        Assert.False(sidebar.Root.HasArea);
        Assert.False(sidebar.Clip.HasArea);
    }

    [Fact]
    public void An_empty_collapsed_growth_target_cannot_be_revived_to_satisfy_a_portrait_ratio()
    {
        AssertCanvasFailure(CollapsedSidebar(), new(600, 900));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(7, 12)]
    [InlineData(13, 17)]
    public void Integer_output_rounding_does_not_undercut_the_requested_minimum_ratio(int width, int height)
    {
        var document = SideDocument() with
        {
            Canvas = Policy(),
            Frame = new()
            {
                Top    = Border(0.25),
                Bottom = Border(0.75),
                Right  = Border(0.25),
                Left   = ContainerFrameEdge.InfoBar("side")
            },
        };
        var layout = Resolve(document, new(width, height));
        var scale  = Math.Max(width, height) / 1000d;

        Assert.True(layout.CanvasPixelSize.Width >= 1.05 * layout.CanvasPixelSize.Height);
        Assert.Equal(width, layout.Photo.Width * scale, 8);
        Assert.Equal(height, layout.Photo.Height * scale, 8);
        Assert.Equal(Math.Ceiling(height + scale), layout.CanvasPixelSize.Height);
    }

    private static ContainerCanvasPolicy Policy(CanvasSide side = CanvasSide.Left) => new()
    {
        MinimumAspectRatio = 1.05, WidthExpansionSide = side,
    };

    private static ContainerLayoutDocument CollapsedSidebar() => SideDocument(root: new LayoutContainer("root")) with
    {
        Canvas = Policy(),
        Placements =
        [
            new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content(min: 100))
            {
                EmptyBehavior = LayoutEmptyBehavior.Collapse, Span = LayoutFrameSpan.Canvas,
            }
        ],
    };

    private static ContainerLayoutDocument
        SideDocument(CanvasSide side = CanvasSide.Left, LayoutContainer? root = null) => new()
    {
        InfoBars   = [new("bar", root ?? Root())],
        Placements = [new FrameContainerPlacement("side", "bar", LayoutAxisSize.Content())],
        Frame = side switch
        {
            CanvasSide.Left => new()
            {
                Top = Border(10), Bottom = Border(30), Right = Border(40), Left = ContainerFrameEdge.InfoBar("side")
            },
            CanvasSide.Right => new()
            {
                Top = Border(10), Bottom = Border(30), Left = Border(40), Right = ContainerFrameEdge.InfoBar("side")
            },
            CanvasSide.Top => new() { Top       = ContainerFrameEdge.InfoBar("side") },
            CanvasSide.Bottom => new() { Bottom = ContainerFrameEdge.InfoBar("side") },
            _ => throw new ArgumentOutOfRangeException(nameof(side)),
        },
    };

    private static LayoutContainer Root(string id = "root", string leafId = "value") => new(id)
    {
        Children =
        [
            new(new LayoutLeaf(leafId)) { Width = LayoutAxisSize.Fixed(100), Height = LayoutAxisSize.Fixed(20) }
        ],
    };

    private static ContainerFrameEdge Border(double thickness) =>
        ContainerFrameEdge.Border(new LayoutLength(thickness));

    private static ContainerCompositionLayout Resolve(ContainerLayoutDocument document, RasterImageSize? photo = null,
        ILayoutLeafMeasurer? measurer = null) => new ContainerPlacementResolver(new ContainerLayoutEngine())
        .Resolve(document, photo ?? new RasterImageSize(1000, 500), measurer ?? new RecordingMeasurer());

    private static ContainerPlacementLayout Placement(ContainerCompositionLayout layout, string id) =>
        Assert.Single(layout.Placements, placement => placement.Id == id);

    private static void AssertCanvasFailure(ContainerLayoutDocument document, RasterImageSize? photo = null)
    {
        var error = Assert.Throws<ContainerLayoutException>(() => Resolve(document, photo));
        Assert.Contains("canvas", error.Path, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class RecordingMeasurer : ILayoutLeafMeasurer
    {
        public List<string> Calls
        {
            get;
        } = [];

        public LayoutLeafMeasurement Measure(LayoutLeaf leaf)
        {
            Calls.Add(leaf.Id);
            return new(new DuSize(100, 20));
        }
    }
}
