using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryPhotoSessionViewModel
{
    private static readonly string[] ImportableExtensions = [".jpg", ".jpeg", ".png"];

    /// <summary>Whether dropped files can be imported right now.</summary>
    public bool CanAcceptDroppedImages => !IsDisposed && !IsExporting;

    /// <summary>Photos among dropped paths: supported files, plus the supported files directly inside dropped folders.</summary>
    internal static IReadOnlyList<string> ExpandImportablePaths(IEnumerable<string> paths) =>
        InspectDroppedPaths(paths).ImportablePaths;

    private static DroppedPathInspection InspectDroppedPaths(IEnumerable<string> paths)
    {
        var importable        = new List<string>();
        var unsupportedFiles  = new List<string>();
        var folderUnsupported = new List<string>();
        var droppedFolders    = 0;
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (Directory.Exists(path))
            {
                droppedFolders++;
                try
                {
                    var folderFiles = Directory.EnumerateFiles(path)
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    foreach (var file in folderFiles)
                    {
                        if (IsImportableImagePath(file))
                        {
                            importable.Add(file);
                        }
                        else
                        {
                            folderUnsupported.Add(file);
                        }
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // An unreadable folder contributes nothing; the other dropped items still import.
                }
            }
            else if (IsImportableImagePath(path))
            {
                importable.Add(path);
            }
            else
            {
                unsupportedFiles.Add(path);
            }
        }

        return new DroppedPathInspection(importable, unsupportedFiles, folderUnsupported, droppedFolders);
    }

    internal static bool IsImportableImagePath(string path) =>
        ImportableExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Imports photos dragged onto the window; reports when nothing dropped was a supported photo.</summary>
    public async Task ImportDroppedPathsAsync(IEnumerable<string> paths)
    {
        if (!CanAcceptDroppedImages)
        {
            return;
        }

        DismissImportErrorDialog();
        var inspection = InspectDroppedPaths(paths);
        if (inspection.ImportablePaths.Count == 0)
        {
            SetStatus("Gallery_DropUnsupported", "Only JPEG and PNG photos can be imported.");
            var unsupportedSource = inspection.UnsupportedFilePaths.Count > 0
                ? inspection.UnsupportedFilePaths
                : inspection.FolderUnsupportedFilePaths;
            var entries = BuildUnsupportedEntries(unsupportedSource);
            SetSessionDiagnostic(_diagnostics.ReportWarning(
                "Gallery.Import",
                StatusMessage,
                details: entries.Count > 0 ? entries.Select(entry => entry.FileName).ToArray() : null));
            SetImportErrorDialog(new ImportErrorPresentation(
                ImportedCount: 0,
                DroppedFoldersOnly: inspection.DroppedFolderCount > 0 && inspection.UnsupportedFilePaths.Count == 0,
                Entries: entries));
            return;
        }

        await AddImagesCoreAsync(inspection.ImportablePaths, inspection.UnsupportedFilePaths);
    }

    public Task AddImagesAsync(IEnumerable<string> imagePaths) =>
        AddImagesCoreAsync(imagePaths, unsupportedDroppedPaths: []);

    private async Task AddImagesCoreAsync(
        IEnumerable<string> imagePaths,
        IReadOnlyList<string> unsupportedDroppedPaths)
    {
        ArgumentNullException.ThrowIfNull(imagePaths);
        if (IsDisposed || IsExporting)
        {
            return;
        }

        DismissImportErrorDialog();
        var paths = imagePaths
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (paths.Length == 0)
        {
            return;
        }

        SetStatus(
            "Status_ReadingImages",
            "Reading {0} image file(s)…",
            paths.Length);
        var results =
            new System.Collections.Concurrent.ConcurrentDictionary<string, ImageProbe>(StringComparer
                .OrdinalIgnoreCase);
        var failures =
            new System.Collections.Concurrent.ConcurrentQueue<(string FileName, string Detail, Exception Exception)>();
        try
        {
            await Parallel.ForEachAsync(
                paths,
                new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = _lifetime.Token },
                (path, _) =>
                {
                    try
                    {
                        results[path] = _imageProbeService.Probe(path);
                    }
                    catch (Exception exception)
                    {
                        var fileName    = Path.GetFileName(path);
                        var displayName = string.IsNullOrEmpty(fileName) ? path : fileName;
                        failures.Enqueue((displayName, $"{displayName}: {exception.Message}", exception));
                    }

                    return ValueTask.CompletedTask;
                });
        }
        catch (OperationCanceledException) when (IsDisposed)
        {
            return;
        }

        if (IsDisposed || IsExporting)
        {
            return;
        }

        ImageItemViewModel? firstAddedOrChanged = null;
        foreach (var path in paths)
        {
            if (!results.TryGetValue(path, out var probe))
            {
                continue;
            }

            var existingIndex = FindImageIndex(probe.Identity);
            if (existingIndex >= 0)
            {
                var existing = Images[existingIndex];
                if (existing.Version == probe.Version)
                {
                    firstAddedOrChanged ??= existing;
                    continue;
                }

                var wasSelected = existing.IsSelected;
                UntrackImage(existing);
                _thumbnailScheduler.CancelImage(existing.Identity);
                _thumbnailCache.RemoveImage(existing.Identity);
                existing.Dispose();
                var refreshed = new ImageItemViewModel(probe, _thumbnailSettings.ThumbnailLongEdge)
                {
                    IsSelected = wasSelected,
                };
                TrackImage(refreshed);
                Images[existingIndex] =   refreshed;
                firstAddedOrChanged   ??= refreshed;
                continue;
            }

            var item = new ImageItemViewModel(probe, _thumbnailSettings.ThumbnailLongEdge);
            TrackImage(item);
            Images.Add(item);
            firstAddedOrChanged ??= item;
        }

        if (firstAddedOrChanged is not null)
        {
            if (SelectedImageCount == 0)
            {
                firstAddedOrChanged.IsSelected = true;
            }

            SelectedImage = firstAddedOrChanged;
        }

        UpdateFilmstripViewport(_visibleFilmstripStart, _visibleFilmstripCount);
        RefreshImageSelectionState();
        var unsupportedEntries = BuildUnsupportedEntries(unsupportedDroppedPaths);
        if (failures.IsEmpty && unsupportedEntries.Count == 0)
        {
            SetStatus(
                "Status_ImagesAdded",
                "Added {0} image(s).",
                results.Count);
            if (results.Count > 0)
            {
                _diagnostics.ReportInfo(
                    "Gallery.Import",
                    $"Imported {results.Count} image(s) (SessionCount={Images.Count}).");
            }
        }
        else if (failures.IsEmpty)
        {
            SetStatus(
                "Status_ImagesAddedWithUnsupported",
                "Added {0} image(s); skipped {1} unsupported file(s).",
                results.Count,
                unsupportedEntries.Count);
            SetSessionDiagnostic(_diagnostics.ReportWarning(
                "Gallery.Import",
                StatusMessage,
                details: unsupportedEntries.Select(entry => entry.FileName).ToArray()));
            SetImportErrorDialog(new ImportErrorPresentation(
                results.Count,
                DroppedFoldersOnly: false,
                unsupportedEntries));
        }
        else
        {
            var failureItems = failures.ToArray();
            var combinedEntries = failureItems
                .Select(item => new ImportErrorEntry(
                    item.FileName,
                    item.Exception is InvalidDataException
                    && item.Exception.Message == ImageProbeService.UnsupportedFormatMessage
                        ? ImportErrorEntryKind.InvalidImageSignature
                        : ImportErrorEntryKind.ReadFailure,
                    item.Exception.Message))
                .Concat(unsupportedEntries)
                .ToArray();
            var details = failureItems
                .Select(item => item.Detail)
                .Concat(unsupportedEntries.Select(entry => entry.FileName))
                .ToArray();
            SetStatus(
                "Status_ImagesAddedWithFailures",
                "Added {0} image(s); {1} could not be read.",
                results.Count,
                combinedEntries.Length);
            SetSessionDiagnostic(_diagnostics.ReportWarning(
                "Gallery.Import",
                StatusMessage,
                details: details,
                exception: failureItems[0].Exception));
            SetImportErrorDialog(new ImportErrorPresentation(
                results.Count,
                DroppedFoldersOnly: false,
                combinedEntries));
        }
    }

    private static IReadOnlyList<ImportErrorEntry> BuildUnsupportedEntries(IEnumerable<string> paths) =>
        paths
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(static path =>
            {
                var fileName = Path.GetFileName(path);
                return new ImportErrorEntry(
                    string.IsNullOrEmpty(fileName) ? path : fileName,
                    ImportErrorEntryKind.UnsupportedExtension);
            })
            .ToArray();

    private readonly record struct DroppedPathInspection(
        IReadOnlyList<string> ImportablePaths,
        IReadOnlyList<string> UnsupportedFilePaths,
        IReadOnlyList<string> FolderUnsupportedFilePaths,
        int DroppedFolderCount);

    public void ReportSourceImageLoadFailure(string message, Exception? exception = null)
    {
        SetStatus(
            "Status_SourceImageLoadFailed",
            "Unable to load source image: {0}",
            message);
        SetSessionDiagnostic(_diagnostics.ReportError(
            "Gallery.PhotoLoad",
            StatusMessage,
            exception: exception,
            contextSummary: SelectedImage?.SourcePath));
    }

    [RelayCommand(CanExecute = nameof(CanCancelExport))]
    private void CancelExport()
    {
        if (_exportCancellation is null || IsCancellingExport)
        {
            return;
        }

        IsCancellingExport = true;
        _exportCancellation.Cancel();
    }

    [RelayCommand(CanExecute = nameof(CanExportSelected))]
    private Task ExportSelectedAsync() => _export?.Invoke() ?? Task.CompletedTask;

    private bool CanExportSelected() => !IsDisposed && (_canExport?.Invoke() ?? false);

    private bool CanCancelExport()
    {
        return IsExporting && !IsCancellingExport;
    }

    /// <summary>
    /// Applies a thumbnail click. A plain click selects only that photo and previews it;
    /// toggle and range clicks change the selection while keeping the previewed photo.
    /// </summary>
    public void SelectPhoto(ImageItemViewModel photo, PhotoSelectionMode mode)
    {
        ArgumentNullException.ThrowIfNull(photo);
        if (IsDisposed || !Images.Contains(photo))
        {
            return;
        }

        switch (mode)
        {
            case PhotoSelectionMode.Toggle:
                photo.IsSelected =   !photo.IsSelected;
                SelectedImage    ??= photo;
                break;
            case PhotoSelectionMode.Range when SelectedImage is { } anchor && Images.Contains(anchor):
                var start = Images.IndexOf(anchor);
                var end   = Images.IndexOf(photo);
                var (low, high) = start <= end ? (start, end) : (end, start);
                for (var index = 0; index < Images.Count; index++)
                {
                    Images[index].IsSelected = index >= low && index <= high;
                }

                break;
            default:
                foreach (var image in Images)
                {
                    image.IsSelected = ReferenceEquals(image, photo);
                }

                SelectedImage = photo;
                break;
        }

        RefreshImageSelectionState();
    }

    /// <summary>Previews the previous photo, wrapping around; the edit and export selection is unchanged.</summary>
    [RelayCommand(CanExecute = nameof(CanStepPhoto))]
    private void SelectPreviousPhoto() => StepPhoto(-1);

    /// <summary>Previews the next photo, wrapping around; the edit and export selection is unchanged.</summary>
    [RelayCommand(CanExecute = nameof(CanStepPhoto))]
    private void SelectNextPhoto() => StepPhoto(1);

    private bool CanStepPhoto() => !IsDisposed && Images.Count > 1;

    private void StepPhoto(int direction)
    {
        if (!CanStepPhoto())
        {
            return;
        }

        var index = SelectedImage is { } current ? Images.IndexOf(current) : -1;
        SelectedImage = Images[((index < 0 ? 0 : index + direction) % Images.Count + Images.Count) % Images.Count];
    }

    [RelayCommand(CanExecute = nameof(CanChangeImageCollection))]
    private void ToggleSelectAllImages()
    {
        if (!CanChangeImageCollection())
        {
            return;
        }

        var shouldSelect = !AreAllImagesSelected;
        foreach (var image in Images)
        {
            image.IsSelected = shouldSelect;
        }

        RefreshImageSelectionState();
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedImages))]
    private void RemoveSelectedImages()
    {
        if (!CanRemoveSelectedImages())
        {
            return;
        }

        var removed = Images.Where(static image => image.IsSelected).ToArray();
        if (SelectedImage is { IsSelected: true } current)
        {
            var currentIndex = Images.IndexOf(current);
            SelectedImage = Images.Skip(currentIndex + 1).FirstOrDefault(static image => !image.IsSelected)
                            ?? Images.Take(currentIndex).LastOrDefault(static image => !image.IsSelected);
        }

        foreach (var image in removed)
        {
            UntrackImage(image);
            _thumbnailScheduler.CancelImage(image.Identity);
            _thumbnailCache.RemoveImage(image.Identity);
            Images.Remove(image);
            image.Dispose();
        }

        _visibleFilmstripStart = Math.Min(_visibleFilmstripStart, Math.Max(0, Images.Count - _visibleFilmstripCount));
        if (Images.Count == 0)
        {
            _visibleFilmstripCount = 0;
        }

        RefreshThumbnailRequests();
        RefreshImageSelectionState();
        SetStatus("Status_ImagesRemoved", "Removed {0} photo(s) from the list. Original files were kept.",
            removed.Length);
    }

    private bool CanRemoveSelectedImages() => CanChangeImageCollection() && HasSelectedImages;

    [RelayCommand(CanExecute = nameof(CanChangeImageCollection))]
    private void ClearImages()
    {
        if (!CanChangeImageCollection())
        {
            return;
        }

        _visibleFilmstripStart = 0;
        _visibleFilmstripCount = 0;
        _thumbnailInterest     = [];
        SelectedImage          = null;
        foreach (var image in Images)
        {
            UntrackImage(image);
            _thumbnailScheduler.CancelImage(image.Identity);
            _thumbnailCache.RemoveImage(image.Identity);
            image.Dispose();
        }

        Images.Clear();
        _originalMetadataByIdentity.Clear();
        _thumbnailScheduler.CancelExcept(_thumbnailInterest);
        ImageData.Clear();
        RefreshImageSelectionState();
        SetStatus("Status_ImagesCleared", "Image collection cleared.");
    }

    private bool CanChangeImageCollection() => !IsDisposed && !IsExporting && Images.Count > 0;

    private void NotifyCollectionCommands()
    {
        ToggleSelectAllImagesCommand.NotifyCanExecuteChanged();
        RemoveSelectedImagesCommand.NotifyCanExecuteChanged();
        ClearImagesCommand.NotifyCanExecuteChanged();
    }

    public void UpdateFilmstripViewport(int visibleStart, int visibleCount)
    {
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
        double renderScaling)
    {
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

    private void RefreshThumbnailRequests()
    {
        if (IsDisposed)
        {
            return;
        }

        var prioritized = new Dictionary<ImageItemViewModel, ThumbnailPriority>();
        if (SelectedImage is not null && Images.Contains(SelectedImage))
        {
            prioritized[SelectedImage] = ThumbnailPriority.Selected;
        }

        var visibleEnd = Math.Min(Images.Count, checked(_visibleFilmstripStart + _visibleFilmstripCount));
        for (var index = Math.Min(_visibleFilmstripStart, Images.Count); index < visibleEnd; index++)
        {
            prioritized.TryAdd(Images[index], ThumbnailPriority.Visible);
        }

        var nearStart = Math.Max(0, _visibleFilmstripStart - _thumbnailSettings.NearVisibleDistance);
        var nearEnd   = Math.Min(Images.Count, checked(visibleEnd + _thumbnailSettings.NearVisibleDistance));
        for (var index = nearStart; index < nearEnd; index++)
        {
            prioritized.TryAdd(Images[index], ThumbnailPriority.NearVisible);
        }

        var nextInterest = prioritized.Keys.Select(static image => image.ThumbnailKey).ToHashSet();
        foreach (var image in Images)
        {
            if (!nextInterest.Contains(image.ThumbnailKey))
            {
                _thumbnailCache.SetRetention(image.ThumbnailKey, ThumbnailPriority.Remaining);
                image.ClearThumbnail();
            }
        }

        _thumbnailInterest = nextInterest;
        _thumbnailScheduler.CancelExcept(_thumbnailInterest);
        foreach (var (image, priority) in prioritized.OrderBy(pair => pair.Value))
        {
            _thumbnailCache.SetRetention(image.ThumbnailKey, priority);
            if (image.ThumbnailBitmap is not null)
            {
                continue;
            }

            image.SetThumbnailLoading();
            var key = image.ThumbnailKey;
            _thumbnailScheduler.Request(
                image.CreateThumbnailRequest(),
                priority,
                lease =>
                {
                    if (_thumbnailInterest.Contains(key) && Images.Contains(image))
                    {
                        image.SetThumbnail(lease);
                    }
                    else
                    {
                        lease.Dispose();
                    }
                },
                _ =>
                {
                    if (_thumbnailInterest.Contains(key) && Images.Contains(image))
                    {
                        image.SetThumbnailFailure();
                    }
                });
        }
    }

    private int FindImageIndex(string identity)
    {
        for (var index = 0; index < Images.Count; index++)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(Images[index].Identity, identity))
            {
                return index;
            }
        }

        return -1;
    }

    private void TrackImage(ImageItemViewModel image)
    {
        if (_trackedImages.Add(image))
        {
            image.PropertyChanged += OnImagePropertyChanged;
        }
    }

    private void UntrackImage(ImageItemViewModel image)
    {
        if (!_trackedImages.Remove(image))
        {
            return;
        }

        image.PropertyChanged -= OnImagePropertyChanged;
        _imageMetadataEdits.Remove(image.Identity);
    }

    private void OnImagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImageItemViewModel.IsSelected))
        {
            RefreshImageSelectionState();
        }
    }

    private void OnOutputEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OutputEditorViewModel.CanReset))
        {
            OnPropertyChanged(nameof(CanResetOutput));
        }

        if (e.PropertyName is nameof(OutputEditorViewModel.DestinationFolder)
            or nameof(OutputEditorViewModel.FormatMode)
            or nameof(OutputEditorViewModel.JpegQuality)
            or nameof(OutputEditorViewModel.AppendSuffix)
            or nameof(OutputEditorViewModel.OutputSuffix))
        {
            ClearExportResult();
        }

        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
    }

    private void RefreshImageSelectionState()
    {
        ClearExportResult();
        OnPropertyChanged(nameof(CanImportFromPreview));
        var selectedCount = Images.Count(static image => image.IsSelected);
        SelectedImageCount   = selectedCount;
        AreAllImagesSelected = Images.Count > 0 && selectedCount == Images.Count;
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(ExportSelectedLabel));
        SelectPreviousPhotoCommand.NotifyCanExecuteChanged();
        SelectNextPhotoCommand.NotifyCanExecuteChanged();
        OutputEditor.UpdateSelection(
            selectedCount,
            Images.Count(static image => image.IsSelected && image.Format == ImageFileFormat.Jpeg),
            Images.Count(static image => image.IsSelected && image.Format == ImageFileFormat.Png));
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
        NotifyCollectionCommands();
        SyncImageDataSelectionAndOverrides();
    }

    private void SyncImageDataSelectionAndOverrides()
    {
        var currentHasOverride = SelectedImage is { } current
                                 && _imageMetadataEdits.TryGetValue(current.Identity, out var currentEdit)
                                 && currentEdit.Version == current.Version
                                 && !currentEdit.MetadataOverride.IsEmpty;
        var hasSelectedOverrides = Images.Any(image =>
            image.IsSelected
            && _imageMetadataEdits.TryGetValue(image.Identity, out var edit)
            && edit.Version == image.Version
            && !edit.MetadataOverride.IsEmpty);
        ImageData.SetCurrentOverrideState(currentHasOverride);
        ImageData.UpdateBatchSelection(Images.Count, SelectedImageCount, hasSelectedOverrides);
    }

    private void SetLoadedImage(LoadedImage? loadedImage)
    {
        if (ReferenceEquals(_loadedImage, loadedImage))
        {
            return;
        }

        _loadedImage = loadedImage;
    }

    private void ApplyImageMetadataOverride(ImageMetadataOverride metadataOverride)
    {
        ArgumentNullException.ThrowIfNull(metadataOverride);
        if (metadataOverride.IsEmpty || SelectedImage is not { } image || _originalLoadedImage is null)
        {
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
        ImageData.SetImage(
            _imageDataFormatter.Format(image.DisplayName, loadedImage),
            loadedImage.Metadata,
            _originalLoadedImage.Metadata);
        SyncImageDataSelectionAndOverrides();
        PhotoMetadataChanged?.Invoke();
        RequestPreview();
    }

    private void ApplyBatchImageMetadataOverride(ImageMetadataOverride metadataOverride)
    {
        ArgumentNullException.ThrowIfNull(metadataOverride);
        if (metadataOverride.IsEmpty)
        {
            return;
        }

        var targets = Images.Where(static image => image.IsSelected).ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        var currentAffected = false;
        foreach (var target in targets)
        {
            var mergedOverride = _imageMetadataEdits.TryGetValue(target.Identity, out var edits)
                                 && edits.Version == target.Version
                ? edits.MetadataOverride.Merge(metadataOverride)
                : metadataOverride;
            _imageMetadataEdits[target.Identity] = new ImageMetadataEditSession(target.Version, mergedOverride);

            if (ReferenceEquals(target, SelectedImage) && _originalLoadedImage is not null)
            {
                var loadedImage =
                    _originalLoadedImage.WithMetadata(mergedOverride.ApplyTo(_originalLoadedImage.Metadata));
                target.Metadata = loadedImage.Metadata;
                SetLoadedImage(loadedImage);
                ImageData.SetImage(
                    _imageDataFormatter.Format(target.DisplayName, loadedImage),
                    loadedImage.Metadata,
                    _originalLoadedImage.Metadata);
                currentAffected = true;
            }
            else if (_originalMetadataByIdentity.TryGetValue(target.Identity, out var cached)
                     && cached.Version == target.Version)
            {
                target.Metadata = mergedOverride.ApplyTo(cached.Metadata);
            }
        }

        SyncImageDataSelectionAndOverrides();
        if (currentAffected)
        {
            PhotoMetadataChanged?.Invoke();
            RequestPreview();
        }
    }

    private void ResetCurrentImageMetadataOverride()
    {
        if (SelectedImage is not { } image)
        {
            return;
        }

        if (!_imageMetadataEdits.Remove(image.Identity))
        {
            SyncImageDataSelectionAndOverrides();
            return;
        }

        if (_originalLoadedImage is not null)
        {
            image.Metadata = _originalLoadedImage.Metadata;
            SetLoadedImage(_originalLoadedImage);
            ImageData.SetImage(
                _imageDataFormatter.Format(image.DisplayName, _originalLoadedImage),
                _originalLoadedImage.Metadata,
                _originalLoadedImage.Metadata);
            PhotoMetadataChanged?.Invoke();
            RequestPreview();
        }

        SyncImageDataSelectionAndOverrides();
    }

    private void ResetBatchImageMetadataOverride()
    {
        var targets = Images.Where(static image => image.IsSelected).ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        var currentAffected = false;
        foreach (var target in targets)
        {
            if (!_imageMetadataEdits.Remove(target.Identity))
            {
                continue;
            }

            if (ReferenceEquals(target, SelectedImage) && _originalLoadedImage is not null)
            {
                target.Metadata = _originalLoadedImage.Metadata;
                SetLoadedImage(_originalLoadedImage);
                ImageData.SetImage(
                    _imageDataFormatter.Format(target.DisplayName, _originalLoadedImage),
                    _originalLoadedImage.Metadata,
                    _originalLoadedImage.Metadata);
                currentAffected = true;
            }
            else if (_originalMetadataByIdentity.TryGetValue(target.Identity, out var cached)
                     && cached.Version == target.Version)
            {
                target.Metadata = cached.Metadata;
            }
        }

        SyncImageDataSelectionAndOverrides();
        if (currentAffected)
        {
            PhotoMetadataChanged?.Invoke();
            RequestPreview();
        }
    }

    private void OnImagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var tracked in _trackedImages.Where(image => !Images.Contains(image)).ToArray())
        {
            UntrackImage(tracked);
        }

        foreach (var image in Images)
        {
            TrackImage(image);
        }

        if (SelectedImage is not null && !Images.Contains(SelectedImage))
        {
            SelectedImage = null;
        }

        RefreshImageSelectionState();
    }

    partial void OnSelectedImageChanged(ImageItemViewModel? oldValue, ImageItemViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.IsCurrent = false;
        if (newValue is not null)
            newValue.IsCurrent = true;
    }

    partial void OnSelectedImageChanged(ImageItemViewModel? value)
    {
        if (IsDisposed)
            return;
        PhotoChanged?.Invoke();
        _selectedImageLoadCancellation?.Cancel();
        _selectedImageLoadCancellation?.Dispose();
        _selectedImageLoadCancellation = null;
        _originalLoadedImage           = null;
        SetLoadedImage(null);
        _fullCanvasPixelSize = default;
        SetPreviewBitmap(null);
        RefreshThumbnailRequests();
        HasSourceImage = false;
        if (value is null)
        {
            ImageData.Clear();
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _selectedImageLoadCancellation = cancellation;
        ImageData.BeginLoading(value.DisplayName);
        SetStatus("Status_LoadingImage", "Loading {0}…", value.DisplayName);
        _ = LoadSelectedImageAsync(value, cancellation.Token);
    }

    private async Task LoadSelectedImageAsync(ImageItemViewModel image, CancellationToken cancellationToken)
    {
        try
        {
            var source = await Task.Run(() => _imageService.Open(image.SourcePath), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDisposed || !ReferenceEquals(SelectedImage, image) || !Images.Contains(image))
            {
                return;
            }

            _originalLoadedImage                        = source;
            _originalMetadataByIdentity[image.Identity] = (image.Version, source.Metadata);
            if (_imageMetadataEdits.TryGetValue(image.Identity, out var edits) && edits.Version == image.Version)
            {
                source = source.WithMetadata(edits.MetadataOverride.ApplyTo(source.Metadata));
            }

            image.Metadata = source.Metadata;
            SetLoadedImage(source);
            ImageData.SetImage(
                _imageDataFormatter.Format(image.DisplayName, source),
                source.Metadata,
                _originalLoadedImage.Metadata);
            SyncImageDataSelectionAndOverrides();
            HasSourceImage = true;
            PhotoMetadataChanged?.Invoke();
            RequestPreview();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!IsDisposed && ReferenceEquals(SelectedImage, image))
            {
                ImageData.SetUnavailable(image.DisplayName);
                ReportSourceImageLoadFailure(exception.Message, exception);
            }
        }
    }
}
