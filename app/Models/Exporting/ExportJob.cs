using Watermark.App.Models.Templates;

namespace Watermark.App.Models.Exporting;

public sealed record ExportJob(
    IReadOnlyList<string> SourcePaths,
    EffectiveTemplate EffectiveTemplate,
    string DestinationFolder,
    OutputFormatMode FormatMode,
    int JpegQuality);

public sealed record ExportProgress(
    int Completed,
    int Total,
    int Succeeded,
    int Failed,
    string CurrentFileName);

public sealed record ExportFailure(string SourcePath, string Message);

public sealed record ExportResult(
    int Total,
    int Succeeded,
    int Failed,
    bool Cancelled,
    IReadOnlyList<ExportFailure> Failures);
