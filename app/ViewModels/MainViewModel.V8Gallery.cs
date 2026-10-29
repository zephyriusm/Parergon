using Avalonia;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Images;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels;

public partial class MainViewModel {
    public GalleryWorkspaceViewModel? V8Gallery { get; private set; }
    public bool UsesV8Gallery => V8Gallery is not null;

    internal void AttachV8Gallery(GalleryWorkspaceViewModel gallery) {
        V8Gallery = gallery;
        _previewRenderScheduler.InvalidatePendingRequest();
        _effectiveTemplateRevision = checked(_effectiveTemplateRevision + 1);
        OnPropertyChanged(nameof(V8Gallery));
        OnPropertyChanged(nameof(UsesV8Gallery));
        RefreshV8Commands();
    }

    internal ImageMetadataOverride? CaptureMetadataOverride(ImageItemViewModel photo) =>
        _imageMetadataEdits.TryGetValue(photo.Identity, out var edits) && edits.Version == photo.Version ? edits.MetadataOverride : null;

    internal int CaptureV8DisplayLongEdge(LoadedImage source) {
        if (_previewViewportInput is not { } viewport || _fullCanvasPixelSize.Width <= 0 || _fullCanvasPixelSize.Height <= 0) return 1280;
        var requirement = _previewResolutionEvaluator.Evaluate(new PreviewViewportState {
            Mode = viewport.Mode, CustomZoom = viewport.CustomZoom, OffsetX = viewport.OffsetX, OffsetY = viewport.OffsetY,
        }, viewport.LogicalSize, _fullCanvasPixelSize, PreviewImageGeometry.GetOrientedPixelSize(source), viewport.RenderScaling);
        if (!requirement.IsValid) return 1280;
        var required = Math.Min(Math.Max(requirement.RequiredCanvasWidth, requirement.RequiredCanvasHeight),
            Math.Max(_fullCanvasPixelSize.Width, _fullCanvasPixelSize.Height));
        return Math.Clamp((int)Math.Ceiling(required / 512d) * 512, 1280, 8192);
    }

    internal void CommitV8Preview(TemplatePreviewResult result) {
        _fullCanvasPixelSize = new PixelSize(result.Plan.Layout.CanvasPixelSize.Width, result.Plan.Layout.CanvasPixelSize.Height);
        SetPreviewBitmap(result.Bitmap);
        SetStatus("Status_PreviewRendered", "Rendered {0}: {1} × {2} px.", V8Gallery?.ActiveTemplateName ?? "", result.Bitmap.PixelSize.Width, result.Bitmap.PixelSize.Height);
    }

    internal void ClearV8Preview() {
        _fullCanvasPixelSize = default;
        SetPreviewBitmap(null);
    }

    internal void RefreshV8Commands() {
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
    }

    internal async Task RunV8ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, IGalleryTemplateRenderService renderer) {
        if (IsExporting) return;
        var folder = OutputEditor.DestinationFolder;
        var format = OutputEditor.FormatMode;
        var quality = OutputEditor.JpegQuality;
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        ClearExportResult();
        IsCancellingExport = false;
        ExportProgressValue = 0;
        ExportProgressMaximum = inputs.Count;
        ExportProgressText = $"0 / {inputs.Count}";
        IsExporting = true;
        var progress = new Progress<ExportProgress>(value => {
            if (!ReferenceEquals(_exportCancellation, cancellation)) return;
            ExportProgressValue = value.Completed;
            ExportProgressText = $"{value.Completed} / {value.Total}";
        });
        try {
            var result = await renderer.ExportAsync(inputs, folder, format, quality, progress, cancellation.Token);
            if (result.Cancelled) {
                SetExportResult("Status_ExportCancelledSummary", "Cancelled · {0} of {1} processed",
                    "Status_ExportCancelled", "Export cancelled after {0} of {1} image(s).", result.Succeeded + result.Failed, result.Total);
            } else if (result.Failed == 0) {
                SetExportResult("Status_ExportCompletedSummary", "Exported {0} image(s)",
                    "Status_ExportCompleted", "Exported {0} image(s) to {1}.", result.Succeeded, folder);
            } else {
                SetExportResult("Status_ExportFailuresSummary", "Exported {0} · {1} failed",
                    "Status_ExportCompletedWithFailures", "Exported {0} image(s); {1} failed. First error: {2}",
                    result.Succeeded, result.Failed, result.Failures[0].Message);
            }
        } catch (Exception exception) {
            SetExportResult("Status_ExportFailedSummary", "Export failed", "Status_ExportFailed",
                "Unable to export images: {0}", exception.GetBaseException().Message);
        } finally {
            if (ReferenceEquals(_exportCancellation, cancellation)) _exportCancellation = null;
            IsCancellingExport = false;
            IsExporting = false;
        }
    }
}
