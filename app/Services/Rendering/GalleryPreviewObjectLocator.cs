using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Rendering;

/// <summary>Maps published capability targets to the current plan's canvas-du geometry.</summary>
public static class GalleryPreviewObjectLocator
{
    public static IReadOnlyList<DuRect> GetRegions(ContainerNativePlan plan, CapabilityTarget target)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(target);
        if (target is TemplateCapabilityTarget)
        {
            return plan.Layout.Canvas.HasArea ? [plan.Layout.Canvas] : [];
        }

        var regions = new List<DuRect>();
        foreach (var placement in plan.Layout.Placements)
        {
            if (!IsVisible(placement))
            {
                continue;
            }

            if (target is InfoBarCapabilityTarget bar && bar.InfoBarId == placement.Id)
            {
                Add(placement.Bounds.Intersect(placement.Clip).Intersect(plan.Layout.Canvas));
            }
            else if (target is NodeCapabilityTarget node)
            {
                foreach (var item in Boxes(placement.Root))
                {
                    if (plan.Occurrences.TryGetValue(item.Box.NodeId, out var occurrence)
                        && occurrence.InfoBarId == placement.Id && occurrence.NodeId == node.NodeId)
                    {
                        Add(VisibleBounds(plan, placement, item.Box));
                    }
                }
            }
        }

        return regions.AsReadOnly();

        void Add(DuRect bounds)
        {
            if (bounds.HasArea)
            {
                regions.Add(bounds);
            }
        }
    }

    public static CapabilityTarget? HitTest(ContainerNativePlan plan, IEnumerable<CapabilityTarget> targets,
        double xDu, double yDu)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(targets);
        if (!double.IsFinite(xDu) || !double.IsFinite(yDu) || !Contains(plan.Layout.Canvas, xDu, yDu))
        {
            return null;
        }

        var candidates = targets.Distinct().ToArray();
        // Placement order is also paint order. A later overlay wins over a
        // deeper frame object; within it, prefer the most specific exposed node.
        foreach (var placement in plan.Layout.Placements.Reverse())
        {
            if (!IsVisible(placement))
            {
                continue;
            }

            foreach (var item in Boxes(placement.Root).Select((item, index) => (item.Box, item.Depth, Index: index))
                         .OrderByDescending(item => item.Depth).ThenByDescending(item => item.Index))
            {
                if (!Contains(VisibleBounds(plan, placement, item.Box), xDu, yDu)
                    || !plan.Occurrences.TryGetValue(item.Box.NodeId, out var occurrence)
                    || occurrence.InfoBarId != placement.Id)
                {
                    continue;
                }

                var target = candidates.OfType<NodeCapabilityTarget>()
                    .FirstOrDefault(target => target.NodeId == occurrence.NodeId);
                if (target is not null)
                {
                    return target;
                }
            }

            var bounds = placement.Bounds.Intersect(placement.Clip).Intersect(plan.Layout.Canvas);
            if (!Contains(bounds, xDu, yDu))
            {
                continue;
            }

            var bar = candidates.OfType<InfoBarCapabilityTarget>()
                .FirstOrDefault(target => target.InfoBarId == placement.Id);
            if (bar is not null)
            {
                return bar;
            }
        }

        // The template card can highlight the canvas, but the photo and empty
        // canvas space are not objects to select merely because it exists.
        return null;
    }

    private static bool IsVisible(ContainerPlacementLayout placement) =>
        placement.Bounds.HasArea && placement.Clip.HasArea && placement.Root.Participates;

    private static DuRect VisibleBounds(ContainerNativePlan plan, ContainerPlacementLayout placement, LayoutBox box)
    {
        var placementClip = placement.Bounds.Intersect(placement.Clip).Intersect(plan.Layout.Canvas);
        return box.BorderWidth > 0
            ? box.ResolveBorderOuterBounds(placementClip)
            : box.VisibleBounds.Intersect(placementClip);
    }

    private static bool Contains(DuRect bounds, double x, double y) => bounds.HasArea
                                                                       && x >= bounds.X && x < bounds.Right &&
                                                                       y >= bounds.Y && y < bounds.Bottom;

    private static IEnumerable<(LayoutBox Box, int Depth)> Boxes(LayoutBox box, int depth = 0)
    {
        if (!box.Participates || !box.Bounds.HasArea || !box.Clip.HasArea)
        {
            yield break;
        }

        yield return (box, depth);
        foreach (var child in box.Children)
        {
            foreach (var item in Boxes(child, depth + 1))
            {
                yield return item;
            }
        }
    }
}
