using Parergon.App.Models.Exporting;

namespace Parergon.App.Services.Exporting;

public interface IImageExportService {
    Task<ExportResult> ExportAsync(
        ExportJob job,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken);
}
