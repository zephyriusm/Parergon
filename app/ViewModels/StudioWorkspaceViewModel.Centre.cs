using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.ViewModels;

/// <summary>
/// The centre has two states. “Info bar” shows only the info bar of the selected object, large enough to click
/// and drag its objects. “Finished photo” shows the whole design on the sample photo and is for looking only;
/// the whole layout always shows it, with its guides.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    /// <summary>Blank space shown around an info bar, as a share of its shorter side, so its edges can be seen.</summary>
    private const double ViewportMargin = 0.08;

    private const double                                                   MinimumViewportMargin = 6;
    private       bool                                                     _showFinished;
    private       RelayCommand?                                            _showInfoBarViewCommand;
    private       RelayCommand?                                            _showFinishedViewCommand;
    private       (WriteableBitmap Bitmap, DuRect Viewport, IImage Image)? _croppedPreview;

    /// <summary>The info bar shown in the “Info bar” state: the one holding the selected object.</summary>
    public string? FocusedInfoBarId => IsCanvasSelected ? null : SelectedNode?.InfoBarId;

    public bool IsFinishedView => _showFinished || FocusedInfoBarId is null;
    public bool IsInfoBarView  => !IsFinishedView;

    /// <summary>Clicking and dragging in the preview edit the design only in the “Info bar” state.</summary>
    public bool CanEditInPreview => IsInfoBarView && HasDraft && CanStructureEdit;

    /// <summary>Gallery's cards for this template sit beside the finished photo.</summary>
    public bool CanShowGalleryPanel => CanShowGalleryView && IsFinishedView && HasDraft;

    public bool ShowsGalleryPanel => IsGalleryView && CanShowGalleryPanel;

    public RelayCommand ShowInfoBarViewCommand => _showInfoBarViewCommand ??=
        new RelayCommand(ShowInfoBarView, () => HasDraft && RootNodes.Count != 0);

    public RelayCommand ShowFinishedViewCommand => _showFinishedViewCommand ??= new RelayCommand(() =>
    {
        _showFinished = true;
        RefreshCentre();
    }, () => HasDraft);

    /// <summary>The part of the canvas shown, in canvas du: the whole canvas, or the focused info bar with a little room around it.</summary>
    public DuRect? PreviewViewport
    {
        get
        {
            if (PreviewPlan is not { } plan)
            {
                return null;
            }

            var canvas = plan.Layout.Canvas;
            if (IsFinishedView || plan.Layout.Placements.FirstOrDefault(item => item.Id == FocusedInfoBarId) is not
                    { } placement)
            {
                return canvas;
            }

            var bounds = placement.Bounds.Intersect(placement.Clip);
            if (!bounds.HasArea)
            {
                return canvas;
            }

            var margin = Math.Max(MinimumViewportMargin, Math.Min(bounds.Width, bounds.Height) * ViewportMargin);
            var left   = Math.Max(canvas.X, bounds.X - margin);
            var top    = Math.Max(canvas.Y, bounds.Y - margin);
            var right  = Math.Min(canvas.Right, bounds.Right + margin);
            var bottom = Math.Min(canvas.Bottom, bounds.Bottom + margin);
            return new DuRect(left, top, right - left, bottom - top);
        }
    }

    /// <summary>What the centre shows: the rendered picture, or the part of it inside <see cref="PreviewViewport"/>.</summary>
    public IImage? PreviewImage
    {
        get
        {
            if (PreviewBitmap is not { } bitmap || PreviewPlan is not { } plan || PreviewViewport is not { } viewport)
            {
                return PreviewBitmap;
            }

            var canvas = plan.Layout.Canvas;
            if (viewport == canvas || canvas.Width <= 0 || canvas.Height <= 0)
            {
                return bitmap;
            }

            if (_croppedPreview is { } cached && ReferenceEquals(cached.Bitmap, bitmap) && cached.Viewport == viewport)
            {
                return cached.Image;
            }

            var (scaleX, scaleY) = (bitmap.PixelSize.Width / canvas.Width, bitmap.PixelSize.Height / canvas.Height);
            var    x      = (int)Math.Floor((viewport.X - canvas.X) * scaleX);
            var    y      = (int)Math.Floor((viewport.Y - canvas.Y) * scaleY);
            var    width  = Math.Clamp((int)Math.Ceiling(viewport.Width * scaleX), 1, bitmap.PixelSize.Width - x);
            var    height = Math.Clamp((int)Math.Ceiling(viewport.Height * scaleY), 1, bitmap.PixelSize.Height - y);
            // A cropped bitmap disposes its source with itself, so it is never disposed here; the source is owned by the preview.
            IImage image  = new CroppedBitmap(bitmap, new PixelRect(x, y, width, height));
            _croppedPreview = (bitmap, viewport, image);
            return image;
        }
    }

    private void ShowInfoBarView()
    {
        _showFinished = false;
        if (FocusedInfoBarId is null && RootNodes.Count != 0)
        {
            SelectedNode = RootNodes[0];
        }

        RefreshCentre();
    }

    /// <summary>Selecting an object shows its info bar; selecting the whole layout shows the finished photo.</summary>
    private void FollowSelectionInCentre()
    {
        if (SelectedNode is not null)
        {
            _showFinished = false;
        }

        RefreshCentre();
    }

    private void RefreshCentre()
    {
        // Gallery cards and their trial edits belong to the finished photo; the info bar shows the design itself.
        if (IsInfoBarView && IsGalleryView)
        {
            IsGalleryView = false;
        }

        foreach (var name in new[]
                 {
                     nameof(FocusedInfoBarId), nameof(IsFinishedView), nameof(IsInfoBarView),
                     nameof(CanEditInPreview), nameof(PreviewViewport), nameof(PreviewImage),
                     nameof(CanShowGalleryPanel), nameof(ShowsGalleryPanel)
                 })
        {
            OnPropertyChanged(name);
        }

        _showInfoBarViewCommand?.NotifyCanExecuteChanged();
        _showFinishedViewCommand?.NotifyCanExecuteChanged();
    }
}
