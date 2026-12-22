using Parergon.App.Models.Rendering;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private AspectRatioStatusPresentation? _aspectRatioStatus;
    private AspectRatioDisplayMode         _aspectRatioDisplayMode = AspectRatioDisplayMode.Mix;

    public bool HasCurrentPhoto => Session.SelectedImage is not null;

    public string CurrentPhotoDimensions => Session.SelectedImage is { } photo
        ? $"{photo.CroppedPixelSize.Width} × {photo.CroppedPixelSize.Height}"
        : "";

    public string CurrentPhotoPosition => Session.Images.Count == 0
        ? ""
        : $"{(Session.SelectedImage is { } photo ? Session.Images.IndexOf(photo) + 1 : 0)} / {Session.Images.Count}";

    /// <summary>底部状态栏与画幅详情浮层的画幅比例展示状态。</summary>
    public AspectRatioStatusPresentation? AspectRatioStatus => _aspectRatioStatus;

    public bool HasAspectRatioStatus => _aspectRatioStatus is not null;

    internal void RefreshAspectRatioStatus()
    {
        if (IsDisposed || Session.SelectedImage is not { } photo)
        {
            SetAspectRatioStatus(null);
            return;
        }

        var activePlan = IsCropMode ? null : PreviewPlan;
        var comparison = AspectRatioAnalyzer.Analyze(
            photo.NormalizedPixelSize,
            photo.CroppedPixelSize,
            activePlan?.Layout.CanvasPixelSize,
            activePlan?.Layout.PaddingSource ?? CanvasPaddingAppliedSource.None,
            activePlan?.Layout.AppliedTemplateMinimumAspectRatio);

        SetAspectRatioStatus(AspectRatioStatusPresentation.Create(
            comparison,
            _localization,
            _aspectRatioDisplayMode,
            mode => _aspectRatioDisplayMode = mode,
            LayoutMeasurementUnit.Du));
    }

    private void SetAspectRatioStatus(AspectRatioStatusPresentation? next)
    {
        if (ReferenceEquals(_aspectRatioStatus, next))
        {
            return;
        }

        var hadValue = _aspectRatioStatus is not null;
        _aspectRatioStatus = next;
        OnPropertyChanged(nameof(AspectRatioStatus));
        if (hadValue != (_aspectRatioStatus is not null))
        {
            OnPropertyChanged(nameof(HasAspectRatioStatus));
        }
    }
}
