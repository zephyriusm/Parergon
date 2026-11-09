using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>
/// Gallery cards: a container marked "as card" shows its objects as one card in Gallery. Combining
/// wraps sibling objects in such a container (or marks a single container) and opens the shared
/// text style and arrangement to Gallery; splitting removes the mark, and can dissolve the container.
/// </summary>
public sealed partial class StudioStructureEditor {
    /// <summary>What a card opens to Gallery on its container: the shared text style and the arrangement.</summary>
    internal static readonly IReadOnlyList<string> CardProperties = [
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
        "stack.direction", "stack.crossAlign", "stack.gap",
    ];

    /// <summary>
    /// One container keeps its layout and is marked; several siblings (or one non-container) are wrapped
    /// in a new container at the first one's place, laid out like their parent so the drawing stays the same.
    /// </summary>
    public StudioStructureEditResult CombineAsCard(TemplateDefinition definition, TemplateCapabilities capabilities,
        IReadOnlyCollection<string> nodeIds) {
        ArgumentNullException.ThrowIfNull(nodeIds);
        if (nodeIds.Count == 0) throw new InvalidOperationException("Choose the objects to combine.");
        var source = Capture(definition, capabilities);
        var entries = nodeIds.Distinct(StringComparer.Ordinal).Select(id => Locate(source.Definition, id)).OrderBy(entry => entry.ChildIndex).ToArray();
        if (entries.Any(entry => entry.Parent is null)) throw new InvalidOperationException("An InfoBar root cannot become a card.");
        var parent = entries[0].Parent!;
        if (entries.Any(entry => entry.Parent!.NodeId != parent.NodeId)) {
            throw new InvalidOperationException("Only objects in the same container can be combined into a card.");
        }
        if (CardAncestor(source.Definition, parent.NodeId) is not null) throw new InvalidOperationException("These objects are already inside a card.");
        if (entries is [{ Node: ContainerNode { AsCard: true } }]) throw new InvalidOperationException("The container is already a card.");
        if (entries.SelectMany(entry => Descendants(entry.Node)).Any(node => node is ContainerNode { AsCard: true })) {
            throw new InvalidOperationException("A card cannot contain another card. Split the inner card first.");
        }

        ContainerNode card;
        TemplateDefinition candidate;
        if (entries is [{ Node: ContainerNode single }]) {
            card = Hoist(single with { AsCard = true });
            candidate = Replace(source.Definition, entries[0], card);
        } else {
            var layout = parent.Layout is StackLayout stack
                ? new StackLayout { Direction = stack.Direction, Gap = stack.Gap, CrossAlign = stack.CrossAlign }
                : new StackLayout { Direction = StackDirection.Vertical };
            card = Hoist(new ContainerNode {
                NodeId = Guid.NewGuid().ToString("N"), Layout = layout, AsCard = true,
                Children = [.. entries.Select(entry => new ChildSlot {
                    Node = entry.Node, Layout = new ChildLayout { AlignSelf = parent.Children[entry.ChildIndex].Layout.AlignSelf },
                })],
            });
            var removed = entries.Select(entry => entry.Node.NodeId).ToHashSet(StringComparer.Ordinal);
            var children = parent.Children.Where(slot => !removed.Contains(slot.Node.NodeId)).ToList();
            var at = parent.Children.Take(entries[0].ChildIndex).Count(slot => !removed.Contains(slot.Node.NodeId));
            children.Insert(at, new ChildSlot { Node = card, Layout = parent.Children[entries[0].ChildIndex].Layout });
            candidate = Replace(source.Definition, Locate(source.Definition, parent.NodeId), parent with { Children = [.. children] });
        }
        var target = new NodeCapabilityTarget { NodeId = card.NodeId };
        var existing = source.Capabilities.Rules.Where(rule => rule.Target == target).Select(rule => rule.Property).ToHashSet(StringComparer.Ordinal);
        var added = CardProperties.Where(property => !existing.Contains(property)).Select(property => new CapabilityRule {
            Target = target, Property = property, Mode = CapabilityMode.Editable,
            Range = property == "stack.gap" ? new NumericRange { Min = 0, Max = 40 } : null,
        });
        return Complete(candidate, source.Capabilities with { Rules = source.Capabilities.Rules.AddRange(added) }, card.NodeId);
    }

    /// <summary>
    /// Wraps adjacent objects of one stack in a new plain container at the first one's place. The group runs
    /// across its parent (a horizontal bar's group stacks vertically) and keeps its own spacing.
    /// </summary>
    public StudioStructureEditResult GroupNodes(TemplateDefinition definition, TemplateCapabilities capabilities,
        IReadOnlyList<string> nodeIds) {
        ArgumentNullException.ThrowIfNull(nodeIds);
        if (nodeIds.Count < 2) throw new InvalidOperationException("Choose at least two objects to group.");
        var source = Capture(definition, capabilities);
        var entries = nodeIds.Distinct(StringComparer.Ordinal).Select(id => Locate(source.Definition, id)).OrderBy(entry => entry.ChildIndex).ToArray();
        if (entries.Any(entry => entry.Parent is null)) throw new InvalidOperationException("An InfoBar root cannot be grouped.");
        var parent = entries[0].Parent!;
        if (entries.Any(entry => entry.Parent!.NodeId != parent.NodeId)) throw new InvalidOperationException("Only objects in the same container can be grouped.");
        if (parent.Layout is not StackLayout stack) throw new InvalidOperationException("Objects can be grouped only inside a stack.");
        var group = new ContainerNode {
            NodeId = Guid.NewGuid().ToString("N"),
            Layout = new StackLayout {
                Direction = stack.Direction == StackDirection.Horizontal ? StackDirection.Vertical : StackDirection.Horizontal,
                CrossAlign = CrossAlignment.Start,
            },
            Children = [.. entries.Select(entry => new ChildSlot { Node = entry.Node, Layout = new ChildLayout() })],
        };
        var removed = entries.Select(entry => entry.Node.NodeId).ToHashSet(StringComparer.Ordinal);
        var children = parent.Children.Where(slot => !removed.Contains(slot.Node.NodeId)).ToList();
        var at = parent.Children.Take(entries[0].ChildIndex).Count(slot => !removed.Contains(slot.Node.NodeId));
        children.Insert(at, new ChildSlot { Node = group, Layout = parent.Children[entries[0].ChildIndex].Layout });
        var candidate = Replace(source.Definition, Locate(source.Definition, parent.NodeId), parent with { Children = [.. children] });
        return Complete(candidate, source.Capabilities, nodeIds[0]);
    }

    /// <summary>
    /// Removes the card mark and what the card opened on its container. Dissolving also puts the
    /// container's objects back in its place, carrying down the text style they inherited from it.
    /// </summary>
    public StudioStructureEditResult SplitCard(TemplateDefinition definition, TemplateCapabilities capabilities,
        string nodeId, bool dissolve) {
        var source = Capture(definition, capabilities);
        var card = CardAncestor(source.Definition, nodeId) ?? throw new InvalidOperationException("The object is not in a card.");
        var entry = Locate(source.Definition, card.NodeId);
        var unmarked = card with { AsCard = false };
        var target = new NodeCapabilityTarget { NodeId = card.NodeId };
        var rules = source.Capabilities.Rules.Where(rule => rule.Target != target || !CardProperties.Contains(rule.Property)).ToImmutableArray();
        if (!dissolve) {
            return Complete(Replace(source.Definition, entry, unmarked), source.Capabilities with { Rules = rules }, card.NodeId);
        }
        if (entry.Parent is not { } parent) throw new InvalidOperationException("An InfoBar root cannot be dissolved.");
        var slot = parent.Children[entry.ChildIndex];
        if (parent.Layout is not StackLayout && card.Children.Length != 1) {
            throw new InvalidOperationException("A container in a Grid cell can be dissolved only when it holds one object.");
        }
        var styles = source.Definition.TextStyles.ToDictionary(style => style.StyleId, style => (TextStyle)style, StringComparer.Ordinal);
        var own = Own(card, styles);
        var moved = card.Children.Select(child => new ChildSlot {
            Node = PushDown(child.Node, own, styles),
            Layout = parent.Layout is StackLayout ? new ChildLayout { AlignSelf = child.Layout.AlignSelf } : slot.Layout,
        });
        var children = parent.Children.RemoveAt(entry.ChildIndex).InsertRange(entry.ChildIndex, moved);
        // The container is gone, so nothing may target it any more.
        rules = [.. rules.Where(rule => rule.Target != target)];
        var candidate = Replace(source.Definition, Locate(source.Definition, parent.NodeId), parent with { Children = children });
        return Complete(candidate, source.Capabilities with { Rules = rules }, card.Children.FirstOrDefault()?.Node.NodeId ?? parent.NodeId);
    }

    /// <summary>The card container holding (or being) the node.</summary>
    internal static ContainerNode? CardAncestor(TemplateDefinition definition, string nodeId) {
        foreach (var bar in definition.InfoBars) {
            if (PathTo(bar.Root, nodeId) is { } path) return path.OfType<ContainerNode>().FirstOrDefault(container => container.AsCard);
        }
        return null;
    }

    private static List<DesignNode>? PathTo(DesignNode node, string nodeId) {
        if (node.NodeId == nodeId) return [node];
        if (node is not ContainerNode container) return null;
        foreach (var child in container.Children) {
            if (PathTo(child.Node, nodeId) is { } path) { path.Insert(0, node); return path; }
        }
        return null;
    }

    /// <summary>
    /// A value every object sets the same way on itself moves up to the card, so the card's shared
    /// style reaches them all. Values that differ, or that some object inherits, stay where they are.
    /// </summary>
    private static ContainerNode Hoist(ContainerNode card) {
        var children = card.Children.Select(slot => slot.Node).ToArray();
        // A separator is drawn in the container's own style; moving a value up would restyle it.
        if (children.Length == 0 || card.Layout is StackLayout { Separator: not null }) return card;
        var font = card.TextStyle?.Font ?? new FontRequest();
        var style = card.TextStyle ?? new TextStyle();
        bool Same<T>(Func<DesignNode, StyleValue<T>?> read, out StyleValue<T>? value) {
            value = read(children[0]);
            if (value is null or { Inherit: true }) return false;
            var first = value;
            return children.All(child => read(child) is { Inherit: false } other && EqualityComparer<T>.Default.Equals(other.Value, first.Value));
        }
        var hoisted = new HashSet<string>(StringComparer.Ordinal);
        if (Same(node => node.TextStyle?.Font?.FamilyId, out var family)) { font = font with { FamilyId = family }; hoisted.Add("family"); }
        if (Same(node => node.TextStyle?.Font?.Weight, out var weight)) { font = font with { Weight = weight }; hoisted.Add("weight"); }
        if (Same(node => node.TextStyle?.Font?.Slant, out var slant)) { font = font with { Slant = slant }; hoisted.Add("slant"); }
        if (Same(node => node.TextStyle?.Foreground, out var foreground)) { style = style with { Foreground = foreground }; hoisted.Add("foreground"); }
        if (hoisted.Count == 0) return card;
        DesignNode Clear(DesignNode node) {
            var text = node.TextStyle!;
            var childFont = text.Font;
            if (childFont is not null) {
                childFont = childFont with {
                    FamilyId = hoisted.Contains("family") ? null : childFont.FamilyId,
                    Weight = hoisted.Contains("weight") ? null : childFont.Weight,
                    Slant = hoisted.Contains("slant") ? null : childFont.Slant,
                };
                if (childFont == new FontRequest()) childFont = null;
            }
            var next = text with { Font = childFont, Foreground = hoisted.Contains("foreground") ? null : text.Foreground };
            return node with { TextStyle = next == new TextStyle() ? null : next };
        }
        return card with {
            TextStyle = style with { Font = font },
            Children = [.. card.Children.Select(slot => slot with { Node = Clear(slot.Node) })],
        };
    }

    /// <summary>The container's own text style: inline values over its shared style's.</summary>
    private static TextStyle Own(DesignNode node, IReadOnlyDictionary<string, TextStyle> styles) {
        var inline = node.TextStyle;
        var shared = node.StyleId is { } id && styles.TryGetValue(id, out var found) ? found : null;
        return new TextStyle {
            Font = new FontRequest {
                FamilyId = inline?.Font?.FamilyId ?? shared?.Font?.FamilyId,
                Weight = inline?.Font?.Weight ?? shared?.Font?.Weight,
                Slant = inline?.Font?.Slant ?? shared?.Font?.Slant,
                FallbackFamilyIds = inline?.Font?.FallbackFamilyIds ?? shared?.Font?.FallbackFamilyIds,
            },
            FontSize = inline?.FontSize ?? shared?.FontSize,
            LineHeight = inline?.LineHeight ?? shared?.LineHeight,
            Foreground = inline?.Foreground ?? shared?.Foreground,
            Alignment = inline?.Alignment ?? shared?.Alignment,
        };
    }

    /// <summary>A value the object took from the dissolved container is written on the object itself.</summary>
    private static DesignNode PushDown(DesignNode node, TextStyle parent, IReadOnlyDictionary<string, TextStyle> styles) {
        var mine = node.TextStyle;
        var shared = node.StyleId is { } id && styles.TryGetValue(id, out var found) ? found : null;
        StyleValue<T>? Pick<T>(StyleValue<T>? own, StyleValue<T>? fromShared, StyleValue<T>? inherited) =>
            own ?? (fromShared is not null ? null : inherited);
        var font = new FontRequest {
            FamilyId = Pick(mine?.Font?.FamilyId, shared?.Font?.FamilyId, parent.Font?.FamilyId),
            Weight = Pick(mine?.Font?.Weight, shared?.Font?.Weight, parent.Font?.Weight),
            Slant = Pick(mine?.Font?.Slant, shared?.Font?.Slant, parent.Font?.Slant),
            FallbackFamilyIds = Pick(mine?.Font?.FallbackFamilyIds, shared?.Font?.FallbackFamilyIds, parent.Font?.FallbackFamilyIds),
        };
        var style = new TextStyle {
            Font = font == new FontRequest() ? null : font,
            FontSize = Pick(mine?.FontSize, shared?.FontSize, parent.FontSize),
            LineHeight = Pick(mine?.LineHeight, shared?.LineHeight, parent.LineHeight),
            Foreground = Pick(mine?.Foreground, shared?.Foreground, parent.Foreground),
            Alignment = Pick(mine?.Alignment, shared?.Alignment, parent.Alignment),
        };
        return node with { TextStyle = style == new TextStyle() ? null : style };
    }
}
