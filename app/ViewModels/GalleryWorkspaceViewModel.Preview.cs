using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Gallery;

namespace Parergon.App.ViewModels;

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
        if (_disposed || source is null || Session.SelectedImage is not { } photo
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
        try
        {
            var input  = PreviewInput(photo, _instances.Materialize(instance).Snapshot);
            var result = await _renderer.PreviewAsync(input, edge, cancellation.Token);
            if (_disposed || cancellation.IsCancellationRequested || generation != _previewGeneration ||
                !ReferenceEquals(Session.SelectedImage, photo)
                || !ReferenceEquals(photo.WatermarkInstance, instance) || instance.EditRevision != _requestedRevision)
            {
                result.Bitmap.Dispose();
                return;
            }

            _previewPlan = result.Plan;
            OnPropertyChanged(nameof(PreviewPlan));
            Session.CommitPreview(result, ActiveTemplateName);
            _ = RefreshFontFallbackHintsAsync(result.Plan);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!_disposed && generation == _previewGeneration)
            {
                SetPreviewError(exception.Message);
                Session.ReportPreviewRenderFailure(ActiveTemplateName, exception.Message);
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

    private void SetPreviewError(string value)
    {
        SetProperty(ref _previewError, value, nameof(PreviewError));
        OnPropertyChanged(nameof(HasPreviewError));
    }

    private Task ApplyFieldAsync(GalleryFieldEditorViewModel field) => ApplyBufferedFieldsAsync(field);

    private Task ResetFieldAsync(GalleryFieldEditorViewModel field) => ResetSingleFieldAsync(field);
}
