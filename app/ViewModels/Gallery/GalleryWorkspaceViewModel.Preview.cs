using System.Diagnostics;
using System.Globalization;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Gallery;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private LoadedImage?             _currentSource;
    private LoadedImage?             _requestedSource;
    private string?                  _requestedInstance;
    private long                     _requestedRevision;
    private long                     _requestedContext;
    private int                      _requestedLongEdge;
    private long                     _previewGeneration;
    private CancellationTokenSource? _previewCancellation;
    private ContainerNativePlan?     _previewPlan;
    private string                   _previewError = "";

    public Task PreviewWork
    {
        get;
        private set;
    } = Task.CompletedTask;

    public ContainerNativePlan? PreviewPlan     => _previewPlan;
    public string               PreviewError    => _previewError;
    public bool                 HasPreviewError => PreviewError.Length != 0;

    internal void RequestPreview(LoadedImage? source)
    {
        if (IsDisposed || source is null || Session.SelectedImage is not { } photo
            || !string.Equals(source.SourcePath, photo.SourcePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentSource = source;
        if (photo.WatermarkInstance is not { } instance)
        {
            Session.ReportPreviewRequiresTemplate();
            return;
        }

        var edge = Session.CaptureDisplayLongEdge(source);
        var sameContent = ReferenceEquals(source, _requestedSource) && _requestedInstance == instance.InstanceId &&
                          _requestedRevision == instance.EditRevision
                          && _requestedContext == _contextRevision;
        if (sameContent && _requestedLongEdge == edge)
        {
            return;
        }

        InvalidatePreview(clearBitmap: !sameContent);
        _requestedSource   = source;
        _requestedInstance = instance.InstanceId;
        _requestedRevision = instance.EditRevision;
        _requestedContext  = _contextRevision;
        _requestedLongEdge = edge;
        var generation   = _previewGeneration;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _previewCancellation = cancellation;
        Session.ReportPreviewPreparing();
        PreviewWork = RenderPreviewAsync(photo, instance, edge, generation, cancellation);
    }

    private async Task RenderPreviewAsync(ImageItemViewModel photo, GalleryWatermarkInstance instance, int edge,
        long generation, CancellationTokenSource cancellation)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var input  = PreviewInput(photo, _instances.Materialize(instance).Snapshot);
            var result = await _renderer.PreviewAsync(input, edge, cancellation.Token);
            if (IsDisposed || cancellation.IsCancellationRequested || generation != _previewGeneration ||
                !ReferenceEquals(Session.SelectedImage, photo)
                || !ReferenceEquals(photo.WatermarkInstance, instance) || instance.EditRevision != _requestedRevision)
            {
                result.Bitmap.Dispose();
                return;
            }

            _previewPlan = result.Plan;
            OnPropertyChanged(nameof(PreviewPlan));
            Session.CommitPreview(result, ActiveTemplateName);
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var canvasPx  = result.Plan.Layout.CanvasPixelSize;
            _diagnostics.ReportDebug(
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
                Session.ReportPreviewRenderFailure(ActiveTemplateName, exception.Message);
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

    private void InvalidatePreview(bool clearBitmap = true)
    {
        _previewGeneration = checked(_previewGeneration + 1);
        var cancellation = _previewCancellation;
        _previewCancellation = null;
        cancellation?.Cancel();
        _requestedSource   = null;
        _requestedInstance = null;
        if (clearBitmap)
        {
            _previewPlan = null;
            OnPropertyChanged(nameof(PreviewPlan));
            Session.ClearPreview();
        }

        ClearFontFallbackHints();
        SetPreviewError("");
    }

    private void ReportPreviewFailure(Exception exception, string statusSummary)
    {
        var summary = string.IsNullOrWhiteSpace(statusSummary) ? exception.Message : statusSummary;
        var entry = _diagnostics.ReportError(
            "Gallery.Preview",
            summary,
            exception: exception,
            contextSummary: BuildDiagnosticContext());
        ApplyPreviewDiagnostic(entry, exception.Message);
    }

    private void SetPreviewError(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            ApplyPreviewDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportError(
            "Gallery.Preview",
            value,
            contextSummary: BuildDiagnosticContext());
        ApplyPreviewDiagnostic(entry, value);
    }

    private void ApplyPreviewDiagnostic(DiagnosticEntry? diagnostic, string rawMessage)
    {
        _previewDiagnostic = diagnostic;
        SetProperty(ref _previewError, rawMessage, nameof(PreviewError));
        OnPropertyChanged(nameof(HasPreviewError));
        OnPropertyChanged(nameof(PreviewDiagnostic));
        NotifyStatusBarDiagnosticChanged();
    }

    private Task ApplyFieldAsync(GalleryFieldEditorViewModel field) => ApplyBufferedFieldsAsync(field);

    private Task ResetFieldAsync(GalleryFieldEditorViewModel field) => ResetSingleFieldAsync(field);
}
