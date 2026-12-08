using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.ViewModels.Studio;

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
    private       AnnotationDensityLevel                                   _annotationDensity           = AnnotationDensityLevel.Standard;
    private       AnnotationDensityLevel                                   _lastActiveAnnotationDensity = AnnotationDensityLevel.Standard;
    private       RelayCommand?                                            _showInfoBarViewCommand;
    private       RelayCommand?                                            _showFinishedViewCommand;
    private       RelayCommand?                                            _togglePreviewGuidesCommand;
    private       RelayCommand<AnnotationDensityLevel>?                    _setAnnotationDensityCommand;
    private       (WriteableBitmap Bitmap, DuRect Viewport, IImage Image)? _croppedPreview;

    /// <summary>The info bar shown in the “Info bar” state: the one holding the selected object.</summary>
    public string? FocusedInfoBarId => IsCanvasSelected ? null : SelectedNode?.InfoBarId;

    public bool IsFinishedView => _showFinished || FocusedInfoBarId is null;
    public bool IsInfoBarView  => !IsFinishedView;

    /// <summary>Clicking and dragging in the preview edit the design only in the “Info bar” state.</summary>
    public bool CanEditInPreview => IsInfoBarView && HasDraft && CanStructureEdit;

    /// <summary>Gallery's cards for this template sit in the inspector's second tab whenever a draft is open.</summary>
    public bool CanShowGalleryPanel => CanShowGalleryView && HasDraft;

    public bool ShowsGalleryPanel => IsGalleryView && CanShowGalleryPanel;

    /// <summary>Studio 画布尺寸标注繁杂度档位（持久化保存至用户配置）。</summary>
    public AnnotationDensityLevel AnnotationDensity
    {
        get => _annotationDensity;
        set
        {
            if (!Enum.IsDefined(value) || _annotationDensity == value)
            {
                return;
            }

            _annotationDensity = value;
            if (value != AnnotationDensityLevel.Off)
            {
                _lastActiveAnnotationDensity = value;
            }

            _configuration?.SetAnnotationDensity(value);
            OnPropertyChanged(nameof(AnnotationDensity));
            OnPropertyChanged(nameof(ShowPreviewGuides));
            OnPropertyChanged(nameof(IsAnnotationOff));
            OnPropertyChanged(nameof(IsAnnotationMinimal));
            OnPropertyChanged(nameof(IsAnnotationStandard));
            OnPropertyChanged(nameof(IsAnnotationDetailed));
            OnPropertyChanged(nameof(AnnotationDensityLabel));
            OnPropertyChanged(nameof(AnnotationDensityDescription));
        }
    }

    public bool IsAnnotationOff      => _annotationDensity == AnnotationDensityLevel.Off;
    public bool IsAnnotationMinimal  => _annotationDensity == AnnotationDensityLevel.Minimal;
    public bool IsAnnotationStandard => _annotationDensity == AnnotationDensityLevel.Standard;
    public bool IsAnnotationDetailed => _annotationDensity == AnnotationDensityLevel.Detailed;

    public string AnnotationDensityLabel => _annotationDensity switch
    {
        AnnotationDensityLevel.Off      => Text("Studio_AnnotationDensityOff", "Off"),
        AnnotationDensityLevel.Minimal  => Text("Studio_AnnotationDensityMinimal", "Focus"),
        AnnotationDensityLevel.Detailed => Text("Studio_AnnotationDensityDetailed", "Full"),
        _                               => Text("Studio_AnnotationDensityStandard", "Std"),
    };

    public string AnnotationDensityDescription => _annotationDensity switch
    {
        AnnotationDensityLevel.Off      => Text("Studio_AnnotationDensityOffHint", "Hide all annotations and selection boxes for a clean preview (Ctrl+;)"),
        AnnotationDensityLevel.Minimal  => Text("Studio_AnnotationDensityMinimalHint", "Show selection box and external dimension badge"),
        AnnotationDensityLevel.Detailed => Text("Studio_AnnotationDensityDetailedHint", "Show full chained segment dimensions across the info bar"),
        _                               => Text("Studio_AnnotationDensityStandardHint", "Show selection box with dual-layer comparison rulers"),
    };

    /// <summary>是否显示预览画布上的标尺、延伸线与选框辅助层。</summary>
    public bool ShowPreviewGuides
    {
        get => _annotationDensity != AnnotationDensityLevel.Off;
        set => AnnotationDensity = value ? _lastActiveAnnotationDensity : AnnotationDensityLevel.Off;
    }

    public RelayCommand TogglePreviewGuidesCommand => _togglePreviewGuidesCommand ??=
        new RelayCommand(() => ShowPreviewGuides = !ShowPreviewGuides, () => HasDraft);

    public RelayCommand<AnnotationDensityLevel> SetAnnotationDensityCommand => _setAnnotationDensityCommand ??=
        new RelayCommand<AnnotationDensityLevel>(level => AnnotationDensity = level, _ => HasDraft);

    public RelayCommand ShowInfoBarViewCommand => _showInfoBarViewCommand ??=
        new RelayCommand(ShowInfoBarView, () => HasDraft && RootNodes.Count != 0);

    public RelayCommand ShowFinishedViewCommand => _showFinishedViewCommand ??= new RelayCommand(() =>
    {
        _showFinished = true;
        RefreshCentre();
    }, () => HasDraft);

    /// <summary>The part of the canvas shown, in canvas du: the whole canvas, or the focused info bar with a little room around it.</summary>
    public DuRect? PreviewViewport => PreviewPlan is { } plan ? ComputePreviewViewport(plan) : null;

    /// <summary>当前实际展示的位图所对应的逻辑画布区域，供选框和指针命中与图像保持 1:1 同步。</summary>
    public DuRect? DisplayedPreviewViewport
    {
        get
        {
            if (PreviewPlan is not { } plan)
            {
                return null;
            }

            if (_renderedFrame is { Viewport: { } renderedViewport, RequestedViewport: { } requestedViewport })
            {
                if (PreviewViewport is { } targetViewport
                    && IsFinishedToInfoBarTransition(plan, requestedViewport, targetViewport))
                {
                    return targetViewport;
                }

                return renderedViewport;
            }

            return PreviewViewport;
        }
    }

    private DuRect? ComputePreviewViewport(ContainerNativePlan plan)
    {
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

    private static bool IsFinishedToInfoBarTransition(ContainerNativePlan plan, DuRect renderedViewport, DuRect targetViewport) =>
        renderedViewport == plan.Layout.Canvas && targetViewport != plan.Layout.Canvas;

    /// <summary>What the centre shows: the rendered picture, or the part of it inside <see cref="PreviewViewport"/>.</summary>
    public IImage? PreviewImage
    {
        get
        {
            if (PreviewBitmap is not { } bitmap || PreviewPlan is not { } plan || PreviewViewport is not { } viewport)
            {
                return PreviewBitmap;
            }

            if (_renderedFrame is { Viewport: { } renderedViewport, RequestedViewport: { } requestedViewport })
            {
                if (!IsFinishedToInfoBarTransition(plan, requestedViewport, viewport))
                {
                    return bitmap;
                }
                // 从整图切到信息条的数毫秒间隙内，临时使用整图裁剪过渡避免闪白。
                return CropFromBitmap(bitmap, renderedViewport, viewport);
            }

            var canvas = plan.Layout.Canvas;
            if (viewport == canvas || canvas.Width <= 0 || canvas.Height <= 0)
            {
                return bitmap;
            }

            return CropFromBitmap(bitmap, canvas, viewport);
        }
    }

    private IImage CropFromBitmap(WriteableBitmap bitmap, DuRect sourceViewport, DuRect targetViewport)
    {
        if (sourceViewport.Width <= 0 || sourceViewport.Height <= 0)
        {
            return bitmap;
        }

        if (_croppedPreview is { } cached && ReferenceEquals(cached.Bitmap, bitmap) && cached.Viewport == targetViewport)
        {
            return cached.Image;
        }

        var (scaleX, scaleY) = (bitmap.PixelSize.Width / sourceViewport.Width,
            bitmap.PixelSize.Height / sourceViewport.Height);
        var x      = Math.Clamp((int)Math.Floor((targetViewport.X - sourceViewport.X) * scaleX), 0, bitmap.PixelSize.Width - 1);
        var y      = Math.Clamp((int)Math.Floor((targetViewport.Y - sourceViewport.Y) * scaleY), 0, bitmap.PixelSize.Height - 1);
        var width  = Math.Clamp((int)Math.Ceiling(targetViewport.Width * scaleX), 1, bitmap.PixelSize.Width - x);
        var height = Math.Clamp((int)Math.Ceiling(targetViewport.Height * scaleY), 1, bitmap.PixelSize.Height - y);
        // A cropped bitmap disposes its source with itself, so it is never disposed here; the source is owned by the preview.
        IImage image = new CroppedBitmap(bitmap, new PixelRect(x, y, width, height));
        _croppedPreview = (bitmap, targetViewport, image);
        return image;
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

    /// <summary>保持用户当前选择的“信息栏/成片”视角，不再在编辑属性或切换节点时强制跳回信息栏。</summary>
    private void FollowSelectionInCentre() => RefreshCentre();

    private void RefreshCentre(bool triggerRerender = true)
    {
        if (triggerRerender && _previewService is { SupportsTargetRendering: true } && _previewPlan is not null)
        {
            CancelViewportDebounce();
            QueueViewportRerender();
        }

        foreach (var name in new[]
                 {
                     nameof(FocusedInfoBarId), nameof(IsFinishedView), nameof(IsInfoBarView),
                     nameof(CanEditInPreview), nameof(PreviewViewport), nameof(DisplayedPreviewViewport),
                     nameof(PreviewImage), nameof(CanShowGalleryPanel), nameof(ShowsGalleryPanel)
                 })
        {
            OnPropertyChanged(name);
        }

        _showInfoBarViewCommand?.NotifyCanExecuteChanged();
        _showFinishedViewCommand?.NotifyCanExecuteChanged();
        _togglePreviewGuidesCommand?.NotifyCanExecuteChanged();
    }
}
