using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryObjectPositionTests
{
    [Theory]
    [InlineData("zh-CN", "底栏 · 左端", "底栏 · 左侧信息 · 第1行", "底栏 · 右侧信息 · 第1行第2项")]
    [InlineData("en-US", "Bottom bar · Left end", "Bottom bar · Left information · Row 1",
        "Bottom bar · Right information · Row 1, item 2")]
    public void Structural_paths_distinguish_logo_information_rows_and_parameter_items(
        string culture, string logo, string identity, string parameter)
    {
        var definition   = Example();
        var localization = new LocalizationService(culture, preferencePath: null);
        Assert.Equal(logo, Position(definition, "brand", localization));
        Assert.Equal(identity, Position(definition, "identity-one", localization));
        Assert.Equal(parameter, Position(definition, "parameter-two", localization));
        var target = new NodeCapabilityTarget { NodeId = "identity-one" };
        var field = new GalleryFieldEditorViewModel(
            new(target,
                new CapabilityRule { Target = target, Property = "text.font.weight", Mode = CapabilityMode.Editable, }),
            new GalleryValue<int>(400), _ => Task.CompletedTask, _ => Task.CompletedTask, localization);
        using var card = new GalleryObjectCardViewModel([field], [field], definition, null, localization);
        Assert.Equal(identity, card.Position);
    }

    [Fact]
    public void Hidden_data_disabled_siblings_and_multiline_text_do_not_renumber_declared_rows()
    {
        var definition = Example();
        var before     = Position(definition, "identity-two");
        var root       = (ContainerNode)definition.InfoBars[0].Root;
        var group      = (ContainerNode)root.Children[1].Node;
        var first      = (TextNode)group.Children[0].Node;
        var second     = (TextNode)group.Children[1].Node;
        group = group with
        {
            Children =
            [
                group.Children[0] with
                {
                    Node = first with
                    {
                        Enabled = false, Visibility = new MetadataPresentVisibility("camera.model")
                    }
                },
                group.Children[1] with
                {
                    Node = second with
                    {
                        Content = new()
                        {
                            Segments =
                            [
                                new LiteralSegment
                                {
                                    Value = "A long custom caption\nwith several\nvisible text lines"
                                }
                            ]
                        }
                    }
                },
            ]
        };
        definition = WithRoot(definition,
            root with { Children = root.Children.SetItem(1, root.Children[1] with { Node = group }) });
        Assert.Equal(before, Position(definition, "identity-two"));
        Assert.Equal("底栏 · 左侧信息 · 第2行", Position(definition, "identity-two", Chinese));
    }

    [Fact]
    public void Author_named_ancestor_regions_replace_automatic_region_names()
    {
        var definition = Example();
        var root       = (ContainerNode)definition.InfoBars[0].Root;
        var group      = (ContainerNode)root.Children[1].Node;
        definition = WithRoot(definition, root with
        {
            Children = root.Children.SetItem(1,
                root.Children[1] with { Node = group with { DisplayName = "摄影署名区域" } })
        });
        Assert.Equal("底栏 · 摄影署名区域 · 第1行", Position(definition, "identity-one", Chinese));

        var first = Column("custom-first", CrossAlignment.Start, Text("first-caption"))
            with
            {
                Size = new NodeSize { Width = new FillAxisSize() }
            };
        var second = Column("custom-second", CrossAlignment.Start, Text("second-caption"))
            with
            {
                Size = new NodeSize { Width = new FillAxisSize() }
            };
        definition = WithRoot(definition, root with { Children = [new() { Node = first }, new() { Node = second }] });
        Assert.Equal("底栏 · 左侧信息 · 第1列 · 第1行", Position(definition, "first-caption", Chinese));
        Assert.Equal("底栏 · 左侧信息 · 第2列 · 第1行", Position(definition, "second-caption", Chinese));
    }

    [Fact]
    public void Grid_positions_use_declared_cells_instead_of_child_order()
    {
        var definition = Example();
        var grid = new ContainerNode
        {
            NodeId = "custom-grid",
            Layout = new GridLayout
            {
                Rows    = [new ContentAxisSize(), new ContentAxisSize()],
                Columns = [new ContentAxisSize(), new ContentAxisSize(), new ContentAxisSize()],
            },
            Children =
            [
                new() { Node = Text("grid-target"), Layout     = new() { Row = 1, Column = 2 } },
                new() { Node = Text("grid-first-cell"), Layout = new() { Row = 0, Column = 0 } },
            ],
        };
        definition = WithRoot(definition, grid);
        Assert.Equal("底栏 · 第2行第3列", Position(definition, "grid-target", Chinese));
    }

    [Fact]
    public void Content_is_named_by_the_side_or_overlay_that_owns_its_infoBar()
    {
        var definition = Example();
        var bottom     = Assert.IsType<InfoBarFrameEdge>(definition.Frame.Bottom);
        definition = definition.MoveFrameBar(FrameSide.Bottom, FrameSide.Top);
        Assert.Equal("Top bar · Left information · Row 1", Position(definition, "identity-one"));
        Assert.Equal("Top bar", GalleryObjectPositionFormatter.Format(definition,
            new InfoBarCapabilityTarget { InfoBarId = bottom.Bar.Id }, LocalizationService.English));

        var firstOverlay = new OverlayInfoBar
        {
            Id         = "overlay-one",
            Background = bottom.Bar.Background,
            Root       = bottom.Bar.Root,
            Reference  = new PhotoOverlayReference(),
            Anchor     = OverlayAnchor.TopRight
        };
        var secondOverlay = firstOverlay with
        {
            Id = "overlay-two",
            Root = new ContainerNode
            {
                NodeId = "second-root", Layout = new StackLayout { Direction = StackDirection.Horizontal }
            }
        };
        definition = definition with
        {
            Overlays = [firstOverlay, secondOverlay],
            Frame = definition.Frame with { Top = new NoFrameEdge(), Bottom = new NoFrameEdge() }
        };
        Assert.Equal("Over photo · Top right · Placement 1 · Left information · Row 1",
            Position(definition, "identity-one"));
        Assert.Equal("Over photo · Top right · Placement 2", GalleryObjectPositionFormatter.Format(definition,
            new InfoBarCapabilityTarget { InfoBarId = "overlay-two" }, LocalizationService.English));
    }

    [Fact]
    public void Unplaced_or_ambiguous_content_is_not_assumed_to_be_on_the_right()
    {
        var definition = Example();
        var removed    = definition.InfoBars[0].Id;
        var unplaced   = definition with { Frame = definition.Frame with { Bottom = new NoFrameEdge() } };
        Assert.Equal("Unplaced content", GalleryObjectPositionFormatter.Format(unplaced,
            new InfoBarCapabilityTarget { InfoBarId = removed }, LocalizationService.English));
        Assert.Equal("Unplaced content", GalleryObjectPositionFormatter.Format(definition,
            new NodeCapabilityTarget { NodeId = "not-in-the-design" }, LocalizationService.English));
        Assert.Equal("Unplaced content", GalleryObjectPositionFormatter.Format(null,
            new NodeCapabilityTarget { NodeId = "identity-one" }, LocalizationService.English));
        var compact = new ContainerNode
        {
            NodeId   = "compact",
            Layout   = new StackLayout { Direction = StackDirection.Horizontal },
            Children = [new() { Node = Text("first") }, new() { Node = Text("second") }]
        };
        definition = WithRoot(definition, compact);
        Assert.Equal("Bottom bar · Item 2", Position(definition, "second"));

        var distributed = new ContainerNode
        {
            NodeId   = "distributed",
            Layout   = new StackLayout { Direction = StackDirection.Horizontal, MainAlign = MainAlignment.SpaceBetween },
            Children = [new() { Node = Text("left") }, new() { Node = Text("right") }]
        };
        definition = WithRoot(definition, distributed);
        Assert.Equal("Bottom bar · Left end", Position(definition, "left"));
        Assert.Equal("Bottom bar · Right end", Position(definition, "right"));
    }

    private static ILocalizationService Chinese => new LocalizationService("zh-CN", preferencePath: null);

    private static string Position(TemplateDefinition definition, string nodeId,
        ILocalizationService? localization = null) =>
        GalleryObjectPositionFormatter.Format(definition, new NodeCapabilityTarget { NodeId = nodeId },
            localization ?? LocalizationService.English);

    private static TextNode Text(string id) => new()
    {
        NodeId = id, Content = new() { Segments = [new LiteralSegment { Value = id }] },
    };

    private static ContainerNode Column(string id, CrossAlignment alignment, params DesignNode[] children) => new()
    {
        NodeId   = id,
        Layout   = new StackLayout { Direction = StackDirection.Vertical, CrossAlign = alignment },
        Children = children.Select(child => new ChildSlot { Node = child }).ToImmutableArray(),
    };

    private static TemplateDefinition WithRoot(TemplateDefinition definition, DesignNode root) =>
        definition with { InfoBars = [definition.InfoBars[0] with { Root = root }] };

    private static TemplateDefinition Example()
    {
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var identity = Column("identity-area", CrossAlignment.Start, Text("identity-one"), Text("identity-two"))
            with
            {
                Size = new NodeSize { Width = new FillAxisSize() }
            };
        var parameterRow = new ContainerNode
        {
            NodeId = "parameter-row",
            Layout = new StackLayout { Direction = StackDirection.Horizontal, MainAlign = MainAlignment.End },
            Children =
            [
                new() { Node = Text("parameter-one") }, new() { Node = Text("parameter-two") },
                new() { Node = Text("parameter-three") }
            ],
        };
        var information = Column("parameter-area", CrossAlignment.End, parameterRow, Text("metadata-second-row"));
        var root = new ContainerNode
        {
            NodeId = "root-layout",
            Layout = new StackLayout { Direction = StackDirection.Horizontal },
            Children =
            [
                new() { Node = new LogoNode { NodeId = "brand", Source = new AutoLogoSource() } },
                new() { Node = identity }, new() { Node = information }
            ],
        };
        return WithRoot(definition, root);
    }
}
