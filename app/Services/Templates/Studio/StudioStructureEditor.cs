using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

public enum StudioNewNodeKind
{
    Text,
    Container,
    Spacer,
    Rule,
    Logo
}

public sealed record StudioStructureEditResult(TemplateDefinition Definition, string? SelectedNodeId);

/// <summary>Applies one structure transaction to an isolated, validated candidate.</summary>
public sealed partial class StudioStructureEditor
{
    private readonly TemplateDocumentSerializer _serializer;

    public StudioStructureEditor(TemplateDocumentSerializer serializer)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
    }

    public StudioStructureEditResult AddNode(TemplateDefinition definition,
        string parentNodeId, StudioNewNodeKind kind)
    {
        var source = Capture(definition);
        var parent = Locate(source.Definition, parentNodeId);
        if (parent.Node is not ContainerNode container)
        {
            throw new InvalidOperationException("Choose a container before adding a node.");
        }

        var node   = CreateNode(kind);
        var layout = NewChildLayout(container);
        var candidate = Replace(source.Definition, parent,
            container with { Children = container.Children.Add(new ChildSlot { Node = node, Layout = layout }), });
        return Complete(candidate, node.NodeId);
    }

    public StudioStructureEditResult RemoveNode(TemplateDefinition definition,
        string nodeId)
    {
        var source = Capture(definition);
        var entry  = Locate(source.Definition, nodeId);
        if (entry.Parent is null)
        {
            throw new InvalidOperationException("An InfoBar root cannot be deleted.");
        }

        var nextParent = entry.Parent with { Children = entry.Parent.Children.RemoveAt(entry.ChildIndex) };
        var candidate  = Replace(source.Definition, Locate(source.Definition, entry.Parent.NodeId), nextParent);
        return Complete(candidate, entry.Parent.NodeId);
    }

    public StudioStructureEditResult MoveNode(TemplateDefinition definition,
        string nodeId, int offset)
    {
        if (offset is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Move one sibling at a time.");
        }

        var source = Capture(definition);
        var entry  = Locate(source.Definition, nodeId);
        if (entry.Parent is null)
        {
            throw new InvalidOperationException("An InfoBar root cannot be moved.");
        }

        if (entry.Parent.Layout is not StackLayout)
        {
            throw new InvalidOperationException(
                "Grid positions are explicit cells; sibling reordering does not move a Grid item.");
        }

        var destination = entry.ChildIndex + offset;
        if (destination < 0 || destination >= entry.Parent.Children.Length)
        {
            return Complete(source.Definition, nodeId);
        }

        var children = entry.Parent.Children.RemoveAt(entry.ChildIndex)
            .Insert(destination, entry.Parent.Children[entry.ChildIndex]);
        var candidate = Replace(source.Definition, Locate(source.Definition, entry.Parent.NodeId),
            entry.Parent with { Children = children });
        return Complete(candidate, nodeId);
    }

    public StudioStructureEditResult UpdateChildLayout(TemplateDefinition definition,
        string parentNodeId, string nodeId, ChildLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var source = Capture(definition);
        var parent = Locate(source.Definition, parentNodeId);
        var child  = Locate(source.Definition, nodeId);
        if (parent.Node is not ContainerNode container || child.Parent?.NodeId != parentNodeId)
        {
            throw new InvalidOperationException("The node must belong directly to the selected container.");
        }

        var candidate = Replace(source.Definition, parent, container with
        {
            Children = container.Children.SetItem(child.ChildIndex,
                container.Children[child.ChildIndex] with { Layout = layout }),
        });
        return Complete(candidate, nodeId);
    }

    /// <summary>Converts a layout only with an explicit replacement slot for every existing child.</summary>
    public StudioStructureEditResult ConvertLayout(TemplateDefinition definition,
        string containerId, ContainerLayoutSpec layout, IReadOnlyDictionary<string, ChildLayout> childLayouts)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(childLayouts);
        var source = Capture(definition);
        var entry  = Locate(source.Definition, containerId);
        if (entry.Node is not ContainerNode container)
        {
            throw new InvalidOperationException("Choose a container before changing its layout.");
        }

        var replacements = childLayouts.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if (replacements.Count != container.Children.Length
            || container.Children.Any(slot => !replacements.ContainsKey(slot.Node.NodeId)))
        {
            throw new InvalidOperationException("Provide exactly one child layout for each existing node.");
        }

        var children = container.Children.Select(slot =>
        {
            var childLayout = replacements[slot.Node.NodeId];
            ArgumentNullException.ThrowIfNull(childLayout);
            return slot with { Layout = childLayout };
        }).ToImmutableArray();
        var candidate = Replace(source.Definition, entry, container with { Layout = layout, Children = children });
        return Complete(candidate, containerId);
    }

    /// <summary>The insertion index addresses the destination after removing the source node.</summary>
    public StudioStructureEditResult MoveNode(TemplateDefinition definition,
        string nodeId, string newParentId, int index, ChildLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var source = Capture(definition);
        var entry  = Locate(source.Definition, nodeId);
        if (entry.Parent is null)
        {
            throw new InvalidOperationException("An InfoBar root cannot be moved.");
        }

        var destination = Locate(source.Definition, newParentId);
        if (destination.Node is not ContainerNode target)
        {
            throw new InvalidOperationException("Choose a container as the destination.");
        }

        if (Descendants(entry.Node).Any(node => node.NodeId == newParentId))
        {
            throw new InvalidOperationException("A node cannot be moved into its own subtree.");
        }

        var destinationCount = target.Children.Length - (entry.Parent.NodeId == newParentId ? 1 : 0);
        if (index < 0 || index > destinationCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var candidate = Replace(source.Definition, Locate(source.Definition, entry.Parent.NodeId),
            entry.Parent with { Children = entry.Parent.Children.RemoveAt(entry.ChildIndex), });
        // Re-locate an ancestor destination after removal so it cannot restore the old subtree.
        destination = Locate(candidate, newParentId);
        target      = (ContainerNode)destination.Node;
        candidate = Replace(candidate, destination,
            target with
            {
                Children = target.Children.Insert(index, new ChildSlot { Node = entry.Node, Layout = layout }),
            });
        return Complete(candidate, nodeId);
    }

    public StudioStructureEditResult UpdateNode(TemplateDefinition definition,
        DesignNode replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        // Check structural ownership before capturing: callers must use Add/Remove/Move for children.
        var original = LocateValidated(definition, replacement.NodeId);
        if (original.Node.GetType() != replacement.GetType())
        {
            throw new InvalidOperationException("A property edit cannot change a node kind.");
        }

        if (original.Node is ContainerNode before && replacement is ContainerNode after)
        {
            if (before.Children != after.Children)
            {
                throw new InvalidOperationException("Use a structure command to change container children.");
            }

            if (before.Layout.GetType() != after.Layout.GetType())
            {
                throw new InvalidOperationException(
                    "Changing the container layout kind requires explicit child-slot conversion.");
            }
        }

        if (original.Parent is null && replacement.Size is not null)
        {
            throw new InvalidOperationException("An InfoBar root receives its size from its Placement.");
        }

        var candidate = Replace(definition, original, replacement);
        return Complete(candidate, replacement.NodeId);
    }

    /// <summary>Updates a node's text style and optional downward-cleared descendant styles without touching layout structure.</summary>
    public StudioStructureEditResult UpdateNodeStyle(TemplateDefinition definition, DesignNode replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        var original = LocateValidated(definition, replacement.NodeId);
        if (original.Node.GetType() != replacement.GetType())
        {
            throw new InvalidOperationException("A property edit cannot change a node kind.");
        }

        if (original.Node is ContainerNode before && replacement is ContainerNode after
                                                 && before.Layout.GetType() != after.Layout.GetType())
        {
            throw new InvalidOperationException(
                "Changing the container layout kind requires explicit child-slot conversion.");
        }

        if (!SameStructureExceptTextStyle(original.Node, replacement))
        {
            throw new InvalidOperationException("Style propagation cannot alter node structure or non-style properties.");
        }

        if (original.Parent is null && replacement.Size is not null)
        {
            throw new InvalidOperationException("An InfoBar root receives its size from its Placement.");
        }

        var candidate = Replace(definition, original, replacement);
        return Complete(candidate, replacement.NodeId);
    }

    private static bool SameStructureExceptTextStyle(DesignNode before, DesignNode after)
    {
        if (before.GetType() != after.GetType() || before.NodeId != after.NodeId)
        {
            return false;
        }

        if (before is ContainerNode left && after is ContainerNode right)
        {
            if (left.Children.Length != right.Children.Length)
            {
                return false;
            }

            for (var index = 0; index < left.Children.Length; index++)
            {
                var a = left.Children[index];
                var b = right.Children[index];
                if (a.Layout != b.Layout || !SameStructureExceptTextStyle(a.Node, b.Node))
                {
                    return false;
                }
            }

            return (left with { TextStyle = null, Children = right.Children }) == (right with { TextStyle = null });
        }

        return (before with { TextStyle = null }) == (after with { TextStyle = null });
    }

    private TemplateSnapshot Capture(TemplateDefinition definition) =>
        _serializer.CreateSnapshot(definition);

    private NodeLocation LocateValidated(TemplateDefinition definition, string nodeId)
    {
        _ = Capture(definition);
        return Locate(definition, nodeId);
    }

    private StudioStructureEditResult Complete(TemplateDefinition definition,
        string? selectedNodeId)
    {
        var snapshot = Capture(definition);
        return new(snapshot.Definition, selectedNodeId);
    }

    private static DesignNode CreateNode(StudioNewNodeKind kind)
    {
        var id = Guid.NewGuid().ToString("N");
        return kind switch
        {
            StudioNewNodeKind.Text => new TextNode
            {
                NodeId = id, Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Text" }] },
            },
            StudioNewNodeKind.Container => new ContainerNode
            {
                NodeId = id, Layout = new StackLayout { Direction = StackDirection.Horizontal },
            },
            StudioNewNodeKind.Spacer => new SpacerNode { NodeId = id, Size = FixedSize(24, 24) },
            StudioNewNodeKind.Rule => new RuleNode
            {
                NodeId      = id,
                Size        = FixedSize(48, 1),
                Direction   = RuleDirection.Horizontal,
                StrokeWidth = 1,
                Foreground  = new SolidForeground { Color = "#FF111111" },
            },
            StudioNewNodeKind.Logo => new LogoNode { NodeId = id, Size = null, Source = new NoLogoSource(), },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static NodeSize FixedSize(double width, double height) => new()
    {
        Width  = new FixedAxisSize { Value = new AbsoluteLength(width) },
        Height = new FixedAxisSize { Value = new AbsoluteLength(height) },
    };

    private static ChildLayout NewChildLayout(ContainerNode parent)
    {
        if (parent.Layout is StackLayout)
        {
            return new ChildLayout();
        }

        if (parent.Layout is not GridLayout grid)
        {
            throw new InvalidOperationException("The container layout is unsupported.");
        }

        var occupied = parent.Children.Select(slot => (slot.Layout.Row, slot.Layout.Column)).ToHashSet();
        for (var row = 0; row < grid.Rows.Length; row++)
        {
            for (var column = 0; column < grid.Columns.Length; column++)
            {
                if (!occupied.Contains(((int?)row, (int?)column)))
                {
                    return new ChildLayout { Row = row, Column = column };
                }
            }
        }

        throw new InvalidOperationException("The Grid has no empty cell. Add a track before adding another node.");
    }

    private static NodeLocation Locate(TemplateDefinition definition, string nodeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        foreach (var bar in definition.InfoBars)
        {
            var found = Find(bar.Root, null, -1, bar.Id, nodeId);
            if (found is not null)
            {
                return found;
            }
        }

        throw new InvalidOperationException("The selected node is no longer in the draft.");
    }

    private static NodeLocation? Find(DesignNode node, ContainerNode? parent, int childIndex, string barId, string id)
    {
        if (node.NodeId == id)
        {
            return new(node, parent, childIndex, barId);
        }

        if (node is not ContainerNode container)
        {
            return null;
        }

        for (var i = 0; i < container.Children.Length; i++)
        {
            var found = Find(container.Children[i].Node, container, i, barId, id);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static TemplateDefinition Replace(TemplateDefinition definition, NodeLocation entry, DesignNode replacement)
    {
        return definition.ReplaceBar(entry.BarId,
            bar => bar with { Root = ReplaceInTree(bar.Root, entry.Node.NodeId, replacement), });
    }

    private static DesignNode ReplaceInTree(DesignNode node, string id, DesignNode replacement)
    {
        if (node.NodeId == id)
        {
            return replacement;
        }

        if (node is not ContainerNode container)
        {
            return node;
        }

        var children = container.Children
            .Select(slot => slot with { Node = ReplaceInTree(slot.Node, id, replacement), }).ToImmutableArray();
        return container with { Children = children };
    }

    private static IEnumerable<DesignNode> Descendants(DesignNode node)
    {
        yield return node;
        if (node is not ContainerNode container)
        {
            yield break;
        }

        foreach (var child in container.Children)
        {
            foreach (var descendant in Descendants(child.Node))
            {
                yield return descendant;
            }
        }
    }

    private sealed record NodeLocation(DesignNode Node, ContainerNode? Parent, int ChildIndex, string BarId);
}
