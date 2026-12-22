using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private readonly HashSet<ImageItemViewModel> _trackedCropPhotos = [];
    private          bool                        _isCropMode;
    private          bool                        _showCropSafeAreaGuides;
    private          int                         _pendingAutoCenteredCropCount;

    private RelayCommand?                      _toggleCropModeCommand;
    private RelayCommand<bool>?                _setCropModeCommand;
    private RelayCommand<CropAspectPreset>?    _applyCropPresetToSelectionCommand;
    private RelayCommand<CropOrientationMode>? _applyCropOrientationToSelectionCommand;
    private RelayCommand<CanvasAspectPadMode>? _setCanvasPadModeToSelectionCommand;
    private RelayCommand<CropAlignAxis>?       _alignCropAxisToSelectionCommand;
    private RelayCommand?                      _resetCropCommand;
    private RelayCommand?                      _flipCurrentCropOrientationCommand;
    private RelayCommand?                      _markCropReviewedAndNextCommand;
    private RelayCommand?                      _jumpToNextAutoCenteredCommand;

    /// <summary>当前预览舞台是否处于构图裁剪视图（裸原图 + 交互裁剪框）。</summary>
    public bool IsCropMode => _isCropMode;

    /// <summary>是否在构图裁剪覆盖层显示安全区参考线。</summary>
    public bool ShowCropSafeAreaGuides
    {
        get => _showCropSafeAreaGuides;
        set => SetProperty(ref _showCropSafeAreaGuides, value);
    }

    /// <summary>成片补白是否跟随当前裁剪比例（供开关双向绑定）。</summary>
    public bool IsCropPadCanvasEnabled
    {
        get => CurrentPhotoCanvasPadMode == CanvasAspectPadMode.FollowPhotoCrop;
        set
        {
            var desired = value ? CanvasAspectPadMode.FollowPhotoCrop : CanvasAspectPadMode.None;
            if (CurrentPhotoCanvasPadMode != desired)
            {
                SetCanvasPadModeToSelection(desired);
            }
        }
    }

    /// <summary>会话中所有仍处于批量自动居中待审阅状态的 photo 数量。</summary>
    public int PendingAutoCenteredCropCount => _pendingAutoCenteredCropCount;

    /// <summary>是否存在待审阅的自动居中裁剪照片。</summary>
    public bool HasPendingAutoCenteredCrops => _pendingAutoCenteredCropCount > 0;

    /// <summary>顶部子工具条待审阅快捷按钮文案。</summary>
    public string PendingAutoCenteredCropLabel => string.Format(
        CultureInfo.CurrentCulture,
        Text("Gallery_CropPendingReview", "{0} to review"),
        _pendingAutoCenteredCropCount);

    /// <summary>当前预览照片的裁剪规格。</summary>
    public PhotoCropSpec CurrentCropSpec => Session.SelectedImage?.Crop ?? PhotoCropSpec.None;

    public RasterImageSize CurrentPhotoOrientedSize => Session.SelectedImage?.NormalizedPixelSize ?? default;

    public CropAspectPreset CurrentPhotoCropPreset => CurrentCropSpec.Preset;

    public CropOrientationMode CurrentPhotoCropOrientation => CurrentCropSpec.Orientation;

    public CanvasAspectPadMode CurrentPhotoCanvasPadMode => CurrentCropSpec.CanvasPadMode;

    public bool IsCurrentPhotoCropped => CurrentCropSpec.HasCrop;

    public bool IsCurrentPhotoAutoCenteredCrop => Session.SelectedImage?.IsAutoCenteredCrop ?? false;

    public string CurrentPhotoCropRatioLabel => Session.SelectedImage?.EffectiveCropRatioLabel ?? string.Empty;

    public string CroppedPhotoMetricsLabel
    {
        get
        {
            if (Session.SelectedImage is not { } photo)
            {
                return "—";
            }

            var cropped = photo.CroppedPixelSize;
            var mp      = (double)cropped.Width * cropped.Height / 1_000_000d;
            return string.Create(CultureInfo.CurrentCulture, $"{cropped.Width} × {cropped.Height} px · {mp:F1} MP");
        }
    }

    public string FinalCanvasMetricsLabel
    {
        get
        {
            if (PreviewPlan is { } plan)
            {
                var canvas = plan.Layout.CanvasPixelSize;
                var mp     = (double)canvas.Width * canvas.Height / 1_000_000d;
                return string.Create(CultureInfo.CurrentCulture, $"{canvas.Width} × {canvas.Height} px · {mp:F1} MP");
            }

            return CroppedPhotoMetricsLabel;
        }
    }

    public string CropRetentionLabel
    {
        get
        {
            var percent = ComputeCropRetentionPercent();
            return percent is { } value ? $"{value}%" : "—";
        }
    }

    public bool HasCropLowResolutionWarning
    {
        get
        {
            if (Session.SelectedImage is not { HasCrop: true } photo)
            {
                return false;
            }

            var cropped   = photo.CroppedPixelSize;
            var shortEdge = Math.Min(cropped.Width, cropped.Height);
            var percent   = ComputeCropRetentionPercent() ?? 100;
            return percent < 30 || shortEdge < 1200;
        }
    }

    public string CropLowResolutionWarningText
    {
        get
        {
            if (!HasCropLowResolutionWarning || Session.SelectedImage is not { } photo)
            {
                return string.Empty;
            }

            var cropped   = photo.CroppedPixelSize;
            var shortEdge = Math.Min(cropped.Width, cropped.Height);
            var percent   = ComputeCropRetentionPercent() ?? 100;
            return string.Format(
                CultureInfo.CurrentCulture,
                Text("Gallery_CropLowResWarning",
                    "Low post-crop resolution ({0}%, short edge {1} px); detail may soften on export."),
                percent,
                shortEdge);
        }
    }

    public bool HasTemplatePaddingYieldHint =>
        IsCropPadCanvasEnabled
        && PreviewPlan?.Layout.PaddingSource == CanvasPaddingAppliedSource.TemplateMinimumAspect
        && PreviewPlan.Layout.AppliedTemplateMinimumAspectRatio is > 0d;

    public string TemplatePaddingYieldHintText
    {
        get
        {
            if (!HasTemplatePaddingYieldHint
                || PreviewPlan?.Layout.AppliedTemplateMinimumAspectRatio is not { } ratio)
            {
                return string.Empty;
            }

            var orientationText = Math.Abs(ratio - 1d) <= 0.01d
                ? Text("Gallery_CropPadOrientationSquare", "square")
                : ratio > 1d
                    ? Text("Gallery_CropPadOrientationLandscape", "landscape")
                    : Text("Gallery_CropPadOrientationPortrait", "portrait");
            var ratioText = FormatTemplateMinimumRatio(ratio);
            return string.Format(
                CultureInfo.CurrentCulture,
                Text("Gallery_CropPadYieldHint",
                    "This template already enforces a {0} canvas aspect (≥ {1}); outer padding yields to the template."),
                orientationText,
                ratioText);
        }
    }

    private bool CanExecuteCropCommand =>
        !IsDisposed && !IsBusy && !Session.IsExporting && Session.SelectedImage is not null;

    public RelayCommand ToggleCropModeCommand => _toggleCropModeCommand ??= new(
        () => SetCropMode(!IsCropMode),
        () => !IsDisposed && !IsBusy && !Session.IsExporting && (IsCropMode || Session.SelectedImage is not null));

    public RelayCommand<bool> SetCropModeCommand => _setCropModeCommand ??= new(
        SetCropMode,
        enabled => !IsDisposed && !IsBusy && !Session.IsExporting && (!enabled || Session.SelectedImage is not null));

    public RelayCommand<CropAspectPreset> ApplyCropPresetToSelectionCommand =>
        _applyCropPresetToSelectionCommand ??= new(ApplyCropPresetToSelection, _ => CanExecuteCropCommand);

    public RelayCommand<CropOrientationMode> ApplyCropOrientationToSelectionCommand =>
        _applyCropOrientationToSelectionCommand ??= new(ApplyCropOrientationToSelection, _ => CanExecuteCropCommand);

    public RelayCommand<CanvasAspectPadMode> SetCanvasPadModeToSelectionCommand =>
        _setCanvasPadModeToSelectionCommand ??= new(SetCanvasPadModeToSelection, _ => CanExecuteCropCommand);

    public RelayCommand<CropAlignAxis> AlignCropAxisToSelectionCommand =>
        _alignCropAxisToSelectionCommand ??= new(AlignCropAxisToSelection,
            _ => CanExecuteCropCommand && CaptureCropTargets().Any(photo => photo.Crop.HasCrop));

    public RelayCommand ResetCropCommand => _resetCropCommand ??= new(
        ResetCrop,
        () => CanExecuteCropCommand && CaptureCropTargets().Any(photo => !photo.Crop.IsDefault));

    public RelayCommand FlipCurrentCropOrientationCommand => _flipCurrentCropOrientationCommand ??= new(
        FlipCurrentCropOrientation,
        () => CanExecuteCropCommand && Session.SelectedImage is { } photo
                                    && photo.Crop.Preset != CropAspectPreset.Original
                                    && photo.Crop.Preset != CropAspectPreset.Ratio1x1);

    public RelayCommand MarkCropReviewedAndNextCommand => _markCropReviewedAndNextCommand ??= new(
        MarkCropReviewedAndNext,
        () => CanExecuteCropCommand);

    public RelayCommand JumpToNextAutoCenteredCommand => _jumpToNextAutoCenteredCommand ??= new(
        JumpToNextAutoCentered,
        () => !IsDisposed && !IsBusy && !Session.IsExporting && HasPendingAutoCenteredCrops);

    public void SetCropMode(bool enabled)
    {
        if (IsDisposed)
        {
            return;
        }

        if (enabled && Session.SelectedImage is null)
        {
            return;
        }

        if (_isCropMode == enabled)
        {
            return;
        }

        CancelAutoEdits();
        _isCropMode = enabled;
        OnPropertyChanged(nameof(IsCropMode));

        // 切态立即作废在途异步预览请求，并保留当前位图避免切换闪白。
        InvalidatePreview(clearBitmap: false);

        if (!enabled)
        {
            // 退出裁剪态返回成片视图时，按裁后尺寸刷新右栏对象卡与 pt 换算显示。
            RefreshObjectCards();
            OnPropertyChanged(nameof(CurrentPhotoDimensions));
        }

        RefreshCropCommands();
        RefreshAspectRatioStatus();
        RequestPreview(_currentSource);
    }

    /// <summary>
    /// 60fps 拖拽或微调裁剪框时的纯前端实时更新：不入 Undo 栈，不触发右栏对象卡重建或原生重渲染。
    /// </summary>
    public void PreviewCropRegionLive(NormalizedCropRect region)
    {
        if (IsDisposed || Session.SelectedImage is not { } photo)
        {
            return;
        }

        var current = photo.Crop;
        var review = current.Preset != CropAspectPreset.Original || !region.IsFullFrame
            ? CropReviewState.Manual
            : CropReviewState.None;
        var next = current with { Region = region, ReviewState = review };
        if (Equals(current, next))
        {
            return;
        }

        photo.Crop = next;
    }

    /// <summary>
    /// 松手或键盘微调结束时一次性提交交互裁剪变更，记录单步 Undo 并按需刷新检查器与成片预览。
    /// </summary>
    public void CommitInteractiveCropChange(
        ImageItemViewModel photo,
        PhotoCropSpec beforeCrop,
        PhotoCropSpec afterCrop,
        bool refreshInspectorCards = true)
    {
        ArgumentNullException.ThrowIfNull(photo);
        ArgumentNullException.ThrowIfNull(beforeCrop);
        ArgumentNullException.ThrowIfNull(afterCrop);

        if (IsDisposed || Equals(beforeCrop, afterCrop))
        {
            return;
        }

        CancelAutoEdits();
        photo.Crop = beforeCrop;
        var before = CapturePhotoState(photo);
        photo.Crop = afterCrop;
        var after  = CapturePhotoState(photo);
        RecordHistory([before], [after]);

        if (ReferenceEquals(Session.SelectedImage, photo))
        {
            OnPropertyChanged(nameof(CurrentPhotoDimensions));
            RefreshCropState();
        }

        if (!IsCropMode)
        {
            if (refreshInspectorCards)
            {
                RefreshObjectCards();
            }

            InvalidatePreview(clearBitmap: false);
            RequestPreview(_currentSource);
        }
    }

    private void InitializeCropTracking()
    {
        foreach (var photo in Session.Images)
        {
            TrackCropPhoto(photo);
        }

        RecalculatePendingAutoCenteredCropCount();
    }

    private void SyncCropPhotoSubscriptions(NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            DisposeCropTracking();
            foreach (var photo in Session.Images)
            {
                TrackCropPhoto(photo);
            }

            RecalculatePendingAutoCenteredCropCount();
            return;
        }

        if (e.OldItems is not null)
        {
            foreach (ImageItemViewModel photo in e.OldItems)
            {
                UntrackCropPhoto(photo);
            }
        }

        if (e.NewItems is not null)
        {
            foreach (ImageItemViewModel photo in e.NewItems)
            {
                TrackCropPhoto(photo);
            }
        }

        RecalculatePendingAutoCenteredCropCount();
    }

    private void DisposeCropTracking()
    {
        foreach (var photo in _trackedCropPhotos)
        {
            photo.PropertyChanged -= OnTrackedPhotoPropertyChanged;
        }

        _trackedCropPhotos.Clear();
    }

    private void TrackCropPhoto(ImageItemViewModel photo)
    {
        if (_trackedCropPhotos.Add(photo))
        {
            photo.PropertyChanged += OnTrackedPhotoPropertyChanged;
        }
    }

    private void UntrackCropPhoto(ImageItemViewModel photo)
    {
        if (_trackedCropPhotos.Remove(photo))
        {
            photo.PropertyChanged -= OnTrackedPhotoPropertyChanged;
        }
    }

    private void OnTrackedPhotoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsDisposed || e.PropertyName != nameof(ImageItemViewModel.Crop))
        {
            return;
        }

        RecalculatePendingAutoCenteredCropCount();
        if (ReferenceEquals(sender, Session.SelectedImage))
        {
            OnPropertyChanged(nameof(CurrentPhotoDimensions));
            RefreshCropState();
        }
    }

    private void RecalculatePendingAutoCenteredCropCount()
    {
        var count = Session.Images.Count(photo => photo.IsAutoCenteredCrop);
        if (_pendingAutoCenteredCropCount == count)
        {
            return;
        }

        _pendingAutoCenteredCropCount = count;
        OnPropertyChanged(nameof(PendingAutoCenteredCropCount));
        OnPropertyChanged(nameof(HasPendingAutoCenteredCrops));
        OnPropertyChanged(nameof(PendingAutoCenteredCropLabel));
        _jumpToNextAutoCenteredCommand?.NotifyCanExecuteChanged();
    }

    private void RefreshCropState()
    {
        RecalculatePendingAutoCenteredCropCount();
        OnPropertyChanged(nameof(CurrentCropSpec));
        OnPropertyChanged(nameof(CurrentPhotoOrientedSize));
        OnPropertyChanged(nameof(CurrentPhotoCropPreset));
        OnPropertyChanged(nameof(CurrentPhotoCropOrientation));
        OnPropertyChanged(nameof(CurrentPhotoCanvasPadMode));
        OnPropertyChanged(nameof(IsCropPadCanvasEnabled));
        OnPropertyChanged(nameof(IsCurrentPhotoCropped));
        OnPropertyChanged(nameof(IsCurrentPhotoAutoCenteredCrop));
        OnPropertyChanged(nameof(CurrentPhotoCropRatioLabel));
        OnPropertyChanged(nameof(CroppedPhotoMetricsLabel));
        OnPropertyChanged(nameof(FinalCanvasMetricsLabel));
        OnPropertyChanged(nameof(CropRetentionLabel));
        OnPropertyChanged(nameof(HasCropLowResolutionWarning));
        OnPropertyChanged(nameof(CropLowResolutionWarningText));
        OnPropertyChanged(nameof(HasTemplatePaddingYieldHint));
        OnPropertyChanged(nameof(TemplatePaddingYieldHintText));
        RefreshAspectRatioStatus();
        RefreshCropCommands();
    }

    private void RefreshCropCommands()
    {
        _toggleCropModeCommand?.NotifyCanExecuteChanged();
        _setCropModeCommand?.NotifyCanExecuteChanged();
        _applyCropPresetToSelectionCommand?.NotifyCanExecuteChanged();
        _applyCropOrientationToSelectionCommand?.NotifyCanExecuteChanged();
        _setCanvasPadModeToSelectionCommand?.NotifyCanExecuteChanged();
        _alignCropAxisToSelectionCommand?.NotifyCanExecuteChanged();
        _resetCropCommand?.NotifyCanExecuteChanged();
        _flipCurrentCropOrientationCommand?.NotifyCanExecuteChanged();
        _markCropReviewedAndNextCommand?.NotifyCanExecuteChanged();
        _jumpToNextAutoCenteredCommand?.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// 解析批量裁剪命令的目标照片集合：当前照已勾选时作用于全部已勾选照片，否则仅作用于当前预览照；
    /// 绝不以 WatermarkInstance != null 过滤（未套用模板的照片同样允许预先构图裁剪）。
    /// </summary>
    private ImageItemViewModel[] CaptureCropTargets()
    {
        if (Session.SelectedImage is not { } current)
        {
            return [];
        }

        if (!current.IsSelected)
        {
            return [current];
        }

        var selected = Session.Images.Where(photo => photo.IsSelected).ToArray();
        return selected.Length > 0 ? selected : [current];
    }

    private void ApplyCropPresetToSelection(CropAspectPreset preset)
    {
        if (!CanExecuteCropCommand)
        {
            return;
        }

        var targets = CaptureCropTargets();
        var isBatch = targets.Length > 1;
        ApplyCropMutation(targets, photo =>
        {
            if (preset == CropAspectPreset.Original)
            {
                return new PhotoCropSpec(
                    CropAspectPreset.Original,
                    CropOrientationMode.Auto,
                    NormalizedCropRect.FullFrame,
                    CropReviewState.None,
                    photo.Crop.CanvasPadMode);
            }

            var oriented    = ResolveOrientedSize(photo);
            var orientation = photo.Crop.Orientation;
            var region      = PhotoCropGeometry.ComputeCenteredCrop(oriented, preset, orientation);
            var review      = isBatch ? CropReviewState.AutoCentered : CropReviewState.Manual;
            return new PhotoCropSpec(preset, orientation, region, review, photo.Crop.CanvasPadMode);
        });
    }

    private void ApplyCropOrientationToSelection(CropOrientationMode orientation)
    {
        if (!CanExecuteCropCommand)
        {
            return;
        }

        var targets = CaptureCropTargets();
        var isBatch = targets.Length > 1;
        ApplyCropMutation(targets, photo =>
        {
            if (photo.Crop.Preset == CropAspectPreset.Original)
            {
                return photo.Crop with { Orientation = orientation };
            }

            var oriented = ResolveOrientedSize(photo);
            var region   = PhotoCropGeometry.ComputeCenteredCrop(oriented, photo.Crop.Preset, orientation);
            var review   = isBatch ? CropReviewState.AutoCentered : CropReviewState.Manual;
            return photo.Crop with
            {
                Orientation = orientation,
                Region = region,
                ReviewState = review,
            };
        });
    }

    private void SetCanvasPadModeToSelection(CanvasAspectPadMode mode)
    {
        if (!CanExecuteCropCommand)
        {
            return;
        }

        ApplyCropMutation(CaptureCropTargets(), photo => photo.Crop with { CanvasPadMode = mode });
    }

    private void AlignCropAxisToSelection(CropAlignAxis axis)
    {
        if (!CanExecuteCropCommand)
        {
            return;
        }

        ApplyCropMutation(CaptureCropTargets(), photo =>
        {
            if (!photo.Crop.HasCrop)
            {
                return photo.Crop;
            }

            var aligned = PhotoCropGeometry.AlignAxis(photo.Crop.Region, axis);
            return photo.Crop with
            {
                Region = aligned,
                ReviewState = CropReviewState.Manual,
            };
        });
    }

    private void ResetCrop()
    {
        if (!CanExecuteCropCommand)
        {
            return;
        }

        ApplyCropMutation(CaptureCropTargets(), _ => PhotoCropSpec.None);
    }

    private void FlipCurrentCropOrientation()
    {
        if (!CanExecuteCropCommand || Session.SelectedImage is not { } photo)
        {
            return;
        }

        if (photo.Crop.Preset is CropAspectPreset.Original or CropAspectPreset.Ratio1x1)
        {
            return;
        }

        var oriented = ResolveOrientedSize(photo);
        var currentlyPortrait = photo.Crop.Orientation switch
        {
            CropOrientationMode.Portrait => true,
            CropOrientationMode.Landscape => false,
            _ => oriented.Height > oriented.Width,
        };
        var nextOrientation = currentlyPortrait ? CropOrientationMode.Landscape : CropOrientationMode.Portrait;
        var region          = PhotoCropGeometry.ComputeCenteredCrop(oriented, photo.Crop.Preset, nextOrientation);
        var nextCrop = photo.Crop with
        {
            Orientation = nextOrientation,
            Region = region,
            ReviewState = CropReviewState.Manual,
        };

        ApplyCropMutation([photo], _ => nextCrop);
    }

    private void MarkCropReviewedAndNext()
    {
        if (!CanExecuteCropCommand || Session.SelectedImage is not { } photo)
        {
            return;
        }

        if (photo.Crop.ReviewState == CropReviewState.AutoCentered)
        {
            ApplyCropMutation([photo], item => item.Crop with { ReviewState = CropReviewState.Manual },
                refreshPreview: false, refreshInspectorCards: false);
        }

        if (Session.SelectNextPhotoCommand.CanExecute(null))
        {
            Session.SelectNextPhotoCommand.Execute(null);
        }
    }

    private void JumpToNextAutoCentered()
    {
        if (IsDisposed || IsBusy || Session.IsExporting || Session.Images.Count == 0)
        {
            return;
        }

        var currentIndex = Session.SelectedImage is { } current ? Session.Images.IndexOf(current) : -1;
        for (var offset = 1; offset <= Session.Images.Count; offset++)
        {
            var index = (currentIndex + offset) % Session.Images.Count;
            if (Session.Images[index].IsAutoCenteredCrop)
            {
                Session.SelectedImage = Session.Images[index];
                return;
            }
        }
    }

    private void ApplyCropMutation(
        ImageItemViewModel[] targets,
        Func<ImageItemViewModel, PhotoCropSpec> computeNext,
        bool refreshPreview = true,
        bool refreshInspectorCards = true)
    {
        if (targets.Length == 0)
        {
            return;
        }

        var changes = new List<(ImageItemViewModel Photo, PhotoCropSpec Next)>(targets.Length);
        foreach (var photo in targets)
        {
            var next = computeNext(photo);
            if (!Equals(photo.Crop, next))
            {
                changes.Add((photo, next));
            }
        }

        if (changes.Count == 0)
        {
            return;
        }

        CancelAutoEdits();
        var before = changes.Select(item => CapturePhotoState(item.Photo)).ToArray();
        foreach (var (photo, next) in changes)
        {
            photo.Crop = next;
        }

        var after = changes.Select(item => CapturePhotoState(item.Photo)).ToArray();
        RecordHistory(before, after);
        OnPropertyChanged(nameof(CurrentPhotoDimensions));
        RefreshCropState();

        if (!IsCropMode)
        {
            if (refreshInspectorCards)
            {
                RefreshObjectCards();
            }

            if (refreshPreview && changes.Any(item => ReferenceEquals(item.Photo, Session.SelectedImage)))
            {
                InvalidatePreview(clearBitmap: false);
                RequestPreview(_currentSource);
            }
        }
    }

    private static RasterImageSize ResolveOrientedSize(ImageItemViewModel photo)
    {
        var size = photo.NormalizedPixelSize;
        if (size.Width > 0 && size.Height > 0)
        {
            return size;
        }

        return new RasterImageSize(1, 1);
    }

    private int? ComputeCropRetentionPercent()
    {
        if (Session.SelectedImage is not { } photo)
        {
            return null;
        }

        var full = photo.NormalizedPixelSize;
        if (full.Width <= 0 || full.Height <= 0)
        {
            return null;
        }

        var cropped = photo.CroppedPixelSize;
        var ratio   = (double)cropped.Width * cropped.Height / ((double)full.Width * full.Height);
        return Math.Clamp((int)Math.Round(ratio * 100d, MidpointRounding.AwayFromZero), 1, 100);
    }

    private static string FormatTemplateMinimumRatio(double ratio)
    {
        if (Math.Abs(ratio - 1d) <= 0.01d)
        {
            return "1:1";
        }

        if (Math.Abs(ratio - 4d / 3d) <= 0.01d)
        {
            return "4:3";
        }

        if (Math.Abs(ratio - 3d / 4d) <= 0.01d)
        {
            return "3:4";
        }

        if (Math.Abs(ratio - 3d / 2d) <= 0.01d)
        {
            return "3:2";
        }

        if (Math.Abs(ratio - 16d / 9d) <= 0.01d)
        {
            return "16:9";
        }

        return string.Create(CultureInfo.InvariantCulture, $"{ratio:F2}:1");
    }

    internal string FormatWorkspaceErrorMessage(Exception exception)
    {
        var message = exception.Message;
        if (!string.IsNullOrEmpty(message)
            && (message.Contains("outputContext.canvas.budget", StringComparison.OrdinalIgnoreCase)
                || message.Contains("128000000", StringComparison.Ordinal)
                || message.Contains("32768", StringComparison.Ordinal)))
        {
            return Text("Gallery_CropBudgetExceeded",
                "Canvas dimensions exceed the safety limit (max 128 MP and 32,768 px per side). Disable canvas padding or choose a closer aspect ratio.");
        }

        return message;
    }
}
