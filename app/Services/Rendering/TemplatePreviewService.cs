using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Rendering;

public sealed record TemplatePreviewResult(WriteableBitmap Bitmap, ContainerNativePlan Plan, LoadedImage Source)
{
    public DuRect? RenderedViewport
    {
        get;
        init;
    }

    public PreviewRenderTarget? RenderedTarget
    {
        get;
        init;
    }

    /// <summary>构图裁剪态轻量裸原图预览结果。</summary>
    public sealed record RawFrame(WriteableBitmap Bitmap, LoadedImage Source);
}

public interface ITemplatePreviewService
{
    bool SupportsTargetRendering => false;

    Task<TemplatePreviewResult> RenderAsync(TemplateSnapshot snapshot, string photoPath, double? outputPpi = null,
        int previewLongEdge = 1280, CancellationToken cancellationToken = default);

    Task<TemplatePreviewResult> RenderWithMetadataAsync(TemplateSnapshot snapshot, string photoPath,
        ImageMetadataOverride metadataOverride, double? outputPpi = null, int previewLongEdge = 1280,
        CancellationToken cancellationToken = default) =>
        metadataOverride.IsEmpty
            ? RenderAsync(snapshot, photoPath, outputPpi, previewLongEdge, cancellationToken)
            : throw new NotSupportedException("This preview producer cannot apply a photo metadata override.");

    Task<TemplatePreviewResult> RenderTargetAsync(TemplateSnapshot snapshot, string photoPath,
        Func<ContainerNativePlan, PreviewRenderTarget> targetSelector,
        ImageMetadataOverride? metadataOverride = null, double? outputPpi = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targetSelector);
        return metadataOverride is null || metadataOverride.IsEmpty
            ? RenderAsync(snapshot, photoPath, outputPpi, 1280, cancellationToken)
            : RenderWithMetadataAsync(snapshot, photoPath, metadataOverride, outputPpi, 1280, cancellationToken);
    }

    Task<TemplatePreviewResult> RenderFromPlanAsync(ContainerNativePlan plan, LoadedImage source,
        PreviewRenderTarget target, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This preview producer cannot re-render directly from an existing plan.");
}

/// <summary>Captures full output geometry before producing a smaller display bitmap.</summary>
public sealed class TemplatePreviewService(
    ImageService images,
    TemplateDefinitionEvaluator evaluator,
    ContainerNativePlanBuilder plans,
    ContainerNativeRenderer renderer,
    TemplateDocumentSerializer serializer,
    PreviewPerformanceDiagnostics? diagnostics = null) : ITemplatePreviewService
{
    private const int MaxCachedSources = 8;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly ImageService _images = images ?? throw new ArgumentNullException(nameof(images));

    private readonly TemplateDefinitionEvaluator _evaluator =
        evaluator ?? throw new ArgumentNullException(nameof(evaluator));

    private readonly ContainerNativePlanBuilder _plans = plans ?? throw new ArgumentNullException(nameof(plans));
    private readonly ContainerNativeRenderer _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));

    private readonly TemplateDocumentSerializer _serializer =
        serializer ?? throw new ArgumentNullException(nameof(serializer));

    private readonly PreviewPerformanceDiagnostics _diagnostics =
        diagnostics ?? PreviewPerformanceDiagnostics.Disabled;

    private readonly object                        _sourceLock = new();
    private readonly LinkedList<CachedSourceEntry> _sourceLru  = new();

    internal int CachedSourceCount
    {
        get
        {
            lock (_sourceLock)
            {
                return _sourceLru.Count;
            }
        }
    }

    public bool SupportsTargetRendering => true;

    public Task<TemplatePreviewResult> RenderAsync(TemplateSnapshot snapshot, string photoPath,
        double? outputPpi = null,
        int previewLongEdge = 1280, CancellationToken cancellationToken = default) =>
        RenderCapturedAsync(snapshot, photoPath, null, outputPpi,
            _ => new PreviewRenderTarget.FullCanvas(previewLongEdge), previewLongEdge, cancellationToken);

    public Task<TemplatePreviewResult> RenderWithMetadataAsync(TemplateSnapshot snapshot, string photoPath,
        ImageMetadataOverride metadataOverride, double? outputPpi = null, int previewLongEdge = 1280,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadataOverride);
        return RenderCapturedAsync(snapshot, photoPath, metadataOverride with { }, outputPpi,
            _ => new PreviewRenderTarget.FullCanvas(previewLongEdge), previewLongEdge, cancellationToken);
    }

    public Task<TemplatePreviewResult> RenderTargetAsync(TemplateSnapshot snapshot, string photoPath,
        Func<ContainerNativePlan, PreviewRenderTarget> targetSelector,
        ImageMetadataOverride? metadataOverride = null, double? outputPpi = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targetSelector);
        return RenderCapturedAsync(snapshot, photoPath, metadataOverride is null ? null : metadataOverride with { },
            outputPpi, targetSelector, previewLongEdgeHint: null, cancellationToken);
    }

    public Task<TemplatePreviewResult> RenderFromPlanAsync(ContainerNativePlan plan, LoadedImage source,
        PreviewRenderTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        return Task.Run(() =>
        {
            using var operation = _diagnostics.Start("studio-preview", "plan-rerender");
            using var scope     = operation?.Enter("worker");
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                ContainerNativeRenderer.EnsureNativeContract();

                operation?.SetSource(plan.OutputContext.OrientedSourceSize,
                    _renderer.SelectProxyLevel(plan, target));
                WriteableBitmap bitmap;
                using (PreviewTimingOperation.MeasureCurrent("render_preview"))
                {
                    bitmap = _renderer.RenderPreview(plan, source, target, cancellationToken);
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    bitmap.Dispose();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var renderedViewport = target is PreviewRenderTarget.Viewport viewportTarget
                    ? ContainerPreviewPlanProjector.ProjectViewport(plan, viewportTarget).ActualViewportDu
                    : plan.Layout.Canvas;
                operation?.Complete("committed");
                return new TemplatePreviewResult(bitmap, plan, source)
                {
                    RenderedViewport = renderedViewport, RenderedTarget = target
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                operation?.Complete("canceled");
                throw;
            }
            catch (Exception exception)
            {
                operation?.Complete("failed", exception);
                throw;
            }
        }, cancellationToken);
    }

    private Task<TemplatePreviewResult> RenderCapturedAsync(TemplateSnapshot snapshot, string photoPath,
        ImageMetadataOverride? metadataOverride,
        double? outputPpi, Func<ContainerNativePlan, PreviewRenderTarget> targetSelector, int? previewLongEdgeHint,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(photoPath);
        if (previewLongEdgeHint is < 1 or > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(previewLongEdgeHint));
        }

        var captured     = _serializer.ValidateSnapshot(snapshot);
        var capturedPath = Path.GetFullPath(photoPath);
        return Task.Run(() =>
        {
            using var operation = _diagnostics.Start("studio-preview", captured.ContentHash);
            using var scope     = operation?.Enter("worker");
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                ContainerNativeRenderer.EnsureNativeContract();
                LoadedImage source;
                using (PreviewTimingOperation.MeasureCurrent("source_load"))
                {
                    source = OpenCachedSource(capturedPath);
                    if (metadataOverride is not null)
                    {
                        source = source.WithMetadata(metadataOverride.ApplyTo(source.Metadata));
                    }
                }

                if (!string.IsNullOrWhiteSpace(source.Metadata.ReadError))
                {
                    throw new ContainerLayoutException("source.metadata", source.Metadata.ReadError);
                }

                var                 oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
                var                 output   = new ContainerOutputContext(oriented, oriented, outputPpi);
                ContainerNativePlan plan;
                using (PreviewTimingOperation.MeasureCurrent("evaluate_plan"))
                {
                    plan = BuildPlanCore(captured, source, output, previewLongEdgeHint, cancellationToken,
                        snapshotValidated: true);
                }

                var target = targetSelector(plan);

                operation?.SetSource(oriented, _renderer.SelectProxyLevel(plan, target));
                cancellationToken.ThrowIfCancellationRequested();
                WriteableBitmap bitmap;
                using (PreviewTimingOperation.MeasureCurrent("render_preview"))
                {
                    bitmap = _renderer.RenderPreview(plan, source, target, cancellationToken);
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    bitmap.Dispose();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var renderedViewport = target is PreviewRenderTarget.Viewport viewportTarget
                    ? ContainerPreviewPlanProjector.ProjectViewport(plan, viewportTarget).ActualViewportDu
                    : plan.Layout.Canvas;
                operation?.Complete("committed");
                return new TemplatePreviewResult(bitmap, plan, source)
                {
                    RenderedViewport = renderedViewport, RenderedTarget = target
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                operation?.Complete("canceled");
                throw;
            }
            catch (Exception exception)
            {
                operation?.Complete("failed", exception);
                throw;
            }
        }, cancellationToken);
    }

    public ContainerNativePlan BuildPlan(TemplateSnapshot snapshot, LoadedImage source, ContainerOutputContext output,
        CancellationToken cancellationToken = default) =>
        BuildPlanCore(snapshot, source, output, previewLongEdgeHint: null, cancellationToken);

    internal ContainerNativePlan BuildPlanCore(TemplateSnapshot snapshot, LoadedImage source,
        ContainerOutputContext output, int? previewLongEdgeHint, CancellationToken cancellationToken,
        bool snapshotValidated = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(source.Metadata.ReadError))
        {
            throw new ContainerLayoutException("source.metadata", source.Metadata.ReadError);
        }

        if (PreviewImageGeometry.GetOrientedPixelSize(source) != output.OrientedSourceSize)
        {
            throw new ContainerLayoutException("outputContext.orientedSourceSize",
                "The output context does not match the selected photo.");
        }

        var evaluated = snapshotValidated
            ? _evaluator.EvaluateValidated(snapshot, source.Metadata, output)
            : _evaluator.Evaluate(snapshot, source.Metadata, output);
        var validatedLayout = ValidatedLayoutDocument.Validate(evaluated.Document.Layout);
        var plan = _plans.Build(ValidatedPaintDocument.Validate(evaluated.Document, validatedLayout), output);
        ValidateBudget(plan);
        if (evaluated.HasAutomaticForegrounds)
        {
            var painted = TemplateAutomaticForegroundResolver.Resolve(evaluated, plan, source, _renderer,
                cancellationToken, previewLongEdgeHint);
            cancellationToken.ThrowIfCancellationRequested();
            plan = _plans.Build(ValidatedPaintDocument.Validate(painted, validatedLayout), output);
        }

        return plan with { Occurrences = evaluated.Occurrences };
    }

    private LoadedImage OpenCachedSource(string fullPath)
    {
        var file = new FileInfo(fullPath);
        if (file.Exists)
        {
            var key = new SourceCacheKey(fullPath, file.Length, file.LastWriteTimeUtc.Ticks);
            lock (_sourceLock)
            {
                EvictStaleSourceVersionsLocked(fullPath, key.Length, key.LastWriteUtcTicks);
                var existing = FindSourceNodeLocked(key);
                if (existing is not null)
                {
                    _sourceLru.Remove(existing);
                    _sourceLru.AddFirst(existing);
                    return existing.Value.Source;
                }
            }
        }

        var loaded    = _images.Open(fullPath);
        var afterFile = new FileInfo(fullPath);
        if (afterFile.Exists && string.IsNullOrWhiteSpace(loaded.Metadata.ReadError))
        {
            var finalKey = new SourceCacheKey(fullPath, afterFile.Length, afterFile.LastWriteTimeUtc.Ticks);
            lock (_sourceLock)
            {
                EvictStaleSourceVersionsLocked(fullPath, finalKey.Length, finalKey.LastWriteUtcTicks);
                var existing = FindSourceNodeLocked(finalKey);
                if (existing is not null)
                {
                    _sourceLru.Remove(existing);
                    _sourceLru.AddFirst(existing);
                    return existing.Value.Source;
                }

                _sourceLru.AddFirst(new CachedSourceEntry(finalKey, loaded));
                while (_sourceLru.Count > MaxCachedSources)
                {
                    _sourceLru.RemoveLast();
                }
            }
        }

        return loaded;
    }

    private LinkedListNode<CachedSourceEntry>? FindSourceNodeLocked(SourceCacheKey key)
    {
        for (var node = _sourceLru.First; node is not null; node = node.Next)
        {
            if (node.Value.Key.Equals(key))
            {
                return node;
            }
        }

        return null;
    }

    private void EvictStaleSourceVersionsLocked(string fullPath, long length, long lastWriteUtcTicks)
    {
        for (var node = _sourceLru.First; node is not null;)
        {
            var next = node.Next;
            var key  = node.Value.Key;
            if (PathComparer.Equals(key.FullPath, fullPath)
                && (key.Length != length || key.LastWriteUtcTicks != lastWriteUtcTicks))
            {
                _sourceLru.Remove(node);
            }

            node = next;
        }
    }

    public const long MaxCanvasPixels   = 128_000_000L;
    public const int  MaxCanvasEdgePx   = 32_768;

    private static void ValidateBudget(ContainerNativePlan plan)
    {
        // A displayed proxy never changes the requested output or makes an oversized design valid.
        var size = plan.Layout.CanvasPixelSize;
        if (size.Width > MaxCanvasEdgePx || size.Height > MaxCanvasEdgePx)
        {
            throw new ContainerLayoutException("outputContext.canvas.budget",
                $"The canvas ({size.Width}x{size.Height}) exceeds the {MaxCanvasEdgePx} px single-edge limit.");
        }

        if ((long)size.Width * size.Height > MaxCanvasPixels)
        {
            throw new ContainerLayoutException("outputContext.canvas.budget",
                $"The canvas ({size.Width}x{size.Height}) exceeds the 128 megapixel layout budget.");
        }
    }

    private readonly record struct SourceCacheKey(string FullPath, long Length, long LastWriteUtcTicks)
        : IEquatable<SourceCacheKey>
    {
        public bool Equals(SourceCacheKey other) =>
            PathComparer.Equals(FullPath, other.FullPath)
            && Length == other.Length
            && LastWriteUtcTicks == other.LastWriteUtcTicks;

        public override int GetHashCode() => HashCode.Combine(PathComparer.GetHashCode(FullPath), Length,
            LastWriteUtcTicks);
    }

    private sealed record CachedSourceEntry(SourceCacheKey Key, LoadedImage Source);
}
