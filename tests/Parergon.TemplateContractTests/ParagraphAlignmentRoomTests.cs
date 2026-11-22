using Parergon.App.Models.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Paragraph alignment is offered only where a text's box can be wider than one of its lines.</summary>
public sealed class ParagraphAlignmentRoomTests
{
    private static TemplateDefinition Source => StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
    private static ContainerNode      Root   => (ContainerNode)Source.InfoBars[0].Root;
    private static TextNode           Text   => (TextNode)Root.Children[0].Node;

    private static InfoBar Bar(StackDirection direction, CrossAlignment cross, TextNode text,
        CrossAlignment? self = null) =>
        Source.InfoBars[0] with
        {
            Root = Root with
            {
                Layout = new StackLayout { Direction = direction, CrossAlign = cross },
                Children = [new ChildSlot { Node = text, Layout = new ChildLayout { AlignSelf = self } }],
            }
        };

    [Theory]
    [InlineData(StackDirection.Horizontal, CrossAlignment.Center)]
    [InlineData(StackDirection.Horizontal, CrossAlignment.Stretch)]
    [InlineData(StackDirection.Vertical, CrossAlignment.Start)]
    [InlineData(StackDirection.Vertical, CrossAlignment.Center)]
    [InlineData(StackDirection.Vertical, CrossAlignment.End)]
    public void A_text_as_wide_as_its_line_has_no_room(StackDirection direction, CrossAlignment cross)
    {
        var bar = Bar(direction, cross, Text with { Size = null });
        Assert.False(ParagraphAlignmentRoom.Has(bar, Text.NodeId));
        // A container has room when a text inside it has.
        Assert.False(ParagraphAlignmentRoom.Has(bar, bar.Root.NodeId));
        Assert.False(ParagraphAlignmentRoom.Has(bar));
    }

    [Fact]
    public void A_width_of_its_own_gives_room()
    {
        AxisSize[] widths =
        [
            new FixedAxisSize { Value = new AbsoluteLength(120) }, new FillAxisSize(),
            new ContentAxisSize { Min = new AbsoluteLength(40) }
        ];
        foreach (var width in widths)
        {
            var bar = Bar(StackDirection.Horizontal, CrossAlignment.Center,
                Text with { Size = new NodeSize { Width = width } });
            Assert.True(ParagraphAlignmentRoom.Has(bar, Text.NodeId), width.GetType().Name);
            Assert.True(ParagraphAlignmentRoom.Has(bar, bar.Root.NodeId));
        }

        // A height alone leaves the width to the line.
        Assert.False(ParagraphAlignmentRoom.Has(Bar(StackDirection.Horizontal, CrossAlignment.Center,
                Text with { Size = new NodeSize { Height = new FixedAxisSize { Value = new AbsoluteLength(40) } } }),
            Text.NodeId));
    }

    [Fact]
    public void Stretching_across_a_vertical_stack_gives_room_and_the_slot_overrides_the_stack()
    {
        var text = Text with { Size = null };
        Assert.True(ParagraphAlignmentRoom.Has(Bar(StackDirection.Vertical, CrossAlignment.Stretch, text),
            text.NodeId));
        Assert.False(ParagraphAlignmentRoom.Has(
            Bar(StackDirection.Vertical, CrossAlignment.Stretch, text, CrossAlignment.Start), text.NodeId));
        Assert.True(ParagraphAlignmentRoom.Has(
            Bar(StackDirection.Vertical, CrossAlignment.Center, text, CrossAlignment.Stretch), text.NodeId));
    }

    [Fact]
    public void A_grid_cell_gives_room_only_when_the_text_is_stretched_across_it()
    {
        InfoBar Grid(CrossAlignment? horizontal) => Source.InfoBars[0] with
        {
            Root = Root with
            {
                Layout = new GridLayout { Rows = [new ContentAxisSize()], Columns = [new FillAxisSize()] },
                Children =
                [
                    new ChildSlot
                    {
                        Node   = Text with { Size = null },
                        Layout = new ChildLayout { Row = 0, Column = 0, HorizontalAlign = horizontal }
                    }
                ],
            }
        };

        Assert.False(ParagraphAlignmentRoom.Has(Grid(null), Text.NodeId));
        Assert.False(ParagraphAlignmentRoom.Has(Grid(CrossAlignment.Center), Text.NodeId));
        Assert.True(ParagraphAlignmentRoom.Has(Grid(CrossAlignment.Stretch), Text.NodeId));
    }

    [Fact]
    public void Several_lines_of_its_own_and_being_the_whole_bar_give_room()
    {
        var lines = Text with
        {
            Size = null,
            Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "one\nlonger line" }] }
        };
        Assert.True(ParagraphAlignmentRoom.Has(Bar(StackDirection.Horizontal, CrossAlignment.Center, lines),
            lines.NodeId));
        var alone = Source.InfoBars[0] with { Root = Text with { Size = null } };
        Assert.True(ParagraphAlignmentRoom.Has(alone, Text.NodeId));
    }

    [Fact]
    public void An_object_is_looked_up_in_every_bar_and_an_unknown_one_has_no_room()
    {
        var bar        = Bar(StackDirection.Vertical, CrossAlignment.Stretch, Text with { Size = null });
        var definition = Source.ReplaceBar(bar.Id, _ => bar);
        Assert.True(ParagraphAlignmentRoom.Has(definition, Text.NodeId));
        Assert.True(ParagraphAlignmentRoom.Has(definition, null));
        Assert.False(ParagraphAlignmentRoom.Has(definition, "no-such-object"));
    }
}
