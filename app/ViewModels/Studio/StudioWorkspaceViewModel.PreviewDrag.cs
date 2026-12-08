using System.Text.Json;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels.Studio;

/// <summary>Moving a whole info bar: an overlay's new anchor and offset, or a frame bar's new edge.</summary>
public sealed record StudioPlacementDrop(
    string InfoBarId,
    DuRect Indicator,
    OverlayAnchor? Anchor = null,
    double OffsetX = 0,
    double OffsetY = 0,
    FrameSide? Side = null);

public enum StudioHandleKind
{
    Gap,
    PaddingTop,
    PaddingRight,
    PaddingBottom,
    PaddingLeft
}

/// <summary>A draggable spacing handle of the selected stack, in canvas du.</summary>
public sealed record StudioPreviewHandle(StudioHandleKind Kind, DuRect Rect);

/// <summary>
/// Direct manipulation in the preview. A drag only proposes; the edit is one command on release.
/// Objects in an info bar move by order and container (never by coordinates); an overlay moves freely and
/// snaps to the nearest of nine anchors, keeping the rest as an offset; a frame bar moves to another edge.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    public StudioPreviewDrop? PlanPreviewDrop(string nodeId, double xDu, double yDu, bool siblingsOnly) =>
        PreviewPlan is { } plan && HasDraft && CanStructureEdit
            ? StudioPreviewDropPlanner.Plan(plan, _activeDraft!.WorkingDefinition, nodeId, xDu, yDu, siblingsOnly)
            : null;

    public string PreviewDropLabel(StudioPreviewDrop drop)
    {
        var name = NodeName(drop.TargetNodeId);
        return drop.Kind switch
        {
            StudioPreviewDropKind.Before => Format("Studio_DropBefore", "Insert before “{0}”", name),
            StudioPreviewDropKind.After => Format("Studio_DropAfter", "Insert after “{0}”", name),
            StudioPreviewDropKind.Inside => Format("Studio_DropInside", "Put into “{0}”", name),
            StudioPreviewDropKind.Combine => Format("Studio_DropCombine", "Combine with “{0}”", name),
            _ => string.Format(_localization.Culture, Text("Studio_DropAlign", "Align “{0}”: {1}"), name,
                Text("StudioEnum_MainAlignment_" + drop.Align, drop.Align.ToString()!)),
        };
    }

    /// <summary>Carries out a planned drop as one undoable step, keeping the dragged object selected.</summary>
    public void ApplyPreviewDrop(string nodeId, StudioPreviewDrop drop)
    {
        if (Flatten(RootNodes).FirstOrDefault(node => node.NodeId == nodeId) is not { IsRoot: false } source)
        {
            return;
        }

        int Adjust(int index) => source.ParentNodeId == drop.ParentNodeId && source.Index < index ? index - 1 : index;
        if (drop.Kind is StudioPreviewDropKind.Before or StudioPreviewDropKind.After or StudioPreviewDropKind.Inside
            && source.ParentNodeId == drop.ParentNodeId && Adjust(drop.Index) == source.Index)
        {
            return;
        }

        _outlineSelection = [];
        RunStructureEdit(capture =>
        {
            var parent = (ContainerNode)FindNode(capture.Definition, source.ParentNodeId!)!;
            var layout = source.ParentNodeId == drop.ParentNodeId
                ? parent.Children[source.Index].Layout
                : new ChildLayout();
            var at    = drop.Kind == StudioPreviewDropKind.Combine && drop.CombineAfter ? drop.Index + 1 : drop.Index;
            var moved = _structureEditor.MoveNode(capture.Definition, nodeId, drop.ParentNodeId, Adjust(at), layout);
            if (drop.Kind == StudioPreviewDropKind.Align &&
                FindNode(moved.Definition, drop.ParentNodeId) is ContainerNode { Layout: StackLayout stack } container)
            {
                moved = _structureEditor.UpdateNode(moved.Definition,
                        container with { Layout = stack with { MainAlign = drop.Align!.Value } }) with
                    {
                        SelectedNodeId = nodeId
                    };
            }

            if (drop.Kind == StudioPreviewDropKind.Combine)
            {
                moved = _structureEditor.GroupNodes(moved.Definition, [nodeId, drop.TargetNodeId]) with
                {
                    SelectedNodeId = nodeId
                };
            }

            return moved;
        });
    }

    /// <summary>The placement drawn at a canvas point, topmost first.</summary>
    public string? PlacementAtPreviewPoint(double xDu, double yDu) => PreviewPlan?.Layout.Placements.Reverse()
        .FirstOrDefault(placement =>
            placement.Root.Participates && Contains(placement.Bounds.Intersect(placement.Clip), xDu, yDu))?.Id;

    /// <summary>
    /// Where a whole info bar would go when dragged by (dx, dy) with the pointer at (px, py): an overlay snaps to
    /// the nearest anchor and keeps the rest as an offset; a frame bar moves to the canvas edge nearest the pointer.
    /// </summary>
    public StudioPlacementDrop? PlanPlacementDrop(string placementId, double dxDu, double dyDu, double pxDu,
        double pyDu)
    {
        if (PreviewPlan is not { } plan || !HasDraft || !CanStructureEdit)
        {
            return null;
        }

        var definition = _activeDraft!.WorkingDefinition;
        var layout     = plan.Layout.Placements.FirstOrDefault(item => item.Id == placementId);
        var placement  = definition.FindBar(placementId);
        if (layout is null || placement is null)
        {
            return null;
        }

        if (placement is OverlayInfoBar overlay)
        {
            var reference = overlay.Reference switch
            {
                PhotoOverlayReference => plan.Layout.Photo,
                FrameSideOverlayReference frame when definition.Frame.Edge(frame.Side) is InfoBarFrameEdge edge
                    => plan.Layout.Placements.FirstOrDefault(item => item.Id == edge.Bar.Id)?.Bounds ??
                       plan.Layout.Canvas,
                _ => plan.Layout.Canvas,
            };
            var target = new DuRect(layout.Bounds.X + dxDu, layout.Bounds.Y + dyDu, layout.Bounds.Width,
                layout.Bounds.Height);
            var best = Enum.GetValues<OverlayAnchor>().Select(anchor =>
            {
                var (ax, ay) = AnchorFactors(anchor);
                var naturalX = reference.X + (reference.Width - target.Width) * ax;
                var naturalY = reference.Y + (reference.Height - target.Height) * ay;
                return (Anchor: anchor, X: Math.Round(target.X - naturalX), Y: Math.Round(target.Y - naturalY));
            }).OrderBy(item => item.X * item.X + item.Y * item.Y).First();
            return new(placementId, target, best.Anchor, best.X, best.Y);
        }

        var canvas = plan.Layout.Canvas;
        var distances = new[]
        {
            (Side: FrameSide.Top, Distance: pyDu - canvas.Y),
            (Side: FrameSide.Bottom, Distance: canvas.Bottom - pyDu),
            (Side: FrameSide.Left, Distance: pxDu - canvas.X),
            (Side: FrameSide.Right, Distance: canvas.Right - pxDu),
        };
        var side = distances.OrderBy(item => item.Distance).First().Side;
        if (definition.SideOf(placementId) == side)
        {
            return null;
        }

        var band = Math.Max(Math.Min(canvas.Width, canvas.Height) / 12, 1);
        var indicator = side switch
        {
            FrameSide.Top => new DuRect(canvas.X, canvas.Y, canvas.Width, band),
            FrameSide.Bottom => new DuRect(canvas.X, canvas.Bottom - band, canvas.Width, band),
            FrameSide.Left => new DuRect(canvas.X, canvas.Y, band, canvas.Height),
            _ => new DuRect(canvas.Right - band, canvas.Y, band, canvas.Height),
        };
        return new(placementId, indicator, Side: side);
    }

    public string PlacementDropLabel(StudioPlacementDrop drop) => drop.Side is { } side
        ? Format("Studio_DropSide", "Move to the {0} edge", Text("StudioEnum_FrameSide_" + side, side.ToString()))
        : string.Format(_localization.Culture, Text("Studio_DropAnchor", "{0} · offset {1}, {2} du"),
            Text("StudioEnum_OverlayAnchor_" + drop.Anchor, drop.Anchor.ToString()!), drop.OffsetX, drop.OffsetY);

    /// <summary>Moves the info bar as planned; a frame bar swaps with whatever held the new edge.</summary>
    public void ApplyPlacementDrop(StudioPlacementDrop drop) => CommitDefinition(definition =>
    {
        if (definition.FindBar(drop.InfoBarId) is OverlayInfoBar overlay && drop.Anchor is { } anchor)
        {
            return definition.ReplaceBar(overlay.Id,
                _ => overlay with
                {
                    Anchor = anchor,
                    Offset = new DesignOffset
                    {
                        X = new AbsoluteLength(drop.OffsetX), Y = new AbsoluteLength(drop.OffsetY)
                    },
                });
        }

        return drop.Side is { } side && definition.SideOf(drop.InfoBarId) is { } from
            ? definition.MoveFrameBar(from, side)
            : definition;
    });

    /// <summary>Arrow keys move the selected overlay by 1 du (10 with Shift), keeping its anchor.</summary>
    public bool NudgeOverlay(double dx, double dy)
    {
        if (SelectedPlacement is not { } selected || !HasDraft
                                                  || _activeDraft!.WorkingDefinition.FindBar(selected.InfoBarId) is not
                                                      OverlayInfoBar overlay
                                                  || PreviewPlan?.Layout.Placements.FirstOrDefault(item =>
                                                      item.Id == overlay.Id) is null)
        {
            return false;
        }

        var drop = PlanPlacementDrop(overlay.Id, dx, dy, 0, 0);
        if (drop is null)
        {
            return false;
        }

        // A nudge keeps the anchor; only the offset changes.
        var x = (overlay.Offset.X as AbsoluteLength)?.Value ?? 0;
        var y = (overlay.Offset.Y as AbsoluteLength)?.Value ?? 0;
        ApplyPlacementDrop(drop with { Anchor = overlay.Anchor, OffsetX = x + dx, OffsetY = y + dy });
        return true;
    }

    /// <summary>
    /// Tells the arrangement rows whether the selected stack, as last drawn, has room to move its objects:
    /// along the direction when they do not fill it, across it when one is smaller than the stack (or stretched).
    /// Without a drawn stack both stay available.
    /// </summary>
    private void RefreshArrangementRoom()
    {
        if (_nodeEditor is null)
        {
            return;
        }

        if (SelectedNode?.Node is not ContainerNode { Layout: StackLayout stack } || PreviewPlan is not { } plan
            || FindBox(plan, SelectedNode.NodeId) is not { } box)
        {
            _nodeEditor.SetAlignRoom(true, true);
            return;
        }

        var children = box.Children.Where(child => child.HasArea).Select(child => child.Bounds).ToArray();
        if (children.Length == 0)
        {
            _nodeEditor.SetAlignRoom(true, true);
            return;
        }

        var horizontal = stack.Direction == StackDirection.Horizontal;
        var content    = box.ContentBounds;
        var used = stack.MainAlign == MainAlignment.SpaceBetween && children.Length >= 2
            ? children.Sum(child => horizontal ? child.Width : child.Height) + (children.Length - 1) * stack.Gap
            : horizontal ? children[^1].Right - children[0].X : children[^1].Bottom - children[0].Y;
        var main       = (horizontal ? content.Width : content.Height) - used > 1;
        var across     = horizontal ? content.Height : content.Width;
        var cross = stack.CrossAlign == CrossAlignment.Stretch
                    || children.Any(child => across - (horizontal ? child.Height : child.Width) > 1);
        _nodeEditor.SetAlignRoom(main, cross);
    }

    /// <summary>The selected stack's spacing handles: each gap between its objects, and its four padding edges.</summary>
    public IReadOnlyList<StudioPreviewHandle> PreviewHandles()
    {
        if (SelectedNode?.Node is not ContainerNode { Layout: StackLayout stack } || PreviewPlan is not { } plan
            || FindBox(plan, SelectedNode.NodeId) is not { } box)
        {
            return [];
        }

        var handles    = new List<StudioPreviewHandle>();
        var horizontal = stack.Direction == StackDirection.Horizontal;
        var children   = box.Children.Where(child => child.HasArea).Select(child => child.VisibleBounds).ToArray();
        if (stack.MainAlign != MainAlignment.SpaceBetween)
        {
            for (var i = 1; i < children.Length; i++)
            {
                var (a, b) = (children[i - 1], children[i]);
                handles.Add(new(StudioHandleKind.Gap, horizontal
                    ? new DuRect(a.Right, box.ContentBounds.Y, Math.Max(b.X - a.Right, 0), box.ContentBounds.Height)
                    : new DuRect(box.ContentBounds.X, a.Bottom, box.ContentBounds.Width, Math.Max(b.Y - a.Bottom, 0))));
            }
        }

        var outer = box.BorderWidth > 0 ? box.Bounds.Inset(DuInsets.Uniform(box.BorderWidth)) : box.Bounds;
        var inner = box.ContentBounds;
        handles.Add(new(StudioHandleKind.PaddingLeft,
            new DuRect(outer.X, outer.Y, Math.Max(inner.X - outer.X, 0), outer.Height)));
        handles.Add(new(StudioHandleKind.PaddingRight,
            new DuRect(inner.Right, outer.Y, Math.Max(outer.Right - inner.Right, 0), outer.Height)));
        handles.Add(new(StudioHandleKind.PaddingTop,
            new DuRect(outer.X, outer.Y, outer.Width, Math.Max(inner.Y - outer.Y, 0))));
        handles.Add(new(StudioHandleKind.PaddingBottom,
            new DuRect(outer.X, inner.Bottom, outer.Width, Math.Max(outer.Bottom - inner.Bottom, 0))));
        return handles;
    }

    /// <summary>The value a handle would set after dragging it by (dx, dy) du, rounded to whole du.</summary>
    public double? HandleValue(StudioHandleKind kind, double dxDu, double dyDu)
    {
        if (SelectedNode?.Node is not ContainerNode { Layout: StackLayout stack } container)
        {
            return null;
        }

        var horizontal = stack.Direction == StackDirection.Horizontal;
        var value = kind switch
        {
            StudioHandleKind.Gap => stack.Gap + (horizontal ? dxDu : dyDu),
            StudioHandleKind.PaddingLeft => container.Padding.Left + dxDu,
            StudioHandleKind.PaddingRight => container.Padding.Right - dxDu,
            StudioHandleKind.PaddingTop => container.Padding.Top + dyDu,
            _ => container.Padding.Bottom - dyDu,
        };
        return Math.Max(0, Math.Round(value));
    }

    public string HandleLabel(StudioHandleKind kind, double value) => string.Format(_localization.Culture,
        Text("Studio_Handle" + kind, kind + " {0} du"), value);

    /// <summary>Sets the gap or one padding edge of the selected stack as one undoable step.</summary>
    public void ApplyHandle(StudioHandleKind kind, double value)
    {
        if (SelectedNode?.Node is not ContainerNode { Layout: StackLayout } || !CanStructureEdit)
        {
            return;
        }

        var id = SelectedNode.NodeId;
        RunStructureEdit(capture =>
        {
            var container = (ContainerNode)FindNode(capture.Definition, id)!;
            var stack     = (StackLayout)container.Layout;
            ContainerNode updated = kind switch
            {
                StudioHandleKind.Gap => container with { Layout = stack with { Gap = value } },
                StudioHandleKind.PaddingLeft => container with { Padding = container.Padding with { Left = value } },
                StudioHandleKind.PaddingRight => container with { Padding = container.Padding with { Right = value } },
                StudioHandleKind.PaddingTop => container with { Padding = container.Padding with { Top = value } },
                _ => container with { Padding = container.Padding with { Bottom = value } },
            };
            return _structureEditor.UpdateNode(capture.Definition, updated);
        });
    }

    private void CommitDefinition(Func<TemplateDefinition, TemplateDefinition> change)
    {
        SettleInputs();
        if (!CanStructureEdit)
        {
            return;
        }

        try
        {
            var draft   = _activeDraft!;
            var capture = draft.CaptureEdit(SelectedNode?.NodeId, SelectedPlacement?.InfoBarId);
            draft.CommitEdit(capture, change(capture.Definition), capture.Metadata,
                SelectedNode?.NodeId, SelectedPlacement?.InfoBarId);
            SetError("");
            _displayedDefinition = null;
            RefreshDraftState();
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            ReportFailure(exception, reveal: false);
        }
    }

    private string NodeName(string id) => Flatten(RootNodes).FirstOrDefault(node => node.NodeId == id)?.Name ?? id;

    private string Format(string key, string fallback, string value) =>
        string.Format(_localization.Culture, Text(key, fallback), value);

    private static (double X, double Y) AnchorFactors(OverlayAnchor anchor) => anchor switch
    {
        OverlayAnchor.TopLeft => (0, 0),
        OverlayAnchor.TopCenter => (0.5, 0),
        OverlayAnchor.TopRight => (1, 0),
        OverlayAnchor.CenterLeft => (0, 0.5),
        OverlayAnchor.Center => (0.5, 0.5),
        OverlayAnchor.CenterRight => (1, 0.5),
        OverlayAnchor.BottomLeft => (0, 1),
        OverlayAnchor.BottomCenter => (0.5, 1),
        _ => (1, 1),
    };

    internal DuSize? MeasureNodeSize(string nodeId) =>
        PreviewPlan is { } plan && FindBox(plan, nodeId) is { Bounds.HasArea: true } box
            ? new DuSize(box.Bounds.Width, box.Bounds.Height)
            : null;

    internal DuSize? MeasurePlacementSize(string infoBarId) =>
        PreviewPlan?.Layout.Placements.FirstOrDefault(item =>
            string.Equals(item.Id, infoBarId, StringComparison.Ordinal) && item.Bounds.HasArea) is
            { } placement
            ? new DuSize(placement.Bounds.Width, placement.Bounds.Height)
            : null;

    internal double? MeasureEdgeBarThickness(FrameSide side)
    {
        if (!HasDraft || PreviewPlan is not { } plan
                      || _activeDraft!.WorkingDefinition.Frame.Edge(side) is not InfoBarFrameEdge { Bar: { } bar })
        {
            return null;
        }

        var placement = plan.Layout.Placements.FirstOrDefault(item =>
            string.Equals(item.Id, bar.Id, StringComparison.Ordinal) && item.Bounds.HasArea);
        if (placement is null)
        {
            return null;
        }

        return side is FrameSide.Left or FrameSide.Right ? placement.Bounds.Width : placement.Bounds.Height;
    }

    private static LayoutBox? FindBox(ContainerNativePlan plan, string nodeId)
    {
        foreach (var placement in plan.Layout.Placements)
        {
            var found = Find(placement.Root, placement.Id);
            if (found is not null)
            {
                return found;
            }
        }

        return null;

        LayoutBox? Find(LayoutBox box, string placementId)
        {
            if (plan.Occurrences.TryGetValue(box.NodeId, out var occurrence) && occurrence.InfoBarId == placementId &&
                occurrence.NodeId == nodeId)
            {
                return box;
            }

            return box.Children.Select(child => Find(child, placementId)).FirstOrDefault(found => found is not null);
        }
    }

    private static bool Contains(DuRect bounds, double x, double y) => bounds.HasArea
                                                                       && x >= bounds.X && x < bounds.Right &&
                                                                       y >= bounds.Y && y < bounds.Bottom;
}
