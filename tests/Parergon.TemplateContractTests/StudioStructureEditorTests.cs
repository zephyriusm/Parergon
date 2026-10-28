using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioStructureEditorTests {
    private readonly TemplateDocumentSerializer _serializer = new();

    [Theory]
    [InlineData(StudioNewNodeKind.Text)]
    [InlineData(StudioNewNodeKind.Container)]
    [InlineData(StudioNewNodeKind.Spacer)]
    [InlineData(StudioNewNodeKind.Rule)]
    [InlineData(StudioNewNodeKind.Logo)]
    public void Adding_allocates_one_new_identity_and_keeps_existing_structure_and_policy(StudioNewNodeKind kind) {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var editor = new StudioStructureEditor(_serializer);
        var result = editor.AddNode(source.Definition, source.Capabilities, root.NodeId, kind);
        var next = Root(result.Definition);

        Assert.Equal(2, next.Children.Length);
        Assert.Equal(root.NodeId, next.NodeId);
        Assert.Equal(root.Children[0].Node.NodeId, next.Children[0].Node.NodeId);
        Assert.True(Guid.TryParseExact(result.SelectedNodeId, "N", out var newId));
        Assert.NotEqual(Guid.Empty, newId);
        Assert.Equal(result.SelectedNodeId, next.Children[1].Node.NodeId);
        Assert.Equal(source.Capabilities.Rules.Length, result.Capabilities.Rules.Length);
        Assert.Single(root.Children);
        Assert.Empty(new TemplateDocumentValidator().Validate(result.Definition, result.Capabilities));
    }

    [Fact]
    public void Grid_add_uses_the_first_free_cell_and_a_full_grid_is_unchanged() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var grid = root with {
            Layout = new GridLayout { Rows = [new ContentAxisSize()], Columns = [new ContentAxisSize(), new FillAxisSize()] },
            Children = [root.Children[0] with { Layout = new ChildLayout { Row = 0, Column = 0 } }],
        };
        var definition = WithRoot(source.Definition, grid);
        var editor = new StudioStructureEditor(_serializer);
        var result = editor.AddNode(definition, source.Capabilities, grid.NodeId, StudioNewNodeKind.Text);
        var added = Root(result.Definition).Children[1];
        Assert.Equal(0, added.Layout.Row);
        Assert.Equal(1, added.Layout.Column);
        var bytes = _serializer.SerializeSnapshot(_serializer.CreateSnapshot(result.Definition, result.Capabilities));
        Assert.Throws<InvalidOperationException>(() => editor.AddNode(result.Definition, result.Capabilities,
            grid.NodeId, StudioNewNodeKind.Text));
        Assert.Throws<InvalidOperationException>(() => editor.MoveNode(result.Definition, result.Capabilities,
            added.Node.NodeId, -1));
        Assert.Equal(bytes, _serializer.SerializeSnapshot(_serializer.CreateSnapshot(result.Definition, result.Capabilities)));
    }

    [Fact]
    public void Reordering_keeps_node_ids_slot_settings_and_policy_and_stops_at_the_edge() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var definition = WithRoot(source.Definition, root with {
            Children = [root.Children[0] with { Layout = new ChildLayout { AlignSelf = CrossAlignment.End } }],
        });
        var editor = new StudioStructureEditor(_serializer);
        var added = editor.AddNode(definition, source.Capabilities, root.NodeId, StudioNewNodeKind.Text);
        var moved = editor.MoveNode(added.Definition, added.Capabilities, added.SelectedNodeId!, -1);
        var children = Root(moved.Definition).Children;
        Assert.Equal(added.SelectedNodeId, children[0].Node.NodeId);
        Assert.Equal(root.Children[0].Node.NodeId, children[1].Node.NodeId);
        Assert.Equal(CrossAlignment.End, children[1].Layout.AlignSelf);
        Assert.Equal(source.Capabilities.Rules.Length, moved.Capabilities.Rules.Length);
        var unchanged = editor.MoveNode(moved.Definition, moved.Capabilities, added.SelectedNodeId!, -1);
        Assert.Equal(_serializer.ComputeContentHash(moved.Definition, moved.Capabilities),
            _serializer.ComputeContentHash(unchanged.Definition, unchanged.Capabilities));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.MoveNode(definition, source.Capabilities,
            root.Children[0].Node.NodeId, 2));
    }

    [Fact]
    public void Removing_a_subtree_cleans_all_descendant_targets_including_placement_specific_rules() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var subtree = new ContainerNode {
            NodeId = "group", Layout = new StackLayout { Direction = StackDirection.Vertical }, Children = root.Children,
        };
        var definition = WithRoot(source.Definition, root with { Children = [new ChildSlot { Node = subtree }] });
        var capabilities = source.Capabilities with {
            Rules = source.Capabilities.Rules.Add(new CapabilityRule {
                Target = new NodeCapabilityTarget { NodeId = root.Children[0].Node.NodeId, PlacementId = source.Definition.Placements[0].PlacementId },
                Property = "node.enabled", Mode = CapabilityMode.Editable,
            }).Add(new CapabilityRule {
                Target = new NodeCapabilityTarget { NodeId = root.NodeId }, Property = "node.enabled", Mode = CapabilityMode.Readonly,
            }),
        };
        var editor = new StudioStructureEditor(_serializer);
        var result = editor.RemoveNode(definition, capabilities, subtree.NodeId);
        Assert.Empty(Root(result.Definition).Children);
        Assert.Equal(root.NodeId, result.SelectedNodeId);
        Assert.Equal(root.NodeId, Assert.IsType<NodeCapabilityTarget>(Assert.Single(result.Capabilities.Rules).Target).NodeId);
        Assert.Single(Root(definition).Children);
        Assert.Equal(4, capabilities.Rules.Length);
    }

    [Fact]
    public void Roots_and_leaf_parents_are_protected_and_unknown_ids_do_not_change_the_source() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var editor = new StudioStructureEditor(_serializer);
        var before = _serializer.SerializeSnapshot(source);
        Assert.Throws<InvalidOperationException>(() => editor.RemoveNode(source.Definition, source.Capabilities, root.NodeId));
        Assert.Throws<InvalidOperationException>(() => editor.MoveNode(source.Definition, source.Capabilities, root.NodeId, 1));
        Assert.Throws<InvalidOperationException>(() => editor.AddNode(source.Definition, source.Capabilities,
            root.Children[0].Node.NodeId, StudioNewNodeKind.Text));
        Assert.Throws<InvalidOperationException>(() => editor.RemoveNode(source.Definition, source.Capabilities, "missing"));
        Assert.Equal(before, _serializer.SerializeSnapshot(source));
    }

    [Fact]
    public void Property_edits_validate_before_returning_and_cannot_bypass_child_ownership_or_node_kind() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var editor = new StudioStructureEditor(_serializer);
        var changed = editor.UpdateNode(source.Definition, source.Capabilities, root with {
            Enabled = false, Layout = (StackLayout)root.Layout with { Direction = StackDirection.Vertical, Gap = 12 },
        });
        Assert.False(Root(changed.Definition).Enabled);
        Assert.Equal(12, Assert.IsType<StackLayout>(Root(changed.Definition).Layout).Gap);
        Assert.True(root.Enabled);
        Assert.Throws<JsonException>(() => editor.UpdateNode(source.Definition, source.Capabilities,
            root with { Layout = (StackLayout)root.Layout with { Gap = -1 } }));
        Assert.Throws<InvalidOperationException>(() => editor.UpdateNode(source.Definition, source.Capabilities,
            root with { Children = [] }));
        Assert.Throws<InvalidOperationException>(() => editor.UpdateNode(source.Definition, source.Capabilities,
            root with { Size = new NodeSize() }));
        Assert.Throws<InvalidOperationException>(() => editor.UpdateNode(source.Definition, source.Capabilities,
            new SpacerNode { NodeId = root.Children[0].Node.NodeId }));
        var text = (TextNode)root.Children[0].Node;
        var literal = editor.UpdateNode(source.Definition, source.Capabilities, text with {
            Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Edited" }] },
        });
        Assert.Equal("Edited", Assert.IsType<LiteralSegment>(((TextNode)Root(literal.Definition).Children[0].Node).Content.Segments[0]).Value);
        Assert.IsType<MetadataBinding>(text.Content.Segments[0]);
    }

    private static ContainerNode Root(TemplateDefinition definition) => (ContainerNode)definition.InfoBars[0].Root;
    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with {
        InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with { Root = root }),
    };
}
