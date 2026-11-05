using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryPhotoSessionViewModel {
    public async Task AddImagesAsync(IEnumerable<string> imagePaths) {
        ArgumentNullException.ThrowIfNull(imagePaths);
        if (_isDisposed || IsExporting) {
            return;
        }

        var paths = imagePaths
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (paths.Length == 0) {
            return;
        }

        SetStatus(
            "Status_ReadingImages",
            "Reading {0} image file(s)…",
            paths.Length);
        var results = new System.Collections.Concurrent.ConcurrentDictionary<string, ImageProbe>(StringComparer.OrdinalIgnoreCase);
        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        try {
            await Parallel.ForEachAsync(
                paths,
                new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = _lifetime.Token },
                (path, _) => {
                    try {
                        results[path] = _imageProbeService.Probe(path);
                    }
                    catch (Exception exception) {
                        failures.Enqueue($"{Path.GetFileName(path)}: {exception.Message}");
                    }

                    return ValueTask.CompletedTask;
                });
        } catch (OperationCanceledException) when (_isDisposed) {
            return;
        }

        if (_isDisposed || IsExporting) {
            return;
        }

        ImageItemViewModel? firstAddedOrChanged = null;
        foreach (var path in paths) {
            if (!results.TryGetValue(path, out var probe)) {
                continue;
            }

            var existingIndex = FindImageIndex(probe.Identity);
            if (existingIndex >= 0) {
                var existing = Images[existingIndex];
                if (existing.Version == probe.Version) {
                    firstAddedOrChanged ??= existing;
                    continue;
                }

                var wasSelected = existing.IsSelected;
                UntrackImage(existing);
                _thumbnailScheduler.CancelImage(existing.Identity);
                _thumbnailCache.RemoveImage(existing.Identity);
                existing.Dispose();
                var refreshed = new ImageItemViewModel(probe, _thumbnailSettings.ThumbnailLongEdge) {
                    IsSelected = wasSelected,
                };
                TrackImage(refreshed);
                Images[existingIndex] = refreshed;
                firstAddedOrChanged ??= refreshed;
                continue;
            }

            var item = new ImageItemViewModel(probe, _thumbnailSettings.ThumbnailLongEdge);
            TrackImage(item);
            Images.Add(item);
            firstAddedOrChanged ??= item;
        }

        if (firstAddedOrChanged is not null) {
            if (SelectedImageCount == 0) {
                firstAddedOrChanged.IsSelected = true;
            }
            SelectedImage = firstAddedOrChanged;
        }

        UpdateFilmstripViewport(_visibleFilmstripStart, _visibleFilmstripCount);
        RefreshImageSelectionState();
        if (failures.IsEmpty) {
            SetStatus(
                "Status_ImagesAdded",
                "Added {0} image(s).",
                results.Count);
        } else {
            SetStatus(
                "Status_ImagesAddedWithFailures",
                "Added {0} image(s); {1} could not be read.",
                results.Count,
                failures.Count);
        }
    }

    public void ReportSourceImageLoadFailure(string message) {
        SetStatus(
            "Status_SourceImageLoadFailed",
            "Unable to load source image: {0}",
            message);
    }

    [RelayCommand(CanExecute = nameof(CanCancelExport))]
    private void CancelExport() {
        if (_exportCancellation is null || IsCancellingExport) {
            return;
        }

        IsCancellingExport = true;
        _exportCancellation.Cancel();
    }

    [RelayCommand(CanExecute = nameof(CanExportSelected))]
    private Task ExportSelectedAsync() => _export?.Invoke() ?? Task.CompletedTask;

    private bool CanExportSelected() => !_isDisposed && (_canExport?.Invoke() ?? false);

    private bool CanCancelExport() {
        return IsExporting && !IsCancellingExport;
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedImage))]
    private void RemoveSelectedImage() {
        if (!CanRemoveSelectedImage() || SelectedImage is null) {
            return;
        }

        var removedIndex = Images.IndexOf(SelectedImage);
        if (removedIndex < 0) {
            return;
        }

        var removed = SelectedImage;
        UntrackImage(removed);
        _thumbnailScheduler.CancelImage(removed.Identity);
        _thumbnailCache.RemoveImage(removed.Identity);
        Images.RemoveAt(removedIndex);
        removed.Dispose();
        SelectedImage = Images.Count == 0
            ? null
            : Images[Math.Min(removedIndex, Images.Count - 1)];
        UpdateFilmstripViewport(_visibleFilmstripStart, _visibleFilmstripCount);
        RefreshImageSelectionState();
    }

    /// <summary>
    /// Applies a thumbnail click. A plain click selects only that photo and previews it;
    /// toggle and range clicks change the selection while keeping the previewed photo.
    /// </summary>
    public void SelectPhoto(ImageItemViewModel photo, PhotoSelectionMode mode) {
        ArgumentNullException.ThrowIfNull(photo);
        if (_isDisposed || !Images.Contains(photo)) return;
        switch (mode) {
            case PhotoSelectionMode.Toggle:
                photo.IsSelected = !photo.IsSelected;
                SelectedImage ??= photo;
                break;
            case PhotoSelectionMode.Range when SelectedImage is { } anchor && Images.Contains(anchor):
                var start = Images.IndexOf(anchor);
                var end = Images.IndexOf(photo);
                var (low, high) = start <= end ? (start, end) : (end, start);
                for (var index = 0; index < Images.Count; index++) Images[index].IsSelected = index >= low && index <= high;
                break;
            default:
                foreach (var image in Images) image.IsSelected = ReferenceEquals(image, photo);
                SelectedImage = photo;
                break;
        }
        RefreshImageSelectionState();
    }

    [RelayCommand(CanExecute = nameof(CanChangeImageCollection))]
    private void ToggleSelectAllImages() {
        if (!CanChangeImageCollection()) {
            return;
        }

        var shouldSelect = !AreAllImagesSelected;
        foreach (var image in Images) {
            image.IsSelected = shouldSelect;
        }

        RefreshImageSelectionState();
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedImages))]
    private void RemoveSelectedImages() {
        if (!CanRemoveSelectedImages()) {
            return;
        }

        var selectedImages = Images.Where(static image => image.IsSelected).ToArray();
        if (selectedImages.Length == 0) {
            return;
        }

        var selectedSet = selectedImages.ToHashSet();
        var selectedImageIndex = SelectedImage is null ? -1 : Images.IndexOf(SelectedImage);
        var selectedImageWasRemoved = SelectedImage is not null && selectedSet.Contains(SelectedImage);
        var survivors = Images.Where(image => !selectedSet.Contains(image)).ToArray();
        var nextImage = selectedImageWasRemoved && survivors.Length > 0
            ? survivors[Math.Min(Math.Max(selectedImageIndex, 0), survivors.Length - 1)]
            : SelectedImage;

        if (selectedImageWasRemoved) {
            SelectedImage = null;
        }

        foreach (var image in selectedImages) {
            var imageIndex = Images.IndexOf(image);
            if (imageIndex < 0) {
                continue;
            }

            UntrackImage(image);
            _thumbnailScheduler.CancelImage(image.Identity);
            _thumbnailCache.RemoveImage(image.Identity);
            Images.RemoveAt(imageIndex);
            image.Dispose();
        }

        if (nextImage is not null && Images.Contains(nextImage)) {
            SelectedImage = nextImage;
        }

        UpdateFilmstripViewport(_visibleFilmstripStart, _visibleFilmstripCount);
        RefreshImageSelectionState();
        SetStatus(
            "Status_SelectedImagesRemoved",
            "Removed {0} selected image(s).",
            selectedImages.Length);
    }

    [RelayCommand(CanExecute = nameof(CanChangeImageCollection))]
    private void ClearImages() {
        if (!CanChangeImageCollection()) {
            return;
        }

        _visibleFilmstripStart = 0;
        _visibleFilmstripCount = 0;
        _thumbnailInterest = [];
        SelectedImage = null;
        foreach (var image in Images) {
            UntrackImage(image);
            _thumbnailScheduler.CancelImage(image.Identity);
            _thumbnailCache.RemoveImage(image.Identity);
            image.Dispose();
        }

        Images.Clear();
        _thumbnailScheduler.CancelExcept(_thumbnailInterest);
        ImageData.Clear();
        RefreshImageSelectionState();
        SetStatus("Status_ImagesCleared", "Image collection cleared.");
    }

    private bool CanChangeImageCollection() => !_isDisposed && !IsExporting && Images.Count > 0;

    private bool CanRemoveSelectedImages() => !_isDisposed && !IsExporting && HasSelectedImages;

    private bool CanRemoveSelectedImage() => !_isDisposed && !IsExporting && SelectedImage is not null;

    private void NotifyCollectionCommands() {
        ToggleSelectAllImagesCommand.NotifyCanExecuteChanged();
        RemoveSelectedImagesCommand.NotifyCanExecuteChanged();
        RemoveSelectedImageCommand.NotifyCanExecuteChanged();
        ClearImagesCommand.NotifyCanExecuteChanged();
    }

    public void UpdateFilmstripViewport(int visibleStart, int visibleCount) {
        _visibleFilmstripStart = Math.Max(0, visibleStart);
        _visibleFilmstripCount = Math.Max(0, visibleCount);
        RefreshThumbnailRequests();
    }

    /// <summary>
    /// Accepts current Viewport geometry without duplicating any transform or
    /// Fit mathematics in the View. Pan callers never invoke this method.
    /// </summary>
    public void UpdatePreviewViewport(
        PreviewViewportState state,
        Size viewportLogicalSize,
        double renderScaling) {
        ArgumentNullException.ThrowIfNull(state);

        _previewViewportInput = new PreviewViewportInput(
            state.Mode,
            state.CustomZoom,
            state.OffsetX,
            state.OffsetY,
            viewportLogicalSize,
            renderScaling);
        RequestPreview();
    }

    private void RefreshThumbnailRequests() {
        if (_isDisposed) return;
        var prioritized = new Dictionary<ImageItemViewModel, ThumbnailPriority>();
        if (SelectedImage is not null && Images.Contains(SelectedImage)) {
            prioritized[SelectedImage] = ThumbnailPriority.Selected;
        }

        var visibleEnd = Math.Min(Images.Count, checked(_visibleFilmstripStart + _visibleFilmstripCount));
        for (var index = Math.Min(_visibleFilmstripStart, Images.Count); index < visibleEnd; index++) {
            prioritized.TryAdd(Images[index], ThumbnailPriority.Visible);
        }

        var nearStart = Math.Max(0, _visibleFilmstripStart - _thumbnailSettings.NearVisibleDistance);
        var nearEnd = Math.Min(Images.Count, checked(visibleEnd + _thumbnailSettings.NearVisibleDistance));
        for (var index = nearStart; index < nearEnd; index++) {
            prioritized.TryAdd(Images[index], ThumbnailPriority.NearVisible);
        }

        var nextInterest = prioritized.Keys.Select(static image => image.ThumbnailKey).ToHashSet();
        foreach (var image in Images) {
            if (!nextInterest.Contains(image.ThumbnailKey)) {
                _thumbnailCache.SetRetention(image.ThumbnailKey, ThumbnailPriority.Remaining);
                image.ClearThumbnail();
            }
        }

        _thumbnailInterest = nextInterest;
        _thumbnailScheduler.CancelExcept(_thumbnailInterest);
        foreach (var (image, priority) in prioritized.OrderBy(pair => pair.Value)) {
            _thumbnailCache.SetRetention(image.ThumbnailKey, priority);
            if (image.ThumbnailBitmap is not null) {
                continue;
            }

            image.SetThumbnailLoading();
            var key = image.ThumbnailKey;
            _thumbnailScheduler.Request(
                image.CreateThumbnailRequest(),
                priority,
                lease => {
                    if (_thumbnailInterest.Contains(key) && Images.Contains(image)) {
                        image.SetThumbnail(lease);
                    } else {
                        lease.Dispose();
                    }
                },
                _ => {
                    if (_thumbnailInterest.Contains(key) && Images.Contains(image)) {
                        image.SetThumbnailFailure();
                    }
                });
        }
    }

    private int FindImageIndex(string identity) {
        for (var index = 0; index < Images.Count; index++) {
            if (StringComparer.OrdinalIgnoreCase.Equals(Images[index].Identity, identity)) {
                return index;
            }
        }

        return -1;
    }

    private void TrackImage(ImageItemViewModel image) {
        if (_trackedImages.Add(image)) image.PropertyChanged += OnImagePropertyChanged;
    }

    private void UntrackImage(ImageItemViewModel image) {
        if (!_trackedImages.Remove(image)) return;
        image.PropertyChanged -= OnImagePropertyChanged;
        _imageMetadataEdits.Remove(image.Identity);
    }

    private void OnImagePropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(ImageItemViewModel.IsSelected)) {
            RefreshImageSelectionState();
        }
    }

    private void OnOutputEditorPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(OutputEditorViewModel.CanReset)) {
            OnPropertyChanged(nameof(CanResetOutput));
        }
        if (e.PropertyName is nameof(OutputEditorViewModel.DestinationFolder)
            or nameof(OutputEditorViewModel.FormatMode)
            or nameof(OutputEditorViewModel.JpegQuality)) {
            ClearExportResult();
        }
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
    }

    private void RefreshImageSelectionState() {
        ClearExportResult();
        OnPropertyChanged(nameof(CanImportFromPreview));
        var selectedCount = Images.Count(static image => image.IsSelected);
        SelectedImageCount = selectedCount;
        AreAllImagesSelected = Images.Count > 0 && selectedCount == Images.Count;
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(ExportSelectedLabel));
        OutputEditor.UpdateSelection(
            selectedCount,
            Images.Count(static image => image.IsSelected && image.Format == ImageFileFormat.Jpeg),
            Images.Count(static image => image.IsSelected && image.Format == ImageFileFormat.Png));
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
        NotifyCollectionCommands();
    }

    private void SetLoadedImage(LoadedImage? loadedImage) {
        if (ReferenceEquals(_loadedImage, loadedImage)) {
            return;
        }

        _loadedImage = loadedImage;
    }

    private void ApplyImageMetadataOverride(ImageMetadataOverride metadataOverride) {
        ArgumentNullException.ThrowIfNull(metadataOverride);
        if (metadataOverride.IsEmpty || SelectedImage is not { } image || _originalLoadedImage is null) {
            return;
        }

        var mergedOverride = _imageMetadataEdits.TryGetValue(image.Identity, out var edits)
            && edits.Version == image.Version
                ? edits.MetadataOverride.Merge(metadataOverride)
                : metadataOverride;
        _imageMetadataEdits[image.Identity] = new ImageMetadataEditSession(image.Version, mergedOverride);
        var loadedImage = _originalLoadedImage.WithMetadata(mergedOverride.ApplyTo(_originalLoadedImage.Metadata));
        image.Metadata = loadedImage.Metadata;
        SetLoadedImage(loadedImage);
        ImageData.SetImage(_imageDataFormatter.Format(image.DisplayName, loadedImage), loadedImage.Metadata);
        RequestPreview();
    }

    private void OnImagesChanged(object? sender, NotifyCollectionChangedEventArgs e) {
        foreach (var tracked in _trackedImages.Where(image => !Images.Contains(image)).ToArray()) UntrackImage(tracked);
        foreach (var image in Images) TrackImage(image);
        if (SelectedImage is not null && !Images.Contains(SelectedImage)) SelectedImage = null;
        RefreshImageSelectionState();
    }

    partial void OnSelectedImageChanged(ImageItemViewModel? oldValue, ImageItemViewModel? newValue) {
        if (oldValue is not null) oldValue.IsCurrent = false;
        if (newValue is not null) newValue.IsCurrent = true;
    }

    partial void OnSelectedImageChanged(ImageItemViewModel? value) {
        if (_isDisposed) return;
        PhotoChanged?.Invoke();
        RemoveSelectedImageCommand.NotifyCanExecuteChanged();
        _selectedImageLoadCancellation?.Cancel();
        _selectedImageLoadCancellation?.Dispose();
        _selectedImageLoadCancellation = null;
        _originalLoadedImage = null;
        SetLoadedImage(null);
        _fullCanvasPixelSize = default;
        SetPreviewBitmap(null);
        RefreshThumbnailRequests();
        HasSourceImage = false;
        if (value is null) { ImageData.Clear(); return; }
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _selectedImageLoadCancellation = cancellation;
        ImageData.BeginLoading(value.DisplayName);
        SetStatus("Status_LoadingImage", "Loading {0}…", value.DisplayName);
        _ = LoadSelectedImageAsync(value, cancellation.Token);
    }

    private async Task LoadSelectedImageAsync(ImageItemViewModel image, CancellationToken cancellationToken) {
        try {
            var source = await Task.Run(() => _imageService.Open(image.SourcePath), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (_isDisposed || !ReferenceEquals(SelectedImage, image) || !Images.Contains(image)) return;
            _originalLoadedImage = source;
            if (_imageMetadataEdits.TryGetValue(image.Identity, out var edits) && edits.Version == image.Version) {
                source = source.WithMetadata(edits.MetadataOverride.ApplyTo(source.Metadata));
            }
            image.Metadata = source.Metadata;
            SetLoadedImage(source);
            ImageData.SetImage(_imageDataFormatter.Format(image.DisplayName, source), source.Metadata);
            HasSourceImage = true;
            SetStatus("Status_ImageLoadedChooseTemplate", "Loaded {0}; choose a template to render its preview.", image.DisplayName);
            RequestPreview();
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        } catch (Exception exception) {
            if (!_isDisposed && ReferenceEquals(SelectedImage, image)) {
                ImageData.SetUnavailable(image.DisplayName);
                ReportSourceImageLoadFailure(exception.Message);
            }
        }
    }

}
