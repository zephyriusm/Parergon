using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Rendering;

public sealed record TemplatePreviewResult(WriteableBitmap Bitmap, ContainerNativePlan Plan, LoadedImage Source);

public interface ITemplatePreviewService
{
    Task<TemplatePreviewResult> RenderAsync(TemplateSnapshot snapshot, string photoPath, double? outputPpi = null,
        int previewLongEdge = 1280, CancellationToken cancellationToken = default);

    Task<TemplatePreviewResult> RenderWithMetadataAsync(TemplateSnapshot snapshot, string photoPath,
        ImageMetadataOverride metadataOverride, double? outputPpi = null, int previewLongEdge = 1280,
        CancellationToken cancellationToken = default) =>
        metadataOverride.IsEmpty
            ? RenderAsync(snapshot, photoPath, outputPpi, previewLongEdge, cancellationToken)
            : throw new NotSupportedException("This preview producer cannot apply a photo metadata override.");
}

/// <summary>Captures full output geometry before producing a smaller display bitmap.</summary>
public sealed class TemplatePreviewService(
    ImageService images,
    TemplateDefinitionEvaluator evaluator,
    ContainerNativePlanBuilder plans,
    ContainerNativeRenderer renderer,
    TemplateDocumentSerializer serializer) : ITemplatePreviewService
{
    private readonly ImageService _images = images ?? throw new ArgumentNullException(nameof(images));

    private readonly TemplateDefinitionEvaluator _evaluator =
        evaluator ?? throw new ArgumentNullException(nameof(evaluator));

    private readonly ContainerNativePlanBuilder _plans = plans ?? throw new ArgumentNullException(nameof(plans));
    private readonly ContainerNativeRenderer _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));

    private readonly TemplateDocumentSerializer _serializer =
        serializer ?? throw new ArgumentNullException(nameof(serializer));

    public Task<TemplatePreviewResult> RenderAsync(TemplateSnapshot snapshot, string photoPath,
        double? outputPpi = null,
        int previewLongEdge = 1280, CancellationToken cancellationToken = default) =>
        RenderCapturedAsync(snapshot, photoPath, null, outputPpi, previewLongEdge, cancellationToken);

    public Task<TemplatePreviewResult> RenderWithMetadataAsync(TemplateSnapshot snapshot, string photoPath,
        ImageMetadataOverride metadataOverride, double? outputPpi = null, int previewLongEdge = 1280,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadataOverride);
        return RenderCapturedAsync(snapshot, photoPath, metadataOverride with { }, outputPpi, previewLongEdge,
            cancellationToken);
    }

    private Task<TemplatePreviewResult> RenderCapturedAsync(TemplateSnapshot snapshot, string photoPath,
        ImageMetadataOverride? metadataOverride,
        double? outputPpi, int previewLongEdge, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(photoPath);
        if (previewLongEdge is < 1 or > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(previewLongEdge));
        }

        var captured     = _serializer.DeserializeSnapshot(_serializer.SerializeSnapshot(snapshot));
        var capturedPath = Path.GetFullPath(photoPath);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            ContainerNativeRenderer.EnsureTemplateNativeContract();
            var source = _images.Open(capturedPath);
            if (metadataOverride is not null)
            {
                source = source.WithMetadata(metadataOverride.ApplyTo(source.Metadata));
            }

            if (!string.IsNullOrWhiteSpace(source.Metadata.ReadError))
            {
                throw new ContainerLayoutException("source.metadata", source.Metadata.ReadError);
            }

            var oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
            var output   = new ContainerOutputContext(oriented, oriented, outputPpi);
            var plan     = BuildPlan(captured, source, output, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var bitmap = _renderer.RenderPreview(plan, source, previewLongEdge, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                bitmap.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return new TemplatePreviewResult(bitmap, plan, source);
        }, cancellationToken);
    }

    public ContainerNativePlan BuildPlan(TemplateSnapshot snapshot, LoadedImage source, ContainerOutputContext output,
        CancellationToken cancellationToken = default)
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

        var evaluated = _evaluator.Evaluate(snapshot, source.Metadata, output);
        var plan      = _plans.Build(evaluated.Document, output);
        ValidateBudget(plan);
        if (evaluated.AutomaticForegrounds.Count != 0)
        {
            var painted =
                TemplateAutomaticForegroundResolver.Resolve(evaluated, plan, source, _renderer, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            plan = _plans.Build(painted, output);
        }

        return plan with { Occurrences = evaluated.Occurrences };
    }

    private static void ValidateBudget(ContainerNativePlan plan)
    {
        // A displayed proxy never changes the requested output or makes an oversized design valid.
        var size = plan.Layout.CanvasPixelSize;
        if ((long)size.Width * size.Height > 64_000_000)
        {
            throw new ContainerLayoutException("outputContext.canvas",
                "The canvas exceeds the 64 megapixel preview layout budget.");
        }
    }
}
