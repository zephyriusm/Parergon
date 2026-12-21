using Avalonia.Media.Imaging;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Rendering;

/// <summary>The materialized template and photo-level metadata captured for one photo.</summary>
public sealed record GalleryPhotoRenderInput(
    string PhotoId,
    string SourcePath,
    TemplateSnapshot Snapshot,
    ImageMetadataOverride? MetadataOverride = null,
    double? OutputPpi = null,
    PhotoCropSpec? Crop = null)
{
    // A viewport may borrow its already loaded source. Validation and export always read their own source.
    public LoadedImage? PreviewSource
    {
        get;
        init;
    }

    public ImageFileVersion? PreviewSourceVersion
    {
        get;
        init;
    }
}

public sealed record GalleryPhotoValidationResult(ContainerNativePlan Plan, LoadedImage Source);

public interface IGalleryTemplateRenderService
{
    Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
        CancellationToken cancellationToken = default);

    Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
        CancellationToken cancellationToken = default);

    Task<TemplatePreviewResult.RawFrame> PreviewRawAsync(string sourcePath, LoadedImage? previewSource = null,
        ImageFileVersion? previewSourceVersion = null, int previewLongEdge = 1280, double renderScaling = 1d,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This gallery render service does not support raw preview rendering.");

    Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
        OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
        OutputFormatMode formatMode, int jpegQuality, string? fileNameSuffix,
        IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        ExportAsync(inputs, destinationFolder, formatMode, jpegQuality, progress, cancellationToken);
}

/// <summary>Shares one physical-plan pipeline between Gallery validation, preview and per-photo export.</summary>
public sealed class GalleryTemplateRenderService(
    ImageService images,
    TemplatePreviewService previews,
    ContainerNativeRenderer renderer,
    TemplateDocumentSerializer serializer,
    OutputPathPlanner pathPlanner,
    PreviewPerformanceDiagnostics? diagnostics = null) : IGalleryTemplateRenderService
{
    private readonly ImageService            _images   = images ?? throw new ArgumentNullException(nameof(images));
    private readonly TemplatePreviewService  _previews = previews ?? throw new ArgumentNullException(nameof(previews));
    private readonly ContainerNativeRenderer _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));

    private readonly TemplateDocumentSerializer _serializer =
        serializer ?? throw new ArgumentNullException(nameof(serializer));

    private readonly OutputPathPlanner _paths = pathPlanner ?? throw new ArgumentNullException(nameof(pathPlanner));

    private readonly PreviewPerformanceDiagnostics _diagnostics =
        diagnostics ?? PreviewPerformanceDiagnostics.Disabled;

    public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
        CancellationToken cancellationToken = default)
    {
        var captured = Capture(input);
        return Task.Run(() => Validate(captured, cancellationToken), cancellationToken);
    }

    public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
        CancellationToken cancellationToken = default)
    {
        if (previewLongEdge is < 1 or > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(previewLongEdge));
        }

        var captured = Capture(input);
        return Task.Run(() =>
        {
            using var operation = _diagnostics.Start("gallery-preview", captured.Snapshot.ContentHash);
            using var scope     = operation?.Enter("worker");
            try
            {
                var evaluated = Validate(captured, cancellationToken, ReusablePreviewSource(captured), previewLongEdge);
                operation?.SetSource(evaluated.Plan.OutputContext.OrientedSourceSize,
                    _renderer.SelectProxyLevel(evaluated.Plan, previewLongEdge));
                WriteableBitmap bitmap;
                using (PreviewTimingOperation.MeasureCurrent("render_preview"))
                {
                    bitmap = _renderer.RenderPreview(evaluated.Plan, evaluated.Source, previewLongEdge,
                        cancellationToken);
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    bitmap.Dispose();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                operation?.Complete("committed");
                return new TemplatePreviewResult(bitmap, evaluated.Plan, evaluated.Source);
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

    public Task<TemplatePreviewResult.RawFrame> PreviewRawAsync(string sourcePath, LoadedImage? previewSource = null,
        ImageFileVersion? previewSourceVersion = null, int previewLongEdge = 1280, double renderScaling = 1d,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        if (previewLongEdge is < 0 or > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(previewLongEdge));
        }

        var fullPath = Path.GetFullPath(sourcePath);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            LoadedImage? reusable = null;
            if (previewSource is not null && previewSourceVersion is { } version
                && string.Equals(previewSource.SourcePath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                var file = new FileInfo(fullPath);
                if (file.Exists && file.Length == version.Length
                    && file.LastWriteTimeUtc.Ticks == version.LastWriteUtcTicks)
                {
                    reusable = previewSource;
                }
            }

            var source = reusable ?? _images.Open(fullPath);
            cancellationToken.ThrowIfCancellationRequested();
            var bitmap = _renderer.RenderRawPreview(source, previewLongEdge, renderScaling, cancellationToken);
            return new TemplatePreviewResult.RawFrame(bitmap, source);
        }, cancellationToken);
    }

    public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
        OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        ExportAsync(inputs, destinationFolder, formatMode, jpegQuality, OutputPathPlanner.DefaultFileNameSuffix,
            progress, cancellationToken);

    public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
        OutputFormatMode formatMode, int jpegQuality, string? fileNameSuffix,
        IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolder);
        if (!Enum.IsDefined(formatMode))
        {
            throw new ArgumentOutOfRangeException(nameof(formatMode));
        }

        if (jpegQuality is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(jpegQuality));
        }

        if (!OutputPathPlanner.IsValidFileNameSuffix(fileNameSuffix))
        {
            throw new ArgumentException("The output file name suffix is invalid.", nameof(fileNameSuffix));
        }

        // Capture before scheduling: later selection, overrides, settings or list changes
        // cannot affect an in-flight export batch.
        var captured = inputs.Select(Capture).ToArray();
        var folder   = Path.GetFullPath(destinationFolder);
        return Task.Run(
            () => Export(captured, folder, formatMode, jpegQuality, fileNameSuffix, progress, cancellationToken),
            CancellationToken.None);
    }

    private GalleryPhotoRenderInput Capture(GalleryPhotoRenderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.PhotoId);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.SourcePath);
        return input with
        {
            SourcePath = Path.GetFullPath(input.SourcePath),
            Snapshot = _serializer.ValidateSnapshot(input.Snapshot),
            MetadataOverride = input.MetadataOverride is { } metadata ? metadata with { } : null,
        };
    }

    private static LoadedImage? ReusablePreviewSource(GalleryPhotoRenderInput input)
    {
        if (input.PreviewSource is not { } source || input.PreviewSourceVersion is not { } version
                                                  || !string.Equals(source.SourcePath, input.SourcePath,
                                                      StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var file = new FileInfo(input.SourcePath);
        return file.Exists && file.Length == version.Length && file.LastWriteTimeUtc.Ticks == version.LastWriteUtcTicks
            ? source
            : null;
    }

    private GalleryPhotoValidationResult Validate(GalleryPhotoRenderInput input, CancellationToken cancellationToken,
        LoadedImage? previewSource = null, int? previewLongEdgeHint = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ContainerNativeRenderer.EnsureNativeContract();
        LoadedImage source;
        using (PreviewTimingOperation.MeasureCurrent("source_load"))
        {
            source = previewSource ?? _images.Open(input.SourcePath);
            cancellationToken.ThrowIfCancellationRequested();
            if (input.MetadataOverride is { } metadata)
            {
                source = source.WithMetadata(metadata.ApplyTo(source.Metadata));
            }
        }

        if (!string.IsNullOrWhiteSpace(source.Metadata.ReadError))
        {
            throw new ContainerLayoutException("source.metadata", source.Metadata.ReadError);
        }

        var size = PreviewImageGeometry.GetOrientedPixelSize(source);
        NormalizedCropRect? sourceCrop              = null;
        var                 croppedSize             = size;
        double?             targetCanvasAspectRatio = null;
        if (input.Crop is { } cropSpec)
        {
            if (!cropSpec.Region.IsFullFrame)
            {
                var aligned = cropSpec.Region.ToPixelAlignedNormalized(size);
                if (!aligned.IsFullFrame)
                {
                    sourceCrop  = aligned;
                    croppedSize = aligned.ToPixelRect(size).Size;
                }
            }

            if (cropSpec.CanvasPadMode == CanvasAspectPadMode.FollowPhotoCrop)
            {
                targetCanvasAspectRatio = sourceCrop is not null
                    ? (double)croppedSize.Width / croppedSize.Height
                    : PhotoCropGeometry.ResolveEffectiveAspectRatio(size, cropSpec.Preset, cropSpec.Orientation);
            }
        }

        ContainerNativePlan plan;
        using (PreviewTimingOperation.MeasureCurrent("evaluate_plan"))
        {
            plan = _previews.BuildPlanCore(input.Snapshot, source,
                new ContainerOutputContext(size, croppedSize, input.OutputPpi, sourceCrop, targetCanvasAspectRatio),
                previewLongEdgeHint, cancellationToken, snapshotValidated: true);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new GalleryPhotoValidationResult(plan, source);
    }

    private ExportResult Export(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
        OutputFormatMode formatMode, int jpegQuality, string? fileNameSuffix, IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destinationFolder);
        var failures  = new List<ExportFailure>();
        var reserved  = OutputPathPlanner.CreateReservationSet();
        var succeeded = 0;
        foreach (var input in inputs)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Result(cancelled: true);
            }

            try
            {
                var evaluated = Validate(input, cancellationToken);
                var format    = ResolveFormat(formatMode, evaluated.Source.Format);
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var path = _paths.CreateAvailablePath(destinationFolder, input.SourcePath, evaluated.Source.Format,
                        format, formatMode, reserved, fileNameSuffix);
                    var output = new NativeOutputImage(path, format,
                        format == NativeImageFormat.Jpeg ? jpegQuality : null);
                    try
                    {
                        _renderer.Export(evaluated.Plan, evaluated.Source, output);
                        break;
                    }
                    catch (NativeImageExportException exception) when (exception.Status ==
                                                                       NativeExportFileStatus.OutputExists)
                    {
                        // Another process claimed this name. Native did not overwrite it.
                    }
                }

                succeeded++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Result(cancelled: true);
            }
            catch (Exception exception)
            {
                failures.Add(new ExportFailure(input.SourcePath, exception.GetBaseException().Message, exception));
            }

            progress?.Report(new ExportProgress(succeeded + failures.Count, inputs.Count, succeeded, failures.Count,
                Path.GetFileName(input.SourcePath)));
        }

        return Result(cancelled: false);

        ExportResult Result(bool cancelled) =>
            new(inputs.Count, succeeded, failures.Count, cancelled, failures.AsReadOnly());
    }

    private static NativeImageFormat ResolveFormat(OutputFormatMode mode, ImageFileFormat source) => mode switch
    {
        OutputFormatMode.Jpeg => NativeImageFormat.Jpeg,
        OutputFormatMode.Png => NativeImageFormat.Png,
        OutputFormatMode.Auto when source == ImageFileFormat.Jpeg => NativeImageFormat.Jpeg,
        OutputFormatMode.Auto when source == ImageFileFormat.Png => NativeImageFormat.Png,
        _ => throw new NotSupportedException($"Source format '{source}' is not supported."),
    };
}
