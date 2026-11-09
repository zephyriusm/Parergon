using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>Maps use node:, infoBar: and placement: prefixes because identity domains may share a spelling.</summary>
public sealed record StudioCompositionEditResult(TemplateDefinition Definition, TemplateCapabilities Capabilities,
    string? SelectedNodeId, string? SelectedPlacementId, ImmutableDictionary<string, string> IdMap);

/// <summary>Builds complete composition candidates without publishing them or touching library files.</summary>
public sealed class StudioCompositionEditor(TemplateDocumentSerializer serializer) {
    private readonly TemplateDocumentSerializer _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));

    public StudioCompositionEditResult DuplicateNode(TemplateDefinition definition, TemplateCapabilities capabilities,
        string nodeId, string parentId, int index, ChildLayout layout) {
        ArgumentNullException.ThrowIfNull(layout);
        var source = Capture(definition, capabilities);
        var original = FindNode(source.Definition, nodeId);
        var destination = FindNode(source.Definition, parentId);
        if (destination.Node is not ContainerNode parent) throw new InvalidOperationException("Choose a container as the copy destination.");
        if (index < 0 || index > parent.Children.Length) throw new ArgumentOutOfRangeException(nameof(index));
        var map = NodeMap(original.Node);
        var copiedRules = source.Capabilities.Rules.Where(rule => rule.Target is NodeCapabilityTarget target && map.ContainsKey(target.NodeId))
            .Select(rule => {
                var target = (NodeCapabilityTarget)rule.Target;
                if (original.Bar.InfoBarId != destination.Bar.InfoBarId && target.PlacementId is not null) {
                    throw new InvalidOperationException("Copying a placement-specific node rule to another InfoBar requires an explicit scope mapping.");
                }
                return rule with { Target = target with { NodeId = map[target.NodeId] } };
            }).ToImmutableArray();
        var clone = CloneNode(original.Node, map);
        var candidate = ReplaceNode(source.Definition, parentId, parent with {
            Children = parent.Children.Insert(index, new ChildSlot { Node = clone, Layout = layout }),
        });
        return Complete(candidate, source.Capabilities with { Rules = source.Capabilities.Rules.AddRange(copiedRules) },
            clone.NodeId, FirstPlacement(candidate, destination.Bar.InfoBarId), ToMap(map));
    }

    public StudioCompositionEditResult AddInfoBar(TemplateDefinition definition, TemplateCapabilities capabilities) {
        var source = Capture(definition, capabilities);
        var bar = NewInfoBar();
        return Complete(source.Definition with { InfoBars = source.Definition.InfoBars.Add(bar) },
            source.Capabilities, bar.Root.NodeId, null);
    }

    public StudioCompositionEditResult AddPlacement(TemplateDefinition definition, TemplateCapabilities capabilities,
        FrameSide? side = null, string? infoBarId = null) {
        var source = Capture(definition, capabilities);
        // A new bar runs along its edge: vertically on the left and right, horizontally elsewhere.
        var bar = infoBarId is null
            ? NewInfoBar(side is FrameSide.Left or FrameSide.Right ? StackDirection.Vertical : StackDirection.Horizontal)
            : FindBar(source.Definition, infoBarId);
        var id = NewId();
        InfoBarPlacement placement = side is null
            ? new OverlayPlacement { PlacementId = id, InfoBarId = bar.InfoBarId, Reference = new PhotoOverlayReference() }
            : new FramePlacement {
                PlacementId = id, InfoBarId = bar.InfoBarId,
                Thickness = new ContentAxisSize { Min = new AbsoluteLength(64), Max = new AbsoluteLength(160) },
                Inset = new Insets { Top = 12, Right = 20, Bottom = 12, Left = 20 },
            };
        var candidate = source.Definition with {
            InfoBars = infoBarId is null ? source.Definition.InfoBars.Add(bar) : source.Definition.InfoBars,
            Placements = source.Definition.Placements.Add(placement),
            Frame = side is { } target ? PlaceOnSide(source.Definition.Frame, target, id) : source.Definition.Frame,
        };
        return Complete(candidate, source.Capabilities, bar.Root.NodeId, id);
    }

    public StudioCompositionEditResult DuplicatePlacement(TemplateDefinition definition, TemplateCapabilities capabilities,
        string sourceId, FrameSide? targetSide = null, bool linked = false) {
        var source = Capture(definition, capabilities);
        var placement = FindPlacement(source.Definition, sourceId);
        if ((placement is FramePlacement) != targetSide.HasValue) {
            throw new InvalidOperationException("A frame copy requires an explicit target side; an overlay copy does not take a frame side.");
        }
        var bar = FindBar(source.Definition, placement.InfoBarId);
        var placementId = NewId();
        var nodes = linked ? new Dictionary<string, string>(StringComparer.Ordinal) : NodeMap(bar.Root);
        var clone = linked ? bar : bar with { InfoBarId = NewId(), Root = CloneNode(bar.Root, nodes) };
        var copiedPlacement = placement with { PlacementId = placementId, InfoBarId = clone.InfoBarId };
        var rules = source.Capabilities.Rules.ToBuilder();
        foreach (var rule in source.Capabilities.Rules) {
            var mapped = CopyRule(rule, bar.InfoBarId, sourceId, clone.InfoBarId, placementId, nodes, linked);
            if (mapped is not null) rules.Add(mapped);
        }
        var candidate = source.Definition with {
            InfoBars = linked ? source.Definition.InfoBars : source.Definition.InfoBars.Add(clone),
            Placements = source.Definition.Placements.Add(copiedPlacement),
            Frame = targetSide is { } side ? PlaceOnSide(source.Definition.Frame, side, placementId) : source.Definition.Frame,
        };
        var ids = ToMap(nodes).Add("placement:" + sourceId, placementId);
        if (!linked) ids = ids.Add("infoBar:" + bar.InfoBarId, clone.InfoBarId);
        return Complete(candidate, source.Capabilities with { Rules = rules.ToImmutable() }, clone.Root.NodeId, placementId, ids);
    }

    public StudioCompositionEditResult DetachPlacement(TemplateDefinition definition, TemplateCapabilities capabilities,
        string placementId) {
        var source = Capture(definition, capabilities);
        var placement = FindPlacement(source.Definition, placementId);
        var bar = FindBar(source.Definition, placement.InfoBarId);
        if (source.Definition.Placements.Count(item => item.InfoBarId == bar.InfoBarId) < 2) {
            return Complete(source.Definition, source.Capabilities, bar.Root.NodeId, placementId);
        }
        var nodes = NodeMap(bar.Root);
        var clone = bar with { InfoBarId = NewId(), Root = CloneNode(bar.Root, nodes) };
        var rules = ImmutableArray.CreateBuilder<CapabilityRule>();
        foreach (var rule in source.Capabilities.Rules) {
            // Unscoped rules remain on the shared tree and are copied to the detached tree.
            // Scoped rules for this occurrence move with it; they must not remain dangling on the old tree.
            if (!HasOccurrenceScope(rule.Target, placementId)) rules.Add(rule);
            var mapped = CopyRule(rule, bar.InfoBarId, placementId, clone.InfoBarId, placementId, nodes, linked: false);
            if (mapped is not null && rule.Target is not PlacementCapabilityTarget) rules.Add(mapped);
        }
        var candidate = source.Definition with {
            InfoBars = source.Definition.InfoBars.Add(clone),
            Placements = source.Definition.Placements.Select(item => item.PlacementId == placementId
                ? item with { InfoBarId = clone.InfoBarId } : item).ToImmutableArray(),
        };
        var ids = ToMap(nodes).Add("infoBar:" + bar.InfoBarId, clone.InfoBarId);
        return Complete(candidate, source.Capabilities with { Rules = rules.ToImmutable() }, clone.Root.NodeId, placementId, ids);
    }

    public StudioCompositionEditResult RemovePlacement(TemplateDefinition definition, TemplateCapabilities capabilities,
        string placementId, bool cascadeDependents = false) {
        var source = Capture(definition, capabilities);
        _ = FindPlacement(source.Definition, placementId);
        var removed = new HashSet<string>(StringComparer.Ordinal) { placementId };
        foreach (var overlay in source.Definition.Placements.OfType<OverlayPlacement>()) {
            if (overlay.Reference is FramePlacementOverlayReference reference && removed.Contains(reference.PlacementId)) {
                if (!cascadeDependents) throw new InvalidOperationException("This placement is referenced by an overlay. Remove or redirect that overlay first, or explicitly include its removal.");
                removed.Add(overlay.PlacementId);
            }
        }
        var candidate = source.Definition with {
            Placements = source.Definition.Placements.Where(item => !removed.Contains(item.PlacementId)).ToImmutableArray(),
            Frame = ClearSides(source.Definition.Frame, removed),
        };
        var rules = source.Capabilities.Rules.Where(rule => rule.Target switch {
            PlacementCapabilityTarget target => !removed.Contains(target.PlacementId),
            NodeCapabilityTarget { PlacementId: { } id } => !removed.Contains(id),
            InfoBarCapabilityTarget { PlacementId: { } id } => !removed.Contains(id),
            _ => true,
        }).ToImmutableArray();
        return Complete(candidate, source.Capabilities with { Rules = rules }, DefaultNode(candidate), candidate.Placements.FirstOrDefault()?.PlacementId);
    }

    public StudioCompositionEditResult RemoveInfoBar(TemplateDefinition definition, TemplateCapabilities capabilities,
        string infoBarId) {
        var source = Capture(definition, capabilities);
        var bar = FindBar(source.Definition, infoBarId);
        if (source.Definition.Placements.Any(item => item.InfoBarId == infoBarId)) {
            throw new InvalidOperationException("An InfoBar still used by a placement cannot be removed.");
        }
        var nodes = Flatten(bar.Root).Select(node => node.NodeId).ToHashSet(StringComparer.Ordinal);
        var candidate = source.Definition with { InfoBars = source.Definition.InfoBars.Remove(bar) };
        var rules = source.Capabilities.Rules.Where(rule => rule.Target switch {
            InfoBarCapabilityTarget target => target.InfoBarId != infoBarId,
            NodeCapabilityTarget target => !nodes.Contains(target.NodeId),
            _ => true,
        }).ToImmutableArray();
        return Complete(candidate, source.Capabilities with { Rules = rules }, DefaultNode(candidate), candidate.Placements.FirstOrDefault()?.PlacementId);
    }

    public StudioCompositionEditResult UpdatePlacement(TemplateDefinition definition, TemplateCapabilities capabilities,
        InfoBarPlacement replacement) {
        ArgumentNullException.ThrowIfNull(replacement);
        var source = Capture(definition, capabilities);
        var original = FindPlacement(source.Definition, replacement.PlacementId);
        if (original.GetType() != replacement.GetType() || original.InfoBarId != replacement.InfoBarId) {
            throw new InvalidOperationException("A placement property edit cannot change its kind or content ownership.");
        }
        var candidate = source.Definition with { Placements = source.Definition.Placements.Select(item =>
            item.PlacementId == original.PlacementId ? replacement : item).ToImmutableArray() };
        return Complete(candidate, source.Capabilities, FindBar(candidate, original.InfoBarId).Root.NodeId, original.PlacementId);
    }

    public StudioCompositionEditResult UpdateInfoBar(TemplateDefinition definition, TemplateCapabilities capabilities,
        InfoBarDefinition replacement) {
        ArgumentNullException.ThrowIfNull(replacement);
        _ = Capture(definition, capabilities);
        var original = FindBar(definition, replacement.InfoBarId);
        if (!ReferenceEquals(original.Root, replacement.Root)) {
            throw new InvalidOperationException("Use a structure command to change the InfoBar content tree.");
        }
        var candidate = definition with { InfoBars = definition.InfoBars.Select(item =>
            item.InfoBarId == original.InfoBarId ? replacement : item).ToImmutableArray() };
        return Complete(candidate, capabilities, replacement.Root.NodeId, FirstPlacement(candidate, replacement.InfoBarId));
    }

    private TemplateSnapshot Capture(TemplateDefinition definition, TemplateCapabilities capabilities) =>
        _serializer.CreateSnapshot(definition, capabilities);

    private StudioCompositionEditResult Complete(TemplateDefinition definition, TemplateCapabilities capabilities,
        string? selectedNodeId, string? placementId, ImmutableDictionary<string, string>? ids = null) {
        var snapshot = Capture(definition, capabilities);
        return new(snapshot.Definition, snapshot.Capabilities, selectedNodeId, placementId,
            ids ?? ImmutableDictionary<string, string>.Empty);
    }

    private static CapabilityRule? CopyRule(CapabilityRule rule, string oldBar, string oldPlacement,
        string newBar, string newPlacement, IReadOnlyDictionary<string, string> nodes, bool linked) => rule.Target switch {
        PlacementCapabilityTarget target when target.PlacementId == oldPlacement =>
            rule with { Target = target with { PlacementId = newPlacement } },
        InfoBarCapabilityTarget target when target.InfoBarId == oldBar
            && (target.PlacementId == oldPlacement || target.PlacementId is null && !linked) =>
            rule with { Target = target with { InfoBarId = newBar, PlacementId = target.PlacementId is null ? null : newPlacement } },
        NodeCapabilityTarget target when target.PlacementId == oldPlacement || target.PlacementId is null && !linked =>
            linked ? rule with { Target = target with { PlacementId = newPlacement } }
                : nodes.TryGetValue(target.NodeId, out var id) ? rule with {
                    Target = target with { NodeId = id, PlacementId = target.PlacementId is null ? null : newPlacement },
                } : null,
        _ => null,
    };

    private static bool HasOccurrenceScope(CapabilityTarget target, string placementId) => target switch {
        NodeCapabilityTarget node => node.PlacementId == placementId,
        InfoBarCapabilityTarget bar => bar.PlacementId == placementId,
        _ => false,
    };

    private static InfoBarDefinition NewInfoBar(StackDirection direction = StackDirection.Horizontal) => new() {
        InfoBarId = NewId(), Background = new SolidBackground { Color = "#FFFFFFFF" },
        Root = new ContainerNode {
            NodeId = NewId(), Layout = new StackLayout { Direction = direction, MainAlign = MainAlignment.Center },
            Children = [new ChildSlot { Node = new TextNode {
                NodeId = NewId(), Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Text" }] },
            } }],
        },
    };

    private static string NewId() => Guid.NewGuid().ToString("N");
    private static Dictionary<string, string> NodeMap(DesignNode node) => Flatten(node).ToDictionary(item => item.NodeId, _ => NewId(), StringComparer.Ordinal);
    private static ImmutableDictionary<string, string> ToMap(IReadOnlyDictionary<string, string> nodes) =>
        nodes.ToImmutableDictionary(pair => "node:" + pair.Key, pair => pair.Value, StringComparer.Ordinal);
    private static DesignNode CloneNode(DesignNode node, IReadOnlyDictionary<string, string> nodes) {
        var clone = node with { NodeId = nodes[node.NodeId] };
        return clone is ContainerNode container ? container with {
            Children = container.Children.Select(slot => slot with { Node = CloneNode(slot.Node, nodes) }).ToImmutableArray(),
        } : clone;
    }
    private static IEnumerable<DesignNode> Flatten(DesignNode node) {
        yield return node;
        if (node is ContainerNode container) foreach (var slot in container.Children) foreach (var child in Flatten(slot.Node)) yield return child;
    }
    private static (InfoBarDefinition Bar, DesignNode Node) FindNode(TemplateDefinition definition, string id) {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        foreach (var bar in definition.InfoBars) {
            var node = Flatten(bar.Root).FirstOrDefault(node => node.NodeId == id);
            if (node is not null) return (bar, node);
        }
        throw new InvalidOperationException("The node is no longer in the design.");
    }
    private static InfoBarDefinition FindBar(TemplateDefinition definition, string id) =>
        definition.InfoBars.FirstOrDefault(item => item.InfoBarId == id) ?? throw new InvalidOperationException("The InfoBar is no longer in the design.");
    private static InfoBarPlacement FindPlacement(TemplateDefinition definition, string id) =>
        definition.Placements.FirstOrDefault(item => item.PlacementId == id) ?? throw new InvalidOperationException("The placement is no longer in the design.");
    private static string? FirstPlacement(TemplateDefinition definition, string barId) => definition.Placements.FirstOrDefault(item => item.InfoBarId == barId)?.PlacementId;
    private static string? DefaultNode(TemplateDefinition definition) {
        var barId = definition.Placements.FirstOrDefault()?.InfoBarId;
        return (definition.InfoBars.FirstOrDefault(bar => bar.InfoBarId == barId) ?? definition.InfoBars.FirstOrDefault())?.Root.NodeId;
    }
    private static TemplateDefinition ReplaceNode(TemplateDefinition definition, string id, DesignNode replacement) {
        DesignNode Rewrite(DesignNode node) {
            if (node.NodeId == id) return replacement;
            return node is ContainerNode container ? container with {
                Children = container.Children.Select(slot => slot with { Node = Rewrite(slot.Node) }).ToImmutableArray(),
            } : node;
        }
        return definition with { InfoBars = definition.InfoBars.Select(bar => bar with { Root = Rewrite(bar.Root) }).ToImmutableArray() };
    }
    private static DesignFrame PlaceOnSide(DesignFrame frame, FrameSide side, string id) {
        var current = side switch { FrameSide.Top => frame.Top, FrameSide.Right => frame.Right, FrameSide.Bottom => frame.Bottom,
            FrameSide.Left => frame.Left, _ => throw new ArgumentOutOfRangeException(nameof(side)) };
        if (current is InfoBarFrameEdge) throw new InvalidOperationException("The target side already has a placement. Choose another side or remove it explicitly.");
        return side switch {
            FrameSide.Top => frame with { Top = new InfoBarFrameEdge { PlacementId = id } },
            FrameSide.Right => frame with { Right = new InfoBarFrameEdge { PlacementId = id } },
            FrameSide.Bottom => frame with { Bottom = new InfoBarFrameEdge { PlacementId = id } },
            _ => frame with { Left = new InfoBarFrameEdge { PlacementId = id } },
        };
    }
    private static DesignFrame ClearSides(DesignFrame frame, HashSet<string> removed) {
        FrameEdge Clear(FrameEdge edge) => edge is InfoBarFrameEdge bar && removed.Contains(bar.PlacementId) ? new NoFrameEdge() : edge;
        return frame with { Top = Clear(frame.Top), Right = Clear(frame.Right), Bottom = Clear(frame.Bottom), Left = Clear(frame.Left) };
    }
}
