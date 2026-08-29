using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Diagnostics;
using Watermark.App.Models.Images;
using Watermark.App.Models.Rendering;
using Watermark.App.Services.Localization;
using Watermark.App.Services.Rendering;
using Watermark.App.Services.Templates;
using Watermark.App.ViewModels;

namespace Watermark.App.Views;

public partial class MainWindow : Window {
    private const double WheelZoomFactor = 1.15d;
    private const double FilmstripWheelStep = 48d;
    private static readonly TimeSpan ImageDataCopyStatusDuration = TimeSpan.FromMilliseconds(1500);

    private readonly PreviewViewportTransformCalculator _previewViewportTransformCalculator = new();
    private readonly PreviewViewportState _previewViewportState = new() {
        Mode = PreviewZoomMode.Fit,
    };
    private readonly DispatcherTimer _imageDataCopyStatusTimer;
    private readonly ILocalizationService _localizationService;
    private readonly TemplateLoader? _templateLoader;
    private MainViewModel? _previewViewModel;
    private Border? _selectedTemplateItem;
    private bool _isPanning;
    private Point _panStartPosition;
    private double _panStartOffsetX;
    private double _panStartOffsetY;
    private bool _panCanMoveHorizontally;
    private bool _panCanMoveVertically;
    private double _filmstripHorizontalOffset;

    public MainWindow() : this(null, null) {
    }

    public MainWindow(
        TemplateLoader? templateLoader,
        ILocalizationService? localizationService = null) {
        _templateLoader = templateLoader;
        _localizationService = localizationService ?? LocalizationService.English;
        InitializeComponent();
        _imageDataCopyStatusTimer = new DispatcherTimer {
            Interval = ImageDataCopyStatusDuration,
        };
        _imageDataCopyStatusTimer.Tick += OnImageDataCopyStatusTimerTick;
        FilmstripRow.AddHandler(
            InputElement.PointerWheelChangedEvent,
            OnFilmstripPointerWheelChanged,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        _selectedTemplateItem = MinimalTemplateItem;
        DataContextChanged += OnDataContextChanged;
        ScalingChanged += OnScalingChanged;
        Opened += OnOpened;
        Closed += OnClosed;
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e) {
        if (e.Handled
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || IsInteractivePointerSource(e.Source as Visual)) {
            return;
        }

        BeginMoveDrag(e);
    }

    private bool IsInteractivePointerSource(Visual? source) {
        for (var visual = source; visual is not null; visual = visual.GetVisualParent()) {
            if (visual is Button or ToggleButton or CheckBox or ComboBox or TextBox or ListBoxItem or ScrollBar or Slider) {
                return true;
            }
        }

        return false;
    }

    private void OnContentTokenPickerButtonClick(object? sender, RoutedEventArgs e) {
        if (sender is not Control { DataContext: ContentSlotEditorViewModel slot }
            || DataContext is not MainViewModel viewModel) {
            return;
        }

        viewModel.ContentEditor.SelectContentTarget(slot.Target);
    }

    private void OnContentSlotPointerPressed(object? sender, PointerPressedEventArgs e) {
        if (e.Handled
            || sender is not Control { DataContext: ContentSlotEditorViewModel slot }
            || !e.GetCurrentPoint(sender as Visual ?? this).Properties.IsLeftButtonPressed
            || IsInteractivePointerSource(e.Source as Visual)
            || DataContext is not MainViewModel viewModel) {
            return;
        }

        viewModel.ContentEditor.OpenTextStyleEditor(slot.Target);
        e.Handled = true;
    }

    private void OnFontSizeComboBoxLostFocus(object? sender, RoutedEventArgs e) {
        if (sender is Control { DataContext: ContentSlotEditorViewModel slot }) {
            slot.TextStyleEditor?.SizeEditor?.Commit();
        } else if (DataContext is MainViewModel viewModel) {
            viewModel.TypographyEditor.CurrentTarget?.SizeEditor?.Commit();
        }
    }

    private void OnFontSizeComboBoxKeyDown(object? sender, KeyEventArgs e) {
        if (e.Key != Key.Enter) {
            return;
        }

        if (sender is Control { DataContext: ContentSlotEditorViewModel slot }) {
            slot.TextStyleEditor?.SizeEditor?.Commit();
        } else if (DataContext is MainViewModel viewModel) {
            viewModel.TypographyEditor.CurrentTarget?.SizeEditor?.Commit();
        }

        e.Handled = true;
    }

    private async void OnImageDataHeaderDoubleTapped(object? sender, TappedEventArgs e) {
        if (DataContext is not MainViewModel { ImageData.CanCopy: true } viewModel) {
            return;
        }

        if (await TryCopyImageDataAsync(viewModel.ImageData.ClipboardText)) {
            e.Handled = true;
        }
    }

    private async void OnImageDataValueDoubleTapped(object? sender, TappedEventArgs e) {
        if (sender is not Control { DataContext: ImageDataField field }) {
            return;
        }

        if (await TryCopyImageDataAsync(field.Value)) {
            e.Handled = true;
        }
    }

    private async Task<bool> TryCopyImageDataAsync(string text) {
        if (string.IsNullOrEmpty(text) || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) {
            return false;
        }

        try {
            await clipboard.SetValueAsync(DataFormat.Text, text);
            ShowImageDataCopiedStatus();
            return true;
        }
        catch (Exception exception) {
            Trace.WriteLine($"Image Data clipboard copy failed: {exception}");
            return false;
        }
    }

    private void ShowImageDataCopiedStatus() {
        _imageDataCopyStatusTimer.Stop();
        ImageDataCopyStatus.IsVisible = true;
        _imageDataCopyStatusTimer.Start();
    }

    private void OnImageDataCopyStatusTimerTick(object? sender, EventArgs e) {
        _imageDataCopyStatusTimer.Stop();
        ImageDataCopyStatus.IsVisible = false;
    }

    private void OnSpacingSliderPointerReleased(object? sender, PointerReleasedEventArgs e) {
        if (sender is Slider { DataContext: PercentagePropertyEditorViewModel editor }) {
            editor.CommitNow();
        }
    }

    private void OnSpacingSliderLostFocus(object? sender, RoutedEventArgs e) {
        if (sender is Slider { DataContext: PercentagePropertyEditorViewModel editor }) {
            editor.CommitNow();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) {
        Close();
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeClick(object? sender, RoutedEventArgs e) {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnPreviewViewportSizeChanged(object? sender, SizeChangedEventArgs e) {
        ResetPreviewViewportToFit();
        UpdateFilmstripViewport();
    }

    private void OnDataContextChanged(object? sender, EventArgs e) {
        if (_previewViewModel is not null) {
            _previewViewModel.PropertyChanged -= OnPreviewViewModelPropertyChanged;
        }

        _previewViewModel = DataContext as MainViewModel;
        if (_previewViewModel is not null) {
            _previewViewModel.PropertyChanged += OnPreviewViewModelPropertyChanged;
            SyncTemplateSelection(_previewViewModel.ActiveTemplateId);
        }

        UpdatePreviewViewportTransform();
    }

    private void OnPreviewViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(MainViewModel.ActiveTemplateId)
            && _previewViewModel is not null) {
            SyncTemplateSelection(_previewViewModel.ActiveTemplateId);
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.SelectedImage)) {
            ResetPreviewViewportToFit();
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.PreviewBitmap)) {
            UpdatePreviewViewportTransform();
        }
    }

    private void OnScalingChanged(object? sender, EventArgs e) {
        UpdatePreviewViewportTransform();
    }

    private void OnOpened(object? sender, EventArgs e) {
        // The first DataContext update happens before layout. Re-submit the
        // viewport once it has a real size so an image loaded at startup or
        // immediately after opening can always enqueue its first preview.
        ResetPreviewViewportToFit();
        UpdateFilmstripViewport();
    }

    private void OnClosed(object? sender, EventArgs e) {
        _imageDataCopyStatusTimer.Stop();
    }

    private void OnFilmstripSizeChanged(object? sender, SizeChangedEventArgs e) {
        UpdateFilmstripViewport();
    }

    private void OnFilmstripScrollChanged(object? sender, ScrollChangedEventArgs e) {
        _filmstripHorizontalOffset = Math.Max(0d, _filmstripHorizontalOffset + e.OffsetDelta.X);
        UpdateFilmstripViewport();
    }

    private void OnFilmstripPointerWheelChanged(object? sender, PointerWheelEventArgs e) {
        var scrollViewer = FilmstripList.GetVisualDescendants()
            .OfType<ScrollViewer>()
            .FirstOrDefault();
        if (scrollViewer is null) {
            return;
        }

        var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y)
            ? e.Delta.X
            : e.Delta.Y;
        if (Math.Abs(delta) < double.Epsilon) {
            return;
        }

        var maxOffsetX = Math.Max(0d, scrollViewer.Extent.Width - scrollViewer.Viewport.Width);
        if (maxOffsetX <= 0d) {
            return;
        }

        var nextOffsetX = Math.Clamp(
            scrollViewer.Offset.X - delta * FilmstripWheelStep,
            0d,
            maxOffsetX);
        scrollViewer.Offset = new Vector(nextOffsetX, scrollViewer.Offset.Y);
        e.Handled = true;
    }

    private void OnFilmstripItemDoubleTapped(object? sender, TappedEventArgs e) {
        if (sender is not Border { DataContext: ImageItemViewModel image }
            || DataContext is not MainViewModel viewModel) {
            return;
        }

        image.IsSelected = true;
        viewModel.SelectedImage = image;
        e.Handled = true;
    }

    private void OnTemplateItemPointerPressed(object? sender, PointerPressedEventArgs e) {
        if (_templateLoader is null
            || sender is not Border templateItem
            || templateItem.Tag is not string templateId
            || GetTemplateDirectoryName(templateId) is not string templateDirectory
            || !e.GetCurrentPoint(templateItem).Properties.IsLeftButtonPressed
            || DataContext is not MainViewModel viewModel) {
            return;
        }

        e.Handled = true;
        var templatePath = Path.Combine(
            AppContext.BaseDirectory,
            "templates",
            templateDirectory,
            "template.json");

        try {
            var loadResult = _templateLoader.LoadWithCapabilities(templatePath);
            viewModel.SetActiveTemplate(loadResult.Template, loadResult.Capabilities);
            SetSelectedTemplateItem(templateItem);
        }
        catch (TemplateLoadException exception) {
            Trace.WriteLine($"Template selection failed: {exception}");
        }
    }

    private void SyncTemplateSelection(string? templateId) {
        var templateItem = templateId switch {
            "minimal" => MinimalTemplateItem,
            "classic-camera" => ClassicCameraTemplateItem,
            _ => null,
        };

        if (templateItem is null) {
            _selectedTemplateItem?.Classes.Remove("selected");
            _selectedTemplateItem = null;
            return;
        }

        SetSelectedTemplateItem(templateItem);
    }

    internal static string? GetTemplateDirectoryName(string? templateId) {
        return templateId switch {
            "minimal" => "minimal",
            "classic-camera" => "classic_camera",
            _ => null,
        };
    }

    private void SetSelectedTemplateItem(Border templateItem) {
        if (!ReferenceEquals(_selectedTemplateItem, templateItem)) {
            _selectedTemplateItem?.Classes.Remove("selected");
            _selectedTemplateItem = templateItem;
        }

        if (!templateItem.Classes.Contains("selected")) {
            templateItem.Classes.Add("selected");
        }
    }

    private void ResetPreviewViewportToFit() {
        _isPanning = false;
        _panCanMoveHorizontally = false;
        _panCanMoveVertically = false;
        _previewViewportState.Mode = PreviewZoomMode.Fit;
        _previewViewportState.CustomZoom = 1d;
        _previewViewportState.OffsetX = 0d;
        _previewViewportState.OffsetY = 0d;
        UpdatePreviewViewportTransform();
    }

    private void UpdatePreviewViewportTransform(bool notifyQuality = true) {
        // Viewport geometry is meaningful before a bitmap exists: it lets the
        // ViewModel choose the first Proxy level. Applying a Transform still
        // waits for valid bitmap geometry below.
        if (notifyQuality) {
            _previewViewModel?.UpdatePreviewViewport(
                _previewViewportState,
                PreviewViewport.Bounds.Size,
                RenderScaling);
        }

        var transform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            GetPreviewSurfacePixelSize(),
            RenderScaling);

        if (!transform.IsValid) {
            return;
        }

        if (PreviewSurface.RenderTransform is not MatrixTransform previewSurfaceTransform) {
            return;
        }

        previewSurfaceTransform.Matrix = new Matrix(
            transform.EffectiveScale,
            0d,
            0d,
            transform.EffectiveScale,
            transform.OffsetX,
            transform.OffsetY);
    }

    private void OnPreviewViewportPointerWheelChanged(object? sender, PointerWheelEventArgs e) {
        if (_previewViewModel?.PreviewBitmap is null || Math.Abs(e.Delta.Y) < double.Epsilon) {
            return;
        }

        var previousTransform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            GetPreviewSurfacePixelSize(),
            RenderScaling);
        if (!previousTransform.IsValid) {
            return;
        }

        var pointerPosition = e.GetPosition(PreviewViewport);
        var canvasX = (pointerPosition.X - previousTransform.OffsetX) / previousTransform.EffectiveScale;
        var canvasY = (pointerPosition.Y - previousTransform.OffsetY) / previousTransform.EffectiveScale;
        var currentCustomZoom = previousTransform.EffectiveScale * RenderScaling;
        var direction = e.Delta.Y > 0d ? WheelZoomFactor : 1d / WheelZoomFactor;
        var requestedCustomZoom = Math.Clamp(
            currentCustomZoom * direction,
            PreviewViewportState.MinimumCustomZoom,
            PreviewViewportState.MaximumCustomZoom);

        _previewViewportState.Mode = PreviewZoomMode.Custom;
        _previewViewportState.CustomZoom = requestedCustomZoom;

        var updatedTransform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            GetPreviewSurfacePixelSize(),
            RenderScaling);
        if (!updatedTransform.IsValid) {
            return;
        }

        _previewViewportState.OffsetX = pointerPosition.X - canvasX * updatedTransform.EffectiveScale;
        _previewViewportState.OffsetY = pointerPosition.Y - canvasY * updatedTransform.EffectiveScale;
        UpdatePreviewViewportTransform();
        e.Handled = true;
    }

    private void OnPreviewViewportPointerPressed(object? sender, PointerPressedEventArgs e) {
        if (!e.GetCurrentPoint(PreviewViewport).Properties.IsLeftButtonPressed) {
            return;
        }

        var transform = _previewViewportTransformCalculator.Calculate(
            _previewViewportState,
            PreviewViewport.Bounds.Size,
            GetPreviewSurfacePixelSize(),
            RenderScaling);
        if (!transform.IsValid) {
            return;
        }

        _panCanMoveHorizontally = transform.ScaledWidth > PreviewViewport.Bounds.Width;
        _panCanMoveVertically = transform.ScaledHeight > PreviewViewport.Bounds.Height;
        if (!_panCanMoveHorizontally && !_panCanMoveVertically) {
            return;
        }

        _isPanning = true;
        _panStartPosition = e.GetPosition(PreviewViewport);
        _panStartOffsetX = transform.OffsetX;
        _panStartOffsetY = transform.OffsetY;
        e.Pointer.Capture(PreviewViewport);
        e.Handled = true;
    }

    private void OnPreviewViewportPointerMoved(object? sender, PointerEventArgs e) {
        if (!_isPanning) {
            return;
        }

        var currentPosition = e.GetPosition(PreviewViewport);
        if (_panCanMoveHorizontally) {
            _previewViewportState.OffsetX = _panStartOffsetX + currentPosition.X - _panStartPosition.X;
        }

        if (_panCanMoveVertically) {
            _previewViewportState.OffsetY = _panStartOffsetY + currentPosition.Y - _panStartPosition.Y;
        }

        // Panning is only a placement update. It intentionally bypasses quality evaluation.
        UpdatePreviewViewportTransform(notifyQuality: false);
        e.Handled = true;
    }

    private void OnPreviewViewportPointerReleased(object? sender, PointerReleasedEventArgs e) {
        EndPreviewPan(e.Pointer);
    }

    private void OnPreviewViewportPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) {
        EndPreviewPan(e.Pointer);
    }

    private void EndPreviewPan(IPointer pointer) {
        if (!_isPanning) {
            return;
        }

        _isPanning = false;
        _panCanMoveHorizontally = false;
        _panCanMoveVertically = false;
        if (ReferenceEquals(pointer.Captured, PreviewViewport)) {
            pointer.Capture(null);
        }
    }

    private PixelSize GetPreviewSurfacePixelSize() {
        var previewBitmap = _previewViewModel?.PreviewBitmap;
        if (previewBitmap is null) {
            return default;
        }

        var pixelSize = previewBitmap.PixelSize;
        PreviewSurface.Width = pixelSize.Width;
        PreviewSurface.Height = pixelSize.Height;
        return pixelSize;
    }

    private void UpdateFilmstripViewport() {
        if (_previewViewModel is null || FilmstripList.Bounds.Width <= 0d) {
            return;
        }

        const double itemExtent = 144d;
        var firstVisible = Math.Max(0, (int)Math.Floor(_filmstripHorizontalOffset / itemExtent));
        var visibleCount = Math.Max(1, (int)Math.Ceiling(FilmstripList.Bounds.Width / itemExtent) + 1);
        _previewViewModel.UpdateFilmstripViewport(firstVisible, visibleCount);
    }

    private async void OnChooseImageClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not MainViewModel viewModel) {
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = _localizationService.Get("FilePicker_Title", "Choose an image"),
            AllowMultiple = true,
            FileTypeFilter = [
                new FilePickerFileType(_localizationService.Get("FilePicker_Images", "Images")) {
                    Patterns = ["*.jpeg", "*.jpg", "*.png"],
                },
            ],
        });

        if (files.Count == 0) {
            return;
        }

        var imagePaths = files
            .Select(file => file.Path.LocalPath)
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .ToArray();
        if (imagePaths.Length == 0) {
            viewModel.ReportSourceImageLoadFailure(_localizationService.Get(
                "FilePicker_NoLocalPaths",
                "The selected images do not have local paths."));
            return;
        }

        try {
            await viewModel.AddImagesAsync(imagePaths);
        }
        catch (Exception exception) {
            viewModel.ReportSourceImageLoadFailure(exception.Message);
        }
    }

    private async void OnChooseOutputFolderClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not MainViewModel viewModel) {
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions {
            Title = _localizationService.Get("FolderPicker_OutputTitle", "Choose an output folder"),
            AllowMultiple = false,
        });
        if (folders.Count == 0 || string.IsNullOrWhiteSpace(folders[0].Path.LocalPath)) {
            return;
        }

        viewModel.OutputEditor.DestinationFolder = folders[0].Path.LocalPath;
    }
}
