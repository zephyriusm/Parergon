using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.Views.Studio;

/// <summary>
/// Dragging in the preview. A spacing handle of the selected stack changes its gap or padding; an object moves
/// by order and container (Alt keeps it beside its neighbours); an info bar's background moves the whole bar.
/// Only indicators are drawn while dragging; releasing commits one edit and Esc cancels.
/// </summary>
public partial class StudioView
{
    private const double MinimumHandlePixels = 8;

    private enum PreviewDragMode
    {
        None,
        Pending,
        Handle,
        Node,
        Placement
    }

    private PreviewDragMode      _previewDrag;
    private Point                _previewPressedAt;
    private Point                _previewPressedDu;
    private string?              _previewDragNode;
    private string?              _previewDragPlacement;
    private StudioPreviewHandle? _previewDragHandle;
    private StudioPreviewHandle? _hoveredHandle;
    private StudioPreviewDrop?   _previewDrop;
    private StudioPlacementDrop? _placementDrop;
    private double?              _handleValue;

    private void InitializePreviewDrag()
    {
        StudioPreviewArea.PointerPressed  += OnPreviewPointerPressed;
        StudioPreviewArea.PointerMoved    += OnPreviewPointerMoved;
        StudioPreviewArea.PointerReleased += OnPreviewPointerReleased;
        StudioPreviewArea.PointerCaptureLost += (_, _) =>
        {
            if (_previewDrag != PreviewDragMode.None)
            {
                CancelPreviewDrag();
            }
        };
        StudioPreviewArea.KeyDown += OnPreviewKeyDown;
    }

    private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // The finished photo is for looking only; objects are clicked and dragged in the info bar.
        if (_workspace is not { CanEditInPreview: true } ||
            !e.GetCurrentPoint(StudioPreviewArea).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetPosition(StudioPreviewArea);
        if (PreviewPointToDu(point) is not { } du)
        {
            return;
        }

        StudioPreviewArea.Focus();
        _previewPressedAt     = point;
        _previewPressedDu     = du;
        _previewDragHandle    = HandleAt(point);
        _previewDragNode      = _workspace.NodeAtPreviewPoint(du.X, du.Y);
        // A whole bar is moved in the whole layout, not by dragging inside its own close-up.
        _previewDragPlacement = null;
        _previewDrag          = PreviewDragMode.Pending;
        e.Pointer.Capture(StudioPreviewArea);
    }

    private void OnPreviewPointerMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetPosition(StudioPreviewArea);
        var du    = PreviewPointToDu(point);
        if (_previewDrag == PreviewDragMode.None)
        {
            var canEdit = _workspace is { CanEditInPreview: true };
            SetHoveredHandle(canEdit ? HandleAt(point) : null);
            SetHoveredNode(du is { } hover && canEdit
                ? _workspace!.NodeAtPreviewPoint(hover.X, hover.Y)
                : null);
            return;
        }

        if (_workspace is null)
        {
            return;
        }

        if (_previewDrag == PreviewDragMode.Pending)
        {
            if (Math.Abs(point.X - _previewPressedAt.X) < DragThreshold &&
                Math.Abs(point.Y - _previewPressedAt.Y) < DragThreshold)
            {
                return;
            }

            var root = _previewDragNode is { } id && _workspace.RootNodes.Any(node => node.NodeId == id);
            _previewDrag = _previewDragHandle is not null ? PreviewDragMode.Handle
                : _previewDragNode is not null && !root ? PreviewDragMode.Node
                : _previewDragPlacement is not null ? PreviewDragMode.Placement : PreviewDragMode.None;
            if (_previewDrag == PreviewDragMode.None)
            {
                return;
            }

            SetHoveredNode(null);
            SetHoveredHandle(null);
        }

        var current = du ?? UnclampedDu(point);
        if (current is null)
        {
            return;
        }

        var (dx, dy) = (current.Value.X - _previewPressedDu.X, current.Value.Y - _previewPressedDu.Y);
        string? label = null;
        switch (_previewDrag)
        {
            case PreviewDragMode.Handle:
                _handleValue = _workspace.HandleValue(_previewDragHandle!.Kind, dx, dy);
                if (_handleValue is { } value)
                {
                    label = _workspace.HandleLabel(_previewDragHandle.Kind, value);
                }

                break;
            case PreviewDragMode.Node:
                _previewDrop = du is { } inside
                    ? _workspace.PlanPreviewDrop(_previewDragNode!, inside.X, inside.Y,
                        (e.KeyModifiers & KeyModifiers.Alt) != 0)
                    : null;
                if (_previewDrop is not null)
                {
                    label = _workspace.PreviewDropLabel(_previewDrop);
                }

                MarkOutlineDrop(_previewDrop);
                break;
            case PreviewDragMode.Placement:
                _placementDrop =
                    _workspace.PlanPlacementDrop(_previewDragPlacement!, dx, dy, current.Value.X, current.Value.Y);
                if (_placementDrop is not null)
                {
                    label = _workspace.PlacementDropLabel(_placementDrop);
                }

                break;
        }

        DrawPreviewDrag(point, label);
        e.Handled = true;
    }

    private void OnPreviewPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_workspace is null || e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        var mode = _previewDrag;
        var (node, drop, placementDrop, handle, value) = (_previewDragNode, _previewDrop, _placementDrop,
            _previewDragHandle, _handleValue);
        e.Pointer.Capture(null);
        EndPreviewDrag();
        e.Handled = true;
        switch (mode)
        {
            case PreviewDragMode.Pending:
                // A click without a drag selects what is under the pointer.
                if (PreviewPointToDu(e.GetPosition(StudioPreviewArea)) is { } du)
                {
                    _workspace.SelectNodeAtPreviewPoint(du.X, du.Y);
                }

                break;
            case PreviewDragMode.Handle when handle is not null && value is { } amount:
                _workspace.ApplyHandle(handle.Kind, amount);
                break;
            case PreviewDragMode.Node when node is not null && drop is not null:
                _workspace.ApplyPreviewDrop(node, drop);
                break;
            case PreviewDragMode.Placement when placementDrop is not null:
                _workspace.ApplyPlacementDrop(placementDrop);
                break;
        }
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_workspace is null)
        {
            return;
        }

        if (e.Key == Key.Escape && _previewDrag != PreviewDragMode.None)
        {
            CancelPreviewDrag();
            e.Handled = true;
            return;
        }

        var step = (e.KeyModifiers & KeyModifiers.Shift) != 0 ? 10 : 1;
        var (dx, dy) = e.Key switch
        {
            Key.Left => (-step, 0),
            Key.Right => (step, 0),
            Key.Up => (0, -step),
            Key.Down => (0, step),
            _ => (0, 0)
        };
        if ((dx, dy) != (0, 0) && _workspace.NudgeOverlay(dx, dy))
        {
            e.Handled = true;
        }
    }

    private void CancelPreviewDrag()
    {
        EndPreviewDrag();
        UpdatePreviewHighlights();
    }

    private void EndPreviewDrag()
    {
        _previewDrag       = PreviewDragMode.None;
        _previewDrop       = null;
        _placementDrop     = null;
        _previewDragHandle = null;
        _handleValue       = null;
        StudioPreviewDragLayer.Children.Clear();
        SetDropRow(null, null);
    }

    /// <summary>The outline marks the same landing spot as the preview.</summary>
    private void MarkOutlineDrop(StudioPreviewDrop? drop)
    {
        if (drop is null || _workspace is null)
        {
            SetDropRow(null, null);
            return;
        }

        var target = AllOutlineNodes(_workspace.RootNodes).FirstOrDefault(node => node.NodeId == drop.TargetNodeId);
        SetDropRow(target is null ? null : RowFor(target), drop.Kind switch
        {
            StudioPreviewDropKind.Before => StudioDropPosition.Before,
            StudioPreviewDropKind.After => StudioDropPosition.After,
            _ => StudioDropPosition.Inside,
        });
    }

    private static IEnumerable<StudioNodeViewModel> AllOutlineNodes(IEnumerable<StudioNodeViewModel> nodes) =>
        nodes.SelectMany(node => new[] { node }.Concat(AllOutlineNodes(node.Children)));

    private void DrawPreviewDrag(Point pointer, string? label)
    {
        StudioPreviewDragLayer.Children.Clear();
        if (_workspace?.PreviewPlan is not { } plan || PreviewImageRect() is not { } image)
        {
            return;
        }

        var canvas = _workspace.DisplayedPreviewViewport ?? _workspace.PreviewViewport ?? plan.Layout.Canvas;
        var (scaleX, scaleY) = (image.Width / canvas.Width, image.Height / canvas.Height);

        Rect View(DuRect rect) => new(image.X + (rect.X - canvas.X) * scaleX, image.Y + (rect.Y - canvas.Y) * scaleY,
            rect.Width * scaleX, rect.Height * scaleY);

        void Add(Rect rect, string style)
        {
            var shape = new Rectangle
            {
                Width = Math.Max(rect.Width, 0), Height = Math.Max(rect.Height, 0), Classes = { style }
            };
            Canvas.SetLeft(shape, rect.X);
            Canvas.SetTop(shape, rect.Y);
            StudioPreviewDragLayer.Children.Add(shape);
        }

        if (_previewDrag == PreviewDragMode.Node && _previewDragNode is { } node)
        {
            foreach (var region in _workspace.PreviewRegions(node))
            {
                Add(View(region), "drag-source");
            }

            if (_previewDrop is { } drop)
            {
                var rect = View(drop.Indicator);
                // A zero-thickness indicator is an insertion line.
                if (drop.IsLine)
                {
                    rect = rect.Width < 1
                        ? new Rect(rect.X - 1.5, rect.Y, 3, rect.Height)
                        : new Rect(rect.X, rect.Y - 1.5, rect.Width, 3);
                }

                Add(rect, drop.IsLine ? "drop-line" : "drop-area");
            }
        }
        else if (_previewDrag == PreviewDragMode.Placement && _placementDrop is { } placement)
        {
            Add(View(placement.Indicator), "drop-area");
        }
        else if (_previewDrag == PreviewDragMode.Handle && _previewDragHandle is { } handle)
        {
            Add(HandleViewRect(handle.Rect, image, canvas, scaleX, scaleY), "drop-area");
        }

        if (label is null)
        {
            return;
        }

        var tag = new Border { Classes = { "drop-label" }, Child = new TextBlock { Text = label } };
        Canvas.SetLeft(tag, pointer.X + 12);
        Canvas.SetTop(tag, pointer.Y + 12);
        StudioPreviewDragLayer.Children.Add(tag);
    }

    /// <summary>A handle in view pixels, at least <see cref="MinimumHandlePixels"/> thick so a zero gap can still be grabbed.</summary>
    private static Rect HandleViewRect(DuRect rect, Rect image, DuRect canvas, double scaleX, double scaleY)
    {
        var view = new Rect(image.X + (rect.X - canvas.X) * scaleX, image.Y + (rect.Y - canvas.Y) * scaleY,
            rect.Width * scaleX, rect.Height * scaleY);
        if (view.Width < MinimumHandlePixels)
        {
            view = new Rect(view.Center.X - MinimumHandlePixels / 2, view.Y, MinimumHandlePixels, view.Height);
        }

        if (view.Height < MinimumHandlePixels)
        {
            view = new Rect(view.X, view.Center.Y - MinimumHandlePixels / 2, view.Width, MinimumHandlePixels);
        }

        return view;
    }

    private StudioPreviewHandle? HandleAt(Point point)
    {
        if (_workspace?.PreviewPlan is not { } plan || PreviewImageRect() is not { } image)
        {
            return null;
        }

        var canvas = _workspace.DisplayedPreviewViewport ?? _workspace.PreviewViewport ?? plan.Layout.Canvas;
        var (scaleX, scaleY) = (image.Width / canvas.Width, image.Height / canvas.Height);
        // Gaps first: they sit between objects, padding edges along the outside.
        return _workspace.PreviewHandles().OrderBy(handle => handle.Kind == StudioHandleKind.Gap ? 0 : 1)
            .FirstOrDefault(handle => HandleViewRect(handle.Rect, image, canvas, scaleX, scaleY).Contains(point));
    }

    private void SetHoveredHandle(StudioPreviewHandle? handle)
    {
        if (Equals(_hoveredHandle, handle))
        {
            return;
        }

        _hoveredHandle = handle;
        StudioPreviewArea.Cursor = handle is null ? Cursor.Default : ResolveHandleCursor(handle.Kind);
        UpdatePreviewHighlights();
    }

    private Cursor ResolveHandleCursor(StudioHandleKind kind)
    {
        if (kind is StudioHandleKind.PaddingLeft or StudioHandleKind.PaddingRight)
        {
            return new Cursor(StandardCursorType.SizeWestEast);
        }

        if (kind is StudioHandleKind.PaddingTop or StudioHandleKind.PaddingBottom)
        {
            return new Cursor(StandardCursorType.SizeNorthSouth);
        }

        var horizontal = _workspace?.InfoBarRuler()?.IsHorizontal ?? true;
        return new Cursor(horizontal ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth);
    }

    /// <summary>A view point in canvas du even outside the image, so a bar can be dragged towards any edge.</summary>
    private Point? UnclampedDu(Point point)
    {
        if (_workspace?.PreviewPlan is not { } plan || PreviewImageRect() is not { } image)
        {
            return null;
        }

        var canvas = _workspace.DisplayedPreviewViewport ?? _workspace.PreviewViewport ?? plan.Layout.Canvas;
        return new Point(canvas.X + (point.X - image.X) * canvas.Width / image.Width,
            canvas.Y + (point.Y - image.Y) * canvas.Height / image.Height);
    }
}
