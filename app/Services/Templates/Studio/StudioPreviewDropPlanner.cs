using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

public enum StudioPreviewDropKind
{
    /// <summary>Insert as the target's previous sibling.</summary>
    Before,

    /// <summary>Insert as the target's next sibling.</summary>
    After,

    /// <summary>Insert into the target container between two of its objects.</summary>
    Inside,

    /// <summary>Wrap the dragged object and the target in a new container.</summary>
    Combine,

    /// <summary>Snap the target container's main alignment and put the object at that end.</summary>
    Align,
}

/// <summary>
/// Where a dragged object would land. <see cref="Index"/> counts the parent's objects before the dragged
/// one is removed; <see cref="Indicator"/> is in canvas du (zero thickness means a line).
/// </summary>
public sealed record StudioPreviewDrop(
    StudioPreviewDropKind Kind,
    string TargetNodeId,
    string ParentNodeId,
    int Index,
    DuRect Indicator,
    MainAlignment? Align = null,
    bool CombineAfter = false)
{
    public bool IsLine =>
        Kind is StudioPreviewDropKind.Before or StudioPreviewDropKind.After or StudioPreviewDropKind.Inside;
}

/// <summary>
/// Turns a pointer position over the preview into a drop: the outer quarters of an object insert beside it
/// (along its parent's direction), its middle combines with it, the space between a container's objects inserts
/// there, and free space past a container's objects snaps its alignment by thirds. Only stacks take drops.
/// </summary>
public static class StudioPreviewDropPlanner
{
    private const double EdgeFraction = 0.25;

    public static StudioPreviewDrop? Plan(ContainerNativePlan plan, TemplateDefinition definition, string draggedNodeId,
        double x, double y, bool siblingsOnly)
    {
        var nodes = Index(definition);
        if (!nodes.TryGetValue(draggedNodeId, out var dragged) || dragged.Parent is null)
        {
            return null;
        }

        var excluded = Subtree(dragged.Node).ToHashSet(StringComparer.Ordinal);
        foreach (var placement in plan.Layout.Placements.Reverse())
        {
            if (!placement.Root.Participates || !Contains(placement.Bounds.Intersect(placement.Clip), x, y))
            {
                continue;
            }

            var path = new List<(LayoutBox Box, string NodeId)>();
            Walk(placement.Root);
            if (path.Count == 0)
            {
                continue;
            }

            for (var depth = path.Count - 1; depth >= 0; depth--)
            {
                var (box, id) = path[depth];
                var                entry   = nodes[id];
                var                isStack = entry.Node is ContainerNode { Layout: StackLayout };
                StudioPreviewDrop? drop    = null;
                if (entry.Parent is null)
                {
                    // The info bar itself: anywhere not on an object inserts into it (or snaps its alignment).
                    if (isStack)
                    {
                        drop = IntoContainer(box, entry, placement, allowAlign: true);
                    }
                }
                else if (entry.Parent is { Layout: StackLayout } parent && depth > 0)
                {
                    // A container's outer quarters insert beside it; between two of its objects inserts into it.
                    drop = isStack && !Outer(box, parent) && Between(box, entry, placement)
                        ? IntoContainer(box, entry, placement, allowAlign: false)
                        : Beside(box, entry, parent, path[depth - 1].Box);
                }

                if (drop is not null)
                {
                    return Allowed(drop) ? drop : null;
                }
            }

            void Walk(LayoutBox box)
            {
                if (!box.HasArea || !Contains(box.VisibleBounds, x, y) || !NodeOf(box, placement, out var id) ||
                    excluded.Contains(id))
                {
                    return;
                }

                if (!nodes.ContainsKey(id))
                {
                    return;
                }

                path.Add((box, id));
                foreach (var child in box.Children)
                {
                    Walk(child);
                }
            }
        }

        return null;

        IEnumerable<(LayoutBox Box, string NodeId)> ChildBoxes(LayoutBox box, ContainerPlacementLayout placement)
        {
            foreach (var child in box.Children)
            {
                if (child.HasArea && NodeOf(child, placement, out var id) && !excluded.Contains(id))
                {
                    yield return (child, id);
                }
            }
        }

        bool Outer(LayoutBox box, ContainerNode parent)
        {
            var horizontal = ((StackLayout)parent.Layout).Direction == StackDirection.Horizontal;
            var bounds     = box.VisibleBounds;
            var fraction = horizontal
                ? (x - bounds.X) / Math.Max(bounds.Width, 1e-9)
                : (y - bounds.Y) / Math.Max(bounds.Height, 1e-9);
            return siblingsOnly || fraction < EdgeFraction || fraction > 1 - EdgeFraction;
        }

        bool Between(LayoutBox box, Entry container, ContainerPlacementLayout placement)
        {
            var horizontal = ((StackLayout)((ContainerNode)container.Node).Layout).Direction ==
                             StackDirection.Horizontal;
            var children = ChildBoxes(box, placement).Select(child => child.Box.VisibleBounds).ToArray();
            if (children.Length < 2)
            {
                return false;
            }

            var position = horizontal ? x : y;
            var start    = horizontal ? children[0].Right : children[0].Bottom;
            var end      = horizontal ? children[^1].X : children[^1].Y;
            return position > start && position < end && !children.Any(child => Contains(child, x, y));
        }

        StudioPreviewDrop? IntoContainer(LayoutBox box, Entry container, ContainerPlacementLayout placement,
            bool allowAlign)
        {
            var stack      = (StackLayout)((ContainerNode)container.Node).Layout;
            var horizontal = stack.Direction == StackDirection.Horizontal;
            double Main(DuRect rect) => horizontal ? rect.X : rect.Y;
            double MainEnd(DuRect rect) => horizontal ? rect.Right : rect.Bottom;
            var position = horizontal ? x : y;
            var children = ChildBoxes(box, placement)
                .Select(child => (child.Box.VisibleBounds, Index: nodes[child.NodeId].Index)).ToArray();
            var content = box.ContentBounds;
            var inside = children.FirstOrDefault(child =>
                (Main(child.VisibleBounds) + MainEnd(child.VisibleBounds)) / 2 > position);
            var index = children.Length == 0 ? ((ContainerNode)container.Node).Children.Length
                : inside.VisibleBounds.HasArea ? inside.Index : children[^1].Index + 1;
            if (allowAlign && !siblingsOnly && children.Length != 0)
            {
                var start = Main(children[0].VisibleBounds);
                var end   = MainEnd(children[^1].VisibleBounds);
                var free  = (MainEnd(content) - Main(content)) - (end - start);
                // Past the objects, in free space: snap the container's alignment by thirds.
                if ((position < start || position > end) && free > 1)
                {
                    var third = (MainEnd(content) - Main(content)) / 3;
                    var zone  = (int)Math.Clamp(Math.Floor((position - Main(content)) / third), 0, 2);
                    var align = zone == 0 ? MainAlignment.Start : zone == 1 ? MainAlignment.Center : MainAlignment.End;
                    var zoneRect = horizontal
                        ? new DuRect(content.X + third * zone, content.Y, third, content.Height)
                        : new DuRect(content.X, content.Y + third * zone, content.Width, third);
                    var at = align == MainAlignment.Start ? children[0].Index :
                        align == MainAlignment.End ? children[^1].Index + 1 : index;
                    return new(StudioPreviewDropKind.Align, container.Node.NodeId, container.Node.NodeId, at, zoneRect,
                        align);
                }
            }

            // A line between two objects (or at the edge of an empty container).
            double line;
            if (children.Length == 0)
            {
                line = (Main(content) + MainEnd(content)) / 2;
            }
            else if (!inside.VisibleBounds.HasArea)
            {
                line = MainEnd(children[^1].VisibleBounds);
            }
            else
            {
                var at = Array.FindIndex(children, child => child.Index == inside.Index);
                line = at == 0
                    ? Main(inside.VisibleBounds)
                    : (MainEnd(children[at - 1].VisibleBounds) + Main(inside.VisibleBounds)) / 2;
            }

            var indicator = horizontal
                ? new DuRect(line, content.Y, 0, content.Height)
                : new DuRect(content.X, line, content.Width, 0);
            return new(StudioPreviewDropKind.Inside, container.Node.NodeId, container.Node.NodeId, index, indicator);
        }

        StudioPreviewDrop Beside(LayoutBox box, Entry target, ContainerNode parent, LayoutBox parentBox)
        {
            var horizontal = ((StackLayout)parent.Layout).Direction == StackDirection.Horizontal;
            var bounds     = box.VisibleBounds;
            var fraction = horizontal
                ? (x - bounds.X) / Math.Max(bounds.Width, 1e-9)
                : (y - bounds.Y) / Math.Max(bounds.Height, 1e-9);
            var cross = parentBox.ContentBounds;

            DuRect Edge(double at) =>
                horizontal ? new DuRect(at, cross.Y, 0, cross.Height) : new DuRect(cross.X, at, cross.Width, 0);

            if (siblingsOnly || fraction < EdgeFraction || fraction > 1 - EdgeFraction)
            {
                return fraction < 0.5
                    ? new(StudioPreviewDropKind.Before, target.Node.NodeId, parent.NodeId, target.Index,
                        Edge(horizontal ? bounds.X : bounds.Y))
                    : new(StudioPreviewDropKind.After, target.Node.NodeId, parent.NodeId, target.Index + 1,
                        Edge(horizontal ? bounds.Right : bounds.Bottom));
            }

            return new(StudioPreviewDropKind.Combine, target.Node.NodeId, parent.NodeId, target.Index, bounds,
                CombineAfter: fraction >= 0.5);
        }

        bool Allowed(StudioPreviewDrop drop)
        {
            if (excluded.Contains(drop.ParentNodeId))
            {
                return false;
            }

            if (drop.Kind == StudioPreviewDropKind.Combine && drop.TargetNodeId == draggedNodeId)
            {
                return false;
            }

            // A card cannot end up inside another card.
            var carriesCard = Subtree(dragged.Node).Select(id => nodes[id].Node)
                .Any(node => node is ContainerNode { AsCard: true });
            return !carriesCard || !InCard(drop.ParentNodeId);
        }

        bool InCard(string id)
        {
            for (var current = nodes.GetValueOrDefault(id);
                 current is not null;
                 current = current.Parent is { } parent ? nodes[parent.NodeId] : null)
            {
                if (current.Node is ContainerNode { AsCard: true })
                {
                    return true;
                }
            }

            return false;
        }

        bool NodeOf(LayoutBox box, ContainerPlacementLayout placement, out string id)
        {
            id = "";
            if (!plan.Occurrences.TryGetValue(box.NodeId, out var occurrence) || occurrence.InfoBarId != placement.Id)
            {
                return false;
            }

            id = occurrence.NodeId;
            return true;
        }
    }

    private sealed record Entry(DesignNode Node, ContainerNode? Parent, int Index);

    private static Dictionary<string, Entry> Index(TemplateDefinition definition)
    {
        var map = new Dictionary<string, Entry>(StringComparer.Ordinal);

        void Add(DesignNode node, ContainerNode? parent, int index)
        {
            map[node.NodeId] = new(node, parent, index);
            if (node is ContainerNode container)
            {
                for (var i = 0; i < container.Children.Length; i++)
                {
                    Add(container.Children[i].Node, container, i);
                }
            }
        }

        foreach (var bar in definition.InfoBars)
        {
            Add(bar.Root, null, 0);
        }

        return map;
    }

    private static IEnumerable<string> Subtree(DesignNode node)
    {
        yield return node.NodeId;
        if (node is ContainerNode container)
        {
            foreach (var slot in container.Children)
            {
                foreach (var id in Subtree(slot.Node))
                {
                    yield return id;
                }
            }
        }
    }

    private static bool Contains(DuRect bounds, double x, double y) => bounds.HasArea
                                                                       && x >= bounds.X && x < bounds.Right &&
                                                                       y >= bounds.Y && y < bounds.Bottom;
}
