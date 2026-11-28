using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerLayoutEngineTests
{
    private readonly ContainerLayoutEngine _engine = new();

    [Fact]
    public void Fill_weights_redistribute_space_after_a_sibling_reaches_its_maximum()
    {
        var root = Stack(
            Slot("fixed", width: LayoutAxisSize.Fixed(10)),
            Slot("limited", width: LayoutAxisSize.Fill(weight: 1, max: 20)),
            Slot("remaining", width: LayoutAxisSize.Fill(weight: 2)));
        var measurement = _engine.Measure(root, Definite(100, 10), Natural(5, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 10), new DuRect(0, 0, 100, 10));

        Assert.Equal(10, Child(box, "fixed").Bounds.Width);
        Assert.Equal(20, Child(box, "limited").Bounds.Width);
        Assert.Equal(70, Child(box, "remaining").Bounds.Width);
        Assert.Equal(30, Child(box, "remaining").Bounds.X);
    }

    [Fact]
    public void Space_shortage_preserves_fixed_and_content_sizes_and_uses_signed_alignment()
    {
        var root = Stack(Slot("fixed", width: LayoutAxisSize.Fixed(80)), Slot("natural")) with
        {
            MainAlignment = LayoutAlignment.Center,
        };
        var measurement = _engine.Measure(root, Definite(100, 10), Natural(40, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 10), new DuRect(0, 0, 100, 10));

        Assert.Equal(80, Child(box, "fixed").Bounds.Width);
        Assert.Equal(40, Child(box, "natural").Bounds.Width);
        Assert.Equal(-10, Child(box, "fixed").Bounds.X);
        Assert.Equal(70, Child(box, "natural").Bounds.X);
        Assert.Equal(30, Child(box, "natural").VisibleBounds.Width);
    }

    [Fact]
    public void Fill_minimum_is_not_compressed_when_fixed_content_already_uses_the_available_space()
    {
        var root = Stack(Slot("fixed", width: LayoutAxisSize.Fixed(90)),
            Slot("fill", width: LayoutAxisSize.Fill(min: 25)));
        var measurement = _engine.Measure(root, Definite(100, 10), Natural(10, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 10), new DuRect(0, 0, 100, 10));

        Assert.Equal(25, Child(box, "fill").Bounds.Width);
        Assert.Equal(90, Child(box, "fill").Bounds.X);
        Assert.Equal(10, Child(box, "fill").VisibleBounds.Width);
    }

    [Fact]
    public void Padding_and_a_single_interior_gap_are_counted_once()
    {
        var root = Stack(Slot("first"), Slot("second")) with { Gap = 3, Padding = new DuInsets(2, 4, 6, 8), };
        var measurer = new LeafMeasurer(leaf => new LayoutLeafMeasurement(
            leaf.Id == "first" ? new DuSize(10, 5) : new DuSize(20, 7)));
        var measurement = _engine.Measure(root, Intrinsic(), measurer);
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 41, 19), new DuRect(0, 0, 41, 19));

        Assert.Equal(new DuSize(41, 19), measurement.DesiredSize);
        Assert.Equal(new DuRect(2, 4, 33, 7), box.ContentBounds);
        Assert.Equal(new DuRect(2, 4, 10, 5), Child(box, "first").Bounds);
        Assert.Equal(new DuRect(15, 4, 20, 7), Child(box, "second").Bounds);
    }

    [Fact]
    public void Content_constraints_apply_to_the_outer_box_after_padding_is_added()
    {
        var padded = new LayoutContainer("padded")
        {
            Padding = DuInsets.Uniform(4), CrossAlignment = LayoutAlignment.Start, Children = [Slot("content")],
        };
        var root        = Stack(new LayoutChildSlot(padded) { Width = LayoutAxisSize.Content(min: 20, max: 22) });
        var measurement = _engine.Measure(root, Intrinsic(), Natural(10, 6));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 20, 14), new DuRect(0, 0, 20, 14));

        Assert.Equal(new DuSize(20, 14), measurement.DesiredSize);
        Assert.Equal(new DuRect(4, 4, 12, 6), Assert.Single(box.Children).ContentBounds);
    }

    [Fact]
    public void Cross_axis_fill_fills_each_child_without_competing_with_its_siblings()
    {
        var root = Stack(Slot("first", height: LayoutAxisSize.Fill()),
            Slot("second", height: LayoutAxisSize.Fill()));
        var measurement = _engine.Measure(root, Definite(100, 30), Natural(10, 5));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 30), new DuRect(0, 0, 100, 30));

        Assert.All(box.Children, child => Assert.Equal(30, child.Bounds.Height));
        Assert.All(box.Children, child => Assert.Equal(10, child.Bounds.Width));
    }

    [Fact]
    public void Empty_content_tracks_do_not_add_leading_or_trailing_grid_gaps()
    {
        var root = new LayoutContainer("root")
        {
            Kind = LayoutContainerKind.Grid,
            Gap  = 5,
            Columns =
            [
                LayoutAxisSize.Content(), LayoutAxisSize.Fixed(20), LayoutAxisSize.Content(), LayoutAxisSize.Content()
            ],
            Rows = [LayoutAxisSize.Fixed(10)],
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("fixed-cell"))
                {
                    Column = 1, HorizontalAlignment = LayoutAlignment.Start
                },
                new LayoutChildSlot(new LayoutLeaf("content-cell")) { Column = 2 }
            ],
        };
        var measurement = _engine.Measure(root, Intrinsic(), Natural(10, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 35, 10), new DuRect(0, 0, 35, 10));

        Assert.Equal(new DuSize(35, 10), measurement.DesiredSize);
        Assert.Equal(0, Child(box, "fixed-cell").Bounds.X);
        Assert.Equal(25, Child(box, "content-cell").Bounds.X);
    }

    [Fact]
    public void An_explicit_empty_fill_track_reserves_space_in_a_definite_grid()
    {
        var root = new LayoutContainer("root")
        {
            Kind     = LayoutContainerKind.Grid,
            Gap      = 5,
            Columns  = [LayoutAxisSize.Fill(), LayoutAxisSize.Content()],
            Rows     = [LayoutAxisSize.Fixed(10)],
            Children = [new LayoutChildSlot(new LayoutLeaf("content")) { Column = 1 }],
        };
        var measurement = _engine.Measure(root, Definite(100, 10), Natural(10, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 10), new DuRect(0, 0, 100, 10));

        Assert.Equal(90, Child(box, "content").Bounds.X);
        Assert.Equal(10, Child(box, "content").Bounds.Width);
    }

    [Theory]
    [InlineData(20, 15)]
    [InlineData(26, 15)]
    [InlineData(40, 30)]
    public void A_zero_fill_track_does_not_add_gaps_or_gain_space_during_arrangement(double width, double rightX)
    {
        var root = new LayoutContainer("root")
        {
            Kind    = LayoutContainerKind.Grid,
            Gap     = 5,
            Columns = [LayoutAxisSize.Content(), LayoutAxisSize.Fill(), LayoutAxisSize.Content()],
            Rows    = [LayoutAxisSize.Fixed(10)],
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("left")),
                new LayoutChildSlot(new LayoutLeaf("right")) { Column = 2 }
            ],
        };
        var measurement = _engine.Measure(root, Definite(width, 10), Natural(10, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, width, 10), new DuRect(0, 0, width, 10));

        Assert.Equal(0, Child(box, "left").Bounds.X);
        Assert.Equal(rightX, Child(box, "right").Bounds.X);
        Assert.Equal(rightX + 10, Child(box, "right").Bounds.Right);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_intrinsic_maximum_does_not_make_parent_ratio_or_fill_definite(bool ratio)
    {
        var width = ratio
            ? LayoutAxisSize.Fixed(new LayoutLength(0.5, LayoutLengthReference.ParentWidth))
            : LayoutAxisSize.Fill();
        var root = Stack(Slot("dependent", width: width));
        var context = new LayoutMeasureContext(new DuSize(200, 100),
            AxisConstraint.Intrinsic(max: 100), AxisConstraint.Definite(10));

        var exception = Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root, context, Natural(10, 10)));

        Assert.Contains("width", exception.Path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_content_grid_cell_cannot_borrow_the_grids_definite_width_for_a_parent_ratio()
    {
        var root = new LayoutContainer("root")
        {
            Kind    = LayoutContainerKind.Grid,
            Columns = [LayoutAxisSize.Content()],
            Rows    = [LayoutAxisSize.Fixed(10)],
            Children =
            [
                Slot("dependent", LayoutAxisSize.Fixed(
                    new LayoutLength(0.5, LayoutLengthReference.ParentWidth)))
            ],
        };

        var exception =
            Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root, Definite(100, 10), Natural(10, 10)));

        Assert.Contains("width", exception.Path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Photo_relative_lengths_remain_resolvable_on_an_intrinsic_parent_axis()
    {
        var root = Stack(Slot("photo-width",
            width: LayoutAxisSize.Fixed(new LayoutLength(0.5, LayoutLengthReference.PhotoWidth))));
        var measurement = _engine.Measure(root, Intrinsic(), Natural(10, 8));

        Assert.Equal(new DuSize(100, 8), measurement.DesiredSize);
    }

    [Fact]
    public void Hidden_and_disabled_subtrees_are_not_measured_or_given_gaps()
    {
        var hidden = Stack(Slot("hidden-child")) with { Id = "hidden", Visible = false };
        var root = Stack(new LayoutChildSlot(hidden),
                new LayoutChildSlot(new LayoutLeaf("disabled") { Enabled = false }), Slot("visible")) with
            {
                Gap = 8
            };
        var measurer = new LeafMeasurer(leaf =>
        {
            Assert.Equal("visible", leaf.Id);
            return new LayoutLeafMeasurement(new DuSize(10, 5));
        });
        var measurement = _engine.Measure(root, Intrinsic(), measurer);
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 10, 5), new DuRect(0, 0, 10, 5));

        Assert.Equal(["visible"], measurer.Calls);
        Assert.Equal(new DuSize(10, 5), measurement.DesiredSize);
        Assert.Equal("visible", Assert.Single(box.Children).NodeId);
    }

    [Theory]
    [InlineData(LayoutEmptyBehavior.Collapse, 10, 1)]
    [InlineData(LayoutEmptyBehavior.Keep, 25, 2)]
    public void Empty_keep_preserves_its_box_while_collapse_removes_the_box_and_gap(
        LayoutEmptyBehavior emptyBehavior, double expectedWidth, int expectedChildren)
    {
        var empty = new LayoutLeaf("empty") { EmptyBehavior = emptyBehavior };
        var root = Stack(new LayoutChildSlot(empty) { Width = LayoutAxisSize.Fixed(12) }, Slot("content")) with
        {
            Gap = 3
        };
        var measurer = new LeafMeasurer(leaf => leaf.Id == "empty"
            ? new LayoutLeafMeasurement(new DuSize(0, 8), HasContent: false)
            : new LayoutLeafMeasurement(new DuSize(10, 8)));
        var measurement = _engine.Measure(root, Intrinsic(), measurer);
        var box = _engine.Arrange(measurement, new DuRect(0, 0, expectedWidth, 8), new DuRect(0, 0, expectedWidth, 8));

        Assert.Equal(expectedWidth, measurement.DesiredSize.Width);
        Assert.Equal(expectedChildren, box.Children.Count);
        Assert.True(measurement.HasSemanticContent);
    }

    [Fact]
    public void Empty_keep_container_preserves_padding_without_claiming_semantic_content()
    {
        var root = new LayoutContainer("root")
        {
            EmptyBehavior = LayoutEmptyBehavior.Keep, Padding = DuInsets.Uniform(4),
        };
        var measurement = _engine.Measure(root, Intrinsic(), Natural(0, 0));

        Assert.Equal(new DuSize(8, 8), measurement.DesiredSize);
        Assert.True(measurement.HasLayoutContent);
        Assert.False(measurement.HasSemanticContent);
    }

    [Fact]
    public void An_empty_root_does_not_gain_layout_content_from_its_external_definite_box()
    {
        var root        = new LayoutContainer("root") { EmptyBehavior = LayoutEmptyBehavior.Keep };
        var measurement = _engine.Measure(root, Definite(100, 40), Natural(0, 0));

        Assert.Equal(new DuSize(100, 40), measurement.DesiredSize);
        Assert.False(measurement.HasLayoutContent);
        Assert.False(measurement.HasSemanticContent);
    }

    [Fact]
    public void An_empty_kept_child_preserves_its_explicit_layout_box()
    {
        var child = new LayoutContainer("kept") { EmptyBehavior = LayoutEmptyBehavior.Keep };
        var root = Stack(new LayoutChildSlot(child)
        {
            Width = LayoutAxisSize.Fixed(10), Height = LayoutAxisSize.Fixed(10),
        });
        var measurement = _engine.Measure(root, Definite(100, 40), Natural(0, 0));

        Assert.True(measurement.HasLayoutContent);
        Assert.False(measurement.HasSemanticContent);
    }

    [Fact]
    public void A_visible_descendant_cannot_escape_an_ancestors_clip_or_the_hard_clip()
    {
        var nested = new LayoutContainer("visible-container")
        {
            Overflow       = LayoutOverflow.Visible,
            CrossAlignment = LayoutAlignment.Start,
            Children       = [Slot("large-leaf", LayoutAxisSize.Fixed(60), LayoutAxisSize.Fixed(60))],
        };
        var root = Stack(new LayoutChildSlot(nested)
        {
            Width = LayoutAxisSize.Fixed(50), Height = LayoutAxisSize.Fixed(50),
        });
        var measurement = _engine.Measure(root, Definite(20, 20), Natural(60, 60));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 20, 20), new DuRect(5, 5, 8, 8));
        var leaf        = Assert.Single(Assert.Single(box.Children).Children);

        Assert.Equal(new DuRect(0, 0, 60, 60), leaf.Bounds);
        Assert.Equal(new DuRect(5, 5, 8, 8), leaf.Clip);
    }

    [Fact]
    public void Grid_cells_do_not_create_an_extra_clipping_boundary()
    {
        var root = new LayoutContainer("root")
        {
            Kind    = LayoutContainerKind.Grid,
            Columns = [LayoutAxisSize.Fixed(10)],
            Rows    = [LayoutAxisSize.Fixed(10)],
            Children =
            [
                Slot("oversized", LayoutAxisSize.Fixed(30), LayoutAxisSize.Fixed(10)) with
                {
                    HorizontalAlignment = LayoutAlignment.Start,
                }
            ],
        };
        var measurement = _engine.Measure(root, Definite(100, 10), Natural(30, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 10), new DuRect(0, 0, 100, 10));

        Assert.Equal(30, Assert.Single(box.Children).Bounds.Width);
        Assert.Equal(30, Assert.Single(box.Children).VisibleBounds.Width);
    }

    [Fact]
    public void A_leaf_does_not_add_a_clip_boundary_to_its_fixed_allocation()
    {
        var root = Stack(Slot("wide-ink", LayoutAxisSize.Fixed(10), LayoutAxisSize.Fixed(10))) with
        {
            Overflow = LayoutOverflow.Visible,
        };
        var measurement = _engine.Measure(root, Definite(100, 10), Natural(50, 10));
        var hardClip    = new DuRect(0, 0, 100, 10);
        var box         = _engine.Arrange(measurement, hardClip, hardClip);
        var leaf        = Assert.Single(box.Children);

        Assert.Equal(10, leaf.Bounds.Width);
        Assert.Equal(hardClip, leaf.Clip);
        Assert.Equal(10, leaf.VisibleBounds.Width);
        Assert.True(leaf.HasArea);
    }

    [Fact]
    public void A_box_fully_outside_the_effective_clip_has_no_visible_area()
    {
        var root = Stack(Slot("outside", LayoutAxisSize.Fixed(10), LayoutAxisSize.Fixed(10))) with
        {
            MainAlignment = LayoutAlignment.End, Overflow = LayoutOverflow.Visible,
        };
        var measurement = _engine.Measure(root, Definite(100, 10), Natural(10, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 10), new DuRect(0, 0, 20, 10));
        var leaf        = Assert.Single(box.Children);

        Assert.Equal(90, leaf.Bounds.X);
        Assert.Equal(0, leaf.VisibleBounds.Width);
        Assert.False(leaf.HasArea);
    }

    [Fact]
    public void Zero_area_allocation_produces_no_drawable_child_area()
    {
        var root        = Stack(Slot("fill", LayoutAxisSize.Fill(), LayoutAxisSize.Fill()));
        var measurement = _engine.Measure(root, Definite(0, 10), Natural(10, 10));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 0, 10), new DuRect(0, 0, 0, 10));

        Assert.False(box.HasArea);
        Assert.All(box.Children, child => Assert.False(child.HasArea));
    }

    [Fact]
    public void Separator_uses_symmetric_full_gaps_and_zero_main_size_stays_single_gap()
    {
        var root = Stack(Slot("first"), Slot("second")) with
        {
            Gap = 4, Separator = new LayoutSeparator(2, CrossSize: 100),
        };
        var measurement = _engine.Measure(root, Intrinsic(), Natural(10, 5));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 30, 5), new DuRect(0, 0, 30, 5));

        Assert.Equal(new DuSize(30, 5), measurement.DesiredSize);
        Assert.Equal(20, Child(box, "second").Bounds.X);
        var sep = Assert.Single(box.Separators);
        Assert.Equal(14, sep.X, 6);
        Assert.Equal(2, sep.Width, 6);

        // 零宽占位分隔符退化为单侧 gap。
        var zero = root with { Separator = new LayoutSeparator(0, CrossSize: 0) };
        var zeroMeasurement = _engine.Measure(zero, Intrinsic(), Natural(10, 5));
        var zeroBox         = _engine.Arrange(zeroMeasurement, new DuRect(0, 0, 24, 5), new DuRect(0, 0, 24, 5));
        Assert.Equal(new DuSize(24, 5), zeroMeasurement.DesiredSize);
        Assert.Equal(14, Child(zeroBox, "second").Bounds.X);
    }

    [Theory]
    [InlineData(LayoutLeafKind.Spacer)]
    [InlineData(LayoutLeafKind.Rule)]
    [InlineData(LayoutLeafKind.Content)]
    public void Spacer_rule_and_kept_empty_boxes_are_separator_barriers(LayoutLeafKind barrierKind)
    {
        var barrier = new LayoutLeaf("barrier", barrierKind) { EmptyBehavior = LayoutEmptyBehavior.Keep };
        var root = Stack(Slot("first"), new LayoutChildSlot(barrier), Slot("second")) with
        {
            Gap = 2, Separator = new LayoutSeparator(4),
        };
        var measurer = new LeafMeasurer(leaf => new LayoutLeafMeasurement(
            new DuSize(leaf.Id == "barrier" ? 3 : 10, 5), HasContent: leaf.Id != "barrier"));
        var measurement = _engine.Measure(root, Intrinsic(), measurer);
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 27, 5), new DuRect(0, 0, 27, 5));

        Assert.Empty(box.Separators);
        Assert.Equal(3, box.Children.Count);
        Assert.True(measurement.HasSemanticContent);
    }

    [Fact]
    public void Collapsed_empty_nodes_are_removed_before_separator_adjacency_is_decided()
    {
        var root = Stack(Slot("first"), Slot("empty"), Slot("second")) with
        {
            Gap = 2, Separator = new LayoutSeparator(4),
        };
        var measurer    = new LeafMeasurer(leaf => new LayoutLeafMeasurement(new DuSize(10, 5), leaf.Id != "empty"));
        var measurement = _engine.Measure(root, Intrinsic(), measurer);
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 28, 5), new DuRect(0, 0, 28, 5));

        Assert.Equal(28, measurement.DesiredSize.Width);
        Assert.Single(box.Separators);
        Assert.Equal(2, box.Children.Count);
    }

    [Fact]
    public void Duplicate_node_ids_are_rejected_before_leaf_measurement()
    {
        var root     = Stack(Slot("duplicate"), Slot("duplicate"));
        var measurer = Natural(10, 10);

        var exception = Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root, Intrinsic(), measurer));

        Assert.NotEmpty(exception.Path);
        Assert.Empty(measurer.Calls);
    }

    [Fact]
    public void A_node_cannot_be_owned_by_two_different_containers()
    {
        var shared = new LayoutLeaf("shared");
        var root = Stack(
            new LayoutChildSlot(new LayoutContainer("first-parent") { Children  = [new LayoutChildSlot(shared)], }),
            new LayoutChildSlot(new LayoutContainer("second-parent") { Children = [new LayoutChildSlot(shared)], }));

        var exception =
            Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root, Intrinsic(), Natural(10, 10)));

        Assert.NotEmpty(exception.Path);
    }

    [Fact]
    public void Cyclic_container_ownership_is_reported_with_a_path()
    {
        var children = new List<LayoutChildSlot>();
        var root     = new LayoutContainer("root") { Children = children };
        children.Add(new LayoutChildSlot(root));

        var exception =
            Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root, Intrinsic(), Natural(10, 10)));

        Assert.NotEmpty(exception.Path);
    }

    [Fact]
    public void Grid_rejects_two_nodes_in_the_same_explicit_cell()
    {
        var root = new LayoutContainer("root")
        {
            Kind     = LayoutContainerKind.Grid,
            Columns  = [LayoutAxisSize.Content()],
            Rows     = [LayoutAxisSize.Content()],
            Children = [Slot("first"), Slot("second")],
        };

        var exception =
            Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root, Intrinsic(), Natural(10, 10)));

        Assert.NotEmpty(exception.Path);
    }

    [Fact]
    public void SpaceBetween_distributes_free_space_between_items_and_centers_separators()
    {
        var root = Stack(Slot("first"), Slot("second"), Slot("third")) with
        {
            MainAlignment = LayoutAlignment.SpaceBetween,
            Gap           = 4,
            Separator     = new LayoutSeparator(2, CrossSize: 6),
        };
        var measurement = _engine.Measure(root, Definite(100, 10), Natural(10, 5));
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 10), new DuRect(0, 0, 100, 10));

        // 3 个 10 宽子项占 30，剩余 70 均分给 2 个间隔，每个间隔 35（首在 [0..10]，中在 [45..55]，尾在 [90..100]）。
        Assert.Equal(0, Child(box, "first").Bounds.X);
        Assert.Equal(45, Child(box, "second").Bounds.X);
        Assert.Equal(90, Child(box, "third").Bounds.X);
        Assert.Equal(100, Child(box, "third").Bounds.Right);
        Assert.Equal(2, box.Separators.Count);
        Assert.Equal(26.5, box.Separators[0].X, 6);
        Assert.Equal(71.5, box.Separators[1].X, 6);

        // 只有一个子项时退化为靠始端。
        var single = Stack(Slot("only")) with { MainAlignment = LayoutAlignment.SpaceBetween };
        var singleBox = _engine.Arrange(_engine.Measure(single, Definite(100, 10), Natural(10, 5)),
            new DuRect(0, 0, 100, 10), new DuRect(0, 0, 100, 10));
        Assert.Equal(0, Child(singleBox, "only").Bounds.X);
    }

    [Fact]
    public void SpaceBetween_compresses_widest_flexible_item_first_when_content_overflows()
    {
        var root = Stack(
            Slot("wide-lens"),
            Slot("fixed-logo", width: LayoutAxisSize.Fixed(12)),
            Slot("narrow-exposure")) with
        {
            MainAlignment = LayoutAlignment.SpaceBetween,
            Gap           = 4,
        };
        var measurer = new LeafMeasurer(leaf => leaf.Id switch
        {
            "wide-lens" => new LayoutLeafMeasurement(new DuSize(120, 10)),
            "fixed-logo" => new LayoutLeafMeasurement(new DuSize(12, 10)),
            _ => new LayoutLeafMeasurement(new DuSize(30, 10)),
        });
        var measurement = _engine.Measure(root, Definite(100, 10), measurer);
        var box         = _engine.Arrange(measurement, new DuRect(0, 0, 100, 10), new DuRect(0, 0, 100, 10));

        // 总需求 = 120 + 12 + 30 + 8 = 170，超出 70；全部 70 由最宽弹性项 wide-lens 吸收（120 -> 50）。
        Assert.Equal(50, Child(box, "wide-lens").Bounds.Width);
        Assert.Equal(12, Child(box, "fixed-logo").Bounds.Width);
        Assert.Equal(30, Child(box, "narrow-exposure").Bounds.Width);
        Assert.Equal(100, Child(box, "narrow-exposure").Bounds.Right);
    }

    [Fact]
    public void SpaceBetween_is_rejected_on_cross_alignment_and_child_slots()
    {
        var invalidCross = Stack(Slot("item")) with { CrossAlignment = LayoutAlignment.SpaceBetween };
        Assert.Throws<ContainerLayoutException>(() => _engine.Measure(invalidCross, Intrinsic(), Natural(10, 10)));

        var invalidSlot = Stack(Slot("item") with { VerticalAlignment = LayoutAlignment.SpaceBetween });
        Assert.Throws<ContainerLayoutException>(() => _engine.Measure(invalidSlot, Intrinsic(), Natural(10, 10)));
    }

    [Fact]
    public void Symmetric_connector_scales_from_inner_height_horizontally_and_shortest_row_vertically()
    {
        var horizontal = Stack(Slot("first"), Slot("second")) with
        {
            Gap       = 5,
            Separator = new LayoutSeparator(0) { Kind = LayoutSeparatorKind.Cross, ShortSideRatio = 0.5 },
        };
        var hMeas = _engine.Measure(horizontal, Intrinsic(), Natural(10, 20));
        var hBox  = _engine.Arrange(hMeas, new DuRect(0, 0, hMeas.DesiredSize.Width, hMeas.DesiredSize.Height),
            new DuRect(0, 0, hMeas.DesiredSize.Width, hMeas.DesiredSize.Height));
        // 高 20 * 0.5 = 10；总宽 = 10 + (5 * 2 + 10) + 10 = 40。
        Assert.Equal(40, hMeas.DesiredSize.Width, 6);
        var hSep = Assert.Single(hBox.Separators);
        Assert.Equal((10d, 10d, 15d, 5d), (hSep.Width, hSep.Height, hSep.X, hSep.Y));

        var vertical = new LayoutContainer("root")
        {
            Direction      = LayoutStackDirection.Vertical,
            CrossAlignment = LayoutAlignment.Start,
            Gap            = 4,
            Children       = [Slot("wide-tall"), Slot("narrow-short")],
            Separator      = new LayoutSeparator(0) { Kind = LayoutSeparatorKind.Dot, ShortSideRatio = 0.25 },
        };
        var vMeas = _engine.Measure(vertical, Intrinsic(),
            new LeafMeasurer(leaf => leaf.Id == "wide-tall"
                ? new LayoutLeafMeasurement(new DuSize(120, 20))
                : new LayoutLeafMeasurement(new DuSize(80, 12))));
        // 最大非 Fill 子项高 = 20，小于宽 120，所以基准 = 20 -> 直径 = 20 * 0.25 = 5；总高 = 20 + (4 * 2 + 5) + 12 = 45。
        Assert.Equal(45, vMeas.DesiredSize.Height, 6);
        var vBox = _engine.Arrange(vMeas, new DuRect(0, 0, 120, 45), new DuRect(0, 0, 120, 45));
        var vSep = Assert.Single(vBox.Separators);
        Assert.Equal((5d, 5d, 24d), (vSep.Width, vSep.Height, vSep.Y));
    }

    [Fact]
    public void Container_border_width_adds_to_outer_occupancy_and_clips_children_inside_the_stroke()
    {
        var bordered = new LayoutContainer("bordered")
        {
            BorderWidth    = 2,
            Padding        = new DuInsets(4, 3, 4, 3),
            Overflow       = LayoutOverflow.Clip,
            CrossAlignment = LayoutAlignment.Start,
            Children       = [Slot("inner", width: LayoutAxisSize.Fixed(20), height: LayoutAxisSize.Fixed(10))],
        };
        var measurement = _engine.Measure(bordered, Intrinsic(), Natural(20, 10));
        // 宽 = 20 + (4 + 2) * 2 = 32；高 = 10 + (3 + 2) * 2 = 20
        Assert.Equal(new DuSize(32, 20), measurement.DesiredSize);

        var arranged = _engine.Arrange(measurement, new DuRect(10, 20, 32, 20), new DuRect(0, 0, 100, 100));
        Assert.Equal(2, arranged.BorderWidth);
        // 容器自身 Clip 保留完整外框（自身边框不被自己裁切），内容区从 Padding + BorderWidth 开始。
        Assert.Equal(new DuRect(10, 20, 32, 20), arranged.Clip);
        Assert.Equal(new DuRect(16, 25, 20, 10), arranged.ContentBounds);
        var child = Assert.Single(arranged.Children);
        Assert.Equal(new DuRect(16, 25, 20, 10), child.Bounds);
        // 子节点的 Clip 位于线框内沿之内（[12, 22, 28, 16]），避免溢出子元素覆盖容器线框。
        Assert.Equal(new DuRect(12, 22, 28, 16), child.Clip);

        // 当父容器 Clip 更窄、而物理信息栏边界更宽时，ResolveBorderOuterBounds 从内框裁剪区向外增厚 BorderWidth，
        // 并在物理边界处钳位，保证四边完整闭合不被裁断。
        var placementClip = new DuRect(0, 0, 100, 100);
        var clippedBox = new LayoutBox(
            "clipped-border",
            Bounds: new DuRect(10, 6, 40, 68),
            ContentBounds: new DuRect(12, 8, 36, 64),
            Clip: new DuRect(10, 12, 40, 56),
            Children: [],
            Separators: [])
        {
            BorderWidth = 2,
        };
        var expanded = clippedBox.ResolveBorderOuterBounds(placementClip);
        Assert.Equal(new DuRect(10, 10, 40, 60), expanded);

        // 极端 inset = 0 贴边场景下，框线外扩仍安全钳位在 placementClip 内。
        var tightClip     = new DuRect(10, 12, 40, 56);
        var clampedBounds = clippedBox.ResolveBorderOuterBounds(tightClip);
        Assert.Equal(tightClip, clampedBounds);
    }

    private static LayoutContainer Stack(params LayoutChildSlot[] children) => new("root")
    {
        Direction = LayoutStackDirection.Horizontal, CrossAlignment = LayoutAlignment.Start, Children = children,
    };

    private static LayoutChildSlot Slot(string id, LayoutAxisSize? width = null, LayoutAxisSize? height = null) =>
        new(new LayoutLeaf(id))
        {
            Width = width ?? LayoutAxisSize.Content(), Height = height ?? LayoutAxisSize.Content(),
        };

    private static LayoutMeasureContext Definite(double width, double height) => new(new DuSize(200, 100),
        AxisConstraint.Definite(width), AxisConstraint.Definite(height));

    private static LayoutMeasureContext Intrinsic() =>
        new(new DuSize(200, 100), AxisConstraint.Intrinsic(), AxisConstraint.Intrinsic());

    private static LayoutBox Child(LayoutBox parent, string nodeId) =>
        Assert.Single(parent.Children, child => child.NodeId == nodeId);

    private static LeafMeasurer Natural(double width, double height) =>
        new(_ => new LayoutLeafMeasurement(new DuSize(width, height)));

    private sealed class LeafMeasurer(Func<LayoutLeaf, LayoutLeafMeasurement> measure) : ILayoutLeafMeasurer
    {
        public List<string> Calls
        {
            get;
        } = [];

        public LayoutLeafMeasurement Measure(LayoutLeaf leaf)
        {
            Calls.Add(leaf.Id);
            return measure(leaf);
        }
    }
}
