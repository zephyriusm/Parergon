using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Gallery;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    private LoadedImage? _currentSource;
    private LoadedImage? _requestedSource;
    private string? _requestedInstance;
    private long _requestedRevision;
    private long _requestedContext;
    private int _requestedLongEdge;
    private long _previewGeneration;
    private CancellationTokenSource? _previewCancellation;
    private ContainerNativePlan? _previewPlan;
    private string _previewError = "";
    public Task PreviewWork { get; private set; } = Task.CompletedTask;
    public ContainerNativePlan? PreviewPlan => _previewPlan;
    public string PreviewError => _previewError;
    public bool HasPreviewError => PreviewError.Length != 0;

    internal void RequestPreview(LoadedImage? source) {
        if (_disposed || source is null || Session.SelectedImage is not { } photo
            || !string.Equals(source.SourcePath, photo.SourcePath, StringComparison.OrdinalIgnoreCase)) return;
        _currentSource = source;
        if (_candidateTemplate is { } candidate && _candidatePhotoId == photo.PhotoId) {
            RequestCandidatePreview(photo, candidate, source);
            return;
        }
        if (photo.V8WatermarkInstance is not { } instance) return;
        QueueEffectThumbnail(photo);
        var edge = Session.CaptureV8DisplayLongEdge(source);
        var sameContent = ReferenceEquals(source, _requestedSource) && _requestedInstance == instance.InstanceId && _requestedRevision == instance.EditRevision
            && _requestedContext == _contextRevision;
        if (sameContent && _requestedLongEdge == edge) return;
        InvalidatePreview(clearBitmap: !sameContent);
        _requestedSource = source;
        _requestedInstance = instance.InstanceId;
        _requestedRevision = instance.EditRevision;
        _requestedContext = _contextRevision;
        _requestedLongEdge = edge;
        var generation = _previewGeneration;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _previewCancellation = cancellation;
        PreviewWork = RenderPreviewAsync(photo, instance, edge, generation, cancellation);
    }

    private async Task RenderPreviewAsync(ImageItemViewModel photo, GalleryWatermarkInstance instance, int edge,
        long generation, CancellationTokenSource cancellation) {
        try {
            var input = PreviewInput(photo, _instances.Materialize(instance).Snapshot);
            var result = await _renderer.PreviewAsync(input, edge, cancellation.Token);
            if (_disposed || cancellation.IsCancellationRequested || generation != _previewGeneration || !ReferenceEquals(Session.SelectedImage, photo)
                || !ReferenceEquals(photo.V8WatermarkInstance, instance) || instance.EditRevision != _requestedRevision) {
                result.Bitmap.Dispose();
                return;
            }
            _previewPlan = result.Plan;
            OnPropertyChanged(nameof(PreviewPlan));
            Session.CommitV8Preview(result);
        } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
        } catch (Exception exception) {
            if (!_disposed && generation == _previewGeneration) SetPreviewError(exception.Message);
        } finally {
            if (ReferenceEquals(_previewCancellation, cancellation)) _previewCancellation = null;
            cancellation.Dispose();
        }
    }

    private void InvalidatePreview(bool clearBitmap = true, bool clearCandidate = true) {
        _previewGeneration = checked(_previewGeneration + 1);
        var cancellation = _previewCancellation;
        _previewCancellation = null;
        cancellation?.Cancel();
        _requestedSource = null;
        _requestedInstance = null;
        if (clearCandidate) ClearCandidatePreview();
        if (clearBitmap) {
            _previewPlan = null;
            OnPropertyChanged(nameof(PreviewPlan));
            Session.ClearV8Preview();
        }
        SetPreviewError("");
    }

    private void SetPreviewError(string value) {
        SetProperty(ref _previewError, value, nameof(PreviewError));
        OnPropertyChanged(nameof(HasPreviewError));
    }

    private async Task ApplyFieldAsync(GalleryFieldEditorViewModel field) {
        if (IsBusy || Session.SelectedImage is not { V8WatermarkInstance: { } instance } photo
            || !Fields.Contains(field)) return;
        var context = _contextRevision;
        SetBusy(true);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        try {
            var edits = Fields.Where(editor => editor.IsDirty).Select(editor => editor.Capture()).ToArray();
            if (edits.Length == 0) return;
            var candidate = _instances.CaptureCandidate(instance, edits);
            var input = Input(photo, candidate.Materialized.Snapshot, CapturePpi());
            await _renderer.ValidateAsync(input, cancellation.Token);
            if (_disposed || context != _contextRevision || !Session.Images.Contains(photo) || !ReferenceEquals(photo.V8WatermarkInstance, instance)
                || !Equals(Session.CaptureMetadataOverride(photo), input.MetadataOverride)) {
                throw new InvalidOperationException(Text("Gallery_StaleOperation", "The captured photos or output context changed. Try again."));
            }
            _instances.Commit(instance, candidate);
            QueueEffectThumbnail(photo);
            SetError("");
            ForgetFields(instance.InstanceId);
            RefreshFields();
            InvalidatePreview();
            RequestPreview(_currentSource);
        } catch (Exception exception) { if (!_disposed) SetError(exception.Message); }
        finally { SetBusy(false); }
    }

    private async Task ResetFieldAsync(GalleryFieldEditorViewModel field) {
        if (IsBusy || Session.SelectedImage is not { V8WatermarkInstance: { } instance } photo
            || !Fields.Contains(field)) return;
        if (Fields.Any(editor => !ReferenceEquals(editor, field) && editor.IsDirty)) {
            SetError(Text("Gallery_PendingInputs", "Apply or discard the other pending fields before resetting."));
            return;
        }
        var context = _contextRevision;
        SetBusy(true);
        try {
            var candidate = _instances.CaptureCandidate(instance, [], [new(field.Field.Target, field.Field.Rule.Property)]);
            var input = Input(photo, candidate.Materialized.Snapshot, CapturePpi());
            await _renderer.ValidateAsync(input, _lifetime.Token);
            if (_disposed || context != _contextRevision || !Session.Images.Contains(photo) || !ReferenceEquals(photo.V8WatermarkInstance, instance)
                || !Equals(Session.CaptureMetadataOverride(photo), input.MetadataOverride)) {
                throw new InvalidOperationException(Text("Gallery_StaleOperation", "The captured photos or output context changed. Try again."));
            }
            _instances.Commit(instance, candidate);
            QueueEffectThumbnail(photo);
            ForgetFields(instance.InstanceId);
            SetError("");
            RefreshFields();
            InvalidatePreview();
            RequestPreview(_currentSource);
        } catch (Exception exception) { if (!_disposed) SetError(exception.Message); }
        finally { SetBusy(false); }
    }
}
