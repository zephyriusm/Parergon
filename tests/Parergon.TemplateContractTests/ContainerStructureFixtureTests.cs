using System.Globalization;
using System.Security;
using System.Text;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerStructureFixtureTests
{
    [Theory]
    [InlineData(6000, 4000)]
    [InlineData(4000, 6000)]
    [InlineData(3001, 1999)]
    public void Classic_groups_share_remaining_space_and_keep_order_without_scaling_content(int width, int height)
    {
        var fixture    = Classic();
        var layout     = Resolve(fixture, new RasterImageSize(width, height));
        var placement  = Assert.Single(layout.Placements);
        var left       = Find(placement.Root, "classic-text-group");
        var right      = Find(placement.Root, "classic-logo-group");
        var logo       = Find(placement.Root, "classic-logo");
        var parameters = Find(placement.Root, "classic-parameters");

        Assert.Equal(100, placement.Bounds.Height);
        Assert.Equal(layout.Photo.Width, placement.Bounds.Width);
        Assert.Equal(placement.Root.ContentBounds.Width - right.Bounds.Width - 16, left.Bounds.Width, 8);
        Assert.Equal(placement.Root.ContentBounds.Right, right.Bounds.Right, 8);
        Assert.True(logo.Bounds.X < parameters.Bounds.X);
        Assert.Equal(36, logo.Bounds.Width);
        Assert.Equal(55, Find(placement.Root, "classic-settings").Bounds.Width);
        Assert.Equal(layout.Photo.Bottom, placement.Bounds.Y);
    }

    [Fact]
    public void Classic_changing_side_does_not_rotate_the_internal_tree_or_shrink_fixed_content()
    {
        var fixture = Classic();
        var document = fixture.Document with
        {
            Frame = new ContainerFrame { Right = ContainerFrameEdge.InfoBar("classic-placement") }
        };
        var layout    = Resolve(fixture with { Document = document }, new RasterImageSize(1000, 600));
        var placement = Assert.Single(layout.Placements);
        Assert.Equal(100, placement.Bounds.Width);
        Assert.Equal(layout.Photo.Height, placement.Bounds.Height);
        Assert.Equal(36, Find(placement.Root, "classic-logo").Bounds.Width);
        Assert.True(Find(placement.Root, "classic-logo").Bounds.X <
                    Find(placement.Root, "classic-parameters").Bounds.X);
        Assert.Equal(placement.Bounds, placement.Clip);
    }

    [Theory]
    [InlineData(6000, 4000)]
    [InlineData(4000, 6000)]
    [InlineData(300, 6000)]
    public void Impression_uses_text_label_containers_and_an_explicit_grid_on_the_photo_edge(int width, int height)
    {
        var fixture      = Impression();
        var layout       = Resolve(fixture, new RasterImageSize(width, height));
        var placement    = Assert.Single(layout.Placements);
        var grid         = Find(placement.Root, "impression-parameters");
        var aperture     = Find(placement.Root, "aperture-label");
        var apertureText = Find(placement.Root, "aperture-text");
        var shutter      = Find(placement.Root, "shutter-label");

        Assert.Equal(layout.Photo.Height, placement.Bounds.Height);
        Assert.Equal(layout.Photo.Y, placement.Bounds.Y);
        Assert.Equal(0, placement.Bounds.X);
        Assert.True(placement.Bounds.Width > 0);
        Assert.Equal(22, aperture.Bounds.Height);
        Assert.Equal(aperture.Bounds.X + 4, apertureText.Bounds.X, 8);
        Assert.True(aperture.Bounds.Y < shutter.Bounds.Y);
        Assert.True(grid.Bounds.Width >= Find(placement.Root, "aperture-value").Bounds.Width);
        Assert.Equal(layout.Photo.Height, layout.Canvas.Height);
    }

    [Fact]
    public void Impression_long_values_grow_only_the_side_and_then_clip_at_its_maximum()
    {
        var fixture = Impression();
        var normal  = Resolve(fixture, new RasterImageSize(1000, 600));
        var longFixture = fixture with
        {
            Sizes = new Dictionary<string, DuSize>(fixture.Sizes) { ["aperture-value"] = new(1000, 14) }
        };
        var longer    = Resolve(longFixture, new RasterImageSize(1000, 600));
        var placement = Assert.Single(longer.Placements);
        var value     = Find(placement.Root, "aperture-value");

        Assert.True(longer.Canvas.Width > normal.Canvas.Width);
        Assert.Equal(350, placement.Bounds.Width);
        Assert.Equal(normal.Canvas.Height, longer.Canvas.Height);
        Assert.Equal(1000, value.Bounds.Width);
        Assert.True(value.Clip.Width < value.Bounds.Width);
        Assert.Equal(14, value.Bounds.Height);
    }

    [Fact]
    public void Overlay_collapses_a_missing_row_and_keeps_the_same_edge_anchor_and_canvas()
    {
        var fixture = Overlay();
        var normal  = Resolve(fixture, new RasterImageSize(1000, 600));
        var missing = Resolve(
            fixture with { HiddenContent = new HashSet<string>(StringComparer.Ordinal) { "overlay-lens" } },
            new RasterImageSize(1000, 600));
        var full      = Assert.Single(normal.Placements);
        var collapsed = Assert.Single(missing.Placements);

        Assert.Equal(normal.Canvas, missing.Canvas);
        Assert.Equal(normal.Photo, missing.Photo);
        Assert.True(collapsed.Bounds.Height < full.Bounds.Height);
        Assert.Equal(normal.Photo.Right, collapsed.Bounds.Right, 8);
        Assert.Equal(normal.Photo.Bottom, collapsed.Bounds.Bottom, 8);
        Assert.DoesNotContain(collapsed.Root.Children, box => box.NodeId == "overlay-lens");
        Assert.Equal(new[] { "overlay-camera", "overlay-settings" }, collapsed.Root.Children.Select(box => box.NodeId));
    }

    [Theory]
    [InlineData("classic")]
    [InlineData("impression")]
    [InlineData("overlay")]
    public void Three_generic_trees_can_use_existing_native_font_measurement(string name)
    {
        var fixture = name switch
        {
            "classic" => Classic(),
            "impression" => Impression(),
            _ => Overlay()
        };
        var photo    = new RasterImageSize(3000, 2000);
        var measurer = new NativeFixtureMeasurer(fixture, photo);
        var result =
            new ContainerPlacementResolver(new ContainerLayoutEngine()).Resolve(fixture.Document, photo, measurer);

        Assert.True(measurer.MeasurementCount > 0);
        Assert.True(result.Canvas.HasArea);
        Assert.True(Assert.Single(result.Placements).Root.HasArea);
        Assert.Equal(photo.Height, (int)Math.Round(result.Photo.Height * 3));
        WriteSvgIfRequested(name, result);
    }

    private static Fixture Classic()
    {
        var text       = Vertical("classic-text-group", 4, Leaf("classic-title"), Leaf("classic-camera"));
        var parameters = Vertical("classic-parameters", 3, Leaf("classic-settings"), Leaf("classic-date"));
        var logos = new LayoutContainer("classic-logo-group")
        {
            Gap = 8,
            Children =
            [
                Leaf("classic-logo") with { Width = LayoutAxisSize.Fixed(36), Height = LayoutAxisSize.Fixed(36) },
                new(parameters)
            ],
        };
        var root = new LayoutContainer("classic-root")
        {
            Gap = 16, Children = [new(text) { Width = LayoutAxisSize.Fill() }, new(logos)],
        };
        return new Fixture(
            new ContainerLayoutDocument
            {
                InfoBars = [new("classic-bar", root)],
                Placements =
                [
                    new FrameContainerPlacement("classic-placement", "classic-bar", LayoutAxisSize.Fixed(100))
                    {
                        Inset = DuInsets.Uniform(10)
                    }
                ],
                Frame = new ContainerFrame { Bottom = ContainerFrameEdge.InfoBar("classic-placement") },
            }, new Dictionary<string, DuSize>(StringComparer.Ordinal)
            {
                ["classic-title"]    = new(150, 22),
                ["classic-camera"]   = new(120, 14),
                ["classic-logo"]     = new(36, 36),
                ["classic-settings"] = new(55, 12),
                ["classic-date"]     = new(50, 12),
            });
    }

    private static Fixture Impression()
    {
        string[] keys  = ["aperture", "shutter", "iso"];
        var      cells = new List<LayoutChildSlot>();
        for (var row = 0; row < keys.Length; row++)
        {
            var key = keys[row];
            var label = new LayoutContainer(key + "-label")
            {
                Padding = DuInsets.Uniform(4), Children = [Leaf(key + "-text")],
            };
            cells.Add(new LayoutChildSlot(label) { Row = row, Column = 0 });
            cells.Add(Leaf(key + "-value") with { Row = row, Column = 1 });
        }

        var grid = new LayoutContainer("impression-parameters")
        {
            Kind     = LayoutContainerKind.Grid,
            Gap      = 8,
            Columns  = [LayoutAxisSize.Content(), LayoutAxisSize.Content()],
            Rows     = [LayoutAxisSize.Content(), LayoutAxisSize.Content(), LayoutAxisSize.Content()],
            Children = cells,
        };
        var root = Vertical("impression-root", 10, Leaf("impression-logo"), Leaf("impression-title"), new(grid)) with
        {
            Padding = DuInsets.Uniform(6),
        };
        return new Fixture(
            new ContainerLayoutDocument
            {
                InfoBars = [new("impression-bar", root)],
                Placements =
                [
                    new FrameContainerPlacement("impression-placement", "impression-bar",
                        LayoutAxisSize.Content(max: 350)) { Inset = DuInsets.Uniform(12) }
                ],
                Frame = new ContainerFrame { Left = ContainerFrameEdge.InfoBar("impression-placement") },
            }, new Dictionary<string, DuSize>(StringComparer.Ordinal)
            {
                ["impression-logo"]  = new(100, 40),
                ["impression-title"] = new(180, 24),
                ["aperture-text"]    = new(6, 14),
                ["shutter-text"]     = new(6, 14),
                ["iso-text"]         = new(18, 14),
                ["aperture-value"]   = new(110, 14),
                ["shutter-value"]    = new(60, 14),
                ["iso-value"]        = new(80, 14),
            });
    }

    private static Fixture Overlay() => new(
        new ContainerLayoutDocument
        {
            InfoBars =
            [
                new("overlay-bar",
                    Vertical("overlay-root", 4, Leaf("overlay-camera"), Leaf("overlay-lens"),
                        Leaf("overlay-settings")))
            ],
            Placements =
            [
                new OverlayContainerPlacement("overlay-placement", "overlay-bar")
                {
                    Inset = DuInsets.Uniform(8), Anchor = OverlayAnchor.BottomRight,
                }
            ],
        },
        new Dictionary<string, DuSize>(StringComparer.Ordinal)
        {
            ["overlay-camera"] = new(100, 14), ["overlay-lens"] = new(180, 14), ["overlay-settings"] = new(150, 14),
        });

    private static LayoutChildSlot Leaf(string id) => new(new LayoutLeaf(id));

    private static LayoutContainer Vertical(string id, double gap, params LayoutChildSlot[] children) => new(id)
    {
        Direction = LayoutStackDirection.Vertical, Gap = gap, Children = children,
    };

    private static ContainerCompositionLayout Resolve(Fixture fixture, RasterImageSize photo) =>
        new ContainerPlacementResolver(new ContainerLayoutEngine()).Resolve(fixture.Document, photo,
            new FixtureMeasurer(fixture));

    private static LayoutBox Find(LayoutBox root, string id) => Traverse(root).Single(box => box.NodeId == id);

    private static IEnumerable<LayoutBox> Traverse(LayoutBox root)
    {
        yield return root;
        foreach (var box in root.Children.SelectMany(Traverse))
        {
            yield return box;
        }
    }

    private sealed record Fixture(ContainerLayoutDocument Document, IReadOnlyDictionary<string, DuSize> Sizes)
    {
        public IReadOnlySet<string> HiddenContent
        {
            get;
            init;
        } = new HashSet<string>(StringComparer.Ordinal);
    }

    private sealed class FixtureMeasurer(Fixture fixture) : ILayoutLeafMeasurer
    {
        public LayoutLeafMeasurement Measure(LayoutLeaf leaf) =>
            new(fixture.Sizes[leaf.Id], !fixture.HiddenContent.Contains(leaf.Id));
    }

    private sealed class NativeFixtureMeasurer(Fixture fixture, RasterImageSize photo) : ILayoutLeafMeasurer
    {
        private readonly NativeTextMeasurementService _text  = new();
        private readonly FontRegistry                 _fonts = new();

        public int MeasurementCount
        {
            get;
            private set;
        }

        public LayoutLeafMeasurement Measure(LayoutLeaf leaf)
        {
            var natural = fixture.Sizes[leaf.Id];
            if (leaf.Id.EndsWith("-logo", StringComparison.Ordinal))
            {
                return new(natural);
            }

            var face = _fonts.ResolveRequired("font.montserrat.regular");
            var k    = Math.Max(photo.Width, photo.Height) / 1000d;
            var measured = _text.Measure(face.AbsolutePath, leaf.Id.Replace('-', ' '), natural.Height * k,
                face.FreeTypeFaceIndex);
            MeasurementCount++;
            return new(new DuSize(Math.Max(measured.AdvanceWidthPx, measured.InkBounds.WidthPx) / k,
                measured.LineHeightPx / k));
        }
    }

    private static void WriteSvgIfRequested(string name, ContainerCompositionLayout layout)
    {
        var directory = Environment.GetEnvironmentVariable("PARERGON_CONTAINER_ARTIFACT_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var svg = new StringBuilder(FormattableString.Invariant(
            $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 {layout.Canvas.Width} {layout.Canvas.Height}'>"));
        Rect(layout.Canvas, "#f1f3f5", "#8993a0");
        Rect(layout.Photo, "#dfe8ef", "#7b8fa1");
        foreach (var placement in layout.Placements)
        {
            Rect(placement.Bounds, "#fff6e2", "#c59438");
            foreach (var node in Traverse(placement.Root))
            {
                if (!node.HasArea)
                {
                    continue;
                }

                Rect(node.Bounds.Intersect(node.Clip), "none", node.Children.Count > 0 ? "#9b8cba" : "#387a68");
                svg.Append(FormattableString.Invariant(
                    $"<text x='{node.Bounds.X + 2}' y='{node.Bounds.Y + 9}' font-family='sans-serif' font-size='7' fill='#263747'>{SecurityElement.Escape(node.NodeId)}</text>"));
            }
        }

        svg.Append("</svg>");
        File.WriteAllText(Path.Combine(directory, name + ".svg"), svg.ToString());
        return;

        void Rect(DuRect rect, string fill, string stroke) => svg.Append(string.Create(CultureInfo.InvariantCulture,
            $"<rect x='{rect.X}' y='{rect.Y}' width='{rect.Width}' height='{rect.Height}' fill='{fill}' stroke='{stroke}' stroke-width='0.6'/>"));
    }
}
