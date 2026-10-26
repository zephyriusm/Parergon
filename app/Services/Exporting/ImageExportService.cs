using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Services.Exporting;

public sealed class ImageExportService : IImageExportService {
    private readonly ImageService _imageService;
    private readonly NativeRenderRequestBuilder _requestBuilder;
    private readonly NativeImageExportWriter _writer;
    private readonly OutputPathPlanner _pathPlanner;

    public ImageExportService(
        ImageService imageService,
        NativeRenderRequestBuilder requestBuilder,
        NativeImageExportWriter writer,
        OutputPathPlanner pathPlanner) {
        _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _requestBuilder = requestBuilder ?? throw new ArgumentNullException(nameof(requestBuilder));
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _pathPlanner = pathPlanner ?? throw new ArgumentNullException(nameof(pathPlanner));
    }

    public Task<ExportResult> ExportAsync(
        ExportJob job,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken) {
        ArgumentNullException.ThrowIfNull(job);
        var formattingOptions = _requestBuilder.CaptureFormattingOptions();
        return Task.Run(() => Export(job, progress, cancellationToken, formattingOptions), CancellationToken.None);
    }

    private ExportResult Export(
        ExportJob job,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken,
        Parergon.App.Models.Rendering.MetadataFormattingOptions formattingOptions) {
        ArgumentException.ThrowIfNullOrWhiteSpace(job.DestinationFolder);
        if (!Directory.Exists(job.DestinationFolder)) {
            throw new DirectoryNotFoundException(
                $"The output folder does not exist: {job.DestinationFolder}");
        }

        var sourcePaths = job.SourcePaths.ToArray();
        var failures = new List<ExportFailure>();
        var reservedPaths = OutputPathPlanner.CreateReservationSet();
        var succeeded = 0;

        for (var index = 0; index < sourcePaths.Length; index++) {
            if (cancellationToken.IsCancellationRequested) {
                return CreateResult(sourcePaths.Length, succeeded, failures, cancelled: true);
            }

            var sourcePath = sourcePaths[index];
            try {
                var effectiveTemplate = job.EffectiveTemplate;
                if (job.PhotoTemplates is not null) {
                    if (!job.PhotoTemplates.TryGetValue(Path.GetFullPath(sourcePath), out effectiveTemplate)) {
                        throw new InvalidOperationException("This photo has no watermark template instance.");
                    }
                }
                var source = _imageService.Open(sourcePath);
                if (job.MetadataOverrides?.TryGetValue(Path.GetFullPath(sourcePath), out var metadataOverride) == true) {
                    source = source.WithMetadata(metadataOverride.ApplyTo(source.Metadata));
                }
                var outputFormat = ResolveOutputFormat(job.FormatMode, source.Format);
                var orientedSource = PreviewImageGeometry.CreateOrientedVariant(source);
                while (true) {
                    var outputPath = _pathPlanner.CreateAvailablePath(
                        job.DestinationFolder,
                        sourcePath,
                        source.Format,
                        outputFormat,
                        job.FormatMode,
                        reservedPaths);
                    var output = outputFormat == NativeImageFormat.Jpeg
                        ? new NativeOutputImage(outputPath, outputFormat, job.JpegQuality)
                        : new NativeOutputImage(outputPath, outputFormat);
                    var request = _requestBuilder.Create(effectiveTemplate, orientedSource, output, formattingOptions);
                    try {
                        _writer.Write(request, source.Metadata.Orientation);
                        break;
                    }
                    catch (NativeImageExportException exception)
                        when (exception.Status == NativeExportFileStatus.OutputExists) {
                    }
                }
                succeeded++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException) {
                failures.Add(new ExportFailure(sourcePath, exception.GetBaseException().Message));
            }

            progress?.Report(new ExportProgress(
                index + 1,
                sourcePaths.Length,
                succeeded,
                failures.Count,
                Path.GetFileName(sourcePath)));
        }

        return CreateResult(sourcePaths.Length, succeeded, failures, cancelled: false);
    }

    private static ExportResult CreateResult(
        int total,
        int succeeded,
        IReadOnlyList<ExportFailure> failures,
        bool cancelled) {
        return new ExportResult(
            total,
            succeeded,
            failures.Count,
            cancelled,
            Array.AsReadOnly(failures.ToArray()));
    }

    private static NativeImageFormat ResolveOutputFormat(
        OutputFormatMode formatMode,
        ImageFileFormat sourceFormat) {
        return formatMode switch {
            OutputFormatMode.Auto => sourceFormat switch {
                ImageFileFormat.Jpeg => NativeImageFormat.Jpeg,
                ImageFileFormat.Png => NativeImageFormat.Png,
                _ => throw new NotSupportedException($"Source format '{sourceFormat}' is not supported."),
            },
            OutputFormatMode.Jpeg => NativeImageFormat.Jpeg,
            OutputFormatMode.Png => NativeImageFormat.Png,
            _ => throw new ArgumentOutOfRangeException(nameof(formatMode), formatMode, null),
        };
    }
}
