using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioStructureTransactionTests {
    private readonly TemplateDocumentSerializer _serializer = new();
    private StudioStructureEditor Editor => new(_serializer);

    [Fact]
    public void Updating_a_child_slot_keeps_the_node_and_policy_and_validates_parent_ownership() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var child = root.Children[0].Node;
        var before = _serializer.SerializeSnapshot(source);
        var result = Editor.UpdateChildLayout(source.Definition, source.Capabilities, root.NodeId, child.NodeId,
            new ChildLayout { AlignSelf = CrossAlignment.End });

        Assert.Equal(CrossAlignment.End, Root(result.Definition).Children[0].Layout.AlignSelf);
        Assert.Equal(child.NodeId, Root(result.Definition).Children[0].Node.NodeId);
        Assert.Equal(child.NodeId, result.SelectedNodeId);
        AssertPolicy(source.Capabilities, result.Capabilities);
        Assert.Throws<InvalidOperationException>(() => Editor.UpdateChildLayout(source.Definition,
            source.Capabilities, child.NodeId, root.NodeId, new ChildLayout()));
        Assert.Throws<JsonException>(() => Editor.UpdateChildLayout(source.Definition,
            source.Capabilities, root.NodeId, child.NodeId, new ChildLayout { Row = 0, Column = 0 }));
        Assert.Equal(before, _serializer.SerializeSnapshot(source));
    }

    [Fact]
    public void Grid_child_positions_are_explicit_and_collisions_or_out_of_range_cells_are_rejected() {
        var source = GridSource();
        var root = Root(source.Definition);
        var child = root.Children[0].Node;
        var before = _serializer.SerializeSnapshot(source);
        var result = Editor.UpdateChildLayout(source.Definition, source.Capabilities, root.NodeId, child.NodeId,
            new ChildLayout { Row = 0, Column = 2, HorizontalAlign = CrossAlignment.End });

        Assert.Equal(2, Root(result.Definition).Children[0].Layout.Column);
        Assert.Equal(CrossAlignment.End, Root(result.Definition).Children[0].Layout.HorizontalAlign);
        Assert.Throws<JsonException>(() => Editor.UpdateChildLayout(source.Definition, source.Capabilities,
            root.NodeId, child.NodeId, new ChildLayout { Row = 0, Column = 1 }));
        Assert.Throws<JsonException>(() => Editor.UpdateChildLayout(source.Definition, source.Capabilities,
            root.NodeId, child.NodeId, new ChildLayout { Row = 0, Column = 3 }));
        Assert.Throws<JsonException>(() => Editor.UpdateChildLayout(source.Definition, source.Capabilities,
            root.NodeId, child.NodeId, new ChildLayout()));
        Assert.Equal(before, _serializer.SerializeSnapshot(source));
    }

    [Fact]
    public void Layout_conversion_replaces_every_slot_and_preserves_node_ids_order_content_and_policy() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var text = root.Children[0].Node;
        var converted = Editor.ConvertLayout(source.Definition, source.Capabilities, root.NodeId, Grid(1),
            new Dictionary<string, ChildLayout> { [text.NodeId] = new() { Row = 0, Column = 0 } });
        var grid = Root(converted.Definition);

        Assert.IsType<GridLayout>(grid.Layout);
        Assert.Equal(root.NodeId, grid.NodeId);
        Assert.Equal(text.NodeId, Assert.Single(grid.Children).Node.NodeId);
        AssertPolicy(source.Capabilities, converted.Capabilities);
        var restored = Editor.ConvertLayout(converted.Definition, converted.Capabilities, root.NodeId, root.Layout,
            new Dictionary<string, ChildLayout> { [text.NodeId] = root.Children[0].Layout });
        Assert.Equal(source.ContentHash, _serializer.ComputeContentHash(restored.Definition, restored.Capabilities));
        Assert.IsType<StackLayout>(root.Layout);
        Assert.Null(root.Children[0].Layout.Row);
    }

    [Fact]
    public void Layout_conversion_rejects_missing_extra_or_incompatible_slots_without_losing_rules() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var childId = root.Children[0].Node.NodeId;
        var before = _serializer.SerializeSnapshot(source);
        Assert.Throws<InvalidOperationException>(() => Editor.ConvertLayout(source.Definition, source.Capabilities,
            root.NodeId, Grid(1), new Dictionary<string, ChildLayout>()));
        Assert.Throws<InvalidOperationException>(() => Editor.ConvertLayout(source.Definition, source.Capabilities,
            root.NodeId, Grid(1), new Dictionary<string, ChildLayout> {
                [childId] = new() { Row = 0, Column = 0 }, ["extra"] = new(),
            }));
        Assert.Throws<InvalidOperationException>(() => Editor.ConvertLayout(source.Definition, source.Capabilities,
            root.NodeId, Grid(1), new Dictionary<string, ChildLayout>(StringComparer.OrdinalIgnoreCase) {
                [childId.ToUpperInvariant()] = new() { Row = 0, Column = 0 },
            }));
        Assert.Throws<JsonException>(() => Editor.ConvertLayout(source.Definition, source.Capabilities,
            root.NodeId, Grid(1), new Dictionary<string, ChildLayout> { [childId] = new() { AlignSelf = CrossAlignment.End } }));
        var policy = source.Capabilities with { Rules = source.Capabilities.Rules.Add(new CapabilityRule {
            Target = new NodeCapabilityTarget { NodeId = root.NodeId }, Property = "stack.gap", Mode = CapabilityMode.Editable,
        }) };
        Assert.Throws<JsonException>(() => Editor.ConvertLayout(source.Definition, policy, root.NodeId, Grid(1),
            new Dictionary<string, ChildLayout> { [childId] = new() { Row = 0, Column = 0 } }));
        Assert.Equal(3, policy.Rules.Length);
        Assert.Equal(before, _serializer.SerializeSnapshot(source));

        var grid = GridSource();
        Assert.Throws<JsonException>(() => Editor.ConvertLayout(grid.Definition, grid.Capabilities,
            Root(grid.Definition).NodeId, Grid(3), new Dictionary<string, ChildLayout> {
                [childId] = new() { Row = 0, Column = 0 }, ["second"] = new() { Row = 0, Column = 0 },
            }));
    }

    [Fact]
    public void Moving_between_parents_requires_new_slot_settings_and_preserves_identity_content_and_rules() {
        var source = NestedSource();
        var before = _serializer.SerializeSnapshot(source);
        var result = Editor.MoveNode(source.Definition, source.Capabilities, "camera-model", "target", 0,
            new ChildLayout { Row = 0, Column = 1, VerticalAlign = CrossAlignment.End });
        var root = Root(result.Definition);
        var origin = Assert.IsType<ContainerNode>(root.Children[0].Node);
        var target = Assert.IsType<ContainerNode>(root.Children[1].Node);
        var moved = Assert.Single(target.Children);

        Assert.Empty(origin.Children);
        Assert.Equal("camera-model", moved.Node.NodeId);
        Assert.Equal("camera-model", result.SelectedNodeId);
        Assert.Equal(1, moved.Layout.Column);
        Assert.Null(moved.Layout.AlignSelf);
        Assert.Equal(CrossAlignment.End, moved.Layout.VerticalAlign);
        Assert.IsType<MetadataBinding>(Assert.Single(Assert.IsType<TextNode>(moved.Node).Content.Segments));
        AssertPolicy(source.Capabilities, result.Capabilities);
        Assert.Throws<JsonException>(() => Editor.MoveNode(result.Definition, result.Capabilities, "group", "target", 1,
            new ChildLayout { Row = 0, Column = 1 }));
        Assert.Equal(before, _serializer.SerializeSnapshot(source));
    }

    [Fact]
    public void Moving_to_an_ancestor_does_not_restore_the_removed_source_and_same_parent_index_is_final() {
        var source = NestedSource();
        var root = Root(source.Definition);
        var result = Editor.MoveNode(source.Definition, source.Capabilities, "camera-model", root.NodeId, 1,
            new ChildLayout { AlignSelf = CrossAlignment.Start });
        var moved = Root(result.Definition);
        Assert.Equal(new[] { "group", "camera-model", "target" }, moved.Children.Select(slot => slot.Node.NodeId));
        Assert.Empty(Assert.IsType<ContainerNode>(moved.Children[0].Node).Children);
        var reordered = Editor.MoveNode(result.Definition, result.Capabilities, "camera-model", root.NodeId, 2,
            new ChildLayout { AlignSelf = CrossAlignment.End });
        Assert.Equal(new[] { "group", "target", "camera-model" }, Root(reordered.Definition).Children.Select(slot => slot.Node.NodeId));
        Assert.Equal(CrossAlignment.End, Root(reordered.Definition).Children[2].Layout.AlignSelf);
    }

    [Fact]
    public void Invalid_moves_leave_the_original_tree_and_policy_unchanged() {
        var source = NestedSource();
        var root = Root(source.Definition);
        var before = _serializer.SerializeSnapshot(source);
        Assert.Throws<InvalidOperationException>(() => Editor.MoveNode(source.Definition, source.Capabilities,
            root.NodeId, "target", 0, new ChildLayout()));
        Assert.Throws<InvalidOperationException>(() => Editor.MoveNode(source.Definition, source.Capabilities,
            "group", "group", 0, new ChildLayout()));
        Assert.Throws<InvalidOperationException>(() => Editor.MoveNode(source.Definition, source.Capabilities,
            "target", "camera-model", 0, new ChildLayout()));
        Assert.Throws<ArgumentOutOfRangeException>(() => Editor.MoveNode(source.Definition, source.Capabilities,
            "camera-model", "target", 1, new ChildLayout { Row = 0, Column = 0 }));
        Assert.Throws<JsonException>(() => Editor.MoveNode(source.Definition, source.Capabilities,
            "camera-model", "target", 0, new ChildLayout { AlignSelf = CrossAlignment.End }));
        Assert.Equal(before, _serializer.SerializeSnapshot(source));

        var group = Assert.IsType<ContainerNode>(root.Children[0].Node);
        var nested = new ContainerNode { NodeId = "nested", Layout = new StackLayout { Direction = StackDirection.Vertical } };
        var definition = WithRoot(source.Definition, root with {
            Children = root.Children.SetItem(0, root.Children[0] with {
                Node = group with { Children = group.Children.Add(new ChildSlot { Node = nested }) },
            }),
        });
        Assert.Throws<InvalidOperationException>(() => Editor.MoveNode(definition, source.Capabilities,
            "group", "nested", 0, new ChildLayout()));
    }

    [Fact]
    public void Cross_InfoBar_moves_keep_unscoped_rules_and_reject_invalid_placement_scopes_atomically() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var definition = source.Definition with {
            InfoBars = source.Definition.InfoBars.Add(new InfoBarDefinition {
                InfoBarId = "other-info", Background = new SolidBackground { Color = "#FFFFFFFF" },
                Root = new ContainerNode { NodeId = "other-root", Layout = new StackLayout { Direction = StackDirection.Vertical } },
            }),
            Placements = source.Definition.Placements.Add(new OverlayPlacement {
                PlacementId = "other-placement", InfoBarId = "other-info", Reference = new PhotoOverlayReference(),
            }),
        };
        var result = Editor.MoveNode(definition, source.Capabilities, "camera-model", "other-root", 0, new ChildLayout());
        Assert.Empty(Root(result.Definition).Children);
        Assert.Equal("camera-model", Assert.Single(Root(result.Definition, 1).Children).Node.NodeId);
        AssertPolicy(source.Capabilities, result.Capabilities);

        var policy = source.Capabilities with { Rules = source.Capabilities.Rules.Add(new CapabilityRule {
            Target = new NodeCapabilityTarget { NodeId = "camera-model", PlacementId = "bottom-placement" },
            Property = "node.enabled", Mode = CapabilityMode.Editable,
        }) };
        var before = _serializer.SerializeSnapshot(_serializer.CreateSnapshot(definition, policy));
        Assert.Throws<JsonException>(() => Editor.MoveNode(definition, policy, "camera-model", "other-root", 0, new ChildLayout()));
        Assert.Equal(before, _serializer.SerializeSnapshot(_serializer.CreateSnapshot(definition, policy)));
    }

    private TemplateSnapshot NestedSource() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var definition = WithRoot(source.Definition, root with { Children = [
            new ChildSlot { Node = new ContainerNode {
                NodeId = "group", Layout = new StackLayout { Direction = StackDirection.Vertical },
                Children = [root.Children[0] with { Layout = new ChildLayout { AlignSelf = CrossAlignment.End } }],
            } },
            new ChildSlot { Node = new ContainerNode { NodeId = "target", Layout = Grid(2) } },
        ] });
        return _serializer.CreateSnapshot(definition, source.Capabilities);
    }

    private TemplateSnapshot GridSource() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var root = Root(source.Definition);
        var definition = WithRoot(source.Definition, root with {
            Layout = Grid(3), Children = [
                root.Children[0] with { Layout = new ChildLayout { Row = 0, Column = 0 } },
                new ChildSlot {
                    Node = root.Children[0].Node with { NodeId = "second" }, Layout = new ChildLayout { Row = 0, Column = 1 },
                },
            ],
        });
        return _serializer.CreateSnapshot(definition, source.Capabilities);
    }

    private static GridLayout Grid(int columns) => new() {
        Rows = [new ContentAxisSize()], Columns = Enumerable.Range(0, columns).Select(_ => (AxisSize)new ContentAxisSize()).ToImmutableArray(),
    };

    private static void AssertPolicy(TemplateCapabilities expected, TemplateCapabilities actual) =>
        Assert.Equal(JsonSerializer.Serialize(expected, TemplateDocumentSerializer.Options),
            JsonSerializer.Serialize(actual, TemplateDocumentSerializer.Options));

    private static ContainerNode Root(TemplateDefinition definition, int index = 0) => (ContainerNode)definition.InfoBars[index].Root;

    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with {
        InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with { Root = root }),
    };
}
