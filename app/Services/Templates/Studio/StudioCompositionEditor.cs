using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>Maps use node: and infoBar: prefixes because identity domains may share a spelling.</summary>
public sealed record StudioCompositionEditResult(TemplateDefinition Definition, TemplateCapabilities Capabilities,
    string? SelectedNodeId, string? SelectedInfoBarId, ImmutableDictionary<string, string> IdMap);

/// <summary>
/// Builds complete composition candidates without publishing them or touching library files.
/// Every InfoBar is owned by one frame side or by the overlay list, so adding, copying and removing
/// an InfoBar always states where it lives.
/// </summary>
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
            .Select(rule => rule with { Target = new NodeCapabilityTarget { NodeId = map[((NodeCapabilityTarget)rule.Target).NodeId] } })
            .ToImmutableArray();
        var clone = CloneNode(original.Node, map);
        var candidate = ReplaceNode(source.Definition, parentId, parent with {
            Children = parent.Children.Insert(index, new ChildSlot { Node = clone, Layout = layout }),
        });
        return Complete(candidate, source.Capabilities with { Rules = source.Capabilities.Rules.AddRange(copiedRules) },
            clone.NodeId, destination.Bar.Id, ToMap(map));
    }

    /// <summary>Adds a new InfoBar on a frame side, or as an overlay on the photo when no side is given.</summary>
    public StudioCompositionEditResult AddInfoBar(TemplateDefinition definition, TemplateCapabilities capabilities,
        FrameSide? side = null) {
        var source = Capture(definition, capabilities);
        var id = NewId();
        // A new bar runs along its edge: vertically on the left and right, horizontally elsewhere.
        var root = NewRoot(side is FrameSide.Left or FrameSide.Right ? StackDirection.Vertical : StackDirection.Horizontal);
        var background = new SolidBackground { Color = "#FFFFFFFF" };
        TemplateDefinition candidate;
        if (side is { } target) {
            candidate = source.Definition with {
                Frame = PlaceOnSide(source.Definition.Frame, target, new FrameInfoBar {
                    Id = id, Background = background, Root = root,
                    Thickness = new ContentAxisSize { Min = new AbsoluteLength(64), Max = new AbsoluteLength(160) },
                    Inset = new Insets { Top = 12, Right = 20, Bottom = 12, Left = 20 },
                }),
            };
        } else {
            candidate = source.Definition with {
                Overlays = source.Definition.Overlays.Add(new OverlayInfoBar {
                    Id = id, Background = background, Root = root, Reference = new PhotoOverlayReference(),
                }),
            };
        }
        return Complete(candidate, source.Capabilities, root.NodeId, id);
    }

    /// <summary>Copies an InfoBar with fresh identities: a frame bar to a free side, an overlay to a new overlay.</summary>
    public StudioCompositionEditResult DuplicateInfoBar(TemplateDefinition definition, TemplateCapabilities capabilities,
        string sourceId, FrameSide? targetSide = null) {
        var source = Capture(definition, capabilities);
        var bar = FindBar(source.Definition, sourceId);
        if ((bar is FrameInfoBar) != targetSide.HasValue) {
            throw new InvalidOperationException("A frame copy requires an explicit target side; an overlay copy does not take a frame side.");
        }
        var nodes = NodeMap(bar.Root);
        var cloneId = NewId();
        var root = CloneNode(bar.Root, nodes);
        var candidate = bar switch {
            FrameInfoBar frame => source.Definition with {
                Frame = PlaceOnSide(source.Definition.Frame, targetSide!.Value, frame with { Id = cloneId, Root = root }),
            },
            OverlayInfoBar overlay => source.Definition with {
                Overlays = source.Definition.Overlays.Add(overlay with { Id = cloneId, Root = root }),
            },
            _ => throw new InvalidOperationException("The InfoBar kind is unsupported."),
        };
        var rules = source.Capabilities.Rules.ToBuilder();
        foreach (var rule in source.Capabilities.Rules) {
            switch (rule.Target) {
                case InfoBarCapabilityTarget target when target.InfoBarId == sourceId:
                    rules.Add(rule with { Target = new InfoBarCapabilityTarget { InfoBarId = cloneId } });
                    break;
                case NodeCapabilityTarget target when nodes.TryGetValue(target.NodeId, out var mapped):
                    rules.Add(rule with { Target = new NodeCapabilityTarget { NodeId = mapped } });
                    break;
            }
        }
        var ids = ToMap(nodes).Add("infoBar:" + sourceId, cloneId);
        return Complete(candidate, source.Capabilities with { Rules = rules.ToImmutable() }, root.NodeId, cloneId, ids);
    }

    /// <summary>Removes an InfoBar with its content. Overlays positioned against it block the removal unless included.</summary>
    public StudioCompositionEditResult RemoveInfoBar(TemplateDefinition definition, TemplateCapabilities capabilities,
        string infoBarId, bool cascadeDependents = false) {
        var source = Capture(definition, capabilities);
        var bar = FindBar(source.Definition, infoBarId);
        var removed = new List<InfoBar> { bar };
        var frame = source.Definition.Frame;
        var overlays = source.Definition.Overlays;
        if (source.Definition.SideOf(infoBarId) is { } side) {
            var dependents = overlays.Where(overlay => overlay.Reference is FrameSideOverlayReference reference && reference.Side == side).ToArray();
            if (dependents.Length != 0 && !cascadeDependents) {
                throw new InvalidOperationException("This InfoBar is referenced by an overlay. Remove or redirect that overlay first, or explicitly include its removal.");
            }
            removed.AddRange(dependents);
            overlays = overlays.RemoveRange(dependents);
            frame = frame.WithEdge(side, new NoFrameEdge());
        } else {
            overlays = overlays.Remove((OverlayInfoBar)bar);
        }
        var candidate = source.Definition with { Frame = frame, Overlays = overlays };
        var barIds = removed.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var nodeIds = removed.SelectMany(item => Flatten(item.Root)).Select(node => node.NodeId).ToHashSet(StringComparer.Ordinal);
        var rules = source.Capabilities.Rules.Where(rule => rule.Target switch {
            InfoBarCapabilityTarget target => !barIds.Contains(target.InfoBarId),
            NodeCapabilityTarget target => !nodeIds.Contains(target.NodeId),
            _ => true,
        }).ToImmutableArray();
        var next = candidate.InfoBars.FirstOrDefault();
        return Complete(candidate, source.Capabilities with { Rules = rules }, next?.Root.NodeId, next?.Id);
    }

    /// <summary>Replaces an InfoBar's own properties; its identity, kind and content tree stay unchanged.</summary>
    public StudioCompositionEditResult UpdateInfoBar(TemplateDefinition definition, TemplateCapabilities capabilities,
        InfoBar replacement) {
        ArgumentNullException.ThrowIfNull(replacement);
        var source = Capture(definition, capabilities);
        var original = FindBar(definition, replacement.Id);
        if (original.GetType() != replacement.GetType()) {
            throw new InvalidOperationException("An InfoBar property edit cannot change whether it is a frame bar or an overlay.");
        }
        if (!ReferenceEquals(original.Root, replacement.Root)) {
            throw new InvalidOperationException("Use a structure command to change the InfoBar content tree.");
        }
        var candidate = definition.ReplaceBar(original.Id, _ => replacement);
        return Complete(candidate, source.Capabilities, replacement.Root.NodeId, replacement.Id);
    }

    private TemplateSnapshot Capture(TemplateDefinition definition, TemplateCapabilities capabilities) =>
        _serializer.CreateSnapshot(definition, capabilities);

    private StudioCompositionEditResult Complete(TemplateDefinition definition, TemplateCapabilities capabilities,
        string? selectedNodeId, string? infoBarId, ImmutableDictionary<string, string>? ids = null) {
        var snapshot = Capture(definition, capabilities);
        return new(snapshot.Definition, snapshot.Capabilities, selectedNodeId, infoBarId,
            ids ?? ImmutableDictionary<string, string>.Empty);
    }

    private static ContainerNode NewRoot(StackDirection direction) => new() {
        NodeId = NewId(), Layout = new StackLayout { Direction = direction, MainAlign = MainAlignment.Center },
        Children = [new ChildSlot { Node = new TextNode {
            NodeId = NewId(), Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Text" }] },
        } }],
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
    private static (InfoBar Bar, DesignNode Node) FindNode(TemplateDefinition definition, string id) {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        foreach (var bar in definition.InfoBars) {
            var node = Flatten(bar.Root).FirstOrDefault(node => node.NodeId == id);
            if (node is not null) return (bar, node);
        }
        throw new InvalidOperationException("The node is no longer in the design.");
    }
    private static InfoBar FindBar(TemplateDefinition definition, string id) =>
        definition.FindBar(id) ?? throw new InvalidOperationException("The InfoBar is no longer in the design.");
    private static TemplateDefinition ReplaceNode(TemplateDefinition definition, string id, DesignNode replacement) {
        DesignNode Rewrite(DesignNode node) {
            if (node.NodeId == id) return replacement;
            return node is ContainerNode container ? container with {
                Children = container.Children.Select(slot => slot with { Node = Rewrite(slot.Node) }).ToImmutableArray(),
            } : node;
        }
        return definition.MapBars(bar => bar with { Root = Rewrite(bar.Root) });
    }
    private static DesignFrame PlaceOnSide(DesignFrame frame, FrameSide side, FrameInfoBar bar) {
        if (frame.Edge(side) is InfoBarFrameEdge) throw new InvalidOperationException("The target side already has an InfoBar. Choose another side or remove it explicitly.");
        return frame.WithEdge(side, new InfoBarFrameEdge { Bar = bar });
    }
}
