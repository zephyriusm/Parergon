using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.Views.Studio;

/// <summary>
/// The outline's multi-selection and drag-to-move, and the preview's hover outline and click-to-select.
/// A drag only draws an indicator; the move is one command on release, and Esc cancels it.
/// </summary>
public partial class StudioView
{
    private const double                                          DragThreshold = 6;
    private       StudioNodeViewModel?                            _pressedNode;
    private       Point                                           _pressedAt;
    private       bool                                            _isDragging;
    private       Border?                                         _dropRow;
    private       Border?                                         _draggedRow;
    private       (string TargetId, StudioDropPosition Position)? _drop;
    private       string?                                         _hoveredNodeId;
    private       StudioWorkspaceViewModel?                       _outlineWorkspace;
    private       StudioLayoutPanelViewModel?                     _observedLayoutPanel;

    private TreeView StructureTree => StudioOutlinePane.StructureTree;

    private void InitializeOutline()
    {
        StructureTree.SelectionChanged += OnOutlineSelectionChanged;
        StructureTree.AddHandler(PointerPressedEvent, OnOutlinePointerPressed, RoutingStrategies.Tunnel,
            handledEventsToo: true);
        StructureTree.AddHandler(PointerMovedEvent, OnOutlinePointerMoved, RoutingStrategies.Tunnel,
            handledEventsToo: true);
        StructureTree.AddHandler(PointerReleasedEvent, OnOutlinePointerReleased, RoutingStrategies.Tunnel,
            handledEventsToo: true);
        StructureTree.AddHandler(PointerCaptureLostEvent, (_, _) => EndOutlineDrag(), RoutingStrategies.Direct);
        StructureTree.KeyDown += OnOutlineKeyDown;
        InitializePreviewDrag();
        StudioPreviewArea.PointerExited += (_, _) =>
        {
            SetHoveredNode(null);
            SetHoveredHandle(null);
        };
        StudioPreviewArea.SizeChanged += (_, _) =>
        {
            ReportPreviewViewportMetrics();
            UpdatePreviewHighlights();
        };
        StudioPreviewToolbar.SizeChanged += (_, _) => UpdatePreviewToolbarWidths();
        StudioCentreMode.SizeChanged     += (_, _) => UpdatePreviewToolbarWidths();
        StudioPreviewImage.SizeChanged   += (_, _) => UpdatePreviewHighlights();
    }

    /// <summary>根据预览工具栏剩余宽度自适应约束样片按钮最大宽度，宽窗口完整显示，窄窗口自动收缩防溢出。</summary>
    private void UpdatePreviewToolbarWidths()
    {
        var toolbarWidth = StudioPreviewToolbar.Bounds.Width;
        if (toolbarWidth <= 0d)
        {
            return;
        }

        var pad         = StudioPreviewToolbar.Padding;
        var centreWidth = StudioCentreMode.IsVisible ? StudioCentreMode.Bounds.Width : 0d;
        var splitWidth  = StudioGuidesSplitGroup.IsVisible
            ? (StudioGuidesSplitGroup.Bounds.Width > 0d ? StudioGuidesSplitGroup.Bounds.Width : 50d)
            : 0d;
        var available = toolbarWidth - pad.Left - pad.Right - centreWidth - splitWidth - 16d;
        StudioSamplePhotoButton.MaxWidth = Math.Max(96d, available);
    }

    private void BindOutline(StudioWorkspaceViewModel? workspace)
    {
        if (_outlineWorkspace is not null)
        {
            _outlineWorkspace.PropertyChanged -= OnOutlineWorkspaceChanged;
        }

        BindLayoutPanelObserver(null);
        _outlineWorkspace = workspace;
        if (workspace is not null)
        {
            workspace.PropertyChanged += OnOutlineWorkspaceChanged;
            BindLayoutPanelObserver(workspace.LayoutPanel);
        }

        _hoveredNodeId = null;
        _hoveredHandle = null;
        UpdatePreviewToolbarWidths();
        UpdatePreviewHighlights();
    }

    private void BindLayoutPanelObserver(StudioLayoutPanelViewModel? panel)
    {
        if (ReferenceEquals(_observedLayoutPanel, panel))
        {
            return;
        }

        if (_observedLayoutPanel is not null)
        {
            _observedLayoutPanel.PropertyChanged -= OnLayoutPanelPropertyChanged;
        }

        _observedLayoutPanel = panel;
        if (_observedLayoutPanel is not null)
        {
            _observedLayoutPanel.PropertyChanged += OnLayoutPanelPropertyChanged;
        }
    }

    private void OnLayoutPanelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StudioLayoutPanelViewModel.SelectedSide)
            or nameof(StudioLayoutPanelViewModel.TopEdge)
            or nameof(StudioLayoutPanelViewModel.RightEdge)
            or nameof(StudioLayoutPanelViewModel.BottomEdge)
            or nameof(StudioLayoutPanelViewModel.LeftEdge))
        {
            UpdatePreviewHighlights();
        }
    }

    private void OnOutlineWorkspaceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StudioWorkspaceViewModel.LayoutPanel))
        {
            BindLayoutPanelObserver(_outlineWorkspace?.LayoutPanel);
            UpdatePreviewHighlights();
            return;
        }

        if (e.PropertyName is nameof(StudioWorkspaceViewModel.PreviewPlan)
            or nameof(StudioWorkspaceViewModel.SelectedNode)
            or nameof(StudioWorkspaceViewModel.PreviewBitmap) or nameof(StudioWorkspaceViewModel.IsCanvasSelected)
            or nameof(StudioWorkspaceViewModel.PreviewViewport)
            or nameof(StudioWorkspaceViewModel.DisplayedPreviewViewport)
            or nameof(StudioWorkspaceViewModel.PreviewImage)
            or nameof(StudioWorkspaceViewModel.ShowPreviewGuides)
            or nameof(StudioWorkspaceViewModel.AnnotationDensity)
            or nameof(StudioWorkspaceViewModel.IsInfoBarView)
            or nameof(StudioWorkspaceViewModel.IsFinishedView))
        {
            UpdatePreviewHighlights();
        }
    }

    private void OnOutlineSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _workspace?.SetOutlineSelection(StructureTree.SelectedItems?.OfType<StudioNodeViewModel>() ?? []);
    }

    private void OnOutlineKeyDown(object? sender, KeyEventArgs e)
    {
        if (_workspace is null)
        {
            return;
        }

        if (e.Key == Key.Escape && _isDragging)
        {
            CancelOutlineDrag();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && _workspace.RemoveNodeCommand.CanExecute(null))
        {
            _workspace.RemoveNodeCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnOutlinePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressedNode = null;
        var properties = e.GetCurrentPoint(StructureTree).Properties;
        if (properties.IsRightButtonPressed && RowAt(e.Source)?.DataContext is StudioNodeViewModel clicked
                                            && StructureTree.SelectedItems?.Contains(clicked) != true)
        {
            // The menu acts on what was right-clicked, unless it is already part of the selection.
            StructureTree.SelectedItem = clicked;
            return;
        }

        if (!properties.IsLeftButtonPressed)
        {
            return;
        }

        if (RowAt(e.Source) is { DataContext: StudioNodeViewModel { IsRoot: false } node })
        {
            _pressedNode = node;
            _pressedAt   = e.GetPosition(StructureTree);
        }
    }

    private void OnOutlinePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedNode is null || _workspace is null)
        {
            return;
        }

        var point = e.GetPosition(StructureTree);
        if (!_isDragging)
        {
            if (Math.Abs(point.X - _pressedAt.X) < DragThreshold && Math.Abs(point.Y - _pressedAt.Y) < DragThreshold)
            {
                return;
            }

            _isDragging = true;
            e.Pointer.Capture(StructureTree);
            _draggedRow = RowFor(_pressedNode);
            _draggedRow?.Classes.Add("dragging");
            StructureTree.Focus();
        }

        UpdateDropTarget(point);
        e.Handled = true;
    }

    private void OnOutlinePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging)
        {
            _pressedNode = null;
            return;
        }

        var source = _pressedNode;
        var drop   = _drop;
        e.Pointer.Capture(null);
        EndOutlineDrag();
        e.Handled = true;
        if (source is not null && drop is { } target)
        {
            _workspace?.DropNode(source.NodeId, target.TargetId, target.Position);
        }
    }

    /// <summary>Top and bottom quarters insert beside the row; the middle of a container drops into it.</summary>
    private void UpdateDropTarget(Point point)
    {
        SetDropRow(null, null);
        _drop = null;
        if (_workspace is null || _pressedNode is null)
        {
            return;
        }

        var row = StructureTree.GetInputElementsAt(point).OfType<Visual>().Select(RowAt)
            .FirstOrDefault(found => found is not null);
        if (row?.DataContext is not StudioNodeViewModel target)
        {
            return;
        }

        var local    = StructureTree.TranslatePoint(point, row) ?? default;
        var fraction = row.Bounds.Height <= 0 ? 0.5 : local.Y / row.Bounds.Height;
        var candidates = fraction < 0.25 ? new[] { StudioDropPosition.Before, StudioDropPosition.Inside }
            : fraction > 0.75 ? [StudioDropPosition.After, StudioDropPosition.Inside]
            : [StudioDropPosition.Inside, fraction < 0.5 ? StudioDropPosition.Before : StudioDropPosition.After];
        foreach (var position in candidates)
        {
            if (!_workspace.CanDropNode(_pressedNode.NodeId, target.NodeId, position))
            {
                continue;
            }

            _drop = (target.NodeId, position);
            SetDropRow(row, position);
            return;
        }
    }

    private void SetDropRow(Border? row, StudioDropPosition? position)
    {
        _dropRow?.Classes.RemoveAll(["drop-before", "drop-after", "drop-inside"]);
        _dropRow = row;
        if (row is not null && position is { } value)
        {
            row.Classes.Add(value switch
            {
                StudioDropPosition.Before => "drop-before",
                StudioDropPosition.After => "drop-after",
                _ => "drop-inside",
            });
        }
    }

    private void CancelOutlineDrag()
    {
        _drop = null;
        EndOutlineDrag();
    }

    private void EndOutlineDrag()
    {
        SetDropRow(null, null);
        _draggedRow?.Classes.Remove("dragging");
        _draggedRow  = null;
        _isDragging  = false;
        _pressedNode = null;
        _drop        = null;
    }

    private static Border? RowAt(object? source) => source is Visual visual
        ? (visual as Border is { } self && self.Classes.Contains("outline-row")
            ? self
            : visual.GetSelfAndVisualAncestors().OfType<TreeViewItem>().FirstOrDefault() is { } item
                ? item.GetVisualDescendants().OfType<Border>().FirstOrDefault(border =>
                    border.Classes.Contains("outline-row")
                    && ReferenceEquals(border.DataContext, item.DataContext))
                : null)
        : null;

    private Border? RowFor(StudioNodeViewModel node) => StructureTree.GetVisualDescendants().OfType<Border>()
        .FirstOrDefault(border => border.Classes.Contains("outline-row") && ReferenceEquals(border.DataContext, node));

    // The preview: hover draws a dashed outline, a click selects the object under the pointer.

    private void SetHoveredNode(string? nodeId)
    {
        if (_hoveredNodeId == nodeId)
        {
            return;
        }

        _hoveredNodeId = nodeId;
        UpdatePreviewHighlights();
    }

    /// <summary>
    /// 基于 StudioPreviewArea 的实时可用槽位扣除 Margin 后按 Uniform 居中拟合图像矩形，
    /// 避免切换视图时因 StudioPreviewImage.Bounds 尚未重排导致辅助层滞后成迷你框。
    /// </summary>
    internal Rect? PreviewImageRect()
    {
        if (_workspace?.PreviewImage is not { } bitmap || !StudioPreviewImage.IsVisible)
        {
            return null;
        }

        var areaBounds = StudioPreviewArea.Bounds.Size;
        if (areaBounds.Width <= 0 || areaBounds.Height <= 0 || bitmap.Size.Width <= 0 || bitmap.Size.Height <= 0)
        {
            return null;
        }

        var margin = StudioPreviewImage.Margin;
        var slotW  = areaBounds.Width - margin.Left - margin.Right;
        var slotH  = areaBounds.Height - margin.Top - margin.Bottom;
        if (slotW <= 0 || slotH <= 0)
        {
            return null;
        }

        var scale = Math.Min(slotW / bitmap.Size.Width, slotH / bitmap.Size.Height);
        var size  = new Size(bitmap.Size.Width * scale, bitmap.Size.Height * scale);
        return new Rect(margin.Left + (slotW - size.Width) / 2, margin.Top + (slotH - size.Height) / 2,
            size.Width, size.Height);
    }

    private Point? PreviewPointToDu(Point point)
    {
        if (_workspace?.PreviewPlan is not { } plan || PreviewImageRect() is not { } image)
        {
            return null;
        }

        var canvas = _workspace.DisplayedPreviewViewport ?? _workspace.PreviewViewport ?? plan.Layout.Canvas;
        if (!image.Contains(point) || canvas.Width <= 0 || canvas.Height <= 0)
        {
            return null;
        }

        return new Point(canvas.X + (point.X - image.X) * canvas.Width / image.Width,
            canvas.Y + (point.Y - image.Y) * canvas.Height / image.Height);
    }

    private void UpdatePreviewHighlights()
    {
        if (_workspace?.PreviewPlan is not { } plan || PreviewImageRect() is not { } image)
        {
            StudioPreviewOverlay.UpdateSnapshot(null);
            return;
        }

        var canvas = _workspace.DisplayedPreviewViewport ?? _workspace.PreviewViewport ?? plan.Layout.Canvas;
        if (canvas.Width <= 0 || canvas.Height <= 0)
        {
            StudioPreviewOverlay.UpdateSnapshot(null);
            return;
        }

        // 切回整图时，若当前位图仍是旧信息栏裁剪帧，先清空辅助层避免过渡帧错位。
        if (_workspace.IsFinishedView && canvas.Width < plan.Layout.Canvas.Width * 0.95)
        {
            StudioPreviewOverlay.UpdateSnapshot(null);
            return;
        }

        var selectedId      = _workspace.SelectedNode?.NodeId;
        var selectedRegions = selectedId is null ? [] : _workspace.PreviewRegions(selectedId);
        var infoRuler       = _workspace.InfoBarRuler();
        var horizontal      = infoRuler?.IsHorizontal ?? true;
        var hasHover        = _hoveredNodeId is not null;
        var hoveredRegions  = hasHover ? _workspace.PreviewRegions(_hoveredNodeId!) : [];
        var hoveredName     = hasHover ? _workspace.NodeDisplayName(_hoveredNodeId!) : "";
        var hoveredSize     = hasHover ? _workspace.MeasureNodeSize(_hoveredNodeId!) : null;
        var hoveredNeighbor = hasHover ? _workspace.NodeNeighborSpan(_hoveredNodeId!, horizontal) : null;
        var selectedNeighbor = selectedId is not null ? _workspace.NodeNeighborSpan(selectedId, horizontal) : null;
        var selectedSize    = selectedId is null ? null : _workspace.MeasureNodeSize(selectedId);
        var hoveredHandleText = _hoveredHandle is { } handle ? _workspace.HandleDisplayName(handle.Kind) : "";

        var snapshot = new StudioPreviewOverlaySnapshot(
            ImageRect: image,
            ViewportDu: canvas,
            Density: _workspace.AnnotationDensity,
            IsInfoBarView: _workspace.IsInfoBarView,
            IsCanvasSelected: _workspace.IsCanvasSelected,
            SelectedRegions: selectedRegions,
            SelectedName: _workspace.SelectedNodeDisplayName,
            SelectedSizeDu: selectedSize,
            SelectedNeighborSpan: selectedNeighbor,
            HoveredRegions: hoveredRegions,
            HoveredName: hoveredName,
            HoveredSizeDu: hoveredSize,
            HoveredNeighborSpan: hoveredNeighbor,
            IsHoveringSelectedNode: hasHover && _hoveredNodeId == selectedId,
            HoveredHandle: _hoveredHandle,
            HoveredHandleText: hoveredHandleText,
            InfoBarRuler: infoRuler,
            LayoutGuides: _workspace.LayoutGuides(),
            CanvasBounds: plan.Layout.Canvas,
            HighlightSide: _workspace.LayoutPanel?.SelectedSide,
            SelectedNodeId: selectedId,
            SelectedHasBorder: selectedId is not null && _workspace.HasVisibleBorder(selectedId),
            HoveredHasBorder: hasHover && _workspace.HasVisibleBorder(_hoveredNodeId!));
        StudioPreviewOverlay.UpdateSnapshot(snapshot);
    }
}
