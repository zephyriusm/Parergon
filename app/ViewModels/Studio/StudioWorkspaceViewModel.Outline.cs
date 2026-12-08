using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels.Studio;

/// <summary>Where a dragged object lands relative to the object under the pointer.</summary>
public enum StudioDropPosition
{
    Before,
    After,
    Inside
}

/// <summary>信息栏视图外置工程标尺所需的几何快照（全为画布 du 坐标）。</summary>
public sealed record StudioInfoBarRuler(
    DuRect BarBounds,
    DuRect ContentBounds,
    bool IsHorizontal,
    IReadOnlyList<DuRect> DirectChildren);

/// <summary>
/// The outline: Ctrl/Shift multi-selection, its right-click commands, drag to reorder or move,
/// and the preview's click-to-select that keeps the outline in step.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private IReadOnlyList<StudioNodeViewModel> _outlineSelection = [];
    private RelayCommand?                      _duplicateHereCommand;
    private RelayCommand?                      _combineSelectionCommand;

    /// <summary>Every selected object; <see cref="SelectedNode"/> is the one the inspector shows.</summary>
    public IReadOnlyList<StudioNodeViewModel> OutlineSelection => _outlineSelection.Count != 0 ? _outlineSelection
        : SelectedNode is { } node ? [node] : [];

    /// <summary>Copies the selected object right after itself.</summary>
    public RelayCommand DuplicateHereCommand =>
        _duplicateHereCommand ??= new RelayCommand(DuplicateHere, () => CanDuplicateHere);

    /// <summary>Makes the selected objects one Gallery card (a single container is marked in place).</summary>
    public RelayCommand CombineSelectionCommand =>
        _combineSelectionCommand ??= new RelayCommand(CombineSelection, () => CanCombineSelection);

    private bool CanDuplicateHere => CanStructureEdit && SelectedNode is { IsRoot: false } node &&
                                     Parent(node)?.Node is ContainerNode { Layout: StackLayout };

    private bool CanCombineSelection
    {
        get
        {
            if (!CanStructureEdit || !HasDraft)
            {
                return false;
            }

            var selection = OutlineSelection;
            if (selection.Count == 0 || selection.Any(node => node.IsRoot) ||
                selection.Select(node => node.ParentNodeId).Distinct().Count() != 1)
            {
                return false;
            }

            if (StudioStructureEditor.CardAncestor(_activeDraft!.WorkingDefinition, selection[0].ParentNodeId!) is not
                null)
            {
                return false;
            }

            return selection.Count == 1 ? !selection[0].IsCard : selection.All(node => !node.IsCard);
        }
    }

    /// <summary>Called by the outline when its selection changes; the last item is the one inspected.</summary>
    public void SetOutlineSelection(IEnumerable<StudioNodeViewModel> nodes)
    {
        var ids = nodes.Select(node => node.NodeId).ToHashSet(StringComparer.Ordinal);
        _outlineSelection = [.. Flatten(RootNodes).Where(node => ids.Contains(node.NodeId))];
        OnPropertyChanged(nameof(OutlineSelection));
        RefreshOutlineCommands();
    }

    private void RefreshOutlineCommands()
    {
        _duplicateHereCommand?.NotifyCanExecuteChanged();
        _combineSelectionCommand?.NotifyCanExecuteChanged();
    }

    private StudioNodeViewModel? Parent(StudioNodeViewModel node) =>
        node.ParentNodeId is { } id ? Flatten(RootNodes).FirstOrDefault(item => item.NodeId == id) : null;

    private void DuplicateHere()
    {
        if (!CanDuplicateHere)
        {
            return;
        }

        var node = SelectedNode!;
        RunCompositionEdit(() =>
        {
            var draft  = _activeDraft!;
            var parent = (ContainerNode)FindNode(draft.WorkingDefinition, node.ParentNodeId!)!;
            var layout = parent.Children[node.Index].Layout;
            return _compositionEditor.DuplicateNode(draft.WorkingDefinition,
                node.NodeId, parent.NodeId, node.Index + 1, layout);
        });
    }

    private void CombineSelection()
    {
        if (!CanCombineSelection)
        {
            return;
        }

        var ids = OutlineSelection.Select(node => node.NodeId).ToArray();
        _outlineSelection = [];
        RunStructureEdit(capture => _structureEditor.CombineAsCard(capture.Definition, ids));
    }

    /// <summary>Removes every selected object (an info bar root stays).</summary>
    private void RemoveSelection()
    {
        var ids = OutlineSelection.Where(node => !node.IsRoot).Select(node => node.NodeId).ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        _outlineSelection = [];
        RunStructureEdit(capture =>
        {
            StudioStructureEditResult? result     = null;
            var                        definition = capture.Definition;
            // A selected object inside another selected one goes with its ancestor.
            foreach (var id in ids.Where(id => FindNode(definition, id) is not null))
            {
                if (FindNode(definition, id) is null)
                {
                    continue;
                }

                result     = _structureEditor.RemoveNode(definition, id);
                definition = result.Definition;
            }

            return result!;
        });
    }

    /// <summary>
    /// Whether <paramref name="nodeId"/> may be dropped at <paramref name="position"/> of <paramref name="targetId"/>:
    /// beside an object in a stack, or inside a stack container. A card cannot end up inside another card.
    /// </summary>
    public bool CanDropNode(string nodeId, string targetId, StudioDropPosition position) =>
        CanStructureEdit && DropDestination(nodeId, targetId, position) is not null;

    /// <summary>Moves the object to the drop point as one undoable step.</summary>
    public void DropNode(string nodeId, string targetId, StudioDropPosition position)
    {
        if (!CanDropNode(nodeId, targetId, position))
        {
            return;
        }

        var (parentId, index) = DropDestination(nodeId, targetId, position)!.Value;
        var source = Flatten(RootNodes).First(node => node.NodeId == nodeId);
        if (source.ParentNodeId == parentId && source.Index == index)
        {
            return;
        }

        _outlineSelection = [];
        RunStructureEdit(capture =>
        {
            var parent = (ContainerNode)FindNode(capture.Definition, source.ParentNodeId!)!;
            var layout = parent.Children[source.Index].Layout;
            return _structureEditor.MoveNode(capture.Definition, nodeId, parentId, index, layout);
        });
    }

    /// <summary>The destination container and insertion index (counted after removing the source), or null.</summary>
    private (string ParentId, int Index)? DropDestination(string nodeId, string targetId, StudioDropPosition position)
    {
        if (!HasDraft || nodeId == targetId)
        {
            return null;
        }

        var nodes  = Flatten(RootNodes).ToArray();
        var source = nodes.FirstOrDefault(node => node.NodeId == nodeId);
        var target = nodes.FirstOrDefault(node => node.NodeId == targetId);
        if (source is null || target is null || source.IsRoot)
        {
            return null;
        }

        if (Flatten([source]).Any(node => node.NodeId == targetId))
        {
            return null;
        }

        StudioNodeViewModel? parent;
        int                  index;
        if (position == StudioDropPosition.Inside)
        {
            if (target.Node is not ContainerNode { Layout: StackLayout })
            {
                return null;
            }

            parent = target;
            index  = target.Children.Count;
        }
        else
        {
            if (target.IsRoot)
            {
                return null;
            }

            parent = Parent(target);
            if (parent?.Node is not ContainerNode { Layout: StackLayout })
            {
                return null;
            }

            index = target.Index + (position == StudioDropPosition.After ? 1 : 0);
        }

        if (source.ParentNodeId == parent.NodeId && source.Index < index)
        {
            index--;
        }

        var definition  = _activeDraft!.WorkingDefinition;
        var carriesCard = Flatten([source]).Any(node => node.IsCard);
        if (carriesCard && StudioStructureEditor.CardAncestor(definition, parent.NodeId) is not null)
        {
            return null;
        }

        return (parent.NodeId, index);
    }

    private static DesignNode? FindNode(TemplateDefinition definition, string id)
    {
        DesignNode? Find(DesignNode node) => node.NodeId == id ? node
            : node is ContainerNode container ? container.Children.Select(slot => Find(slot.Node))
                .FirstOrDefault(found => found is not null) : null;

        return definition.InfoBars.Select(bar => Find(bar.Root)).FirstOrDefault(found => found is not null);
    }

    /// <summary>The object drawn at a canvas point of the preview (deepest first), or null.</summary>
    public string? NodeAtPreviewPoint(double xDu, double yDu)
    {
        if (PreviewPlan is not { } plan || !HasDraft)
        {
            return null;
        }

        var targets = Flatten(RootNodes)
            .Select(node => (CapabilityTarget)new NodeCapabilityTarget { NodeId = node.NodeId });
        return (GalleryPreviewObjectLocator.HitTest(plan, targets, xDu, yDu) as NodeCapabilityTarget)?.NodeId;
    }

    /// <summary>Where an object is drawn in the preview, in canvas du (an object shown by several placements has several).</summary>
    public IReadOnlyList<DuRect> PreviewRegions(string nodeId) => PreviewPlan is { } plan
        ? GalleryPreviewObjectLocator.GetRegions(plan, new NodeCapabilityTarget { NodeId = nodeId })
        : [];

    /// <summary>判断指定节点是否为配置了可见线框的容器，用于选框/悬停框外推避让。</summary>
    public bool HasVisibleBorder(string nodeId)
    {
        if (_activeDraft is null || string.IsNullOrEmpty(nodeId))
        {
            return false;
        }

        if (FindNode(_activeDraft.WorkingDefinition, nodeId) is not ContainerNode
            {
                Border: { Width: > 0 } border
            })
        {
            return false;
        }

        return border.Foreground switch
        {
            SolidForeground solid => Services.Appearance.ThemeSerializer.TryParseArgb(solid.Color, out var parsed)
                ? parsed.Alpha > 0
                : true,
            AutoContrastForeground => true,
            _ => false,
        };
    }

    /// <summary>当前选中对象的显示名称，供外部圆角标签展示。</summary>
    public string SelectedNodeDisplayName => SelectedNode?.Name ?? "";

    /// <summary>获取任意节点的显示名称。</summary>
    public string NodeDisplayName(string nodeId) => NodeName(nodeId);

    /// <summary>获取当前节点沿主轴方向的左/右（或上/下）相邻边界，用于实时标注相邻间距。</summary>
    public (double PrevEdge, double NextEdge)? NodeNeighborSpan(string nodeId, bool horizontal)
    {
        if (PreviewPlan is not { } plan)
        {
            return null;
        }

        foreach (var placement in plan.Layout.Placements)
        {
            if (FocusedInfoBarId is { } focused && !string.Equals(placement.Id, focused, StringComparison.Ordinal))
            {
                continue;
            }

            var match = FindWithParent(placement.Root, null, placement.Id);
            if (match is not var (box, parent))
            {
                continue;
            }

            if (parent is null)
            {
                return horizontal
                    ? (placement.Bounds.X, placement.Bounds.Right)
                    : (placement.Bounds.Y, placement.Bounds.Bottom);
            }

            var siblings = parent.Children
                .Where(c => c.Participates && c.HasArea)
                .OrderBy(c => horizontal ? c.VisibleBounds.X : c.VisibleBounds.Y)
                .ToArray();
            var idx = Array.FindIndex(siblings, c => ReferenceEquals(c, box));
            if (idx < 0)
            {
                continue;
            }

            var outer = ReferenceEquals(parent, placement.Root) ? placement.Bounds : parent.Bounds;
            var prev  = idx > 0
                ? (horizontal ? siblings[idx - 1].VisibleBounds.Right : siblings[idx - 1].VisibleBounds.Bottom)
                : (horizontal ? outer.X : outer.Y);
            var next = idx < siblings.Length - 1
                ? (horizontal ? siblings[idx + 1].VisibleBounds.X : siblings[idx + 1].VisibleBounds.Y)
                : (horizontal ? outer.Right : outer.Bottom);
            return (prev, next);

            (LayoutBox Box, LayoutBox? Parent)? FindWithParent(LayoutBox current, LayoutBox? parentBox, string barId)
            {
                if (plan.Occurrences.TryGetValue(current.NodeId, out var occ) && occ.InfoBarId == barId &&
                    occ.NodeId == nodeId)
                {
                    return (current, parentBox);
                }

                foreach (var child in current.Children)
                {
                    var found = FindWithParent(child, current, barId);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                return null;
            }
        }

        return null;
    }

    /// <summary>获取间距热区的本地化完整标签。</summary>
    public string HandleDisplayName(StudioHandleKind kind) =>
        HandleLabel(kind, HandleValue(kind, 0, 0) ?? 0);

    /// <summary>获取当前聚焦信息栏的外部标尺几何信息（条边界、内容区边界及直接子元素边界）。</summary>
    public StudioInfoBarRuler? InfoBarRuler()
    {
        if (!IsInfoBarView || PreviewPlan is not { } plan || FocusedInfoBarId is not { } barId || !HasDraft)
        {
            return null;
        }

        var placement = plan.Layout.Placements.FirstOrDefault(item => item.Id == barId);
        if (placement is null || !placement.Bounds.HasArea)
        {
            return null;
        }

        var bar        = _activeDraft!.WorkingDefinition.FindBar(barId);
        var horizontal = bar?.Root is not ContainerNode { Layout: StackLayout { Direction: StackDirection.Vertical } };
        var children = placement.Root.Children
            .Where(child => child.Participates && child.HasArea)
            .Select(child => child.Bounds)
            .OrderBy(rect => horizontal ? rect.X : rect.Y)
            .ToArray();
        return new StudioInfoBarRuler(placement.Bounds, placement.Root.Bounds, horizontal, children);
    }

    /// <summary>Selects the object clicked in the preview, keeping the outline in step.</summary>
    public bool SelectNodeAtPreviewPoint(double xDu, double yDu)
    {
        if (NodeAtPreviewPoint(xDu, yDu) is not { } id ||
            Flatten(RootNodes).FirstOrDefault(node => node.NodeId == id) is not { } node)
        {
            return false;
        }

        _outlineSelection = [];
        SelectedNode      = node;
        OnPropertyChanged(nameof(OutlineSelection));
        return true;
    }
}
