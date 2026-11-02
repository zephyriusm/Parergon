using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    private TemplateLibraryDocument? _candidateTemplate;
    private string? _candidatePhotoId;
    private RelayCommand? _showAppliedPreviewCommand;
    private bool _isSelectingCandidate;

    public bool IsCandidatePreview => _candidateTemplate is not null;
    public string PreviewTemplateName => _candidateTemplate?.Name ?? ActiveTemplateName;
    public string PreviewStatus => IsCandidatePreview
        ? string.Format(_localization.Culture, Text("Gallery_CandidatePreview", "Not applied · Previewing {0}"), PreviewTemplateName)
        : "";
    public RelayCommand ShowAppliedPreviewCommand => _showAppliedPreviewCommand ??=
        new(ShowAppliedPreview, () => IsCandidatePreview && HasInstance && !_disposed);

    /// <summary>Only an explicit card selection starts a trial; filtering and library refresh do not render.</summary>
    public void SelectTemplateForPreview(StudioLibraryEntryViewModel entry) {
        ArgumentNullException.ThrowIfNull(entry);
        if (_disposed || IsBusy || !LibraryEntries.Contains(entry)) return;
        _isSelectingCandidate = true;
        try { SelectedTemplate = entry; }
        finally { _isSelectingCandidate = false; }
        if (Session.SelectedImage is not { } photo) return;
        InvalidatePreview(clearBitmap: false);
        _candidateTemplate = entry.Document;
        _candidatePhotoId = photo.PhotoId;
        RefreshCandidatePreviewState();
        RequestPreview(_currentSource);
    }

    public void ShowAppliedPreview() {
        if (!IsCandidatePreview || _disposed) return;
        InvalidatePreview(clearBitmap: !HasInstance);
        RequestPreview(_currentSource);
    }

    private void OnTemplateSelectionChanged(StudioLibraryEntryViewModel? selected) {
        if (_disposed || _isSelectingCandidate || _candidateTemplate is not { } candidate) return;
        var document = selected?.Document;
        if (document is not null && document.TemplateId == candidate.TemplateId
            && document.EntryVersion == candidate.EntryVersion && document.Name == candidate.Name
            && document.CurrentRevision.ContentRevision == candidate.CurrentRevision.ContentRevision
            && string.Equals(document.CurrentRevision.Snapshot.ContentHash, candidate.CurrentRevision.Snapshot.ContentHash,
                StringComparison.OrdinalIgnoreCase)) return;
        ShowAppliedPreview();
    }

    private void ClearCandidatePreview() {
        if (_candidateTemplate is null) return;
        _candidateTemplate = null;
        _candidatePhotoId = null;
        RefreshCandidatePreviewState();
    }

    private void RefreshCandidatePreviewState() {
        OnPropertyChanged(nameof(IsCandidatePreview));
        OnPropertyChanged(nameof(PreviewTemplateName));
        OnPropertyChanged(nameof(PreviewStatus));
        _showAppliedPreviewCommand?.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
    }

    private GalleryPhotoRenderInput PreviewInput(ImageItemViewModel photo, TemplateSnapshot snapshot) =>
        Input(photo, snapshot, CapturePpi()) with {
            PreviewSource = _currentSource,
            PreviewSourceVersion = photo.Version,
        };

    private void RequestCandidatePreview(ImageItemViewModel photo, TemplateLibraryDocument candidate, LoadedImage source) {
        var edge = Session.CaptureDisplayLongEdge(source);
        var identity = "library:" + candidate.TemplateId + ":" + candidate.CurrentRevision.Snapshot.ContentHash;
        var revision = candidate.CurrentRevision.ContentRevision;
        var sameContent = ReferenceEquals(source, _requestedSource) && _requestedInstance == identity
            && _requestedRevision == revision && _requestedContext == _contextRevision;
        if (sameContent && _requestedLongEdge == edge) return;
        InvalidatePreview(clearBitmap: false, clearCandidate: false);
        _requestedSource = source;
        _requestedInstance = identity;
        _requestedRevision = revision;
        _requestedContext = _contextRevision;
        _requestedLongEdge = edge;
        var generation = _previewGeneration;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _previewCancellation = cancellation;
        PreviewWork = RenderCandidatePreviewAsync(photo, candidate, edge, generation, cancellation);
    }

    private async Task RenderCandidatePreviewAsync(ImageItemViewModel photo, TemplateLibraryDocument candidate,
        int edge, long generation, CancellationTokenSource cancellation) {
        try {
            var input = PreviewInput(photo, candidate.CurrentRevision.Snapshot);
            var result = await _renderer.PreviewAsync(input, edge, cancellation.Token);
            if (_disposed || cancellation.IsCancellationRequested || generation != _previewGeneration
                || !ReferenceEquals(Session.SelectedImage, photo) || !ReferenceEquals(_candidateTemplate, candidate)
                || _candidatePhotoId != photo.PhotoId) {
                result.Bitmap.Dispose();
                return;
            }
            _previewPlan = result.Plan;
            OnPropertyChanged(nameof(PreviewPlan));
            Session.CommitPreview(result, PreviewTemplateName);
            _ = RefreshFontFallbackHintsAsync(result.Plan);
        } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
        } catch (Exception exception) {
            if (!_disposed && generation == _previewGeneration) SetPreviewError(exception.Message);
        } finally {
            if (ReferenceEquals(_previewCancellation, cancellation)) _previewCancellation = null;
            cancellation.Dispose();
        }
    }
}
