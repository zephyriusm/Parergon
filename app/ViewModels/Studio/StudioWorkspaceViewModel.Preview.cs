using System.Diagnostics;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

public sealed partial class StudioWorkspaceViewModel
{
    private readonly ITemplatePreviewService?           _previewService;
    private readonly StudioSamplePhoto?                 _samplePhoto;
    private readonly Services.Images.ImageDataFormatter _imageDataFormatter;
    private          bool                               _previewIsSample;
    private          CancellationTokenSource?           _previewCancellation;
    private          long                               _previewGeneration;
    private          string?                            _previewDraftId;
    private          TemplateDefinition?                _previewDefinition;
    private          WriteableBitmap?                   _previewBitmap;
    private          ContainerNativePlan?               _previewPlan;
    private          LoadedImage?                       _previewSource;
    private          ImageMetadata?                     _previewOriginalMetadata;
    private          StudioRenderedFrame?               _renderedFrame;
    private          Avalonia.Size                      _viewportLogicalSize;
    private          double                             _viewportRenderScaling = 1d;
    private          RasterImageSize?                   _requestedViewportPhysicalSlot;
    private          double                             _requestedViewportRenderScaling = 1d;
    private          CancellationTokenSource?           _viewportDebounceCancellation;
    private          bool                               _isFullRenderInFlight;
    private          string                             _previewPhotoPath = "";
    private          ImageMetadataOverride?             _previewMetadataOverride;
    private          AspectRatioStatusPresentation?     _aspectRatioStatus;
    private          AspectRatioDisplayMode             _aspectRatioDisplayMode = AspectRatioDisplayMode.Mix;

    private static readonly RasterImageSize DefaultViewportPhysicalSize = new(1280, 780);

    internal TimeSpan ViewportResizeDebounce
    {
        get;
        set;
    } = TimeSpan.FromMilliseconds(120);

    private sealed record StudioRenderedFrame(
        WriteableBitmap Bitmap,
        DuRect? Viewport,
        DuRect? RequestedViewport,
        RasterImageSize? PhysicalSlot,
        double RenderScaling);

    /// <summary>The output PPI Gallery passes with its photo; Studio has no input for it, since layout no longer depends on it.</summary>
    private double? _previewPpi;

    private bool    _isPreviewBusy;
    private string? _renderedDraftId;
    private string? _renderedPhotoPath;

    public WriteableBitmap?     PreviewBitmap    => _previewBitmap;
    public bool                 HasPreviewBitmap => PreviewBitmap is not null;
    public ContainerNativePlan? PreviewPlan      => _previewPlan;
    public string               PreviewPhotoPath => _previewPhotoPath;

    public ImageDataViewModel ImageData
    {
        get;
    }

    public string PreviewPhotoName => string.IsNullOrEmpty(_previewPhotoPath) ? ""
        : _previewIsSample ? Text("Studio_SamplePhotoName", "Sample photo · Sony ILCE-7M4")
        : Path.GetFileName(_previewPhotoPath);

    /// <summary>The preview shows the built-in sample with preset shooting data.</summary>
    public bool IsPreviewSample => _previewIsSample;

    /// <summary>Only an open draft with no photo at all asks the author to choose one.</summary>
    public bool ShowsChoosePhotoHint => HasDraft && string.IsNullOrEmpty(_previewPhotoPath);

    public bool IsPreviewBusy         => _isPreviewBusy;
    public bool CanChoosePreviewPhoto => HasDraft && !IsModalOpen && !IsDisposed && _previewService is not null;

    public bool CanResetToSamplePhoto =>
        CanChoosePreviewPhoto && _samplePhoto is { IsAvailable: true } && !_previewIsSample;

    private bool CanRefreshPreview => CanChoosePreviewPhoto && !string.IsNullOrEmpty(PreviewPhotoPath);

    public AsyncRelayCommand RefreshPreviewCommand
    {
        get;
    }

    public AsyncRelayCommand ResetToSamplePhotoCommand
    {
        get;
    }

    public Task PreviewWork
    {
        get;
        private set;
    } = Task.CompletedTask;

    public string PreviewContextSummary
    {
        get
        {
            if (_previewPlan is null)
            {
                return "";
            }

            var output     = _previewPlan.OutputContext;
            var dimensions = $"{output.TargetPhotoSize.Width} × {output.TargetPhotoSize.Height} px";
            return output.OutputPpi is { } ppi
                ? dimensions + " · " + ppi.ToString("0.##", CultureInfo.InvariantCulture) + " PPI"
                : dimensions;
        }
    }

    public string PreviewPpiSummary => _previewPlan?.OutputContext.OutputPpi is { } ppi
        ? ppi.ToString("0.##", CultureInfo.InvariantCulture) + " PPI"
        : "";

    /// <summary>Studio 底部状态栏与画幅详情浮层的画幅比例展示状态。</summary>
    public AspectRatioStatusPresentation? AspectRatioStatus => _aspectRatioStatus;

    public bool HasAspectRatioStatus => _aspectRatioStatus is not null;

    private void RefreshAspectRatioStatus()
    {
        if (IsDisposed || _previewPlan is not { } plan)
        {
            SetAspectRatioStatus(null);
            return;
        }

        var comparison = AspectRatioAnalyzer.Analyze(
            plan.OutputContext.OrientedSourceSize,
            plan.OutputContext.TargetPhotoSize,
            plan.Layout.CanvasPixelSize,
            plan.Layout.PaddingSource,
            plan.Layout.AppliedTemplateMinimumAspectRatio);

        SetAspectRatioStatus(AspectRatioStatusPresentation.Create(
            comparison,
            _localization,
            _aspectRatioDisplayMode,
            mode => _aspectRatioDisplayMode = mode,
            LayoutMeasurementUnit.Du));
    }

    private void SetAspectRatioStatus(AspectRatioStatusPresentation? next)
    {
        if (ReferenceEquals(_aspectRatioStatus, next))
        {
            return;
        }

        var hadValue = _aspectRatioStatus is not null;
        _aspectRatioStatus = next;
        OnPropertyChanged(nameof(AspectRatioStatus));
        if (hadValue != (_aspectRatioStatus is not null))
        {
            OnPropertyChanged(nameof(HasAspectRatioStatus));
        }
    }

    public Task SetPreviewPhotoAsync(string path, CancellationToken cancellationToken = default,
        ImageMetadataOverride? metadataOverride = null) =>
        SetPreviewPhotoCoreAsync(path, metadataOverride, isSample: false, cancellationToken);

    /// <summary>A draft opened without a photo is previewed on the sample, so the preview is never empty.</summary>
    private void ShowSampleIfNoPhoto()
    {
        if (IsDisposed || !HasDraft || _previewService is null || !string.IsNullOrEmpty(_previewPhotoPath)
            || _samplePhoto is not { IsAvailable: true } sample)
        {
            return;
        }

        _ = SetPreviewPhotoCoreAsync(sample.Path, sample.Metadata, isSample: true, LifetimeToken);
    }

    private Task SetPreviewPhotoCoreAsync(string path, ImageMetadataOverride? metadataOverride, bool isSample,
        CancellationToken cancellationToken)
    {
        if (IsDisposed)
        {
            return Task.CompletedTask;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _previewPhotoPath        = Path.GetFullPath(path);
        _previewIsSample         = isSample;
        _previewOriginalMetadata = null;
        OnPropertyChanged(nameof(IsPreviewSample));
        OnPropertyChanged(nameof(ShowsChoosePhotoHint));
        _previewMetadataOverride = metadataOverride is null ? null : metadataOverride with { };
        OnPropertyChanged(nameof(PreviewPhotoPath));
        OnPropertyChanged(nameof(PreviewPhotoName));
        OnPropertyChanged(nameof(CanResetToSamplePhoto));
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        ResetToSamplePhotoCommand.NotifyCanExecuteChanged();
        UpdateStudioImageDataLock();
        return QueuePreview(cancellationToken);
    }

    private void UpdateStudioImageDataLock()
    {
        if (_previewIsSample)
        {
            ImageData.ConfigureReadOnlyLock(
                true,
                Text("Studio_SamplePhotoReadOnlyHint",
                    "Built-in sample photo is read-only. Switch to your own photo to edit EXIF."));
        }
        else
        {
            ImageData.ConfigureReadOnlyLock(false);
        }

        ImageData.SetCurrentOverrideState(!_previewIsSample && _previewMetadataOverride is { IsEmpty: false });
    }

    private void SyncStudioImageData()
    {
        if (_previewSource is null || string.IsNullOrEmpty(_previewPhotoPath))
        {
            ImageData.Clear();
            UpdateStudioImageDataLock();
            return;
        }

        var displayName = _previewIsSample
            ? Text("Studio_SamplePhotoName", "Sample photo · Sony ILCE-7M4")
            : Path.GetFileName(_previewPhotoPath);
        ImageData.SetImage(
            _imageDataFormatter.Format(displayName, _previewSource),
            _previewSource.Metadata,
            _previewOriginalMetadata ?? _previewSource.Metadata);
        UpdateStudioImageDataLock();
    }

    private void RefreshStudioImageDataLocalization()
    {
        if (_previewSource is not null && !string.IsNullOrEmpty(_previewPhotoPath))
        {
            var displayName = _previewIsSample
                ? Text("Studio_SamplePhotoName", "Sample photo · Sony ILCE-7M4")
                : Path.GetFileName(_previewPhotoPath);
            ImageData.SetPresentation(_imageDataFormatter.Format(displayName, _previewSource));
        }

        ImageData.RefreshLocalization();
        UpdateStudioImageDataLock();
    }

    private void ApplyStudioImageMetadataOverride(ImageMetadataOverride patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (_previewIsSample || string.IsNullOrEmpty(_previewPhotoPath) || patch.IsEmpty)
        {
            return;
        }

        _previewMetadataOverride = _previewMetadataOverride is null ? patch : _previewMetadataOverride.Merge(patch);
        if (_previewSource is not null)
        {
            _previewSource = _previewSource.WithMetadata(patch.ApplyTo(_previewSource.Metadata));
            SyncStudioImageData();
        }
        else
        {
            UpdateStudioImageDataLock();
        }

        RefreshGalleryTrial(force: true);
        QueuePreview();
    }

    private void ResetStudioImageMetadataOverride()
    {
        if (_previewIsSample || string.IsNullOrEmpty(_previewPhotoPath))
        {
            return;
        }

        _previewMetadataOverride = null;
        UpdateStudioImageDataLock();
        RefreshGalleryTrial(force: true);
        QueuePreview();
    }

    private Task ResetToSamplePhotoAsync(CancellationToken cancellationToken) =>
        _samplePhoto is { IsAvailable: true } sample
            ? SetPreviewPhotoCoreAsync(sample.Path, sample.Metadata, isSample: true, cancellationToken)
            : Task.CompletedTask;

    public void ReportPreviewSelectionFailure(string message)
    {
        if (IsDisposed)
        {
            return;
        }

        ClearPreview();
        var formatted = string.Format(_localization.Culture, Text("Studio_PreviewFailed", "Preview failed: {0}"),
            message);
        SetPreviewError(formatted);
    }

    private Task RefreshPreviewAsync(CancellationToken cancellationToken) => QueuePreview(cancellationToken);

    private void UpdatePreviewForDraft()
    {
        var draftId    = HasDraft ? _activeDraft!.DraftId : null;
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        if (_previewDraftId == draftId && ReferenceEquals(_previewDefinition, definition))
        {
            return;
        }

        _previewDraftId    = draftId;
        _previewDefinition = definition;
        QueuePreview();
    }

    private Task QueuePreview(CancellationToken cancellationToken = default)
    {
        CancelViewportDebounce();
        var draft = _activeDraft;
        // The same draft keeps showing its last good image until the new one is ready or fails.
        var keepImage = draft is { IsClosed: false } && _renderedDraftId == draft.DraftId &&
                        _renderedPhotoPath == _previewPhotoPath;
        if (keepImage)
        {
            CancelPreviewRender();
        }
        else
        {
            ClearPreview();
        }

        if (IsDisposed || !HasDraft || _previewService is null || string.IsNullOrEmpty(_previewPhotoPath))
        {
            if (keepImage)
            {
                ClearPreview();
            }

            PreviewWork = Task.CompletedTask;
            return PreviewWork;
        }

        draft = _activeDraft!;
        var generation       = _previewGeneration;
        var photoPath        = _previewPhotoPath;
        var ppi              = _previewPpi;
        var metadataOverride = _previewMetadataOverride;
        var cancellation     = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, LifetimeToken);
        _previewCancellation = cancellation;
        SetPreviewBusy(true);
        var definition = PreviewDesign(draft);
        if (_previewIsSample)
        {
            var placeholders = StudioSamplePhoto.ShowMissingFields(definition);
            // A template whose rules forbid the placeholder is previewed with its own policy.
            try
            {
                _serializer.CreateSnapshot(placeholders);
                definition = placeholders;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                                  or System.Text.Json.JsonException)
            {
            }
        }

        _isFullRenderInFlight = true;
        PreviewWork = RenderPreviewAsync(draft.DraftId, definition,
            photoPath, ppi, metadataOverride, generation, cancellation);
        return PreviewWork;
    }

    private async Task RenderPreviewAsync(string draftId, TemplateDefinition definition,
        string photoPath, double? ppi, ImageMetadataOverride? metadataOverride, long generation,
        CancellationTokenSource cancellation)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var snapshot = _serializer.CreateSnapshot(definition);
            var result = _previewService!.SupportsTargetRendering
                ? await _previewService.RenderTargetAsync(snapshot, photoPath, ResolveRenderTarget,
                    metadataOverride, ppi, cancellation.Token)
                : metadataOverride is null
                    ? await _previewService.RenderAsync(snapshot, photoPath, ppi, 1280, cancellation.Token)
                    : await _previewService.RenderWithMetadataAsync(snapshot, photoPath, metadataOverride, ppi, 1280,
                        cancellation.Token);
            if (!IsCurrentPreview(draftId, generation) || cancellation.IsCancellationRequested)
            {
                result.Bitmap.Dispose();
                return;
            }

            _previewPlan   = result.Plan;
            _previewSource = result.Source;
            if (metadataOverride is null || _previewOriginalMetadata is null)
            {
                _previewOriginalMetadata = result.Source.Metadata;
            }

            _renderedDraftId   = draftId;
            _renderedPhotoPath = photoPath;
            SetPreviewError("");
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var canvasPx  = result.Plan.Layout.CanvasPixelSize;
            Diagnostics.ReportDebug(
                "Studio.Preview",
                string.Create(CultureInfo.InvariantCulture,
                    $"Preview rendered (Draft={draftId}, Sample={_previewIsSample}, Canvas={canvasPx.Width}x{canvasPx.Height}px, Bitmap={result.Bitmap.PixelSize.Width}x{result.Bitmap.PixelSize.Height}px, Elapsed={elapsedMs:F1}ms)."));
            SyncStudioImageData();
            var renderedTarget = result.RenderedTarget as PreviewRenderTarget.Viewport;
            var requestedRegion = result.RenderedViewport is not null
                ? (renderedTarget?.RegionDu ?? ComputePreviewViewport(result.Plan) ?? result.Plan.Layout.Canvas)
                : (DuRect?)null;
            var renderedSlot = result.RenderedViewport is not null
                ? (renderedTarget?.MaxPhysicalSize ?? CurrentViewportPhysicalSlot())
                : (RasterImageSize?)null;
            var renderedScaling = renderedTarget?.RenderScaling ?? _viewportRenderScaling;
            SetRenderedFrame(new StudioRenderedFrame(
                result.Bitmap,
                result.RenderedViewport,
                requestedRegion,
                renderedSlot,
                renderedScaling));
            if (_previewService.SupportsTargetRendering && IsViewportRerenderNeeded())
            {
                _isFullRenderInFlight = false;
                QueueViewportRerender();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (IsCurrentPreview(draftId, generation))
            {
                ReportPreviewFailure(exception);
            }
        }
        finally
        {
            if (ReferenceEquals(_previewCancellation, cancellation))
            {
                _isFullRenderInFlight = false;
                _previewCancellation  = null;
            }

            if (IsCurrentPreview(draftId, generation))
            {
                SetPreviewBusy(false);
            }

            cancellation.Dispose();
        }
    }

    internal void UpdatePreviewViewportMetrics(Avalonia.Size logicalSlotSize, double renderScaling)
    {
        var effectiveScaling = double.IsFinite(renderScaling) && renderScaling > 0d ? renderScaling : 1d;
        _viewportLogicalSize   = logicalSlotSize;
        _viewportRenderScaling = effectiveScaling;
        var slot = CurrentViewportPhysicalSlot();
        if (_requestedViewportPhysicalSlot == slot
            && Math.Abs(_requestedViewportRenderScaling - effectiveScaling) < 1e-6)
        {
            return;
        }

        _requestedViewportPhysicalSlot  = slot;
        _requestedViewportRenderScaling = effectiveScaling;

        if (IsDisposed || !HasDraft || _previewService is not { SupportsTargetRendering: true }
            || _previewPlan is null || _previewSource is null
            || _renderedDraftId != _activeDraft!.DraftId || _renderedPhotoPath != _previewPhotoPath)
        {
            return;
        }

        ScheduleViewportDebounceRerender();
    }

    private RasterImageSize CurrentViewportPhysicalSlot()
    {
        if (!double.IsFinite(_viewportLogicalSize.Width) || !double.IsFinite(_viewportLogicalSize.Height)
                                                         || _viewportLogicalSize.Width <= 0d ||
                                                         _viewportLogicalSize.Height <= 0d)
        {
            return DefaultViewportPhysicalSize;
        }

        var width = Math.Clamp((int)Math.Floor(_viewportLogicalSize.Width * _viewportRenderScaling), 1,
            ContainerPreviewPlanProjector.MaxViewportEdgePx);
        var height = Math.Clamp((int)Math.Floor(_viewportLogicalSize.Height * _viewportRenderScaling), 1,
            ContainerPreviewPlanProjector.MaxViewportEdgePx);
        return new RasterImageSize(width, height);
    }

    private PreviewRenderTarget ResolveRenderTarget(ContainerNativePlan plan)
    {
        var region = ComputePreviewViewport(plan) ?? plan.Layout.Canvas;
        var slot   = CurrentViewportPhysicalSlot();
        _requestedViewportPhysicalSlot  = slot;
        _requestedViewportRenderScaling = _viewportRenderScaling;
        return new PreviewRenderTarget.Viewport(region, slot, _viewportRenderScaling);
    }

    private bool IsViewportRerenderNeeded()
    {
        if (_previewPlan is not { } plan || _renderedFrame is not { Viewport: not null } frame)
        {
            return true;
        }

        var targetRegion = ComputePreviewViewport(plan) ?? plan.Layout.Canvas;
        var targetSlot   = CurrentViewportPhysicalSlot();
        return frame.RequestedViewport != targetRegion
               || frame.PhysicalSlot != targetSlot
               || Math.Abs(frame.RenderScaling - _viewportRenderScaling) >= 1e-6;
    }

    private void ScheduleViewportDebounceRerender()
    {
        CancelViewportDebounce();
        if (ViewportResizeDebounce <= TimeSpan.Zero)
        {
            QueueViewportRerender();
            return;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
        _viewportDebounceCancellation = cts;
        _                             = DebounceViewportRerenderAsync(cts);
    }

    private async Task DebounceViewportRerenderAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(ViewportResizeDebounce, cts.Token);
            if (!cts.IsCancellationRequested && ReferenceEquals(_viewportDebounceCancellation, cts))
            {
                _viewportDebounceCancellation = null;
                QueueViewportRerender();
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_viewportDebounceCancellation, cts))
            {
                _viewportDebounceCancellation = null;
            }

            cts.Dispose();
        }
    }

    private void CancelViewportDebounce()
    {
        var cts = _viewportDebounceCancellation;
        _viewportDebounceCancellation = null;
        cts?.Cancel();
    }

    private void QueueViewportRerender()
    {
        if (IsDisposed || !HasDraft || _previewService is not { SupportsTargetRendering: true }
            || _previewPlan is not { } plan || _previewSource is not { } source
            || _renderedDraftId != _activeDraft!.DraftId || _renderedPhotoPath != _previewPhotoPath)
        {
            return;
        }

        if (_isFullRenderInFlight || !IsViewportRerenderNeeded())
        {
            return;
        }

        CancelPreviewRender();
        var draftId      = _activeDraft.DraftId;
        var generation   = _previewGeneration;
        var target       = ResolveRenderTarget(plan);
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
        _previewCancellation = cancellation;
        SetPreviewBusy(true);
        PreviewWork = RenderViewportFromPlanAsync(draftId, plan, source, target, generation, cancellation);
    }

    private async Task RenderViewportFromPlanAsync(string draftId, ContainerNativePlan plan, LoadedImage source,
        PreviewRenderTarget target, long generation, CancellationTokenSource cancellation)
    {
        try
        {
            var result = await _previewService!.RenderFromPlanAsync(plan, source, target, cancellation.Token);
            if (!IsCurrentPreview(draftId, generation) || cancellation.IsCancellationRequested)
            {
                result.Bitmap.Dispose();
                return;
            }

            SetPreviewError("");
            var requestedRegion = target is PreviewRenderTarget.Viewport vpTarget
                ? vpTarget.RegionDu
                : plan.Layout.Canvas;
            var slot = target is PreviewRenderTarget.Viewport vp
                ? vp.MaxPhysicalSize
                : CurrentViewportPhysicalSlot();
            var scaling = target is PreviewRenderTarget.Viewport vpScale
                ? vpScale.RenderScaling
                : _viewportRenderScaling;
            SetRenderedFrame(new StudioRenderedFrame(
                result.Bitmap, result.RenderedViewport, requestedRegion, slot, scaling));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (IsCurrentPreview(draftId, generation))
            {
                ReportPreviewFailure(exception);
            }
        }
        finally
        {
            if (ReferenceEquals(_previewCancellation, cancellation))
            {
                _previewCancellation = null;
            }

            if (IsCurrentPreview(draftId, generation))
            {
                SetPreviewBusy(false);
            }

            cancellation.Dispose();
        }
    }

    private bool IsCurrentPreview(string draftId, long generation) => !IsDisposed && generation == _previewGeneration
        && _activeDraft is { IsClosed: false } draft && draft.DraftId == draftId;

    private void ClearPreview()
    {
        CancelViewportDebounce();
        CancelPreviewRender();
        _isFullRenderInFlight    = false;
        _renderedDraftId         = null;
        _renderedPhotoPath       = null;
        _previewPlan             = null;
        _previewSource           = null;
        _previewOriginalMetadata = null;
        if (string.IsNullOrEmpty(_previewPhotoPath))
        {
            ImageData.Clear();
        }

        SetRenderedFrame(null);
        SetPreviewError("");
        SetPreviewBusy(false);
    }

    private void CancelPreviewRender()
    {
        _previewGeneration = checked(_previewGeneration + 1);
        var cancellation = _previewCancellation;
        _previewCancellation = null;
        cancellation?.Cancel();
        // The running operation owns and disposes its linked cancellation source.
    }

    private void SetRenderedFrame(StudioRenderedFrame? frame)
    {
        var previous = _previewBitmap;
        _renderedFrame  = frame;
        _previewBitmap  = frame?.Bitmap;
        _croppedPreview = null;
        OnPropertyChanged(nameof(PreviewBitmap));
        OnPropertyChanged(nameof(HasPreviewBitmap));
        OnPropertyChanged(nameof(PreviewPlan));
        OnPropertyChanged(nameof(DisplayedPreviewViewport));
        _layoutPanel?.NotifyMeasuredSizeChanged();
        RefreshArrangementRoom();
        OnPropertyChanged(nameof(PreviewContextSummary));
        OnPropertyChanged(nameof(PreviewPpiSummary));
        RefreshAspectRatioStatus();
        // The centre switches to the new picture before the old one is released.
        RefreshCentre(triggerRerender: false);
        previous?.Dispose();
    }

    private void SetPreviewBusy(bool value) => SetProperty(ref _isPreviewBusy, value, nameof(IsPreviewBusy));

    private void ReportPreviewFailure(Exception exception)
    {
        if (exception is StudioInputException input)
        {
            var message = Text(input.ResourceKey, input.Message);
            var entry = Diagnostics.ReportInputValidation(
                "Studio.Preview",
                message,
                controlName: ResolveErrorControlName(input),
                exception: input);
            ApplyPreviewDiagnostic(entry, message);
            return;
        }

        var formatted = string.Format(_localization.Culture, Text("Studio_PreviewFailed", "Preview failed: {0}"),
            exception.Message);
        var diagnostic = Diagnostics.ReportError(
            "Studio.Preview",
            formatted,
            exception: exception,
            contextSummary: BuildDiagnosticContext());
        ApplyPreviewDiagnostic(diagnostic, formatted);
    }
}
