using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

/// <summary>
/// The outline's multi-selection and drag-to-move, and the preview's hover outline and click-to-select.
/// A drag only draws an indicator; the move is one command on release, and Esc cancels it.
/// </summary>
public partial class StudioView {
    private const double DragThreshold = 6;
    private StudioNodeViewModel? _pressedNode;
    private Point _pressedAt;
    private bool _isDragging;
    private Border? _dropRow;
    private Border? _draggedRow;
    private (string TargetId, StudioDropPosition Position)? _drop;
    private string? _hoveredNodeId;
    private StudioWorkspaceViewModel? _outlineWorkspace;

    private void InitializeOutline() {
        StudioStructureTree.SelectionChanged += OnOutlineSelectionChanged;
        StudioStructureTree.AddHandler(PointerPressedEvent, OnOutlinePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        StudioStructureTree.AddHandler(PointerMovedEvent, OnOutlinePointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        StudioStructureTree.AddHandler(PointerReleasedEvent, OnOutlinePointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        StudioStructureTree.AddHandler(PointerCaptureLostEvent, (_, _) => EndOutlineDrag(), RoutingStrategies.Direct);
        StudioStructureTree.KeyDown += OnOutlineKeyDown;
        StudioPreviewArea.PointerMoved += OnPreviewPointerMoved;
        StudioPreviewArea.PointerExited += (_, _) => SetHoveredNode(null);
        StudioPreviewArea.PointerReleased += OnPreviewPointerReleased;
        StudioPreviewArea.SizeChanged += (_, _) => UpdatePreviewHighlights();
    }

    private void BindOutline(StudioWorkspaceViewModel? workspace) {
        if (_outlineWorkspace is not null) _outlineWorkspace.PropertyChanged -= OnOutlineWorkspaceChanged;
        _outlineWorkspace = workspace;
        if (workspace is not null) workspace.PropertyChanged += OnOutlineWorkspaceChanged;
        _hoveredNodeId = null;
        UpdatePreviewHighlights();
    }

    private void OnOutlineWorkspaceChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName is nameof(StudioWorkspaceViewModel.PreviewPlan) or nameof(StudioWorkspaceViewModel.SelectedNode)
            or nameof(StudioWorkspaceViewModel.PreviewBitmap)) UpdatePreviewHighlights();
    }

    private void OnOutlineSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        _workspace?.SetOutlineSelection(StudioStructureTree.SelectedItems?.OfType<StudioNodeViewModel>() ?? []);
    }

    private void OnOutlineKeyDown(object? sender, KeyEventArgs e) {
        if (_workspace is null) return;
        if (e.Key == Key.Escape && _isDragging) {
            CancelOutlineDrag();
            e.Handled = true;
        } else if (e.Key == Key.Delete && _workspace.RemoveNodeCommand.CanExecute(null)) {
            _workspace.RemoveNodeCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnOutlinePointerPressed(object? sender, PointerPressedEventArgs e) {
        _pressedNode = null;
        var properties = e.GetCurrentPoint(StudioStructureTree).Properties;
        if (properties.IsRightButtonPressed && RowAt(e.Source)?.DataContext is StudioNodeViewModel clicked
            && StudioStructureTree.SelectedItems?.Contains(clicked) != true) {
            // The menu acts on what was right-clicked, unless it is already part of the selection.
            StudioStructureTree.SelectedItem = clicked;
            return;
        }
        if (!properties.IsLeftButtonPressed) return;
        if (RowAt(e.Source) is { DataContext: StudioNodeViewModel { IsRoot: false } node }) {
            _pressedNode = node;
            _pressedAt = e.GetPosition(StudioStructureTree);
        }
    }

    private void OnOutlinePointerMoved(object? sender, PointerEventArgs e) {
        if (_pressedNode is null || _workspace is null) return;
        var point = e.GetPosition(StudioStructureTree);
        if (!_isDragging) {
            if (Math.Abs(point.X - _pressedAt.X) < DragThreshold && Math.Abs(point.Y - _pressedAt.Y) < DragThreshold) return;
            _isDragging = true;
            e.Pointer.Capture(StudioStructureTree);
            _draggedRow = RowFor(_pressedNode);
            _draggedRow?.Classes.Add("dragging");
            StudioStructureTree.Focus();
        }
        UpdateDropTarget(point);
        e.Handled = true;
    }

    private void OnOutlinePointerReleased(object? sender, PointerReleasedEventArgs e) {
        if (!_isDragging) {
            _pressedNode = null;
            return;
        }
        var source = _pressedNode;
        var drop = _drop;
        e.Pointer.Capture(null);
        EndOutlineDrag();
        e.Handled = true;
        if (source is not null && drop is { } target) _workspace?.DropNode(source.NodeId, target.TargetId, target.Position);
    }

    /// <summary>Top and bottom quarters insert beside the row; the middle of a container drops into it.</summary>
    private void UpdateDropTarget(Point point) {
        SetDropRow(null, null);
        _drop = null;
        if (_workspace is null || _pressedNode is null) return;
        var row = StudioStructureTree.GetInputElementsAt(point).OfType<Visual>().Select(RowAt).FirstOrDefault(found => found is not null);
        if (row?.DataContext is not StudioNodeViewModel target) return;
        var local = StudioStructureTree.TranslatePoint(point, row) ?? default;
        var fraction = row.Bounds.Height <= 0 ? 0.5 : local.Y / row.Bounds.Height;
        var candidates = fraction < 0.25 ? new[] { StudioDropPosition.Before, StudioDropPosition.Inside }
            : fraction > 0.75 ? [StudioDropPosition.After, StudioDropPosition.Inside]
            : [StudioDropPosition.Inside, fraction < 0.5 ? StudioDropPosition.Before : StudioDropPosition.After];
        foreach (var position in candidates) {
            if (!_workspace.CanDropNode(_pressedNode.NodeId, target.NodeId, position)) continue;
            _drop = (target.NodeId, position);
            SetDropRow(row, position);
            return;
        }
    }

    private void SetDropRow(Border? row, StudioDropPosition? position) {
        _dropRow?.Classes.RemoveAll(["drop-before", "drop-after", "drop-inside"]);
        _dropRow = row;
        if (row is not null && position is { } value) row.Classes.Add(value switch {
            StudioDropPosition.Before => "drop-before", StudioDropPosition.After => "drop-after", _ => "drop-inside",
        });
    }

    private void CancelOutlineDrag() {
        _drop = null;
        EndOutlineDrag();
    }

    private void EndOutlineDrag() {
        SetDropRow(null, null);
        _draggedRow?.Classes.Remove("dragging");
        _draggedRow = null;
        _isDragging = false;
        _pressedNode = null;
        _drop = null;
    }

    private static Border? RowAt(object? source) => source is Visual visual
        ? (visual as Border is { } self && self.Classes.Contains("outline-row") ? self
            : visual.GetSelfAndVisualAncestors().OfType<TreeViewItem>().FirstOrDefault() is { } item
                ? item.GetVisualDescendants().OfType<Border>().FirstOrDefault(border => border.Classes.Contains("outline-row")
                    && ReferenceEquals(border.DataContext, item.DataContext))
                : null)
        : null;

    private Border? RowFor(StudioNodeViewModel node) => StudioStructureTree.GetVisualDescendants().OfType<Border>()
        .FirstOrDefault(border => border.Classes.Contains("outline-row") && ReferenceEquals(border.DataContext, node));

    // The preview: hover draws a dashed outline, a click selects the object under the pointer.

    private void OnPreviewPointerMoved(object? sender, PointerEventArgs e) =>
        SetHoveredNode(PreviewPointToDu(e.GetPosition(StudioPreviewArea)) is { } du ? _workspace?.NodeAtPreviewPoint(du.X, du.Y) : null);

    private void OnPreviewPointerReleased(object? sender, PointerReleasedEventArgs e) {
        if (e.InitialPressMouseButton != MouseButton.Left || _workspace is null) return;
        if (PreviewPointToDu(e.GetPosition(StudioPreviewArea)) is { } du && _workspace.SelectNodeAtPreviewPoint(du.X, du.Y)) e.Handled = true;
    }

    private void SetHoveredNode(string? nodeId) {
        if (_hoveredNodeId == nodeId) return;
        _hoveredNodeId = nodeId;
        UpdatePreviewHighlights();
    }

    /// <summary>The displayed image's rectangle within the preview area (the image is uniformly scaled).</summary>
    private Rect? PreviewImageRect() {
        if (_workspace?.PreviewBitmap is not { } bitmap || !StudioPreviewImage.IsVisible) return null;
        var slot = StudioPreviewImage.Bounds;
        if (slot.Width <= 0 || slot.Height <= 0 || bitmap.Size.Width <= 0 || bitmap.Size.Height <= 0) return null;
        var scale = Math.Min(slot.Width / bitmap.Size.Width, slot.Height / bitmap.Size.Height);
        var size = new Size(bitmap.Size.Width * scale, bitmap.Size.Height * scale);
        return new Rect(slot.X + (slot.Width - size.Width) / 2, slot.Y + (slot.Height - size.Height) / 2, size.Width, size.Height);
    }

    private Point? PreviewPointToDu(Point point) {
        if (_workspace?.PreviewPlan is not { } plan || PreviewImageRect() is not { } image) return null;
        var canvas = plan.Layout.Canvas;
        if (!image.Contains(point) || canvas.Width <= 0 || canvas.Height <= 0) return null;
        return new Point(canvas.X + (point.X - image.X) * canvas.Width / image.Width, canvas.Y + (point.Y - image.Y) * canvas.Height / image.Height);
    }

    private void UpdatePreviewHighlights() {
        StudioPreviewHighlights.Children.Clear();
        if (_workspace?.PreviewPlan is not { } plan || PreviewImageRect() is not { } image) return;
        var canvas = plan.Layout.Canvas;
        if (canvas.Width <= 0 || canvas.Height <= 0) return;
        var scaleX = image.Width / canvas.Width;
        var scaleY = image.Height / canvas.Height;
        void Draw(string? nodeId, string style) {
            if (nodeId is null) return;
            foreach (var region in _workspace.PreviewRegions(nodeId)) {
                var outline = new Rectangle { Width = region.Width * scaleX, Height = region.Height * scaleY, Classes = { style } };
                Canvas.SetLeft(outline, image.X + (region.X - canvas.X) * scaleX);
                Canvas.SetTop(outline, image.Y + (region.Y - canvas.Y) * scaleY);
                StudioPreviewHighlights.Children.Add(outline);
            }
        }
        var selected = _workspace.SelectedNode?.NodeId;
        Draw(selected, "preview-selected");
        if (_hoveredNodeId != selected) Draw(_hoveredNodeId, "preview-hover");
    }
}
