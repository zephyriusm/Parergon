using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Shared;

namespace Parergon.App.Views.Gallery;

public partial class GalleryView : UserControl
{
    private const double WheelZoomFactor = 1.15d;

    private readonly PreviewViewportTransformCalculator _previewViewportTransformCalculator = new();
    private readonly PreviewViewportState               _previewViewportState = new() { Mode = PreviewZoomMode.Fit, };
    private readonly TopLevelScalingObserver            _scalingObserver;
    private          ILocalizationService               _localizationService;
    private          GalleryPhotoSessionViewModel?      _previewViewModel;
    private          IPointer?                          _previewPanPointer;
    private          bool                               _isPanning;
    private          Point                              _panStartPosition;
    private          double                             _panStartOffsetX;
    private          double                             _panStartOffsetY;
    private          bool                               _panCanMoveHorizontally;
    private          bool                               _panCanMoveVertically;
    private          double                             _filmstripVerticalOffset;

    public GalleryView() : this(null)
    {
    }

    public GalleryView(
        ILocalizationService? localizationService = null)
    {
        _localizationService = localizationService ?? LocalizationService.English;
        InitializeComponent();
        _scalingObserver = new TopLevelScalingObserver(this, () => UpdatePreviewViewportTransform(),
            () => EndPreviewPan());
        DataContextChanged += OnDataContextChanged;
        GalleryDropTarget.AddHandler(DragDrop.DragEnterEvent, OnPhotoDragOver);
        GalleryDropTarget.AddHandler(DragDrop.DragOverEvent, OnPhotoDragOver);
        GalleryDropTarget.AddHandler(DragDrop.DragLeaveEvent, OnPhotoDragLeave);
        GalleryDropTarget.AddHandler(DragDrop.DropEvent, OnPhotoDrop);
        InitializeCropInteractions();
    }

    /// <summary>Files dragged over the workspace show the drop overlay; anything else is refused.</summary>
    private void OnPhotoDragOver(object? sender, DragEventArgs e)
    {
        var accepts = GalleryDropTarget.IsEffectivelyEnabled
                      && DataContext is GalleryWorkspaceViewModel { Session.CanAcceptDroppedImages: true }
                      && e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects                = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        GalleryDropOverlay.IsVisible = accepts;
        e.Handled                    = true;
    }

    private void OnPhotoDragLeave(object? sender, DragEventArgs e)
    {
        // Leave also bubbles up when the pointer moves between panels; the next
        // DragEnter shows the overlay again, so only a real exit leaves it hidden.
        GalleryDropOverlay.IsVisible = false;
    }

    private async void OnPhotoDrop(object? sender, DragEventArgs e)
    {
        GalleryDropOverlay.IsVisible = false;
        e.Handled                    = true;
        if (!GalleryDropTarget.IsEffectivelyEnabled
            || DataContext is not GalleryWorkspaceViewModel { Session: { CanAcceptDroppedImages: true } session })
        {
            return;
        }

        var paths = (e.DataTransfer.TryGetFiles() ?? [])
            .Select(static item => item.TryGetLocalPath())
            .OfType<string>()
            .ToArray();
        try
        {
            await session.ImportDroppedPathsAsync(paths);
        }
        catch (Exception exception)
        {
            session.ReportSourceImageLoadFailure(exception.Message, exception);
        }
    }

    private double PreviewRenderScaling => _scalingObserver.RenderScaling;

    internal void SetLocalizationService(ILocalizationService localizationService) =>
        _localizationService = localizationService;

    public async Task InitializeAsync()
    {
        var gallery = DataContext as GalleryWorkspaceViewModel
                      ?? throw new InvalidOperationException("GalleryView requires a Gallery workspace.");
        UpdatePreviewViewportTransform();
        UpdateFilmstripViewport();
        await gallery.InitializeAsync();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scalingObserver.Attach();
        OnDataContextChanged(this, EventArgs.Empty);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        EndPreviewPan();
        _scalingObserver.Detach();
        UnbindCropWorkspace();
        UnbindObjectLocations();
        if (_previewViewModel is not null)
        {
            _previewViewModel.PropertyChanged -= OnPreviewViewModelPropertyChanged;
        }

        _previewViewModel = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsVisibleProperty)
        {
            return;
        }

        if (!IsVisible)
        {
            EndPreviewPan();
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsVisible)
                {
                    return;
                }

                UpdatePreviewViewportTransform();
                UpdateFilmstripViewport();
            }, DispatcherPriority.Loaded);
        }
    }

    private void OnPreviewViewportSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ResetPreviewViewportToFit();
        UpdateFilmstripViewport();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        EndPreviewPan();
        if (_previewViewModel is not null)
        {
            _previewViewModel.PropertyChanged -= OnPreviewViewModelPropertyChanged;
        }

        _previewViewModel = (DataContext as GalleryWorkspaceViewModel)?.Session;
        if (_previewViewModel is not null)
        {
            _previewViewModel.PropertyChanged += OnPreviewViewModelPropertyChanged;
        }

        BindCropWorkspace();
        BindObjectLocations();
        UpdatePreviewViewportTransform();
    }

    private void OnPreviewViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.SelectedImage))
        {
            ClearObjectLocations();
            ResetPreviewViewportToFit();
            return;
        }

        if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.PreviewBitmap))
        {
            if (_previewViewModel?.PreviewBitmap is null)
            {
                EndPreviewPan();
            }

            // A completed quality request only replaces pixels. It must not
            // submit another request or change the user's viewport state.
            UpdatePreviewViewportTransform(notifyQuality: false);
        }
    }

    private void OnFilmstripSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        UpdateFilmstripViewport();
    }

    private void OnFilmstripScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        _filmstripVerticalOffset = Math.Max(0d, _filmstripVerticalOffset + e.OffsetDelta.Y);
        UpdateFilmstripViewport();
    }

    // The photo panel owns its click semantics instead of ListBox's toggle selection:
    // a plain click selects one photo, Ctrl/Cmd or the check badge toggles, Shift selects a range.
    private void OnFilmstripItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: ImageItemViewModel image } item
            || DataContext is not GalleryWorkspaceViewModel { Session: var viewModel }
            || !e.GetCurrentPoint(item).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var onBadge = e.Source is Visual source && source.GetSelfAndVisualAncestors()
            .OfType<Border>().Any(border => border.Classes.Contains("filmstrip-selection-indicator"));
        var mode = e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            ? PhotoSelectionMode.Range
            : onBadge || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)
                ? PhotoSelectionMode.Toggle
                : PhotoSelectionMode.Single;
        viewModel.SelectPhoto(image, mode);
        e.Handled = true;
    }

    private void OnFilmstripItemPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Handled = true;
    }

    private void ResetPreviewViewportToFit()
    {
        EndPreviewPan();
        _previewViewportState.Mode       = PreviewZoomMode.Fit;
        _previewViewportState.CustomZoom = 1d;
        _previewViewportState.OffsetX    = 0d;
        _previewViewportState.OffsetY    = 0d;
        UpdatePreviewViewportTransform();
    }

    private void UpdatePreviewViewportTransform(bool notifyQuality = true)
    {
        // Viewport geometry is meaningful before a bitmap exists: it lets the
        // ViewModel choose the first Proxy level. Applying a Transform still
        // waits for valid bitmap geometry below.
        if (notifyQuality)
        {
            _previewViewModel?.UpdatePreviewViewport(
                _previewViewportState,
                PreviewViewport.Bounds.Size,
                PreviewRenderScaling);
        }

        var canvasSize = GetPreviewCanvasPixelSize();
        if (TryApplyCropModeViewportTransform(canvasSize))
        {
            return;
        }

        var transform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            canvasSize,
            PreviewRenderScaling);

        if (!transform.IsValid)
        {
            GalleryObjectHighlightLayer.Children.Clear();
            return;
        }

        if (PreviewSurface.RenderTransform is not MatrixTransform previewSurfaceTransform)
        {
            return;
        }

        previewSurfaceTransform.Matrix = new Matrix(
            transform.EffectiveScale,
            0d,
            0d,
            transform.EffectiveScale,
            transform.OffsetX,
            transform.OffsetY);
        UpdateObjectLocationHighlights();
    }

    private void OnPreviewViewportPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_cropWorkspace?.IsCropMode == true)
        {
            e.Handled = true;
            return;
        }

        var pointerPosition = e.GetPosition(PreviewViewport);
        if (e.Handled || _previewViewModel?.PreviewBitmap is null
                      || !IsInsidePreviewViewport(pointerPosition)
                      || !double.IsFinite(e.Delta.Y) || e.Delta.Y == 0d)
        {
            return;
        }

        var previousTransform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            GetPreviewCanvasPixelSize(),
            PreviewRenderScaling);
        if (!previousTransform.IsValid)
        {
            return;
        }

        EndPreviewPan(e.Pointer);
        var canvasX           = (pointerPosition.X - previousTransform.OffsetX) / previousTransform.EffectiveScale;
        var canvasY           = (pointerPosition.Y - previousTransform.OffsetY) / previousTransform.EffectiveScale;
        var currentCustomZoom = previousTransform.EffectiveScale * PreviewRenderScaling;
        var zoomFactor        = Math.Pow(WheelZoomFactor, e.Delta.Y);
        var requestedCustomZoom = Math.Clamp(
            currentCustomZoom * zoomFactor,
            PreviewViewportState.MinimumCustomZoom,
            PreviewViewportState.MaximumCustomZoom);

        _previewViewportState.Mode       = PreviewZoomMode.Custom;
        _previewViewportState.CustomZoom = requestedCustomZoom;

        var updatedTransform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            GetPreviewCanvasPixelSize(),
            PreviewRenderScaling);
        if (!updatedTransform.IsValid)
        {
            return;
        }

        _previewViewportState.OffsetX = pointerPosition.X - canvasX * updatedTransform.EffectiveScale;
        _previewViewportState.OffsetY = pointerPosition.Y - canvasY * updatedTransform.EffectiveScale;
        UpdatePreviewViewportTransform();
        e.Handled = true;
    }

    private void OnPreviewViewportPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(PreviewViewport).Properties.IsLeftButtonPressed
            || !IsInsidePreviewViewport(e.GetPosition(PreviewViewport)))
        {
            return;
        }

        if (_cropWorkspace?.IsCropMode == true)
        {
            e.Handled = true;
            return;
        }

        EndPreviewPan();
        if (TryBeginSlipSlide(e))
        {
            return;
        }

        BeginObjectClick(e);
        var canvasSize = GetPreviewCanvasPixelSize();
        if (TryApplyCropModeViewportTransform(canvasSize))
        {
            return;
        }

        var transform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            canvasSize,
            PreviewRenderScaling);
        if (!transform.IsValid)
        {
            return;
        }

        _panCanMoveHorizontally = transform.ScaledWidth > PreviewViewport.Bounds.Width;
        _panCanMoveVertically   = transform.ScaledHeight > PreviewViewport.Bounds.Height;
        if (!_panCanMoveHorizontally && !_panCanMoveVertically)
        {
            return;
        }

        _isPanning         = true;
        _panStartPosition  = e.GetPosition(PreviewViewport);
        _panStartOffsetX   = transform.OffsetX;
        _panStartOffsetY   = transform.OffsetY;
        _previewPanPointer = e.Pointer;
        e.Pointer.Capture(PreviewViewport);
        e.Handled = true;
    }

    private void OnPreviewViewportPointerMoved(object? sender, PointerEventArgs e)
    {
        if (TryContinueSlipSlide(e))
        {
            return;
        }

        TrackObjectClick(e);
        if (!_isPanning)
        {
            return;
        }

        if (!e.GetCurrentPoint(PreviewViewport).Properties.IsLeftButtonPressed
            || !ReferenceEquals(e.Pointer.Captured, PreviewViewport))
        {
            EndPreviewPan(e.Pointer);
            return;
        }

        var currentPosition = e.GetPosition(PreviewViewport);
        if (_panCanMoveHorizontally)
        {
            _previewViewportState.OffsetX = _panStartOffsetX + currentPosition.X - _panStartPosition.X;
        }

        if (_panCanMoveVertically)
        {
            _previewViewportState.OffsetY = _panStartOffsetY + currentPosition.Y - _panStartPosition.Y;
        }

        // Panning is only a placement update. It intentionally bypasses quality evaluation.
        UpdatePreviewViewportTransform(notifyQuality: false);
        e.Handled = true;
    }

    private void OnPreviewViewportPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (EndSlipSlide(commit: true, e.Pointer))
        {
            e.Handled = true;
            return;
        }

        FinishObjectClick(e);
        EndPreviewPan(e.Pointer);
    }

    private void OnPreviewViewportPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        EndSlipSlide(commit: true, e.Pointer);
        EndPreviewPan(e.Pointer);
    }

    private void EndPreviewPan(IPointer? pointer = null)
    {
        ResetObjectClick();
        var capturedPointer = _previewPanPointer;
        _previewPanPointer      = null;
        _isPanning              = false;
        _panCanMoveHorizontally = false;
        _panCanMoveVertically   = false;
        if (capturedPointer is not null && ReferenceEquals(capturedPointer.Captured, PreviewViewport))
        {
            capturedPointer.Capture(null);
        }

        if (pointer is not null && !ReferenceEquals(pointer, capturedPointer)
                                && ReferenceEquals(pointer.Captured, PreviewViewport))
        {
            pointer.Capture(null);
        }
    }

    private bool IsInsidePreviewViewport(Point position) =>
        position.X >= 0d && position.X < PreviewViewport.Bounds.Width
                         && position.Y >= 0d && position.Y < PreviewViewport.Bounds.Height;

    private PixelSize GetPreviewCanvasPixelSize()
    {
        if (_previewViewModel?.PreviewBitmap is null)
        {
            return default;
        }

        // Stretch the proxy into its original-resolution canvas before applying
        // the viewport transform, so quality changes cannot resize the picture.
        var pixelSize = _previewViewModel.PreviewCanvasPixelSize;
        PreviewSurface.Width  = pixelSize.Width;
        PreviewSurface.Height = pixelSize.Height;
        return pixelSize;
    }

    private void UpdateFilmstripViewport()
    {
        if (_previewViewModel is null || FilmstripList.Bounds.Height <= 0d)
        {
            return;
        }

        // 双列缩略图按 3:2 比例随左栏宽度自适应高度，动态推导每行高度以准确估算可视区域。
        const int    columns                    = 2;
        const double thumbnailAspectRatio       = 1.5d;
        const double itemHorizontalChrome       = 14d;
        const double itemVerticalChromeAndLabel = 34d;

        var contentWidth   = Math.Max(0d, FilmstripList.Bounds.Width - FilmstripList.Padding.Left - FilmstripList.Padding.Right);
        var thumbnailWidth = Math.Max(1d, contentWidth / columns - itemHorizontalChrome);
        var rowExtent      = Math.Max(48d, thumbnailWidth / thumbnailAspectRatio + itemVerticalChromeAndLabel);

        var firstVisible = Math.Max(0, (int)Math.Floor(_filmstripVerticalOffset / rowExtent)) * columns;
        var visibleCount = Math.Max(1, (int)Math.Ceiling(FilmstripList.Bounds.Height / rowExtent) + 1) * columns;
        _previewViewModel.UpdateFilmstripViewport(firstVisible, visibleCount);
    }

    private async void OnChooseImageClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not GalleryWorkspaceViewModel { Session: var viewModel }
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storageProvider)
        {
            return;
        }

        var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title         = _localizationService.Get("FilePicker_Title", "Choose an image"),
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType(_localizationService.Get("FilePicker_Images", "Images"))
                {
                    Patterns = ["*.jpeg", "*.jpg", "*.png"],
                },
            ],
        });

        if (files.Count == 0)
        {
            return;
        }

        var imagePaths = files
            .Select(file => file.Path.LocalPath)
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .ToArray();
        if (imagePaths.Length == 0)
        {
            viewModel.ReportSourceImageLoadFailure(_localizationService.Get(
                "FilePicker_NoLocalPaths",
                "The selected images do not have local paths."));
            return;
        }

        try
        {
            await viewModel.AddImagesAsync(imagePaths);
        }
        catch (Exception exception)
        {
            viewModel.ReportSourceImageLoadFailure(exception.Message, exception);
        }
    }

    private async void OnOpenExportFolderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not GalleryWorkspaceViewModel
            {
                Session: { CanOpenExportFolder: true, LastExportFolder: { } folder }
            })
        {
            return;
        }

        try
        {
            if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher
                && await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)))
            {
                return;
            }

            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true, });
        }
        catch
        {
            // Ignore OS launcher failures when opening external file managers.
        }
    }
}
