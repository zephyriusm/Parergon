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
    public void Cross_InfoBar_copy_brings_the_node_rules_with_it() {
        var source = Source;
        var added = Editor.AddInfoBar(source.Definition, source.Capabilities);
        var targetRoot = added.SelectedNodeId!;
        var copied = Editor.DuplicateNode(added.Definition, added.Capabilities, "camera-model", targetRoot, 0, new ChildLayout());
        Assert.Equal(added.SelectedInfoBarId, copied.SelectedInfoBarId);
        Assert.Equal(copied.SelectedNodeId, ((ContainerNode)copied.Definition.Overlays[0].Root).Children[0].Node.NodeId);
        Assert.Equal(2, copied.Capabilities.Rules.Count(rule => rule.Target is NodeCapabilityTarget target && target.NodeId == copied.SelectedNodeId));
        Assert.Equal(2, copied.Capabilities.Rules.Count(rule => rule.Target is NodeCapabilityTarget { NodeId: "camera-model" }));
    }

    [Fact]
    public void New_infoBars_take_a_free_side_or_become_overlays_and_occupied_sides_are_protected() {
        var source = Source;
        var top = Editor.AddInfoBar(source.Definition, source.Capabilities, FrameSide.Top);
        Assert.Equal(2, top.Definition.InfoBars.Length);
        var added = Assert.IsType<InfoBarFrameEdge>(top.Definition.Frame.Top).Bar;
        Assert.Equal(top.SelectedInfoBarId, added.Id);
        Assert.Equal(top.SelectedNodeId, added.Root.NodeId);
        Assert.Equal(StackDirection.Horizontal, ((StackLayout)((ContainerNode)added.Root).Layout).Direction);
        var left = Editor.AddInfoBar(source.Definition, source.Capabilities, FrameSide.Left);
        Assert.Equal(StackDirection.Vertical,
            ((StackLayout)((ContainerNode)Assert.IsType<InfoBarFrameEdge>(left.Definition.Frame.Left).Bar.Root).Layout).Direction);
        Assert.Throws<InvalidOperationException>(() => Editor.AddInfoBar(source.Definition, source.Capabilities, FrameSide.Bottom));
        var overlay = Editor.AddInfoBar(source.Definition, source.Capabilities);
        var placed = Assert.Single(overlay.Definition.Overlays);
        Assert.Equal(overlay.SelectedInfoBarId, placed.Id);
        Assert.IsType<PhotoOverlayReference>(placed.Reference);
        Assert.Single(source.Definition.InfoBars);
    }

    [Fact]
    public void InfoBar_copy_rewrites_the_tree_the_bar_and_all_relevant_rules() {
        var source = Source;
        var policy = BarRules(source.Capabilities);
        var result = Editor.DuplicateInfoBar(source.Definition, policy, "camera-info", FrameSide.Top);
        var copy = Assert.IsType<InfoBarFrameEdge>(result.Definition.Frame.Top).Bar;
        Assert.NotEqual("camera-info", copy.Id);
        Assert.Equal(copy.Id, result.SelectedInfoBarId);
        Assert.Equal(copy.Id, result.IdMap["infoBar:camera-info"]);
        Assert.Equal(copy.Root.NodeId, result.IdMap["node:camera-root"]);
        Assert.Equal("camera-info", Assert.IsType<InfoBarFrameEdge>(result.Definition.Frame.Bottom).Bar.Id);
        Assert.Equal(10, result.Capabilities.Rules.Length);
        Assert.Equal(3, result.Capabilities.Rules.Count(rule => rule.Target is NodeCapabilityTarget node
            && node.NodeId == result.IdMap["node:camera-model"]));
        Assert.Equal(2, result.Capabilities.Rules.Count(rule => rule.Target is InfoBarCapabilityTarget target && target.InfoBarId == copy.Id));

        var overlay = Editor.AddInfoBar(source.Definition, source.Capabilities);
        var copied = Editor.DuplicateInfoBar(overlay.Definition, overlay.Capabilities, overlay.SelectedInfoBarId!);
        Assert.Equal(2, copied.Definition.Overlays.Length);
        Assert.Equal(copied.SelectedInfoBarId, copied.Definition.Overlays[1].Id);
        Assert.NotEqual(copied.Definition.Overlays[0].Root.NodeId, copied.Definition.Overlays[1].Root.NodeId);
    }

    [Fact]
    public void Removal_rejects_dependent_overlays_unless_their_removal_is_explicit() {
        var source = Source;
        var definition = source.Definition with { Overlays = [StudioTestFixtures.Overlay("dependent") with {
            Reference = new FrameSideOverlayReference { Side = FrameSide.Bottom },
        }] };
        var policy = BarRules(source.Capabilities);
        var snapshot = _serializer.CreateSnapshot(definition, policy);
        Assert.Throws<InvalidOperationException>(() => Editor.RemoveInfoBar(definition, policy, "camera-info"));
        var result = Editor.RemoveInfoBar(definition, policy, "camera-info", cascadeDependents: true);
        Assert.Empty(result.Definition.InfoBars);
        Assert.IsType<NoFrameEdge>(result.Definition.Frame.Bottom);
        Assert.Empty(result.Capabilities.Rules);
        Assert.Null(result.SelectedNodeId);
        Assert.Null(result.SelectedInfoBarId);
        Assert.Equal(snapshot.ContentHash, _serializer.ComputeContentHash(definition, policy));

        // Removing the overlay alone leaves the frame InfoBar and its rules untouched.
        var withoutOverlay = Editor.RemoveInfoBar(definition, policy, "dependent");
        Assert.Equal("camera-info", Assert.Single(withoutOverlay.Definition.InfoBars).Id);
        Assert.Equal(policy.Rules.Length, withoutOverlay.Capabilities.Rules.Length);
        Assert.Equal("camera-info", withoutOverlay.SelectedInfoBarId);
    }

    [Fact]
    public void Adding_then_removing_an_infoBar_restores_the_original_content() {
        var source = Source;
        var added = Editor.AddInfoBar(source.Definition, source.Capabilities);
        var bar = added.Definition.Overlays[0];
        var updated = Editor.UpdateInfoBar(added.Definition, added.Capabilities, bar with {
            Background = new SolidBackground { Color = "#FF202020" },
        });
        Assert.Equal("#FF202020", Assert.IsType<SolidBackground>(updated.Definition.Overlays[0].Background).Color);
        var removed = Editor.RemoveInfoBar(added.Definition, added.Capabilities, bar.Id);
        Assert.Equal(source.ContentHash, _serializer.ComputeContentHash(removed.Definition, removed.Capabilities));
    }

    [Fact]
    public void Copy_failures_do_not_publish_partial_structures_or_guessed_positions() {
        var source = Source;
        var before = _serializer.SerializeSnapshot(source);
        Assert.Throws<InvalidOperationException>(() => Editor.DuplicateInfoBar(source.Definition, source.Capabilities, "camera-info"));
        Assert.Throws<InvalidOperationException>(() => Editor.DuplicateInfoBar(source.Definition, source.Capabilities, "camera-info", FrameSide.Bottom));
        Assert.Throws<ArgumentOutOfRangeException>(() => Editor.DuplicateNode(source.Definition, source.Capabilities,
            "camera-model", "camera-root", 2, new ChildLayout()));
        Assert.Throws<JsonException>(() => Editor.DuplicateNode(source.Definition, source.Capabilities,
            "camera-model", "camera-root", 1, new ChildLayout { Row = 0, Column = 0 }));
        Assert.Equal(before, _serializer.SerializeSnapshot(source));
    }

    [Fact]
    public void InfoBar_property_edits_preserve_identity_and_validate_the_whole_composition() {
        var source = Source;
        var bar = Assert.IsType<InfoBarFrameEdge>(source.Definition.Frame.Bottom).Bar;
        var updated = Editor.UpdateInfoBar(source.Definition, source.Capabilities,
            bar with { Inset = bar.Inset with { Left = 32 } });
        Assert.Equal(32, updated.Definition.InfoBars[0].Inset.Left);
        Assert.Equal("camera-info", updated.SelectedInfoBarId);
        Assert.Throws<InvalidOperationException>(() => Editor.UpdateInfoBar(source.Definition, source.Capabilities,
            bar with { Id = "another" }));
        Assert.Throws<InvalidOperationException>(() => Editor.UpdateInfoBar(source.Definition, source.Capabilities,
            StudioTestFixtures.Overlay("camera-info") with { Root = bar.Root }));
        Assert.Throws<InvalidOperationException>(() => Editor.UpdateInfoBar(source.Definition, source.Capabilities,
            bar with { Root = bar.Root with { } }));
        Assert.Throws<JsonException>(() => Editor.UpdateInfoBar(source.Definition, source.Capabilities,
            bar with { Thickness = new FixedAxisSize { Value = new AbsoluteLength(-1) } }));
    }

    [Fact]
    public void Composition_commands_round_trip_original_ids_and_references_through_draft_history() {
        var source = Source;
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var capture = draft.CaptureEdit("camera-root");
        var copy = Editor.DuplicateInfoBar(capture.Definition, capture.Capabilities, "camera-info", FrameSide.Top);
        draft.CommitEdit(capture, copy.Definition, copy.Capabilities, capture.Metadata, copy.SelectedNodeId);
        var writtenHash = _serializer.ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities);
        draft.Undo();
        Assert.Equal(source.ContentHash, _serializer.ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities));
        Assert.False(draft.HasUnsavedChanges);
        draft.Redo();
        Assert.Equal(writtenHash, _serializer.ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities));
        Assert.Equal(copy.SelectedInfoBarId, Assert.IsType<InfoBarFrameEdge>(draft.WorkingDefinition.Frame.Top).Bar.Id);
    }

    private static TemplateCapabilities BarRules(TemplateCapabilities policy) => policy with { Rules = policy.Rules.AddRange(ImmutableArray.Create<CapabilityRule>(
        new CapabilityRule { Target = new NodeCapabilityTarget { NodeId = "camera-model" }, Property = "node.enabled", Mode = CapabilityMode.Editable },
        new CapabilityRule { Target = new InfoBarCapabilityTarget { InfoBarId = "camera-info" }, Property = "text.foreground", Mode = CapabilityMode.Readonly },
        new CapabilityRule { Target = new InfoBarCapabilityTarget { InfoBarId = "camera-info" }, Property = "placement.thickness", Mode = CapabilityMode.Editable }
    )) };
    private static ContainerNode Root(TemplateDefinition definition) => (ContainerNode)definition.InfoBars[0].Root;
}
