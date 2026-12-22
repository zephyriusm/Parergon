using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Controls;

namespace Parergon.App.Views.Gallery;

public partial class GalleryView
{
    private const double CropViewportSidePadding   = 28d;
    private const double CropViewportTopPadding    = 32d;
    private const double CropViewportBottomPadding = 28d;

    private GalleryWorkspaceViewModel? _cropWorkspace;
    private bool                       _isSlipSliding;
    private IPointer?                  _slipSlidePointer;
    private Point                      _slipSlideStartPoint;
    private Size                       _slipSlidePhotoScreenSize;
    private ImageItemViewModel?        _slipSlidePhoto;
    private PhotoCropSpec              _slipSlideBeforeCrop = PhotoCropSpec.None;
    private long                       _slipSlideLastPreviewTick;

    private void InitializeCropInteractions()
    {
        AddHandler(KeyDownEvent, OnGalleryKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    private void BindCropWorkspace()
    {
        UnbindCropWorkspace();
        _cropWorkspace = DataContext as GalleryWorkspaceViewModel;
        if (_cropWorkspace is not null)
        {
            _cropWorkspace.PropertyChanged += OnCropWorkspacePropertyChanged;
        }
    }

    private void UnbindCropWorkspace()
    {
        EndSlipSlide(commit: false);
        if (_cropWorkspace is not null)
        {
            _cropWorkspace.PropertyChanged -= OnCropWorkspacePropertyChanged;
        }

        _cropWorkspace = null;
    }

    private void OnCropWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GalleryWorkspaceViewModel.IsCropMode)
            || _cropWorkspace is not { } gallery)
        {
            return;
        }

        EndPreviewPan();
        EndSlipSlide(commit: false);
        if (gallery.IsCropMode)
        {
            ClearObjectLocations();
            ResetPreviewViewportToFit();
            Dispatcher.UIThread.Post(() =>
            {
                if (_cropWorkspace?.IsCropMode == true)
                {
                    GalleryCropOverlay.Focus();
                }
            }, DispatcherPriority.Input);
        }
        else
        {
            GalleryCropOverlay.ImageBounds = default;
            ResetPreviewViewportToFit();
        }
    }

    private void OnStyledViewToggleClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is GalleryWorkspaceViewModel gallery)
        {
            gallery.SetCropMode(false);
        }
    }

    private void OnCropModeToggleClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is GalleryWorkspaceViewModel gallery)
        {
            gallery.SetCropMode(true);
        }
    }

    private void OnOverlayLiveCropChanged(NormalizedCropRect region)
    {
        if (DataContext is GalleryWorkspaceViewModel gallery)
        {
            gallery.PreviewCropRegionLive(region);
        }
    }

    private void OnOverlayCropCommitted(PhotoCropSpec beforeCrop, PhotoCropSpec afterCrop)
    {
        if (DataContext is GalleryWorkspaceViewModel { Session.SelectedImage: { } photo } gallery)
        {
            gallery.CommitInteractiveCropChange(photo, beforeCrop, afterCrop);
        }
    }

    /// <summary>
    /// 在构图裁剪态下计算带四周安全内边距的居中 Fit 变换，同步更新覆盖层图片边界，
    /// 避免 PreviewViewport 的 ClipToBounds 裁切四角手柄与顶部像素胶囊。
    /// </summary>
    private bool TryApplyCropModeViewportTransform(PixelSize canvasSize)
    {
        if (_cropWorkspace?.IsCropMode != true)
        {
            GalleryCropOverlay.ImageBounds = default;
            return false;
        }

        var viewportWidth  = PreviewViewport.Bounds.Width;
        var viewportHeight = PreviewViewport.Bounds.Height;
        if (canvasSize.Width <= 0 || canvasSize.Height <= 0
            || viewportWidth <= 0d || viewportHeight <= 0d)
        {
            GalleryCropOverlay.ImageBounds = default;
            return true;
        }

        var availableWidth  = Math.Max(1d, viewportWidth - CropViewportSidePadding * 2d);
        var availableHeight = Math.Max(1d, viewportHeight - CropViewportTopPadding - CropViewportBottomPadding);
        var scale           = Math.Min(availableWidth / canvasSize.Width, availableHeight / canvasSize.Height);
        var scaledWidth     = canvasSize.Width * scale;
        var scaledHeight    = canvasSize.Height * scale;
        var offsetX         = CropViewportSidePadding + (availableWidth - scaledWidth) * 0.5d;
        var offsetY         = CropViewportTopPadding + (availableHeight - scaledHeight) * 0.5d;

        // 将照片边缘与尺寸对齐到设备物理像素，避免 MatrixTransform 边缘抗锯齿造成 1px 原图边界线出现亚像素缝隙。
        var scaling       = Math.Max(1d, PreviewRenderScaling);
        var snappedX      = Math.Round(offsetX * scaling) / scaling;
        var snappedY      = Math.Round(offsetY * scaling) / scaling;
        var snappedWidth  = Math.Max(1d / scaling, Math.Round(scaledWidth * scaling) / scaling);
        var snappedHeight = Math.Max(1d / scaling, Math.Round(scaledHeight * scaling) / scaling);
        var scaleX        = snappedWidth / canvasSize.Width;
        var scaleY        = snappedHeight / canvasSize.Height;

        if (PreviewSurface.RenderTransform is Avalonia.Media.MatrixTransform surfaceTransform)
        {
            surfaceTransform.Matrix = new Matrix(scaleX, 0d, 0d, scaleY, snappedX, snappedY);
        }

        GalleryCropOverlay.ImageBounds = new Rect(snappedX, snappedY, snappedWidth, snappedHeight);
        GalleryObjectHighlightLayer.Children.Clear();
        return true;
    }

    /// <summary>
    /// 成片视图 Alt + 左键按下时，若指针位于照片区域内则进入滑底片模式（含满幅不可滑动时同样短路水印点击与画布平移）。
    /// </summary>
    private bool TryBeginSlipSlide(PointerPressedEventArgs e)
    {
        if (_cropWorkspace is not { IsCropMode: false, Session: { IsExporting: false, SelectedImage: { } photo } } gallery
            || !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            || gallery.PreviewPlan is not { } plan)
        {
            return false;
        }

        var transform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            GetPreviewCanvasPixelSize(),
            PreviewRenderScaling);
        if (!transform.IsValid)
        {
            return false;
        }

        var photoPx = plan.Composition.Layout.ImageBounds;
        var photoScreen = new Rect(
            transform.OffsetX + photoPx.X * transform.EffectiveScale,
            transform.OffsetY + photoPx.Y * transform.EffectiveScale,
            photoPx.Width * transform.EffectiveScale,
            photoPx.Height * transform.EffectiveScale);

        var pointer = e.GetPosition(PreviewViewport);
        if (!photoScreen.Contains(pointer) || photoScreen.Width <= 1d || photoScreen.Height <= 1d)
        {
            return false;
        }

        _isSlipSliding            = true;
        _slipSlidePointer         = e.Pointer;
        _slipSlideStartPoint      = pointer;
        _slipSlidePhotoScreenSize = photoScreen.Size;
        _slipSlidePhoto           = photo;
        _slipSlideBeforeCrop      = photo.Crop;
        _slipSlideLastPreviewTick = 0;
        e.Pointer.Capture(PreviewViewport);
        e.Handled = true;
        return true;
    }

    private bool TryContinueSlipSlide(PointerEventArgs e)
    {
        if (!_isSlipSliding)
        {
            return false;
        }

        if (!e.GetCurrentPoint(PreviewViewport).Properties.IsLeftButtonPressed
            || !ReferenceEquals(e.Pointer.Captured, PreviewViewport)
            || _cropWorkspace is not { IsCropMode: false } gallery
            || _slipSlidePhoto is null)
        {
            EndSlipSlide(commit: true, e.Pointer);
            return true;
        }

        var current = e.GetPosition(PreviewViewport);
        var region  = _slipSlideBeforeCrop.Region;
        var dx      = -(current.X - _slipSlideStartPoint.X) / _slipSlidePhotoScreenSize.Width * region.Width;
        var dy      = -(current.Y - _slipSlideStartPoint.Y) / _slipSlidePhotoScreenSize.Height * region.Height;
        var updated = PhotoCropGeometry.Translate(region, dx, dy);
        if (!Equals(updated, _slipSlidePhoto.Crop.Region))
        {
            gallery.PreviewCropRegionLive(updated);
            var now = Environment.TickCount64;
            if (now - _slipSlideLastPreviewTick >= 48)
            {
                _slipSlideLastPreviewTick = now;
                gallery.RequestCurrentPreview();
            }
        }

        e.Handled = true;
        return true;
    }

    private bool EndSlipSlide(bool commit, IPointer? pointer = null)
    {
        if (!_isSlipSliding)
        {
            return false;
        }

        var captured   = _slipSlidePointer;
        var photo      = _slipSlidePhoto;
        var beforeCrop = _slipSlideBeforeCrop;

        _isSlipSliding       = false;
        _slipSlidePointer    = null;
        _slipSlidePhoto      = null;
        _slipSlideBeforeCrop = PhotoCropSpec.None;

        if (captured is not null && ReferenceEquals(captured.Captured, PreviewViewport))
        {
            captured.Capture(null);
        }

        if (pointer is not null && !ReferenceEquals(pointer, captured)
                                && ReferenceEquals(pointer.Captured, PreviewViewport))
        {
            pointer.Capture(null);
        }

        if (commit && photo is not null && _cropWorkspace is { } gallery)
        {
            gallery.CommitInteractiveCropChange(photo, beforeCrop, photo.Crop);
        }

        return true;
    }

    /// <summary>
    /// 统一键盘焦点仲裁：接管原 UserControl.KeyBindings 与裁剪快捷键，放行文本/表单输入，
    /// 屏蔽导出中与模态弹窗，并在裁剪态下保护 Space / 方向键不被胶片条误触发。
    /// </summary>
    private void OnGalleryKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (e.Handled || DataContext is not GalleryWorkspaceViewModel gallery)
        {
            return;
        }

        if (gallery.IsExportDialogOpen || gallery.IsImportErrorDialogOpen || gallery.Session.IsExporting)
        {
            return;
        }

        var isTextInput = IsTextOrFormInputFocused(e.Source);
        var ctrl        = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var shift       = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        // 1. 组合键：Ctrl+Z / Ctrl+Shift+Z / Ctrl+Y / Ctrl+Left / Ctrl+Right
        if (ctrl)
        {
            if (isTextInput)
            {
                return;
            }

            if (e.Key == Key.Z)
            {
                var command = shift ? gallery.RedoCommand : gallery.UndoCommand;
                if (command.CanExecute(null))
                {
                    command.Execute(null);
                    e.Handled = true;
                }

                return;
            }

            if (e.Key == Key.Y && !shift)
            {
                if (gallery.RedoCommand.CanExecute(null))
                {
                    gallery.RedoCommand.Execute(null);
                    e.Handled = true;
                }

                return;
            }

            if (e.Key == Key.Left && !shift)
            {
                if (gallery.Session.SelectPreviousPhotoCommand.CanExecute(null))
                {
                    gallery.Session.SelectPreviousPhotoCommand.Execute(null);
                    e.Handled = true;
                }

                return;
            }

            if (e.Key == Key.Right && !shift)
            {
                if (gallery.Session.SelectNextPhotoCommand.CanExecute(null))
                {
                    gallery.Session.SelectNextPhotoCommand.Execute(null);
                    e.Handled = true;
                }

                return;
            }

            return;
        }

        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        // 2. 单键快捷键：放行文本输入、下拉框、滑块、交互按钮及存在未提交文本输入时。
        if (isTextInput || gallery.HasPendingInputs || IsInteractiveControlFocused(e.Source))
        {
            return;
        }

        if (e.Key == Key.C)
        {
            if (gallery.ToggleCropModeCommand.CanExecute(null))
            {
                gallery.ToggleCropModeCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (!gallery.IsCropMode)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.X:
                if (gallery.FlipCurrentCropOrientationCommand.CanExecute(null))
                {
                    gallery.FlipCurrentCropOrientationCommand.Execute(null);
                    e.Handled = true;
                }

                break;

            case Key.R:
                if (gallery.ResetCropCommand.CanExecute(null))
                {
                    gallery.ResetCropCommand.Execute(null);
                    e.Handled = true;
                }

                break;

            case Key.Space:
            case Key.Enter:
                if (gallery.MarkCropReviewedAndNextCommand.CanExecute(null))
                {
                    gallery.MarkCropReviewedAndNextCommand.Execute(null);
                    e.Handled = true;
                }

                break;

            case Key.Left:
                if (gallery.Session.SelectPreviousPhotoCommand.CanExecute(null))
                {
                    gallery.Session.SelectPreviousPhotoCommand.Execute(null);
                    e.Handled = true;
                }

                break;

            case Key.Right:
                if (gallery.Session.SelectNextPhotoCommand.CanExecute(null))
                {
                    gallery.Session.SelectNextPhotoCommand.Execute(null);
                    e.Handled = true;
                }

                break;

            case Key.Escape:
                gallery.SetCropMode(false);
                e.Handled = true;
                break;
        }
    }

    private static bool IsTextOrFormInputFocused(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is TextBox or NumericUpDown or ComboBox or Slider or SliderValueEditor)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInteractiveControlFocused(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Button or ToggleButton or CheckBox or RadioButton)
            {
                return true;
            }
        }

        return false;
    }
}
