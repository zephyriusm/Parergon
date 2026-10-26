using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;

namespace Parergon.App.Models.Exporting;

public sealed record ExportJob(
    IReadOnlyList<string> SourcePaths,
    EffectiveTemplate EffectiveTemplate,
    string DestinationFolder,
    OutputFormatMode FormatMode,
    int JpegQuality,
    IReadOnlyDictionary<string, ImageMetadataOverride>? MetadataOverrides = null,
    IReadOnlyDictionary<string, EffectiveTemplate>? PhotoTemplates = null);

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
