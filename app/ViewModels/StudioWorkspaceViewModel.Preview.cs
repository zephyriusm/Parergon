using System.Globalization;
using Parergon.App.Models.Images;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel {
    private readonly ITemplatePreviewService? _previewService;
    private readonly StudioSamplePhoto? _samplePhoto;
    private bool _previewIsSample;
    private CancellationTokenSource? _previewCancellation;
    private long _previewGeneration;
    private string? _previewDraftId;
    private TemplateDefinition? _previewDefinition;
    private TemplateCapabilities? _previewCapabilities;
    private WriteableBitmap? _previewBitmap;
    private ContainerNativePlan? _previewPlan;
    private string _previewPhotoPath = "";
    private ImageMetadataOverride? _previewMetadataOverride;
    private string _previewPpiText = "";
    private string _previewError = "";
    private bool _isPreviewBusy;
    private string? _renderedDraftId;
    private string? _renderedPhotoPath;

    public WriteableBitmap? PreviewBitmap => _previewBitmap;
    public bool HasPreviewBitmap => PreviewBitmap is not null;
    public ContainerNativePlan? PreviewPlan => _previewPlan;
    public string PreviewPhotoPath => _previewPhotoPath;
    public string PreviewPhotoName => string.IsNullOrEmpty(_previewPhotoPath) ? ""
        : _previewIsSample ? Text("Studio_SamplePhotoName", "Sample photo · Sony ILCE-7M4") : Path.GetFileName(_previewPhotoPath);
    /// <summary>The preview shows the built-in sample with preset shooting data.</summary>
    public bool IsPreviewSample => _previewIsSample;
    /// <summary>Only an open draft with no photo at all asks the author to choose one.</summary>
    public bool ShowsChoosePhotoHint => HasDraft && string.IsNullOrEmpty(_previewPhotoPath);
    public string PreviewError => _previewError;
    public bool HasPreviewError => PreviewError.Length != 0;
    public bool IsPreviewBusy => _isPreviewBusy;
    public bool CanChoosePreviewPhoto => HasDraft && !IsModalOpen && !_disposed && _previewService is not null;
    private bool CanRefreshPreview => CanChoosePreviewPhoto && !string.IsNullOrEmpty(PreviewPhotoPath);
    public AsyncRelayCommand RefreshPreviewCommand { get; }
    public Task PreviewWork { get; private set; } = Task.CompletedTask;

    public string PreviewPpiText {
        get => _previewPpiText;
        set {
            if (_disposed || !SetProperty(ref _previewPpiText, value)) return;
            QueuePreview();
        }
    }

    public string PreviewContextSummary {
        get {
            if (_previewPlan is null) return "";
            var output = _previewPlan.OutputContext;
            var dimensions = $"{output.TargetPhotoSize.Width} × {output.TargetPhotoSize.Height} px";
            return output.OutputPpi is { } ppi ? dimensions + " · " + ppi.ToString("0.##", CultureInfo.InvariantCulture) + " PPI" : dimensions;
        }
    }

    public Task SetPreviewPhotoAsync(string path, CancellationToken cancellationToken = default, ImageMetadataOverride? metadataOverride = null) =>
        SetPreviewPhotoCoreAsync(path, metadataOverride, isSample: false, cancellationToken);

    /// <summary>A draft opened without a photo is previewed on the sample, so the preview is never empty.</summary>
    private void ShowSampleIfNoPhoto() {
        if (_disposed || !HasDraft || _previewService is null || !string.IsNullOrEmpty(_previewPhotoPath)
            || _samplePhoto is not { IsAvailable: true } sample) return;
        _ = SetPreviewPhotoCoreAsync(sample.Path, sample.Metadata, isSample: true, _lifetime.Token);
    }

    private Task SetPreviewPhotoCoreAsync(string path, ImageMetadataOverride? metadataOverride, bool isSample, CancellationToken cancellationToken) {
        if (_disposed) return Task.CompletedTask;
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _previewPhotoPath = Path.GetFullPath(path);
        _previewIsSample = isSample;
        OnPropertyChanged(nameof(IsPreviewSample));
        OnPropertyChanged(nameof(ShowsChoosePhotoHint));
        _previewMetadataOverride = metadataOverride is null ? null : metadataOverride with { };
        OnPropertyChanged(nameof(PreviewPhotoPath));
        OnPropertyChanged(nameof(PreviewPhotoName));
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        return QueuePreview(cancellationToken);
    }

    public void ReportPreviewSelectionFailure(string message) {
        if (_disposed) return;
        ClearPreview();
        SetPreviewError(string.Format(_localization.Culture, Text("Studio_PreviewFailed", "Preview failed: {0}"), message));
    }

    private Task RefreshPreviewAsync(CancellationToken cancellationToken) => QueuePreview(cancellationToken);

    private void UpdatePreviewForDraft() {
        var draftId = HasDraft ? _activeDraft!.DraftId : null;
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        var capabilities = HasDraft ? _activeDraft!.WorkingCapabilities : null;
        if (_previewDraftId == draftId && ReferenceEquals(_previewDefinition, definition)
            && ReferenceEquals(_previewCapabilities, capabilities)) return;
        _previewDraftId = draftId;
        _previewDefinition = definition;
        _previewCapabilities = capabilities;
        QueuePreview();
    }

    private Task QueuePreview(CancellationToken cancellationToken = default) {
        var draft = _activeDraft;
        // The same draft keeps showing its last good image until the new one is ready or fails.
        var keepImage = draft is { IsClosed: false } && _renderedDraftId == draft.DraftId && _renderedPhotoPath == _previewPhotoPath;
        if (keepImage) CancelPreviewRender();
        else ClearPreview();
        if (_disposed || !HasDraft || _previewService is null || string.IsNullOrEmpty(_previewPhotoPath)) {
            if (keepImage) ClearPreview();
            PreviewWork = Task.CompletedTask;
            return PreviewWork;
        }
        draft = _activeDraft!;
        var generation = _previewGeneration;
        var photoPath = _previewPhotoPath;
        var ppiText = _previewPpiText;
        var metadataOverride = _previewMetadataOverride;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        _previewCancellation = cancellation;
        SetPreviewBusy(true);
        var definition = draft.WorkingDefinition;
        if (_previewIsSample) {
            var placeholders = StudioSamplePhoto.ShowMissingFields(definition);
            // A template whose rules forbid the placeholder is previewed with its own policy.
            try { _serializer.CreateSnapshot(placeholders, draft.WorkingCapabilities); definition = placeholders; }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.Text.Json.JsonException) { }
        }
        PreviewWork = RenderPreviewAsync(draft.DraftId, definition, draft.WorkingCapabilities,
            photoPath, ppiText, metadataOverride, generation, cancellation);
        return PreviewWork;
    }

    private async Task RenderPreviewAsync(string draftId, TemplateDefinition definition, TemplateCapabilities capabilities,
        string photoPath, string ppiText, ImageMetadataOverride? metadataOverride, long generation, CancellationTokenSource cancellation) {
        try {
            double? ppi = null;
            if (!string.IsNullOrWhiteSpace(ppiText)) {
                if (!double.TryParse(ppiText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    || !double.IsFinite(parsed) || parsed <= 0) {
                    throw new StudioInputException("Studio_InvalidPreviewPpi", "Enter a positive finite PPI, or leave it empty.");
                }
                ppi = parsed;
            }
            var snapshot = _serializer.CreateSnapshot(definition, capabilities);
            var result = metadataOverride is null
                ? await _previewService!.RenderAsync(snapshot, photoPath, ppi, 1280, cancellation.Token)
                : await _previewService!.RenderWithMetadataAsync(snapshot, photoPath, metadataOverride, ppi, 1280, cancellation.Token);
            if (!IsCurrentPreview(draftId, generation) || cancellation.IsCancellationRequested) {
                result.Bitmap.Dispose();
                return;
            }
            _previewPlan = result.Plan;
            _renderedDraftId = draftId;
            _renderedPhotoPath = photoPath;
            SetPreviewError("");
            SetPreviewBitmap(result.Bitmap);
        } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
        } catch (Exception exception) {
            if (IsCurrentPreview(draftId, generation)) {
                var message = exception is StudioInputException input ? Text(input.ResourceKey, input.Message)
                    : string.Format(_localization.Culture, Text("Studio_PreviewFailed", "Preview failed: {0}"), exception.Message);
                SetPreviewError(message);
                _previewPpiError = exception is StudioInputException { ResourceKey: "Studio_InvalidPreviewPpi" }
                    || exception is ContainerLayoutException layout && (layout.Path.Contains("ppi", StringComparison.OrdinalIgnoreCase)
                        || string.IsNullOrWhiteSpace(ppiText) && layout.Message.Contains("requires an explicit output PPI", StringComparison.Ordinal));
                RefreshErrorCommands();
            }
        } finally {
            if (IsCurrentPreview(draftId, generation)) SetPreviewBusy(false);
            if (ReferenceEquals(_previewCancellation, cancellation)) _previewCancellation = null;
            cancellation.Dispose();
        }
    }

    private bool IsCurrentPreview(string draftId, long generation) => !_disposed && generation == _previewGeneration
        && _activeDraft is { IsClosed: false } draft && draft.DraftId == draftId;

    private void ClearPreview() {
        CancelPreviewRender();
        _renderedDraftId = null;
        _renderedPhotoPath = null;
        _previewPlan = null;
        SetPreviewBitmap(null);
        SetPreviewError("");
        SetPreviewBusy(false);
    }

    private void CancelPreviewRender() {
        _previewGeneration = checked(_previewGeneration + 1);
        var cancellation = _previewCancellation;
        _previewCancellation = null;
        cancellation?.Cancel();
        // The running operation owns and disposes its linked cancellation source.
    }

    private void SetPreviewBitmap(WriteableBitmap? bitmap) {
        var previous = _previewBitmap;
        _previewBitmap = bitmap;
        OnPropertyChanged(nameof(PreviewBitmap));
        OnPropertyChanged(nameof(HasPreviewBitmap));
        OnPropertyChanged(nameof(PreviewPlan));
        OnPropertyChanged(nameof(PreviewContextSummary));
        previous?.Dispose();
    }

    private void SetPreviewBusy(bool value) => SetProperty(ref _isPreviewBusy, value, nameof(IsPreviewBusy));

    private void SetPreviewError(string value) {
        _previewPpiError = false;
        SetProperty(ref _previewError, value, nameof(PreviewError));
        OnPropertyChanged(nameof(HasPreviewError));
        RefreshErrorCommands();
    }
}
