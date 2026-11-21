using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerPlacementResolverTests
{
    [Fact]
    public void Four_structural_sides_follow_only_their_photo_edge_and_leave_corners_to_the_canvas()
    {
        var document = new ContainerLayoutDocument
        {
            InfoBars = [new LayoutInfoBar("bar", Root())],
            Placements = [
                new FrameContainerPlacement("top", "bar", LayoutAxisSize.Fixed(10)),
                new FrameContainerPlacement("right", "bar", LayoutAxisSize.Fixed(20)),
                new FrameContainerPlacement("bottom", "bar", LayoutAxisSize.Fixed(30)),
                new FrameContainerPlacement("left", "bar", LayoutAxisSize.Fixed(40)),
            ],
            Frame = new ContainerFrame
            {
                Top = ContainerFrameEdge.InfoBar("top"),
                Right = ContainerFrameEdge.InfoBar("right"),
                Bottom = ContainerFrameEdge.InfoBar("bottom"),
                Left = ContainerFrameEdge.InfoBar("left"),
            },
        };

        var layout = Resolve(document);

        Assert.Equal(new DuRect(0, 0, 1060, 540), layout.Canvas);
        Assert.Equal(new DuRect(40, 10, 1000, 500), layout.Photo);
        Assert.Equal(new RasterImageSize(1060, 540), layout.CanvasPixelSize);
        Assert.Equal(new DuRect(40, 0, 1000, 10), Placement(layout, "top").Bounds);
        Assert.Equal(new DuRect(1040, 10, 20, 500), Placement(layout, "right").Bounds);
        Assert.Equal(new DuRect(40, 510, 1000, 30), Placement(layout, "bottom").Bounds);
        Assert.Equal(new DuRect(0, 10, 40, 500), Placement(layout, "left").Bounds);
        Assert.All(layout.Placements, placement =>
        {
            Assert.False(placement.IsOverlay);
            Assert.Equal(placement.Bounds, placement.Clip);
        });
    }

    [Fact]
    public void Content_thickness_includes_normal_inset_and_root_receives_only_the_inner_box()
    {
        var placement = new FrameContainerPlacement("top", "bar", LayoutAxisSize.Content())
        {
            Inset = new DuInsets(5, 7, 5, 11),
        };
        var layout = Resolve(FrameDocument(placement, CanvasSide.Top));
        var top = Assert.Single(layout.Placements);

        Assert.Equal(new DuRect(0, 0, 1000, 38), top.Bounds);
        Assert.Equal(new DuRect(5, 7, 990, 20), top.Root.Bounds);
        Assert.Equal(new DuRect(0, 38, 1000, 500), layout.Photo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Content_normal_axis_remains_intrinsic_with_a_maximum_and_rejects_parent_dependencies(bool ratio)
    {
        var normal = ratio
            ? LayoutAxisSize.Fixed(new LayoutLength(0.5, LayoutLengthReference.ParentHeight))
            : LayoutAxisSize.Fill();
        var root = new LayoutContainer("root")
        {
            Direction = LayoutStackDirection.Vertical,
            Children = [new LayoutChildSlot(new LayoutLeaf("dependent")) {
                Width = LayoutAxisSize.Fixed(40), Height = normal,
            }],
        };
        var document = FrameDocument(
            new FrameContainerPlacement("top", "bar", LayoutAxisSize.Content(max: 100)), CanvasSide.Top, root);

        var error = Assert.Throws<ContainerLayoutException>(() => Resolve(document));

        Assert.Contains("dependent", error.Path);
    }

    [Theory]
    [InlineData(OverlayAnchor.TopLeft, 0, 0)]
    [InlineData(OverlayAnchor.TopCenter, 450, 0)]
    [InlineData(OverlayAnchor.TopRight, 900, 0)]
    [InlineData(OverlayAnchor.CenterLeft, 0, 225)]
    [InlineData(OverlayAnchor.Center, 450, 225)]
    [InlineData(OverlayAnchor.CenterRight, 900, 225)]
    [InlineData(OverlayAnchor.BottomLeft, 0, 450)]
    [InlineData(OverlayAnchor.BottomCenter, 450, 450)]
    [InlineData(OverlayAnchor.BottomRight, 900, 450)]
    public void Overlay_nine_anchors_align_the_final_outer_box_then_add_signed_offsets(
        OverlayAnchor anchor, double x, double y)
    {
        var overlay = FixedOverlay() with
        {
            Anchor = anchor,
            OffsetX = 7,
            OffsetY = -11
        };
        var layout = Resolve(OverlayDocument(overlay));
        var placed = Assert.Single(layout.Placements);

        Assert.Equal(new DuRect(x + 7, y - 11, 100, 50), placed.Bounds);
        Assert.Equal(new DuRect(0, 0, 1000, 500), layout.Canvas);
        Assert.True(placed.IsOverlay);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Overlay_photo_and_canvas_references_use_distinct_origins(bool canvasReference)
    {
        var overlay = FixedOverlay() with
        {
            Anchor = OverlayAnchor.TopLeft,
            Reference = canvasReference ? LayoutOverlayReference.Canvas : LayoutOverlayReference.Photo,
        };
        var document = OverlayDocument(overlay) with
        {
            Frame = BorderFrame()
        };
        var layout = Resolve(document);

        Assert.Equal(new DuRect(40, 20, 1000, 500), layout.Photo);
        Assert.Equal(new DuRect(canvasReference ? 0 : 40, canvasReference ? 0 : 20, 100, 50),
            Assert.Single(layout.Placements).Bounds);
    }

    [Theory]
    [InlineData(LayoutOverlayClip.Canvas)]
    [InlineData(LayoutOverlayClip.Reference)]
    public void Overlay_clip_policy_is_independent_of_its_photo_positioning_reference(LayoutOverlayClip clip)
    {
        var overlay = FixedOverlay() with
        {
            Anchor = OverlayAnchor.TopLeft,
            OffsetX = -15,
            Clip = clip
        };
        var layout = Resolve(OverlayDocument(overlay) with
        {
            Frame = BorderFrame()
        });
        var placed = Assert.Single(layout.Placements);

        Assert.Equal(new DuRect(25, 20, 100, 50), placed.Bounds);
        Assert.Equal(clip == LayoutOverlayClip.Reference
            ? new DuRect(40, 20, 85, 50) : new DuRect(25, 20, 100, 50), placed.Clip);
    }

    [Fact]
    public void Overlay_can_reference_a_structural_placement_without_expanding_the_canvas()
    {
        var document = new ContainerLayoutDocument
        {
            InfoBars = [new LayoutInfoBar("frame-bar", Root("frame-root")), new LayoutInfoBar("bar", Root())],
            Placements = [
                new FrameContainerPlacement("bottom", "frame-bar", LayoutAxisSize.Fixed(40)),
                FixedOverlay() with {
                    Height = LayoutAxisSize.Fixed(20),
                    Reference = LayoutOverlayReference.FramePlacement("bottom"),
                },
            ],
            Frame = new ContainerFrame
            {
                Top = ContainerFrameEdge.Border(new LayoutLength(20)),
                Left = ContainerFrameEdge.Border(new LayoutLength(30)),
                Bottom = ContainerFrameEdge.InfoBar("bottom"),
            },
        };
        var layout = Resolve(document);

        Assert.Equal(new DuRect(0, 0, 1030, 560), layout.Canvas);
        Assert.Equal(new DuRect(930, 540, 100, 20), Placement(layout, "overlay").Bounds);
        Assert.Equal(new DuRect(30, 520, 1000, 40), Placement(layout, "bottom").Bounds);
    }

    [Fact]
    public void Overlay_content_larger_than_the_reference_keeps_its_size_and_crops_without_resizing_canvas()
    {
        var overlay = FixedOverlay() with
        {
            Width = LayoutAxisSize.Fixed(1200),
            Height = LayoutAxisSize.Fixed(600),
            Anchor = OverlayAnchor.BottomRight,
        };
        var layout = Resolve(OverlayDocument(overlay));
        var placed = Assert.Single(layout.Placements);

        Assert.Equal(new DuRect(-200, -100, 1200, 600), placed.Bounds);
        Assert.Equal(layout.Canvas, placed.Clip);
        Assert.Equal(new RasterImageSize(1000, 500), layout.CanvasPixelSize);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("overlay")]
    public void Overlay_frame_reference_must_name_an_existing_structural_placement(string target)
    {
        var document = OverlayDocument(FixedOverlay() with
        {
            Reference = LayoutOverlayReference.FramePlacement(target)
        });

        AssertPathFailure(document);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Overlay_rejects_a_zero_area_or_collapsed_structural_reference(bool collapse)
    {
        var empty = new LayoutContainer("empty") { EmptyBehavior = LayoutEmptyBehavior.Keep };
        var document = new ContainerLayoutDocument
        {
            InfoBars = [new LayoutInfoBar("empty-bar", empty), new LayoutInfoBar("bar", Root())],
            Placements = [
                new FrameContainerPlacement("bottom", "empty-bar", LayoutAxisSize.Fixed(collapse ? 40 : 0)) {
                    EmptyBehavior = collapse ? LayoutEmptyBehavior.Collapse : LayoutEmptyBehavior.Keep,
                },
                FixedOverlay() with { Reference = LayoutOverlayReference.FramePlacement("bottom") },
            ],
            Frame = new ContainerFrame { Bottom = ContainerFrameEdge.InfoBar("bottom") },
        };

        AssertPathFailure(document);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Structural_placement_must_be_owned_by_exactly_one_frame_side(int owners)
    {
        var placement = new FrameContainerPlacement("frame", "bar", LayoutAxisSize.Fixed(20));
        var document = FrameDocument(placement, CanvasSide.Top) with
        {
            Frame = owners == 0 ? new ContainerFrame() : new ContainerFrame
            {
                Top = ContainerFrameEdge.InfoBar("frame"),
                Bottom = ContainerFrameEdge.InfoBar("frame"),
            },
        };

        AssertPathFailure(document);
    }

    [Theory]
    [InlineData("overlay")]
    [InlineData("missing")]
    public void Frame_side_cannot_reference_an_overlay_or_an_unknown_placement(string target)
    {
        AssertPathFailure(OverlayDocument(FixedOverlay()) with
        {
            Frame = new ContainerFrame { Top = ContainerFrameEdge.InfoBar(target) },
        });
    }

    [Fact]
    public void Two_placements_of_one_info_bar_receive_independent_root_boxes()
    {
        var document = new ContainerLayoutDocument
        {
            InfoBars = [new LayoutInfoBar("bar", Root())],
            Placements = [
                new FrameContainerPlacement("top", "bar", LayoutAxisSize.Fixed(20)),
                new FrameContainerPlacement("left", "bar", LayoutAxisSize.Fixed(60)),
            ],
            Frame = new ContainerFrame
            {
                Top = ContainerFrameEdge.InfoBar("top"),
                Left = ContainerFrameEdge.InfoBar("left"),
            },
        };
        var layout = Resolve(document);
        var top = Placement(layout, "top");
        var left = Placement(layout, "left");

        Assert.Equal(top.InfoBarId, left.InfoBarId);
        Assert.NotSame(top.Root, left.Root);
        Assert.Equal(new DuRect(60, 0, 1000, 20), top.Root.Bounds);
        Assert.Equal(new DuRect(0, 20, 60, 500), left.Root.Bounds);
        Assert.NotEqual(top.Root.Children.Single().Bounds, left.Root.Children.Single().Bounds);
    }

    [Fact]
    public void Unplaced_info_bars_are_legal_and_do_not_measure_or_change_the_canvas()
    {
        var measurer = new CountingMeasurer();
        var document = new ContainerLayoutDocument { InfoBars = [new LayoutInfoBar("unused", Root())] };
        var layout = Resolve(document, measurer: measurer);

        Assert.Empty(layout.Placements);
        Assert.Equal(new DuRect(0, 0, 1000, 500), layout.Canvas);
        Assert.Equal(layout.Canvas, layout.Photo);
        Assert.Equal(0, measurer.Calls);
    }

    [Fact]
    public void Empty_kept_content_placement_can_have_zero_thickness_without_becoming_an_error()
    {
        var root = new LayoutContainer("empty") { EmptyBehavior = LayoutEmptyBehavior.Keep };
        var layout = Resolve(FrameDocument(
            new FrameContainerPlacement("bottom", "bar", LayoutAxisSize.Content()), CanvasSide.Bottom, root));
        var placement = Assert.Single(layout.Placements);

        Assert.Equal(new DuRect(0, 0, 1000, 500), layout.Canvas);
        Assert.Equal(new DuRect(0, 500, 1000, 0), placement.Bounds);
        Assert.False(placement.Clip.HasArea);
    }

    [Fact]
    public void Zero_sized_overlay_is_legal_and_does_not_force_a_pixel()
    {
        var layout = Resolve(OverlayDocument(FixedOverlay() with
        {
            Width = LayoutAxisSize.Fixed(0),
            Height = LayoutAxisSize.Fixed(0),
        }));
        var placed = Assert.Single(layout.Placements);

        Assert.Equal(new DuRect(1000, 500, 0, 0), placed.Bounds);
        Assert.False(placed.Root.HasArea);
        Assert.Equal(new RasterImageSize(1000, 500), layout.CanvasPixelSize);
    }

    [Fact]
    public void Fractional_du_borders_share_photo_boundaries_and_only_final_canvas_pixels_are_rounded_up()
    {
        var document = new ContainerLayoutDocument
        {
            Frame = new ContainerFrame
            {
                Left = ContainerFrameEdge.Border(new LayoutLength(0.25)),
                Right = ContainerFrameEdge.Border(new LayoutLength(0.25)),
            },
        };
        var layout = Resolve(document, new RasterImageSize(2000, 1000));

        Assert.Equal(new DuRect(0.25, 0, 1000, 500), layout.Photo);
        Assert.Equal(1000.5, layout.Canvas.Width);
        Assert.Equal(new RasterImageSize(2001, 1000), layout.CanvasPixelSize);
    }

    [Theory]
    [InlineData(12, 7)]
    [InlineData(17, 5)]
    [InlineData(13, 17)]
    public void Photo_pixel_dimensions_survive_du_normalization_with_no_border_or_only_an_overlay(int width, int height)
    {
        var photo = new RasterImageSize(width, height);
        Assert.Equal(photo, Resolve(new ContainerLayoutDocument(), photo).CanvasPixelSize);
        Assert.Equal(photo, Resolve(OverlayDocument(FixedOverlay()), photo).CanvasPixelSize);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Frame_thickness_cannot_depend_on_parent_or_fill(bool fill)
    {
        var thickness = fill ? LayoutAxisSize.Fill()
            : LayoutAxisSize.Fixed(new LayoutLength(0.1, LayoutLengthReference.ParentWidth));
        AssertPathFailure(FrameDocument(new FrameContainerPlacement("top", "bar", thickness), CanvasSide.Top));
    }

    [Fact]
    public void Photo_relative_fixed_thickness_must_satisfy_its_resolved_limits()
    {
        var thickness = LayoutAxisSize.Fixed(new LayoutLength(0.1, LayoutLengthReference.PhotoWidth)) with
        {
            Maximum = 50
        };

        AssertPathFailure(FrameDocument(new FrameContainerPlacement("top", "bar", thickness), CanvasSide.Top));
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid\nidentity")]
    public void Invalid_placement_identity_reports_a_path(string id)
    {
        AssertPathFailure(OverlayDocument(FixedOverlay() with
        {
            Id = id
        }));
    }

    [Fact]
    public void Duplicate_placement_identity_and_unknown_info_bar_are_rejected()
    {
        var overlay = FixedOverlay();
        AssertPathFailure(OverlayDocument(overlay) with
        {
            Placements = [overlay, overlay]
        });
        AssertPathFailure(OverlayDocument(overlay with
        {
            InfoBarId = "missing"
        }));
    }

    [Theory]
    [InlineData("duplicate-id")]
    [InlineData("shared-node")]
    [InlineData("cycle")]
    public void Node_ids_and_tree_ownership_are_validated_across_the_whole_document(string defect)
    {
        var root = Root();
        IReadOnlyList<LayoutInfoBar> bars;
        if (defect == "duplicate-id")
        {
            bars = [new LayoutInfoBar("one", root), new LayoutInfoBar("two", Root())];
        }
        else if (defect == "shared-node")
        {
            var leaf = new LayoutLeaf("shared");
            bars = [new LayoutInfoBar("bar", new LayoutContainer("root") {
                Children = [new LayoutChildSlot(leaf), new LayoutChildSlot(leaf)],
            })];
        }
        else
        {
            var children = new List<LayoutChildSlot>();
            var cyclic = new LayoutContainer("cycle") { Children = children };
            children.Add(new LayoutChildSlot(cyclic));
            bars = [new LayoutInfoBar("bar", cyclic)];
        }

        AssertPathFailure(new ContainerLayoutDocument { InfoBars = bars });
    }

    private static LayoutContainer Root(string id = "root") => new(id)
    {
        Children = [new LayoutChildSlot(new LayoutLeaf(id + "-leaf")) {
            Width = LayoutAxisSize.Fixed(40), Height = LayoutAxisSize.Fixed(20),
        }],
    };

    private static OverlayContainerPlacement FixedOverlay() => new("overlay", "bar")
    {
        Width = LayoutAxisSize.Fixed(100),
        Height = LayoutAxisSize.Fixed(50),
    };

    private static ContainerFrame BorderFrame() => new()
    {
        Top = ContainerFrameEdge.Border(new LayoutLength(20)),
        Right = ContainerFrameEdge.Border(new LayoutLength(40)),
        Bottom = ContainerFrameEdge.Border(new LayoutLength(20)),
        Left = ContainerFrameEdge.Border(new LayoutLength(40)),
    };

    private static ContainerLayoutDocument OverlayDocument(OverlayContainerPlacement overlay) => new()
    {
        InfoBars = [new LayoutInfoBar("bar", Root())],
        Placements = [overlay],
    };

    private static ContainerLayoutDocument FrameDocument(
        FrameContainerPlacement placement, CanvasSide side, LayoutContainer? root = null) => new()
        {
            InfoBars = [new LayoutInfoBar("bar", root ?? Root())],
            Placements = [placement],
            Frame = side switch
            {
                CanvasSide.Top => new ContainerFrame { Top = ContainerFrameEdge.InfoBar(placement.Id) },
                CanvasSide.Right => new ContainerFrame { Right = ContainerFrameEdge.InfoBar(placement.Id) },
                CanvasSide.Bottom => new ContainerFrame { Bottom = ContainerFrameEdge.InfoBar(placement.Id) },
                CanvasSide.Left => new ContainerFrame { Left = ContainerFrameEdge.InfoBar(placement.Id) },
                _ => throw new ArgumentOutOfRangeException(nameof(side)),
            },
        };

    private static ContainerCompositionLayout Resolve(ContainerLayoutDocument document,
        RasterImageSize? photoPixels = null, ILayoutLeafMeasurer? measurer = null) =>
        new ContainerPlacementResolver(new ContainerLayoutEngine()).Resolve(
            document, photoPixels ?? new RasterImageSize(1000, 500), measurer ?? new CountingMeasurer());

    private static ContainerPlacementLayout Placement(ContainerCompositionLayout layout, string id) =>
        Assert.Single(layout.Placements, placement => placement.Id == id);

    private static void AssertPathFailure(ContainerLayoutDocument document)
    {
        var error = Assert.Throws<ContainerLayoutException>(() => Resolve(document));
        Assert.False(string.IsNullOrWhiteSpace(error.Path));
    }

    private sealed class CountingMeasurer : ILayoutLeafMeasurer
    {
        public int Calls
        {
            get; private set;
        }

        public LayoutLeafMeasurement Measure(LayoutLeaf leaf)
        {
            Calls++;
            return new LayoutLeafMeasurement(new DuSize(40, 20));
        }
    }
}
