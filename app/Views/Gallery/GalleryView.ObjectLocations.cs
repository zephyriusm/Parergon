using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Gallery;

namespace Parergon.App.Views.Gallery;

public partial class GalleryView
{
    /// <summary>外扩距离（4px 呼吸留白 + 1px 细描边），避免定位边框压住文字或 Logo 边缘。</summary>
    internal const double HighlightOutset = 5d;

    private GalleryWorkspaceViewModel? _objectLocationWorkspace;
    private CapabilityTarget?          _hoveredObjectTarget;
    private CapabilityTarget?          _locatedObjectTarget;
    private IPointer?                  _objectClickPointer;
    private Point                      _objectClickStart;
    private bool                       _objectClickMoved;

    private void BindObjectLocations()
    {
        UnbindObjectLocations();
        _objectLocationWorkspace = DataContext as GalleryWorkspaceViewModel;
        if (_objectLocationWorkspace is not null)
        {
            _objectLocationWorkspace.PropertyChanged += OnObjectLocationWorkspaceChanged;
        }
    }

    private void UnbindObjectLocations()
    {
        if (_objectLocationWorkspace is not null)
        {
            _objectLocationWorkspace.PropertyChanged -= OnObjectLocationWorkspaceChanged;
        }

        _objectLocationWorkspace = null;
        ClearObjectLocations();
    }

    private void ClearObjectLocations()
    {
        _hoveredObjectTarget = null;
        _locatedObjectTarget = null;
        ResetObjectClick();
        GalleryObjectHighlightLayer.Children.Clear();
        UpdateLocatedCardClasses();
    }

    private void OnObjectLocationWorkspaceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GalleryWorkspaceViewModel.PreviewPlan) &&
            _objectLocationWorkspace?.PreviewPlan is null)
        {
            ResetObjectClick();
        }

        if (e.PropertyName == nameof(GalleryWorkspaceViewModel.ObjectCards))
        {
            _hoveredObjectTarget = null;
            if (!_objectLocationWorkspace!.ObjectCards.Any(card => card.Target == _locatedObjectTarget))
            {
                _locatedObjectTarget = null;
            }

            UpdateLocatedCardClasses();
        }

        if (e.PropertyName is nameof(GalleryWorkspaceViewModel.PreviewPlan)
            or nameof(GalleryWorkspaceViewModel.ObjectCards))
        {
            UpdateObjectLocationHighlights();
        }
    }

    internal void ShowObjectLocation(GalleryObjectCardViewModel card)
    {
        if (_objectLocationWorkspace?.ObjectCards.Any(item =>
                ReferenceEquals(item, card) || item.Rows.Contains(card)) != true)
        {
            return;
        }

        _hoveredObjectTarget = card.Target;
        UpdateObjectLocationHighlights();
    }

    internal void HideObjectLocation(GalleryObjectCardViewModel card)
    {
        if (_hoveredObjectTarget != card.Target)
        {
            return;
        }

        _hoveredObjectTarget = null;
        UpdateObjectLocationHighlights();
    }

    internal void ShowTargetLocation(CapabilityTarget target)
    {
        if (_objectLocationWorkspace?.ObjectCardGroups.Any(group =>
                group.PlacementAnchorField?.Field.Target == target) != true)
        {
            return;
        }

        _hoveredObjectTarget = target;
        UpdateObjectLocationHighlights();
    }

    internal void HideTargetLocation(CapabilityTarget target)
    {
        if (_hoveredObjectTarget != target)
        {
            return;
        }

        _hoveredObjectTarget = null;
        UpdateObjectLocationHighlights();
    }

    private void UpdateObjectLocationHighlights()
    {
        GalleryObjectHighlightLayer.Children.Clear();
        var target = _hoveredObjectTarget;
        if (target is null || _objectLocationWorkspace?.PreviewPlan is not { } plan ||
            _previewViewModel?.PreviewBitmap is null)
        {
            return;
        }

        var transform = _previewViewportTransformCalculator.Calculate(_previewViewportState,
            PreviewViewport.Bounds.Size, GetPreviewCanvasPixelSize(), PreviewRenderScaling);
        if (!transform.IsValid)
        {
            return;
        }

        var scale = plan.OutputContext.PixelsPerDu * transform.EffectiveScale;
        foreach (var bounds in GalleryPreviewObjectLocator.GetRegions(plan, target))
        {
            var outline = new Border
            {
                Width   = bounds.Width * scale + HighlightOutset * 2,
                Height  = bounds.Height * scale + HighlightOutset * 2,
                Classes = { "gallery-object-highlight" },
            };
            Canvas.SetLeft(outline, bounds.X * scale + transform.OffsetX - HighlightOutset);
            Canvas.SetTop(outline, bounds.Y * scale + transform.OffsetY - HighlightOutset);
            GalleryObjectHighlightLayer.Children.Add(outline);
        }
    }

    private void UpdateLocatedCardClasses()
    {
        foreach (var view in this.GetVisualDescendants().OfType<GalleryObjectCardView>())
        {
            RefreshObjectCardLocation(view);
        }
    }

    internal void RefreshObjectCardLocation(GalleryObjectCardView view) =>
        view.Classes.Set("located",
            view.DataContext is GalleryObjectCardViewModel card && card.Target == _locatedObjectTarget);

    private bool LocateObject(Point viewportPoint)
    {
        if (!IsInsidePreviewViewport(viewportPoint) || _objectLocationWorkspace?.PreviewPlan is not { } plan ||
            _previewViewModel?.PreviewBitmap is null)
        {
            return false;
        }

        var transform = _previewViewportTransformCalculator.Calculate(_previewViewportState,
            PreviewViewport.Bounds.Size, GetPreviewCanvasPixelSize(), PreviewRenderScaling);
        if (!transform.IsValid)
        {
            return false;
        }

        var scale = transform.EffectiveScale * plan.OutputContext.PixelsPerDu;
        var target = GalleryPreviewObjectLocator.HitTest(plan,
            _objectLocationWorkspace.ObjectCards.Select(card => card.Target),
            (viewportPoint.X - transform.OffsetX) / scale, (viewportPoint.Y - transform.OffsetY) / scale);
        _locatedObjectTarget = target;
        _hoveredObjectTarget = null;
        var card = _objectLocationWorkspace.ObjectCards.FirstOrDefault(card => card.Target == target);
        if (card is not null)
        {
            _objectLocationWorkspace.SelectedInspectorTabIndex = 0;
            card.IsExpanded                                    = true;
            Dispatcher.UIThread.Post(() =>
            {
                if (_locatedObjectTarget != card.Target || _objectLocationWorkspace?.ObjectCards.Contains(card) != true)
                {
                    return;
                }

                GalleryEffectsScroll.UpdateLayout();
                UpdateLocatedCardClasses();
                var view = this.GetVisualDescendants().OfType<GalleryObjectCardView>()
                    .FirstOrDefault(view => ReferenceEquals(view.DataContext, card));
                if (view?.FindControl<Control>("GalleryObjectHeader") is { } header)
                {
                    ScrollObjectHeaderIntoView(header);
                }
            }, DispatcherPriority.Background);
        }

        UpdateLocatedCardClasses();
        UpdateObjectLocationHighlights();
        return card is not null;
    }

    private void ScrollObjectHeaderIntoView(Control header)
    {
        if (header.TranslatePoint(default, GalleryEffectsScroll) is not { } origin)
        {
            return;
        }

        var scroll = GalleryEffectsScroll;
        if (origin.Y >= 0 && origin.Y + header.Bounds.Height <= scroll.Viewport.Height)
        {
            return;
        }

        var offset = Math.Clamp(scroll.Offset.Y + origin.Y - 12, 0,
            Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        scroll.Offset = new Vector(scroll.Offset.X, offset);
    }

    private void BeginObjectClick(PointerPressedEventArgs e)
    {
        if (_objectLocationWorkspace?.PreviewPlan is null || _previewViewModel?.PreviewBitmap is null)
        {
            return;
        }

        _objectClickPointer = e.Pointer;
        _objectClickStart   = e.GetPosition(PreviewViewport);
        _objectClickMoved   = false;
    }

    private void TrackObjectClick(PointerEventArgs e)
    {
        if (ReferenceEquals(_objectClickPointer, e.Pointer) && !IsObjectClickNearStart(e.GetPosition(PreviewViewport)))
        {
            _objectClickMoved = true;
        }
    }

    private void FinishObjectClick(PointerReleasedEventArgs e)
    {
        var click = ReferenceEquals(_objectClickPointer, e.Pointer) && !_objectClickMoved &&
                    e.InitialPressMouseButton == MouseButton.Left
                    && IsObjectClickNearStart(e.GetPosition(PreviewViewport));
        ResetObjectClick();
        if (click && LocateObject(e.GetPosition(PreviewViewport)))
        {
            e.Handled = true;
        }
    }

    private void OnPreviewViewportPointerExited(object? sender, PointerEventArgs e)
    {
        if (ReferenceEquals(_objectClickPointer, e.Pointer))
        {
            _objectClickMoved = true;
        }
    }

    private void ResetObjectClick()
    {
        _objectClickPointer = null;
        _objectClickMoved   = false;
    }

    private bool IsObjectClickNearStart(Point point)
    {
        var dx = point.X - _objectClickStart.X;
        var dy = point.Y - _objectClickStart.Y;
        return dx * dx + dy * dy <= 16;
    }
}
