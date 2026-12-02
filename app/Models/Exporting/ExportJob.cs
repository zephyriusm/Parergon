namespace Parergon.App.Models.Exporting;

public sealed record ExportProgress(
    int Completed,
    int Total,
    int Succeeded,
    int Failed,
    string CurrentFileName);

public sealed record ExportFailure(string SourcePath, string Message, Exception? Exception = null);

public sealed record ExportResult(
    int Total,
    int Succeeded,
    int Failed,
    bool Cancelled,
    IReadOnlyList<ExportFailure> Failures);
