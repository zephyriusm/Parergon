using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerCrossAxisDependencyTests
{
    private readonly ContainerLayoutEngine _engine = new();

    [Theory]
    [InlineData(true, 40, 20)]
    [InlineData(false, 30, 60)]
    public void Nested_container_in_content_cell_resolves_the_independent_axis_first(bool widthDependsOnHeight,
        double expectedWidth, double expectedHeight)
    {
        var leaf = new LayoutChildSlot(new LayoutLeaf("dependent"))
        {
            Width =
                widthDependsOnHeight ? Relative(2, LayoutLengthReference.ParentHeight) : LayoutAxisSize.Content(),
            Height = widthDependsOnHeight
                ? LayoutAxisSize.Content()
                : Relative(2, LayoutLengthReference.ParentWidth),
        };
        var nested   = new LayoutContainer("nested") { Children = [leaf] };
        var root     = Grid([new LayoutChildSlot(nested)]);
        var measurer = new RecordingMeasurer(new DuSize(30, 20));

        var measured = _engine.Measure(root, Intrinsic(), measurer);
        var arranged = Arrange(measured);
        var content  = Assert.Single(Assert.Single(arranged.Children).Children);

        Assert.Equal(new DuSize(expectedWidth, expectedHeight), measured.DesiredSize);
        Assert.Equal(expectedWidth, content.Bounds.Width);
        Assert.Equal(expectedHeight, content.Bounds.Height);
        Assert.Equal(new[] { "dependent" }, measurer.Calls);
    }

    [Fact]
    public void A_stack_can_resolve_a_natural_cross_axis_before_a_parent_relative_main_size()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("dependent"))
                {
                    Width = Relative(2, LayoutLengthReference.ParentHeight),
                }
            ],
        };

        var measured = _engine.Measure(root, Intrinsic(), new RecordingMeasurer(new DuSize(5, 20)));

        Assert.Equal(new DuSize(40, 20), measured.DesiredSize);
        Assert.Equal(40, Assert.Single(Arrange(measured).Children).Bounds.Width);
    }

    [Fact]
    public void Nested_cross_axis_reference_uses_the_owning_containers_content_box_after_padding()
    {
        var nested = new LayoutContainer("nested")
        {
            Padding = new DuInsets(5, 4, 5, 4),
            Children =
            [
                new LayoutChildSlot(new LayoutContainer("inner")
                {
                    Children = [new LayoutChildSlot(new LayoutLeaf("text"))],
                }) { Width = Relative(2, LayoutLengthReference.ParentHeight) }
            ],
        };
        var measured = _engine.Measure(Grid([new LayoutChildSlot(nested)]), Intrinsic(),
            new RecordingMeasurer(new DuSize(10, 20)));
        var node  = Assert.Single(Arrange(measured).Children);
        var inner = Assert.Single(node.Children);

        Assert.Equal(new DuSize(50, 28), measured.DesiredSize);
        Assert.Equal(new DuRect(5, 4, 40, 20), inner.Bounds);
        Assert.Equal(10, Assert.Single(inner.Children).Bounds.Width);
    }

    [Fact]
    public void Different_content_rows_supply_their_own_height_to_a_shared_content_column()
    {
        var root = Grid([
                new LayoutChildSlot(new LayoutContainer("first")
                {
                    Children =
                    [
                        new LayoutChildSlot(new LayoutLeaf("short"))
                        {
                            Width = Relative(2, LayoutLengthReference.ParentHeight),
                        }
                    ],
                }),
                new LayoutChildSlot(new LayoutContainer("second")
                {
                    Children =
                    [
                        new LayoutChildSlot(new LayoutLeaf("tall"))
                        {
                            Width = Relative(2, LayoutLengthReference.ParentHeight),
                        }
                    ],
                }) { Row = 1 },
            ]) with
            {
                Gap = 4, Rows = [LayoutAxisSize.Content(), LayoutAxisSize.Content()]
            };
        var measured = _engine.Measure(root, Intrinsic(), new RecordingMeasurer(leaf =>
            new LayoutLeafMeasurement(new DuSize(5, leaf.Id == "short" ? 20 : 30))));
        var arranged = Arrange(measured);

        Assert.Equal(new DuSize(60, 54), measured.DesiredSize);
        Assert.Equal(40, Assert.Single(arranged.Children[0].Children).Bounds.Width);
        Assert.Equal(60, Assert.Single(arranged.Children[1].Children).Bounds.Width);
        Assert.Equal(24, arranged.Children[1].Bounds.Y);
    }

    [Fact]
    public void Cross_axis_size_can_depend_on_a_stack_fill_allocation_with_definite_available_space()
    {
        var content = new LayoutContainer("content")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("dependent"))
                {
                    Height = Relative(0.5, LayoutLengthReference.ParentWidth),
                }
            ],
        };
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("fixed"))
                {
                    Width = LayoutAxisSize.Fixed(20), Height = LayoutAxisSize.Fixed(10),
                },
                new LayoutChildSlot(content) { Width = LayoutAxisSize.Fill() }
            ],
        };
        var measured = _engine.Measure(root, new LayoutMeasureContext(new DuSize(1000, 500),
            AxisConstraint.Definite(100), AxisConstraint.Intrinsic()), new RecordingMeasurer(new DuSize(10, 10)));
        var arranged = Arrange(measured);

        Assert.Equal(new DuSize(100, 40), measured.DesiredSize);
        Assert.Equal(80, arranged.Children[1].Bounds.Width);
        Assert.Equal(40, Assert.Single(arranged.Children[1].Children).Bounds.Height);
    }

    [Fact]
    public void Cross_axis_size_can_depend_on_a_definite_grid_fill_cell()
    {
        var root = Grid([
                new LayoutChildSlot(new LayoutLeaf("fixed"))
                {
                    Width = LayoutAxisSize.Fixed(20), Height = LayoutAxisSize.Fixed(10)
                },
                new LayoutChildSlot(new LayoutContainer("content")
                {
                    Children =
                    [
                        new LayoutChildSlot(new LayoutLeaf("dependent"))
                        {
                            Height = Relative(0.5, LayoutLengthReference.ParentWidth),
                        }
                    ],
                }) { Column = 1, Width = LayoutAxisSize.Fill() },
            ]) with
            {
                Gap = 5, Columns = [LayoutAxisSize.Fixed(20), LayoutAxisSize.Fill()]
            };
        var measured = _engine.Measure(root, new LayoutMeasureContext(new DuSize(1000, 500),
            AxisConstraint.Definite(100), AxisConstraint.Intrinsic()), new RecordingMeasurer(new DuSize(10, 10)));
        var arranged = Arrange(measured);

        Assert.Equal(new DuSize(100, 37.5), measured.DesiredSize);
        Assert.Equal(75, arranged.Children[1].Bounds.Width);
        Assert.Equal(37.5, Assert.Single(arranged.Children[1].Children).Bounds.Height);
    }

    [Fact]
    public void A_real_cross_axis_cycle_is_rejected_with_the_dependent_node_path()
    {
        var root = Grid([
            new LayoutChildSlot(new LayoutContainer("nested")
            {
                Children =
                [
                    new LayoutChildSlot(new LayoutLeaf("dependent"))
                    {
                        Width  = Relative(2, LayoutLengthReference.ParentHeight),
                        Height = Relative(3, LayoutLengthReference.ParentWidth),
                    }
                ],
            })
        ]);

        var error = Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root, Intrinsic(),
            new RecordingMeasurer(new DuSize(10, 20))));

        Assert.Contains("dependent", error.Path);
        Assert.Contains("Cyclic", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_finite_intrinsic_maximum_still_cannot_supply_the_same_axis_to_a_child(bool fill)
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("dependent"))
                {
                    Width = fill ? LayoutAxisSize.Fill() : Relative(0.5, LayoutLengthReference.ParentWidth),
                }
            ],
        };

        var error = Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root,
            new LayoutMeasureContext(new DuSize(1000, 500), AxisConstraint.Intrinsic(max: 100),
                AxisConstraint.Definite(20)),
            new RecordingMeasurer(new DuSize(10, 10))));

        Assert.Contains("dependent", error.Path);
    }

    [Fact]
    public void A_content_grid_cell_does_not_borrow_the_grids_known_width()
    {
        var root = Grid([
            new LayoutChildSlot(new LayoutContainer("nested")
            {
                Children = [new LayoutChildSlot(new LayoutLeaf("dependent"))],
            }) { Width = Relative(0.5, LayoutLengthReference.ParentWidth) }
        ]);

        var error = Assert.Throws<ContainerLayoutException>(() => _engine.Measure(root,
            new LayoutMeasureContext(new DuSize(1000, 500), AxisConstraint.Definite(100), AxisConstraint.Definite(30)),
            new RecordingMeasurer(new DuSize(10, 10))));

        Assert.Contains("nested", error.Path);
    }

    [Fact]
    public void Hidden_subtrees_are_not_dependencies_and_arrangement_never_remeasures_leaves()
    {
        var root = Grid([
            new LayoutChildSlot(new LayoutContainer("nested")
            {
                Children =
                [
                    new LayoutChildSlot(new LayoutLeaf("visible"))
                    {
                        Width = Relative(2, LayoutLengthReference.ParentHeight),
                    },
                    new LayoutChildSlot(new LayoutLeaf("hidden") { Visible = false })
                    {
                        Width = Relative(1, LayoutLengthReference.ParentWidth),
                    }
                ],
            })
        ]);
        var measurer = new RecordingMeasurer(new DuSize(10, 20));
        var measured = _engine.Measure(root, Intrinsic(), measurer);
        _ = Arrange(measured);
        _ = _engine.Arrange(measured, new DuRect(3, 4, measured.DesiredSize.Width, measured.DesiredSize.Height),
            new DuRect(0, 0, 1000, 1000));

        Assert.Equal(new DuSize(40, 20), measured.DesiredSize);
        Assert.Equal(new[] { "visible" }, measurer.Calls);
    }

    private LayoutBox Arrange(ContainerMeasurement measured) => _engine.Arrange(measured,
        new DuRect(0, 0, measured.DesiredSize.Width, measured.DesiredSize.Height), new DuRect(0, 0, 1000, 1000));

    private static LayoutContainer Grid(IReadOnlyList<LayoutChildSlot> children) => new("root")
    {
        Kind     = LayoutContainerKind.Grid,
        Columns  = [LayoutAxisSize.Content()],
        Rows     = [LayoutAxisSize.Content()],
        Children = children,
    };

    private static LayoutAxisSize Relative(double ratio, LayoutLengthReference reference) =>
        LayoutAxisSize.Fixed(new LayoutLength(ratio, reference));

    private static LayoutMeasureContext Intrinsic() =>
        new(new DuSize(1000, 500), AxisConstraint.Intrinsic(), AxisConstraint.Intrinsic());

    private sealed class RecordingMeasurer : ILayoutLeafMeasurer
    {
        private readonly Func<LayoutLeaf, LayoutLeafMeasurement> _measure;

        public RecordingMeasurer(DuSize natural) : this(_ => new LayoutLeafMeasurement(natural))
        {
        }

        public RecordingMeasurer(Func<LayoutLeaf, LayoutLeafMeasurement> measure) => _measure = measure;

        public List<string> Calls
        {
            get;
        } = [];

        public LayoutLeafMeasurement Measure(LayoutLeaf leaf)
        {
            Calls.Add(leaf.Id);
            return _measure(leaf);
        }
    }
}
