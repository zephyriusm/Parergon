using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private LoadedImage?             _currentSource;
    private LoadedImage?             _requestedSource;
    private string?                  _requestedInstance;
    private long                     _requestedRevision;
    private long                     _requestedContext;
    private int                      _requestedLongEdge;
    private PhotoCropSpec?           _requestedCrop;
    private bool                     _requestedCropMode;
    private long                     _previewGeneration;
    private CancellationTokenSource? _previewCancellation;
    private ContainerNativePlan?     _previewPlan;

    public Task PreviewWork
    {
        get;
        private set;
    } = Task.CompletedTask;

    public ContainerNativePlan? PreviewPlan => _previewPlan;

    internal void RequestCurrentPreview() => RequestPreview(_currentSource);

    internal void RequestPreview(LoadedImage? source)
    {
        if (IsDisposed || source is null || Session.SelectedImage is not { } photo
            || !string.Equals(source.SourcePath, photo.SourcePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentSource = source;
        var edge      = Session.CaptureDisplayLongEdge(source);
        var samePhoto = ReferenceEquals(source, _requestedSource);

        if (IsCropMode)
        {
            // 构图裁剪态直出轻量裸原图预览，不依赖是否已套用模板。
            var sameRaw = samePhoto && _requestedCropMode && _requestedLongEdge == edge;
            if (sameRaw)
            {
                return;
            }

            InvalidatePreview(clearBitmap: !samePhoto);
            _requestedSource   = source;
            _requestedCropMode = true;
            _requestedCrop     = null;
            _requestedInstance = null;
            _requestedLongEdge = edge;
            var rawGeneration   = _previewGeneration;
            var rawCancellation = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
            _previewCancellation = rawCancellation;
            Session.ReportPreviewPreparing();
            PreviewWork = RenderRawPreviewAsync(photo, source, edge, rawGeneration, rawCancellation);
            return;
        }

        if (photo.WatermarkInstance is not { } instance)
        {
            if (_requestedCropMode || Session.HasPreviewBitmap)
            {
                InvalidatePreview(clearBitmap: true);
            }

            Session.ReportPreviewRequiresTemplate();
            return;
        }

        var expectedCrop = photo.Crop;
        var sameContent = samePhoto && !_requestedCropMode && _requestedInstance == instance.InstanceId &&
                          _requestedRevision == instance.EditRevision
                          && _requestedContext == _contextRevision
                          && Equals(_requestedCrop, expectedCrop);
        if (sameContent && _requestedLongEdge == edge)
        {
            return;
        }

        InvalidatePreview(clearBitmap: !samePhoto);
        _requestedSource   = source;
        _requestedCropMode = false;
        _requestedInstance = instance.InstanceId;
        _requestedRevision = instance.EditRevision;
        _requestedContext  = _contextRevision;
        _requestedCrop     = expectedCrop;
        _requestedLongEdge = edge;
        var generation   = _previewGeneration;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
        _previewCancellation = cancellation;
        Session.ReportPreviewPreparing();
        PreviewWork = RenderPreviewAsync(photo, instance, expectedCrop, edge, generation, cancellation);
    }

    private async Task RenderRawPreviewAsync(ImageItemViewModel photo, LoadedImage source, int edge,
        long generation, CancellationTokenSource cancellation)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var raw = await _renderer.PreviewRawAsync(
                photo.SourcePath,
                source,
                photo.Version,
                edge,
                1d,
                cancellation.Token);
            var bitmap = raw.Bitmap;
            if (IsDisposed || cancellation.IsCancellationRequested || generation != _previewGeneration
                || !IsCropMode || !ReferenceEquals(Session.SelectedImage, photo))
            {
                bitmap.Dispose();
                return;
            }

            _previewPlan = null;
            OnPropertyChanged(nameof(PreviewPlan));
            RefreshAspectRatioStatus();
            var orientedSize = photo.NormalizedPixelSize.Width > 0 && photo.NormalizedPixelSize.Height > 0
                ? photo.NormalizedPixelSize
                : PreviewImageGeometry.GetOrientedPixelSize(source);
            var oriented = new PixelSize(orientedSize.Width, orientedSize.Height);
            Session.CommitRawPreview(bitmap, oriented);
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Diagnostics.ReportDebug(
                "Gallery.Preview",
                string.Create(CultureInfo.InvariantCulture,
                    $"Raw crop preview rendered (Edge={edge}px, Oriented={oriented.Width}x{oriented.Height}px, Bitmap={bitmap.PixelSize.Width}x{bitmap.PixelSize.Height}px, Elapsed={elapsedMs:F1}ms)."));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!IsDisposed && generation == _previewGeneration)
            {
                Session.ReportPreviewRenderFailure(Text("Gallery_CropMode", "Crop"), exception.Message);
                ReportPreviewFailure(exception, Session.StatusMessage);
            }
        }
        finally
        {
            if (ReferenceEquals(_previewCancellation, cancellation))
            {
                _previewCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private async Task RenderPreviewAsync(ImageItemViewModel photo, GalleryWatermarkInstance instance,
        PhotoCropSpec expectedCrop, int edge, long generation, CancellationTokenSource cancellation)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var input  = PreviewInput(photo, _instances.Materialize(instance).Snapshot);
            var result = await _renderer.PreviewAsync(input, edge, cancellation.Token);
            if (IsDisposed || cancellation.IsCancellationRequested || generation != _previewGeneration
                || IsCropMode
                || !ReferenceEquals(Session.SelectedImage, photo)
                || !ReferenceEquals(photo.WatermarkInstance, instance)
                || instance.EditRevision != _requestedRevision
                || !Equals(photo.Crop, expectedCrop))
            {
                result.Bitmap.Dispose();
                return;
            }

            _previewPlan = result.Plan;
            OnPropertyChanged(nameof(PreviewPlan));
            OnPropertyChanged(nameof(FinalCanvasMetricsLabel));
            OnPropertyChanged(nameof(HasTemplatePaddingYieldHint));
            OnPropertyChanged(nameof(TemplatePaddingYieldHintText));
            RefreshAspectRatioStatus();
            Session.CommitPreview(result, ActiveTemplateName);
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var canvasPx  = result.Plan.Layout.CanvasPixelSize;
            Diagnostics.ReportDebug(
                "Gallery.Preview",
                string.Create(CultureInfo.InvariantCulture,
                    $"Preview rendered (Template='{ActiveTemplateName}', Edge={edge}px, Canvas={canvasPx.Width}x{canvasPx.Height}px, Bitmap={result.Bitmap.PixelSize.Width}x{result.Bitmap.PixelSize.Height}px, Elapsed={elapsedMs:F1}ms)."));
            _ = RefreshFontFallbackHintsAsync(result.Plan);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!IsDisposed && generation == _previewGeneration)
            {
                var friendly = FormatWorkspaceErrorMessage(exception);
                Session.ReportPreviewRenderFailure(ActiveTemplateName, friendly);
                ReportPreviewFailure(exception, friendly);
            }
        }
        finally
        {
            if (ReferenceEquals(_previewCancellation, cancellation))
            {
                _previewCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void InvalidatePreview(bool clearBitmap = true)
    {
        _previewGeneration = checked(_previewGeneration + 1);
        var cancellation = _previewCancellation;
        _previewCancellation = null;
        cancellation?.Cancel();
        _requestedSource   = null;
        _requestedInstance = null;
        _requestedCrop     = null;
        _requestedCropMode = false;
        if (clearBitmap)
        {
            _previewPlan = null;
            OnPropertyChanged(nameof(PreviewPlan));
            Session.ClearPreview();
            RefreshAspectRatioStatus();
        }

        ClearFontFallbackHints();
        SetPreviewError("");
    }

    private void ReportPreviewFailure(Exception exception, string statusSummary)
    {
        var summary = string.IsNullOrWhiteSpace(statusSummary) ? exception.Message : statusSummary;
        var entry = Diagnostics.ReportError(
            "Gallery.Preview",
            summary,
            exception: exception,
            contextSummary: BuildDiagnosticContext());
        ApplyPreviewDiagnostic(entry, exception.Message);
    }

    private Task ApplyFieldAsync(GalleryFieldEditorViewModel field) => ApplyBufferedFieldsAsync(field);

    private Task ResetFieldAsync(GalleryFieldEditorViewModel field) => ResetSingleFieldAsync(field);
}
