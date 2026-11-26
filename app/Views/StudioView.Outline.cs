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
        StudioPreviewArea.PointerExited += (_, _) => SetHoveredNode(null);
        StudioPreviewArea.SizeChanged += (_, _) =>
        {
            ReportPreviewViewportMetrics();
            UpdatePreviewHighlights();
        };
    }

    private void BindOutline(StudioWorkspaceViewModel? workspace)
    {
        if (_outlineWorkspace is not null)
        {
            _outlineWorkspace.PropertyChanged -= OnOutlineWorkspaceChanged;
        }

        _outlineWorkspace = workspace;
        if (workspace is not null)
        {
            workspace.PropertyChanged += OnOutlineWorkspaceChanged;
        }

        _hoveredNodeId = null;
        UpdatePreviewHighlights();
    }

    private void OnOutlineWorkspaceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StudioWorkspaceViewModel.PreviewPlan)
            or nameof(StudioWorkspaceViewModel.SelectedNode)
            or nameof(StudioWorkspaceViewModel.PreviewBitmap) or nameof(StudioWorkspaceViewModel.IsCanvasSelected)
            or nameof(StudioWorkspaceViewModel.PreviewViewport)
            or nameof(StudioWorkspaceViewModel.DisplayedPreviewViewport)
            or nameof(StudioWorkspaceViewModel.PreviewImage))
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

    /// <summary>The displayed image's rectangle within the preview area (the image is uniformly scaled).</summary>
    private Rect? PreviewImageRect()
    {
        if (_workspace?.PreviewImage is not { } bitmap || !StudioPreviewImage.IsVisible)
        {
            return null;
        }

        var slot = StudioPreviewImage.Bounds;
        if (slot.Width <= 0 || slot.Height <= 0 || bitmap.Size.Width <= 0 || bitmap.Size.Height <= 0)
        {
            return null;
        }

        var scale = Math.Min(slot.Width / bitmap.Size.Width, slot.Height / bitmap.Size.Height);
        var size  = new Size(bitmap.Size.Width * scale, bitmap.Size.Height * scale);
        return new Rect(slot.X + (slot.Width - size.Width) / 2, slot.Y + (slot.Height - size.Height) / 2, size.Width,
            size.Height);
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

    /// <summary>
    /// With the whole layout selected: each edge's thickness, each frame bar's content box, and lines along the
    /// photo's edges, red where bar content lines up with them.
    /// </summary>
    private void DrawLayoutGuides(Rect image, Models.Rendering.Containers.DuRect canvas, double scaleX, double scaleY)
    {
        foreach (var guide in _workspace!.LayoutGuides())
        {
            var rect = new Rect(image.X + (guide.Rect.X - canvas.X) * scaleX,
                image.Y + (guide.Rect.Y - canvas.Y) * scaleY,
                guide.Rect.Width * scaleX, guide.Rect.Height * scaleY);
            var style = guide.Kind switch
            {
                StudioLayoutGuideKind.Band => "layout-band",
                StudioLayoutGuideKind.Content => "layout-content",
                StudioLayoutGuideKind.AlignedGuide => "layout-guide-aligned",
                _ => "layout-guide",
            };
            // A line has no width of its own; draw it one pixel wide (two when lit).
            var thickness = guide.Kind == StudioLayoutGuideKind.AlignedGuide ? 2 : 1;
            if (guide.Kind is StudioLayoutGuideKind.Guide or StudioLayoutGuideKind.AlignedGuide)
            {
                rect = rect.Width < 1
                    ? new Rect(rect.X - thickness / 2.0, rect.Y, thickness, rect.Height)
                    : new Rect(rect.X, rect.Y - thickness / 2.0, rect.Width, thickness);
            }

            var shape = new Rectangle
            {
                Width = Math.Max(rect.Width, 0), Height = Math.Max(rect.Height, 0), Classes = { style }
            };
            Canvas.SetLeft(shape, rect.X);
            Canvas.SetTop(shape, rect.Y);
            StudioPreviewHighlights.Children.Add(shape);
            if (guide.Label.Length == 0)
            {
                continue;
            }

            var label = new Border { Classes = { "drop-label" }, Child = new TextBlock { Text = guide.Label } };
            label.Measure(Size.Infinity);
            Canvas.SetLeft(label, rect.Center.X - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, rect.Center.Y - label.DesiredSize.Height / 2);
            StudioPreviewHighlights.Children.Add(label);
        }
    }

    private void UpdatePreviewHighlights()
    {
        StudioPreviewHighlights.Children.Clear();
        if (_workspace?.PreviewPlan is not { } plan || PreviewImageRect() is not { } image)
        {
            return;
        }

        var canvas = _workspace.DisplayedPreviewViewport ?? _workspace.PreviewViewport ?? plan.Layout.Canvas;
        if (canvas.Width <= 0 || canvas.Height <= 0)
        {
            return;
        }

        var scaleX = image.Width / canvas.Width;
        var scaleY = image.Height / canvas.Height;

        void Draw(string? nodeId, string style)
        {
            if (nodeId is null)
            {
                return;
            }

            foreach (var region in _workspace.PreviewRegions(nodeId))
            {
                var outline = new Rectangle
                {
                    Width = region.Width * scaleX, Height = region.Height * scaleY, Classes = { style }
                };
                Canvas.SetLeft(outline, image.X + (region.X - canvas.X) * scaleX);
                Canvas.SetTop(outline, image.Y + (region.Y - canvas.Y) * scaleY);
                StudioPreviewHighlights.Children.Add(outline);
            }
        }

        DrawLayoutGuides(image, canvas, scaleX, scaleY);
        var selected = _workspace.SelectedNode?.NodeId;
        Draw(selected, "preview-selected");
        // Spacing handles are for editing, which the finished photo is not for.
        foreach (var handle in _workspace.CanEditInPreview ? _workspace.PreviewHandles() : [])
        {
            var rect   = HandleViewRect(handle.Rect, image, canvas, scaleX, scaleY);
            var marker = new Rectangle { Width = rect.Width, Height = rect.Height, Classes = { "preview-handle" } };
            Canvas.SetLeft(marker, rect.X);
            Canvas.SetTop(marker, rect.Y);
            StudioPreviewHighlights.Children.Add(marker);
        }

        if (_hoveredNodeId != selected)
        {
            Draw(_hoveredNodeId, "preview-hover");
        }
    }
}
