using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioCompositionEditorTests {
    private readonly TemplateDocumentSerializer _serializer = new();
    private StudioCompositionEditor Editor => new(_serializer);
    private static TemplateSnapshot Source => StudioTestFixtures.Document().CurrentRevision.Snapshot;

    [Fact]
    public void Node_copy_creates_fresh_identity_preserves_dynamic_content_and_copies_capabilities() {
        var source = Source;
        var root = Root(source.Definition);
        var before = _serializer.SerializeSnapshot(source);
        var result = Editor.DuplicateNode(source.Definition, source.Capabilities, "camera-model", root.NodeId, 1,
            new ChildLayout { AlignSelf = CrossAlignment.End });
        var copy = Root(result.Definition).Children[1];

        Assert.NotEqual("camera-model", copy.Node.NodeId);
        Assert.True(Guid.TryParseExact(copy.Node.NodeId, "N", out _));
        Assert.Equal(copy.Node.NodeId, result.SelectedNodeId);
        Assert.Equal(copy.Node.NodeId, result.IdMap["node:camera-model"]);
        Assert.Equal(CrossAlignment.End, copy.Layout.AlignSelf);
        Assert.IsType<MetadataBinding>(Assert.Single(Assert.IsType<TextNode>(copy.Node).Content.Segments));
        Assert.Equal(4, result.Capabilities.Rules.Length);
        Assert.Equal(2, result.Capabilities.Rules.Count(rule => rule.Target is NodeCapabilityTarget target && target.NodeId == copy.Node.NodeId));
        Assert.Equal(before, _serializer.SerializeSnapshot(source));
    }

    [Fact]
    public void Subtree_copy_maps_every_node_and_keeps_external_style_references() {
        var source = Source;
        var root = Root(source.Definition);
        var definition = source.Definition with {
            TextStyles = [new SharedTextStyle { StyleId = "shared" }],
            InfoBars = [source.Definition.InfoBars[0] with { Root = root with {
                Children = [new ChildSlot { Node = new ContainerNode {
                    NodeId = "group", StyleId = "shared", Layout = new StackLayout { Direction = StackDirection.Vertical },
                    Children = root.Children,
                } }],
            } }],
        };
        var result = Editor.DuplicateNode(definition, source.Capabilities, "group", root.NodeId, 1, new ChildLayout());
        var copy = Assert.IsType<ContainerNode>(Root(result.Definition).Children[1].Node);
        Assert.Equal("shared", copy.StyleId);
        Assert.Equal(copy.NodeId, result.IdMap["node:group"]);
        Assert.Equal(copy.Children[0].Node.NodeId, result.IdMap["node:camera-model"]);
        Assert.NotEqual("camera-model", copy.Children[0].Node.NodeId);
        Assert.Single(result.Definition.TextStyles);
    }

    [Fact]
    public void Cross_InfoBar_copy_requires_an_explicit_mapping_for_scoped_rules() {
        var source = Source;
        var added = Editor.AddPlacement(source.Definition, source.Capabilities);
        var targetRoot = added.SelectedNodeId!;
        var policy = ScopedRules(source.Capabilities);
        var snapshot = _serializer.CreateSnapshot(added.Definition, policy);
        var before = _serializer.SerializeSnapshot(snapshot);
        Assert.Throws<InvalidOperationException>(() => Editor.DuplicateNode(snapshot.Definition, snapshot.Capabilities,
            "camera-model", targetRoot, 0, new ChildLayout()));
        Assert.Equal(before, _serializer.SerializeSnapshot(snapshot));
        var copied = Editor.DuplicateNode(source.Definition, policy, "camera-model", "camera-root", 1, new ChildLayout());
        Assert.Contains(copied.Capabilities.Rules, rule => rule.Target is NodeCapabilityTarget target
            && target.NodeId == copied.SelectedNodeId && target.PlacementId == "bottom-placement");
    }

    [Fact]
    public void New_placements_create_independent_content_or_explicitly_reuse_a_bar_and_protect_occupied_sides() {
        var source = Source;
        var top = Editor.AddPlacement(source.Definition, source.Capabilities, FrameSide.Top);
        Assert.Equal(2, top.Definition.InfoBars.Length);
        Assert.IsType<FramePlacement>(top.Definition.Placements[1]);
        Assert.Equal(top.SelectedPlacementId, Assert.IsType<InfoBarFrameEdge>(top.Definition.Frame.Top).PlacementId);
        Assert.Throws<InvalidOperationException>(() => Editor.AddPlacement(source.Definition, source.Capabilities, FrameSide.Bottom));
        var overlay = Editor.AddPlacement(source.Definition, source.Capabilities, infoBarId: "camera-info");
        Assert.Single(overlay.Definition.InfoBars);
        Assert.Equal("camera-info", overlay.Definition.Placements[1].InfoBarId);
        Assert.IsType<PhotoOverlayReference>(Assert.IsType<OverlayPlacement>(overlay.Definition.Placements[1]).Reference);
        Assert.Single(source.Definition.Placements);
    }

    [Fact]
    public void Ordinary_placement_copy_rewrites_tree_bar_placement_and_all_relevant_rules() {
        var source = Source;
        var policy = ScopedRules(source.Capabilities);
        var result = Editor.DuplicatePlacement(source.Definition, policy, "bottom-placement", FrameSide.Top);
        var copy = result.Definition.Placements[1];
        var bar = result.Definition.InfoBars[1];
        Assert.NotEqual("bottom-placement", copy.PlacementId);
        Assert.NotEqual("camera-info", copy.InfoBarId);
        Assert.Equal(copy.InfoBarId, bar.InfoBarId);
        Assert.Equal(copy.PlacementId, result.IdMap["placement:bottom-placement"]);
        Assert.Equal(bar.InfoBarId, result.IdMap["infoBar:camera-info"]);
        Assert.Equal(10, result.Capabilities.Rules.Length);
        Assert.Contains(result.Capabilities.Rules, rule => rule.Target is NodeCapabilityTarget node
            && node.NodeId == result.IdMap["node:camera-model"] && node.PlacementId == copy.PlacementId);
        Assert.Contains(result.Capabilities.Rules, rule => rule.Target is InfoBarCapabilityTarget target
            && target.InfoBarId == bar.InfoBarId && target.PlacementId == copy.PlacementId);
        Assert.Contains(result.Capabilities.Rules, rule => rule.Target is PlacementCapabilityTarget target && target.PlacementId == copy.PlacementId);
    }

    [Fact]
    public void Linked_copy_only_allocates_a_placement_and_copies_occurrence_specific_rules() {
        var source = Source;
        var policy = ScopedRules(source.Capabilities);
        var result = Editor.DuplicatePlacement(source.Definition, policy, "bottom-placement", FrameSide.Top, linked: true);
        Assert.Single(result.Definition.InfoBars);
        Assert.Equal("camera-info", result.Definition.Placements[1].InfoBarId);
        Assert.Single(result.IdMap);
        Assert.Equal(8, result.Capabilities.Rules.Length);
        Assert.Equal(2, result.Capabilities.Rules.Count(rule => rule.Target is NodeCapabilityTarget target && target.PlacementId is null));
        Assert.Equal(3, result.Capabilities.Rules.Count(rule => Scope(rule.Target) == result.SelectedPlacementId));
    }

    [Fact]
    public void Detaching_a_shared_placement_keeps_its_identity_and_moves_its_scoped_rules() {
        var source = Source;
        var linked = Editor.DuplicatePlacement(source.Definition, ScopedRules(source.Capabilities), "bottom-placement", FrameSide.Top, linked: true);
        var placementId = linked.SelectedPlacementId!;
        var result = Editor.DetachPlacement(linked.Definition, linked.Capabilities, placementId);
        var original = result.Definition.Placements[0];
        var detached = result.Definition.Placements[1];
        Assert.Equal("camera-info", original.InfoBarId);
        Assert.Equal(placementId, detached.PlacementId);
        Assert.NotEqual(original.InfoBarId, detached.InfoBarId);
        Assert.Equal(2, result.Definition.InfoBars.Length);
        Assert.Equal(10, result.Capabilities.Rules.Length);
        Assert.DoesNotContain(result.Capabilities.Rules, rule => rule.Target is NodeCapabilityTarget target
            && target.PlacementId == placementId && target.NodeId == "camera-model");
        Assert.Contains(result.Capabilities.Rules, rule => rule.Target is NodeCapabilityTarget target
            && target.PlacementId == placementId && target.NodeId == result.IdMap["node:camera-model"]);
        Assert.Equal(2, result.Capabilities.Rules.Count(rule => rule.Target is PlacementCapabilityTarget));
        var unchanged = Editor.DetachPlacement(source.Definition, source.Capabilities, "bottom-placement");
        Assert.Empty(unchanged.IdMap);
        Assert.Equal(source.ContentHash, _serializer.ComputeContentHash(unchanged.Definition, unchanged.Capabilities));
    }

    [Fact]
    public void Placement_removal_rejects_dependencies_unless_their_removal_is_explicit() {
        var source = Source;
        var definition = source.Definition with { Placements = source.Definition.Placements.Add(new OverlayPlacement {
            PlacementId = "dependent", InfoBarId = "camera-info",
            Reference = new FramePlacementOverlayReference { PlacementId = "bottom-placement" },
        }) };
        var policy = ScopedRules(source.Capabilities);
        var snapshot = _serializer.CreateSnapshot(definition, policy);
        Assert.Throws<InvalidOperationException>(() => Editor.RemovePlacement(definition, policy, "bottom-placement"));
        var result = Editor.RemovePlacement(definition, policy, "bottom-placement", cascadeDependents: true);
        Assert.Empty(result.Definition.Placements);
        Assert.IsType<NoFrameEdge>(result.Definition.Frame.Bottom);
        Assert.Single(result.Definition.InfoBars);
        Assert.Equal(2, result.Capabilities.Rules.Length);
        Assert.All(result.Capabilities.Rules, rule => Assert.Null(Scope(rule.Target)));
        Assert.Equal(snapshot.ContentHash, _serializer.ComputeContentHash(definition, policy));
        var removedBar = Editor.RemoveInfoBar(result.Definition, result.Capabilities, "camera-info");
        Assert.Empty(removedBar.Definition.InfoBars);
        Assert.Empty(removedBar.Capabilities.Rules);
        Assert.Null(removedBar.SelectedNodeId);
    }

    [Fact]
    public void An_InfoBar_must_be_unreferenced_before_removal_and_new_unplaced_bars_are_editable() {
        var source = Source;
        Assert.Throws<InvalidOperationException>(() => Editor.RemoveInfoBar(source.Definition, source.Capabilities, "camera-info"));
        var added = Editor.AddInfoBar(source.Definition, source.Capabilities);
        Assert.Null(added.SelectedPlacementId);
        Assert.Equal(2, added.Definition.InfoBars.Length);
        var bar = added.Definition.InfoBars[1];
        var updated = Editor.UpdateInfoBar(added.Definition, added.Capabilities, bar with {
            Background = new BlurredPhotoBackground { Blur = 25 },
        });
        Assert.Equal(25, Assert.IsType<BlurredPhotoBackground>(updated.Definition.InfoBars[1].Background).Blur);
        var removed = Editor.RemoveInfoBar(added.Definition, added.Capabilities, bar.InfoBarId);
        Assert.Equal(source.ContentHash, _serializer.ComputeContentHash(removed.Definition, removed.Capabilities));
    }

    [Fact]
    public void Copy_failures_do_not_publish_partial_structures_or_guessed_positions() {
        var source = Source;
        var before = _serializer.SerializeSnapshot(source);
        Assert.Throws<InvalidOperationException>(() => Editor.DuplicatePlacement(source.Definition, source.Capabilities, "bottom-placement"));
        Assert.Throws<InvalidOperationException>(() => Editor.DuplicatePlacement(source.Definition, source.Capabilities, "bottom-placement", FrameSide.Bottom));
        Assert.Throws<ArgumentOutOfRangeException>(() => Editor.DuplicateNode(source.Definition, source.Capabilities,
            "camera-model", "camera-root", 2, new ChildLayout()));
        Assert.Throws<JsonException>(() => Editor.DuplicateNode(source.Definition, source.Capabilities,
            "camera-model", "camera-root", 1, new ChildLayout { Row = 0, Column = 0 }));
        Assert.Equal(before, _serializer.SerializeSnapshot(source));
    }

    [Fact]
    public void Placement_property_edits_preserve_ownership_and_validate_the_whole_composition() {
        var source = Source;
        var placement = Assert.IsType<FramePlacement>(source.Definition.Placements[0]);
        var updated = Editor.UpdatePlacement(source.Definition, source.Capabilities,
            placement with { Inset = placement.Inset with { Left = 32 } });
        Assert.Equal(32, updated.Definition.Placements[0].Inset.Left);
        Assert.Throws<InvalidOperationException>(() => Editor.UpdatePlacement(source.Definition, source.Capabilities,
            placement with { InfoBarId = "another" }));
        Assert.Throws<JsonException>(() => Editor.UpdatePlacement(source.Definition, source.Capabilities,
            placement with { Thickness = new FixedAxisSize { Value = new AbsoluteLength(-1) } }));
    }

    [Fact]
    public void Composition_commands_round_trip_original_ids_and_references_through_draft_history() {
        var source = Source;
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var capture = draft.CaptureEdit("camera-root");
        var copy = Editor.DuplicatePlacement(capture.Definition, capture.Capabilities, "bottom-placement", FrameSide.Top);
        draft.CommitEdit(capture, copy.Definition, copy.Capabilities, capture.Metadata, copy.SelectedNodeId);
        var writtenHash = _serializer.ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities);
        draft.Undo();
        Assert.Equal(source.ContentHash, _serializer.ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities));
        Assert.False(draft.HasUnsavedChanges);
        draft.Redo();
        Assert.Equal(writtenHash, _serializer.ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities));
        Assert.Equal(copy.SelectedPlacementId, Assert.IsType<InfoBarFrameEdge>(draft.WorkingDefinition.Frame.Top).PlacementId);
    }

    private static TemplateCapabilities ScopedRules(TemplateCapabilities policy) => policy with { Rules = policy.Rules.AddRange(ImmutableArray.Create<CapabilityRule>(
        new CapabilityRule { Target = new NodeCapabilityTarget { NodeId = "camera-model", PlacementId = "bottom-placement" }, Property = "node.enabled", Mode = CapabilityMode.Editable },
        new CapabilityRule { Target = new InfoBarCapabilityTarget { InfoBarId = "camera-info", PlacementId = "bottom-placement" }, Property = "text.foreground", Mode = CapabilityMode.Readonly },
        new CapabilityRule { Target = new PlacementCapabilityTarget { PlacementId = "bottom-placement" }, Property = "placement.thickness", Mode = CapabilityMode.Editable }
    )) };
    private static string? Scope(CapabilityTarget target) => target switch {
        NodeCapabilityTarget node => node.PlacementId,
        InfoBarCapabilityTarget bar => bar.PlacementId,
        PlacementCapabilityTarget placement => placement.PlacementId,
        _ => null,
    };
    private static ContainerNode Root(TemplateDefinition definition) => (ContainerNode)definition.InfoBars[0].Root;
}
